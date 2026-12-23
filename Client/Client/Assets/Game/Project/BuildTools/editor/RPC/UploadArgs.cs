using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using YooAsset;
using YooAsset.Editor;

public enum UploadMethod { ssh, ftp }

[Serializable]
public abstract class UploadArgs : RPCArgs
{
    [RPCBackendOnly] public UploadMethod uploadMethod = UploadMethod.ssh;
    [RPCBackendOnly] public string uploadHost = "";
    [RPCBackendOnly] public string username = "";
    [RPCBackendOnly] public string password = "";
    [RPCBackendOnly] public string sshKey = "";
    [RPCBackendOnly(PublicInLinks = true)] public string uploadPath = "";

    [RPCBackendOnly(PublicInLinks = true)] public string downloadUrl = "";

    static readonly HttpClient VersionClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 4096
    };

    internal bool TryDownloadLink(string relativePath, out string link)
    {
        link = "";
        if (string.IsNullOrWhiteSpace(downloadUrl)) return false;
        // downloadUrl already maps to uploadPath on the HTTP server.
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
        var url = AssetPackages.GetPackageUrl(downloadUrl.Trim(), package) +
            YooAssetConfiguration.GetPackageVersionFileName(package.ToString());
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.UserInfo.Length != 0)
            throw new ArgumentException("资源下载地址 downloadUrl 必须是 HTTP 或 HTTPS 地址。");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var response = await VersionClient.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound) return "";
        response.EnsureSuccessStatusCode();
        var version = (await response.Content.ReadAsStringAsync()).Trim().TrimStart('\uFEFF');
        if (version.Length > 128 || version.IndexOfAny(new[] { '<', '>', '\r', '\n' }) >= 0)
            throw new InvalidOperationException($"{package} 的版本文件内容无效。");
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
