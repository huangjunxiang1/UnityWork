using System.Reflection;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

internal record UpdateStatus(string Title, string Detail, double? Percent = null, string? Versions = null);
internal static class UpdateEngine
{
    static string CurrentPlatform()
    {
        if (OperatingSystem.IsWindows())
            return Environment.Is64BitOperatingSystem ? "StandaloneWindows64" : "StandaloneWindows";
        if (OperatingSystem.IsMacOS()) return "StandaloneOSX";
        if (OperatingSystem.IsLinux() && Environment.Is64BitOperatingSystem) return "StandaloneLinux64";
        throw new PlatformNotSupportedException("当前系统没有对应的客户端平台。");
    }

    internal static bool CanReuse(Version? installed, string? hash, Release next) =>
        installed == next.Version &&
            !string.IsNullOrEmpty(hash) && hash.Equals(next.Sha256, StringComparison.OrdinalIgnoreCase);

    public static async Task Run(IProgress<UpdateStatus> progress, CancellationToken token)
    {
        var minimumDisplay = Task.Delay(TimeSpan.FromSeconds(2), token);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        // Keep the installed game outside the signed macOS bundle.
        if (OperatingSystem.IsMacOS() && directory.Name == "MacOS" &&
            directory.Parent?.Name == "Contents" && directory.Parent.Parent?.Extension == ".app")
            directory = directory.Parent.Parent.Parent!;
        Directory.SetCurrentDirectory(directory.FullName);
        using var guard = new FileStream("update.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        var address = typeof(UpdateEngine).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "BootstrapUrl").Value;
        var bootstrap = new Uri(address!, UriKind.Absolute);
        var platform = CurrentPlatform();
        var root = new Uri(bootstrap, $"../../cdn/player/{platform}/");
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        http.MaxResponseContentBufferSize = 65536;
        progress.Report(new("检查更新", "正在获取版本信息…"));
        http.DefaultRequestHeaders.CacheControl = new() { NoCache = true };
        var main = JsonSerializer.Deserialize<Startup>(await http.GetByteArrayAsync(bootstrap, token));
        http.DefaultRequestHeaders.CacheControl = null;
        if (main?.players == null || !main.players.TryGetValue(platform, out var envelope) || envelope == null)
            throw new InvalidDataException("启动配置中尚未发布当前平台的签名更新包。");
        using var verifier = RSA.Create();
        using var key = new StreamReader(typeof(UpdateEngine).Assembly.GetManifestResourceStream("public.xml")!);
        verifier.FromXmlString(key.ReadToEnd());
        if (!verifier.VerifyData(envelope.Data, envelope.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("更新清单签名无效。");
        var next = JsonSerializer.Deserialize<Release>(envelope.Data)!;
        if (next.Version == null || !ValidEntry(next.Entry)) throw new InvalidDataException("此安装包不适用于当前系统，请检查下载地址。");
        const string current = "current";
        const string backup = "previous";
        if (!Directory.Exists(current) && File.Exists(Path.Combine(backup, "app.version")))
            Directory.Move(backup, current);
        var marker = Path.Combine(current, "app.version");
        var local = File.Exists(marker) ? File.ReadAllLines(marker) : [];
        if (Directory.Exists(current) && local.Length == 0 && Directory.EnumerateFileSystemEntries(current).Any())
            throw new IOException("current 中存在未识别的文件，请选择空目录安装。");
        Version? installed = local.Length > 0 ? Version.Parse(local[0]) : null;
        var entry = local.Length > 1 ? local[1] : next.Entry;
        if (!ValidEntry(entry)) throw new InvalidDataException("本地程序名无效。");
        progress.Report(new("检查版本", "正在检查本地文件…", null, $"本地  {installed?.ToString() ?? "未安装"}     /     目标  {next.Version}"));

        if (entry == next.Entry && CanReuse(installed, local.ElementAtOrDefault(2), next) && Complete(current, entry))
        {
            token.ThrowIfCancellationRequested();
            progress.Report(new("启动游戏", "与发布清单一致", 100));
            await minimumDisplay;
            token.ThrowIfCancellationRequested();
            Launch(entry);
            CleanupAfterLaunch(backup);
            return;
        }
        var url = new Uri(root, next.Zip);
        if (!root.IsBaseOf(url) || url.UserInfo.Length > 0) throw new InvalidDataException("下载地址超出发布目录。");
        var stage = Directory.CreateDirectory("staging-" + Guid.NewGuid().ToString("N")).FullName;
        try
        {
            using (var file = new FileStream("update.part", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose))
            {
                progress.Report(new("下载游戏", "正在连接下载服务器…"));
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                using var download = await response.Content.ReadAsStreamAsync(token);
                var total = response.Content.Headers.ContentLength;
                var clock = Stopwatch.StartNew();
                var buffer = new byte[131072];
                long last = -200;
                while (await download.ReadAsync(buffer, token) is int count && count > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, count), token);
                    var ms = clock.ElapsedMilliseconds;
                    if (ms - last < 150) continue;
                    last = ms;
                    var size = $"{file.Position / 1048576d:F1} MB";
                    if (total > 0) size += $" / {total / 1048576d:F1} MB";
                    progress.Report(new("下载游戏", $"{size}     ·     {file.Position / 1048576d / Math.Max(.1, clock.Elapsed.TotalSeconds):F1} MB/s",
                        total > 0 ? 100d * file.Position / total.Value : null));
                }
                progress.Report(new("校验文件", "正在核对安装包完整性…"));
                file.Position = 0;
                if (!Convert.ToHexString(await SHA256.HashDataAsync(file, token)).Equals(next.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("客户端校验失败。");
                file.Position = 0;
                progress.Report(new("安装游戏", "正在解压客户端…"));
                ZipFile.ExtractToDirectory(file, stage);
            }
            token.ThrowIfCancellationRequested();
            if (!Complete(stage, next.Entry)) throw new InvalidDataException("当前系统的游戏文件不完整。");
            File.WriteAllLines(Path.Combine(stage, "app.version"), [next.Version.ToString(), next.Entry, next.Sha256]);
            DeleteBackup(backup);
            progress.Report(new("启动游戏", "安装完成", 100));
            await minimumDisplay;
            token.ThrowIfCancellationRequested();
            var hadCurrent = Directory.Exists(current);
            if (hadCurrent) Directory.Move(current, backup);
            try
            {
                Directory.Move(stage, current);
                try { Launch(next.Entry); }
                catch
                {
                    Directory.Move(current, stage);
                    throw;
                }
            }
            catch
            {
                if (hadCurrent) Directory.Move(backup, current);
                throw;
            }
            CleanupAfterLaunch(backup);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }
    static void DeleteBackup(string backup)
    {
        if (!Directory.Exists(backup)) return;
        if (!File.Exists(Path.Combine(backup, "app.version")) ||
            (File.GetAttributes(backup) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("previous 不是启动器备份目录。");
        Directory.Delete(backup, true);
    }

    static void CleanupAfterLaunch(string backup)
    {
        // The game is already running. A locked backup must not trigger rollback.
        try { DeleteBackup(backup); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.TraceWarning(e.Message); }
    }

    static bool ValidEntry(string name) => !string.IsNullOrWhiteSpace(name) && name is not ("." or "..") &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains((char)92) &&
        (OperatingSystem.IsWindows() ? name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) :
         OperatingSystem.IsMacOS() ? name.EndsWith(".app", StringComparison.Ordinal) :
         !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".app", StringComparison.Ordinal));

    static bool Complete(string path, string name)
    {
        if (OperatingSystem.IsMacOS())
            return File.Exists(Path.Combine(path, name, "Contents", "Info.plist")) &&
                   Directory.Exists(Path.Combine(path, name, "Contents", "MacOS"));
        return File.Exists(Path.Combine(path, name)) &&
               File.Exists(Path.Combine(path, OperatingSystem.IsWindows() ? "UnityPlayer.dll" : "UnityPlayer.so")) &&
               Directory.Exists(Path.Combine(path, Path.GetFileNameWithoutExtension(name) + "_Data"));
    }

    static void Launch(string name)
    {
        var path = Path.GetFullPath(Path.Combine("current", name));
        var info = new ProcessStartInfo(path) { WorkingDirectory = Path.GetFullPath("current"), UseShellExecute = false };
        if (OperatingSystem.IsMacOS())
        {
            info.FileName = "/usr/bin/open";
            info.ArgumentList.Add(path);
            info.ArgumentList.Add("--args");
        }
        else if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        var mode = typeof(UpdateEngine).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "GameMode").Value;
        info.ArgumentList.Add("--game-mode=" + mode);
        using var game = Process.Start(info) ?? throw new IOException("游戏启动失败。");
        if (OperatingSystem.IsMacOS())
        {
            game.WaitForExit();
            if (game.ExitCode != 0) throw new IOException("macOS 无法打开游戏。");
        }
    }
}


record Startup(Dictionary<string, Envelope>? players);
record Envelope(byte[] Data, byte[] Signature);
record Release(Version Version, string Entry, string Zip, string Sha256);


