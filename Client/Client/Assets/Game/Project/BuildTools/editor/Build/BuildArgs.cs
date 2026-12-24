using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using YooAsset;
using Newtonsoft.Json.Linq;

[AttributeUsage(AttributeTargets.Field)]
public sealed class BuildFlagsAttribute : Attribute { }

[Serializable]
public abstract class BuildArgs
{
    internal virtual void Prepare() { }
    internal abstract Task<object> Build();
    internal abstract Task<object> Query();
    /// <summary>Web 所在时区的本地批次时间，同批次所有实例和步骤共用。</summary>
    public DateTimeOffset BatchTime { get; internal set; }
    internal Action<double?, string> ProgressSink { get; set; }

    /// <summary>上报当前阶段进度，0 到 1。无法计量时传 null，仅显示阶段及耗时。</summary>
    public void ReportProgress(double? fraction, string message = "")
    {
        if (fraction is double value)
            fraction = double.IsNaN(value) || double.IsInfinity(value) ? (double?)null : Math.Max(0, Math.Min(1, value));
        ProgressSink?.Invoke(fraction, message);
    }

    public string downloadUrl = "";

    static readonly HttpClient VersionClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };

    internal bool TryDownloadLink(string relativePath, out string link)
    {
        link = "";
        if (string.IsNullOrWhiteSpace(downloadUrl)) return false;
        // downloadUrl already maps to path on the HTTP server.
        var root = downloadUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(root, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
        link = uri.AbsoluteUri.TrimEnd('/') + "/" +
            string.Join("/", Array.ConvertAll(relativePath.Split('/'), Uri.EscapeDataString));
        return true;
    }

    internal async Task<string> PublishedVersion(ResourcePackageName package)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl)) return "";
        var url = downloadUrl.Trim().TrimEnd('/') + "/" + AssetPackages.TestOrigin + "/bootstrap.json";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.UserInfo.Length != 0)
            throw new ArgumentException("资源下载地址 downloadUrl 必须是 HTTP 或 HTTPS 地址。");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var response = await VersionClient.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound) return "";
        response.EnsureSuccessStatusCode();
        var main = JObject.Parse(await response.Content.ReadAsStringAsync());
        var version = (string)main["versions"]?[package.ToString()];
        if (string.IsNullOrWhiteSpace(version)) return "";
        if (!Version.TryParse(version, out _)) throw new InvalidOperationException($"versions.{package} 无效");
        return version;
    }

    internal async Task<string> ResourceVersion(ResourcePackageName package, string requested)
    {
        var pattern = string.IsNullOrWhiteSpace(requested) ? "x.x.x" : requested.Trim();
        if (pattern.IndexOf("x", StringComparison.OrdinalIgnoreCase) < 0) return pattern;

        var parts = pattern.Split('.');
        static bool Auto(string part) => part.Equals("x", StringComparison.OrdinalIgnoreCase);
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (parts.Length != 3 || Array.Exists(parts, part => !Auto(part) &&
            !int.TryParse(part, System.Globalization.NumberStyles.None, culture, out _)))
            throw new ArgumentException($"资源版本模板应为三段数字或 x，例如 1.x.x、x.5.x，当前为 {pattern}。");

        if (Auto(parts[0]))
        {
            var published = await PublishedVersion(package);
            parts[0] = Version.TryParse(published, out var version) ? version.Major.ToString(culture) : "1";
        }
        if (Auto(parts[1])) parts[1] = BatchTime.ToString("yyMMdd", culture);
        if (Auto(parts[2])) parts[2] = BatchTime.ToString("HHmmss", culture);
        return string.Join(".", parts);
    }
}
