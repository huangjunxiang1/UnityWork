using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static BuildTransfer;

// Receipts are scoped to this workspace and task. No credentials are persisted.
sealed class ArtifactStore(string root, string cache, Invocation request, Func<Update,Task> emit, CancellationToken token)
{
    readonly string path = Path.Combine(cache, $"artifact-{request.TaskId:N}.json");
    readonly TransferContext progress = new(request.Fields["downloadUrl"]?.ToString() ?? "", emit, token);
    public TransferContext Progress => progress;
    string Get(string key) => request.Upload?[key]?.ToString() ?? "";
    string Field(string key) => request.Fields[key]?.ToString() ?? "";
    static string Required(JsonObject obj, string key) => obj[key]?.GetValue<string>() ?? throw new InvalidDataException($"缺少产物信息 {key}");
    static string Fingerprint(DirectoryInfo directory)
    {
        var lines = CollectFiles(directory).OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => $"{f.Name}:{f.Size}:{File.GetLastWriteTimeUtc(f.LocalPath).Ticks}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))));
    }

    string Selection() => string.Join("|", request.ArgumentType, Field("PackageName"), Field("vs"), Field("appVersion"), Field("mode"));
    DirectoryInfo DirectoryOf(JsonObject record)
    {
        var directory = new DirectoryInfo(Required(record, "directory"));
        var bundle = Required(record, "artifact") == "bundle";
        var basePath = Path.Combine(root, bundle ? "Bundles" : "Builds");
        var parts = Path.GetRelativePath(basePath, directory.FullName).Split(Path.DirectorySeparatorChar);
        if (parts.Length != 3 || parts.Any(p => p is ".." or "." or "") || Path.IsPathRooted(parts[0]) ||
            !Version.TryParse(Required(record,"version"), out _) ||
            (bundle ? parts[1] != Required(record,"package") || parts[2] != Required(record,"version")
                : parts[0] != Required(record,"platform") || parts[1] != Required(record,"version")))
            throw new InvalidDataException("构建产物目录无效。");
        return directory;
    }
    void Save(JsonObject record)
    {
        File.WriteAllText(path + ".tmp", record.ToJsonString());
        File.Move(path + ".tmp", path, true);
    }
    public void Remember(JsonObject record)
    {
        record["selection"] = Selection();
        record["snapshot"] = Fingerprint(DirectoryOf(record));
        record.Remove("uploaded");
        Save(record);
    }
    JsonObject Read()
    {
        if (!File.Exists(path)) throw new InvalidOperationException("请先成功构建该任务。");
        var record = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (Required(record,"selection") != Selection() || Required(record,"snapshot") != Fingerprint(DirectoryOf(record)))
            throw new InvalidOperationException("构建选择或产物已变化，请重新构建。");
        return record;
    }

    public async Task Upload()
    {
        var record = Read();
        var dir = DirectoryOf(record);
        var origin = Required(record,"origin");
        var destination = Required(record,"destination");
        var version = Required(record,"version");
        int lanes = int.TryParse(Field("uploadConcurrency"), out int n) ? Math.Clamp(n,1,16) : 4;
        var connect = ConnectionFactory(Get, lanes);
        record.Remove("uploaded");
        Save(record);
        if (Required(record,"artifact") == "bundle")
        {
            await foreach (var message in BundleUpload.Run(dir.FullName, lanes, connect, progress, Required(record,"package"), destination, origin))
                await emit(new("log",message));
        }
        else
        {
            var android = record["android"]!.GetValue<bool>();
            var entry = Required(record,"fileName");
            var platform = Required(record,"platform");
            using var signer = android ? null : PlayerUpload.OpenSigner(Field("signingKey"));
            var channels = android ? record["channels"]!.AsArray().Select(c=>c!.ToString().ToLowerInvariant()).ToArray() : new[]{""};
            if (channels.Length == 0) throw new InvalidDataException("缺少 APK 环境。");
            foreach (var channel in channels)
            {
                var suffix = android ? $"_{channel}.apk" : ".zip";
                var local = android ? entry + suffix : entry;
                var name = $"{version}_{dir.Name}{suffix}";
                await Task.Run(() => PlayerUpload.PublishPlayer(dir, local, android, connect, version, signer,
                    progress, destination, origin, platform, name), token);
                await emit(new("log", progress.TryDownloadLink($"{destination}/{name}", out var link)
                    ? $"客户端下载 {link}" : $"已上传 {name}"));
            }
            if (signer != null && progress.TryDownloadLink($"{origin}/bootstrap.json", out var url))
                await emit(new("log", $"更新清单 {url}"));
            if (!android && signer == null) await emit(new("log", "未启用签名，保留原更新清单。"));
        }
        token.ThrowIfCancellationRequested();
        if (Fingerprint(dir) != Required(record,"snapshot")) throw new IOException("上传期间产物已变化，保留本地文件。");
        record["uploaded"] = true;
        Save(record);
        // Report the uploaded artifact without reopening Unity after a Player build.
        var result = Required(record, "artifact") == "bundle"
            ? new JsonObject { ["vs"] = version }
            : new JsonObject { ["packageName"] = $"{version}_{dir.Name}" };
        await emit(new("query", Value: result));
    }

    public void Cleanup()
    {
        var record = Read();
        if (record["uploaded"]?.GetValue<bool>() != true || Required(record,"artifact") != "bundle")
            throw new InvalidOperationException("只能清理已成功上传的资源包。");
        var dir = DirectoryOf(record);
        var files = CollectFiles(dir);
        token.ThrowIfCancellationRequested();
        foreach (var file in files) File.Delete(file.LocalPath);
        foreach (var child in dir.GetDirectories("*", SearchOption.AllDirectories).OrderByDescending(d => d.FullName.Length))
            child.Delete();
        dir.Delete();
        File.Delete(path);
    }

    public JsonObject QueryPlayer(JsonObject query)
    {
        var result = new JsonObject { ["packageName"] = "" };
        if (Get("host") == "") return result;
        var android = query["android"]!.GetValue<bool>();
        var newest = DateTime.MinValue;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        const string stamp = "yyyyMMdd-HHmmss";
        using var remote = ConnectionFactory(Get, 1)();
        try
        {
            foreach (var entry in remote.ListEntries(Required(query,"playerDirectory")))
            {
                if (!entry.Value || !entry.Key.EndsWith(android ? ".apk" : ".zip",StringComparison.OrdinalIgnoreCase)) continue;
                var stem = Path.GetFileNameWithoutExtension(entry.Key);
                if (android)
                {
                    int suffix = stem.LastIndexOf('_');
                    if (suffix < 1 || !query["channels"]!.AsArray().Any(c=>c!.ToString()==stem[(suffix+1)..])) continue;
                    stem = stem[..suffix];
                }
                int split = stem.LastIndexOf('_');
                if (split < 1 || !DateTime.TryParseExact(stem[(split+1)..], new[]{stamp,stamp+"-fff"},culture,
                    System.Globalization.DateTimeStyles.None,out var time) || time <= newest) continue;
                newest = time;
                result["packageName"] = stem[..(split+1)] + time.ToString(stamp,culture);
            }
        }
        catch (Renci.SshNet.Common.SftpPathNotFoundException) { }
        catch (System.Net.WebException ex) when (ex.Response is System.Net.FtpWebResponse ftp &&
            ftp.StatusCode == System.Net.FtpStatusCode.ActionNotTakenFileUnavailable) { ftp.Dispose(); }
        return result;
    }
}
