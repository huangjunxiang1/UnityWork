#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static BuildTransfer;

internal static class BundleUpload
{
    internal static async IAsyncEnumerable<string> Run(string directory, int lanes, Func<Remote> connect,
        TransferContext args, string package, string directoryName, string origin)
    {
        args.ReportProgress(null, $"扫描 {package} 文件");
        var root = new DirectoryInfo(directory);
        if (!Version.TryParse(root.Name, out _)) throw new InvalidDataException("资源版本目录无效");
        var snapshot = await Task.Run(() => CollectFiles(root)).ConfigureAwait(false);
        var marker = snapshot.SingleOrDefault(f => f.Name.EndsWith(".version", StringComparison.OrdinalIgnoreCase));
        if (marker == null || File.ReadAllText(marker.LocalPath).Trim() != root.Name)
            throw new InvalidDataException("资源包版本文件与目录不一致。");
        var files = snapshot.Where(f => f != marker && Path.GetExtension(f.Name).ToLowerInvariant() is not (".json" or ".xml" or ".report"))
            .Select(f => new FileEntry { LocalPath = f.LocalPath, Size = f.Size, Name = directoryName + "/" + f.Name }).ToList();
        if (files.Count == 0) throw new InvalidDataException("没有可上传的资源。");
        var sessions = new Remote[Math.Min(lanes, files.Count)];
        var pending = new List<FileEntry>();
        try
        {
            yield return $"开始按文件名比对 {files.Count} 个文件";
            sessions[0] = await Task.Run(connect).ConfigureAwait(false);
            int scanned = 0;
            var progress = System.Diagnostics.Stopwatch.StartNew();
            foreach (var group in files.GroupBy(file => Parent(file.Name), StringComparer.Ordinal))
            {
                await Task.Run(() =>
                {
                    sessions[0].EnsureDirectory(group.Key);
                    var entries = sessions[0].ListEntries(group.Key);
                    foreach (var file in group)
                    {
                        bool exists = entries.TryGetValue(Path.GetFileName(file.Name), out bool isFile);
                        if (exists && !isFile)
                            throw new IOException($"远端同名条目不是普通文件: {file.Name}");
                        if (!exists)
                            pending.Add(file);
                        args.ReportProgress((double)++scanned / files.Count, $"比对 {package} 文件");
                    }
                }).ConfigureAwait(false);
                if (progress.ElapsedMilliseconds >= 1000)
                {
                    yield return $"已比对 {scanned}/{files.Count}，已跳过远端同名文件 {scanned - pending.Count}";
                    progress.Restart();
                }
            }

            long total = pending.Sum(file => file.Size);
            yield return $"文件名比对完成：已跳过远端同名文件 {files.Count - pending.Count}，待上传 {pending.Count} 个，共 {total:N0} 字节";
            int completed = 0;
            long bytes = 0;
            long sent = 0;
            var progressGate = new object();
            var label = $"上传 {package} 文件";
            args.ReportProgress(0, label);
            await foreach (var file in Process(pending, sessions, connect, (remote, entry) =>
            {
                using var input = File.OpenRead(entry.LocalPath);
                if (input.Length != entry.Size) throw new IOException("扫描后本地文件大小发生变化");
                long last = 0;
                void Report(long position)
                {
                    lock (progressGate)
                    {
                        if (position <= last || total == 0) return;
                        sent += position - last;
                        last = position;
                        args.ReportProgress((double)sent / total, label);
                    }
                }
                remote.Publish(entry.Name, input, Report);
                Report(entry.Size);
            }).ConfigureAwait(false))
            {
                bytes += file.Size;
                yield return $"上传成功={++completed}/{pending.Count} [{bytes:N0}/{total:N0} 字节] -> {file.Name}";
            }
            BootstrapDocument.UpdateTest(sessions[0], origin, config =>
            {
                var versions = config["versions"] ??= new Newtonsoft.Json.Linq.JObject();
                versions[package] = root.Name;
            });
        }
        finally
        {
            foreach (var session in sessions) session?.Dispose();
        }

        yield return $"版本={root.Name}";
    }

    static async IAsyncEnumerable<FileEntry> Process(List<FileEntry> files, Remote[] sessions, Func<Remote> connect,
        Action<Remote, FileEntry> action)
    {
        var active = new Dictionary<Task, (int lane, FileEntry file)>();
        int next = 0;
        void Start(int lane)
        {
            var file = files[next++];
            var task = Task.Run(() =>
            {
                try { action(sessions[lane] ??= connect(), file); }
                catch (Exception e) { throw new IOException($"处理 {file.Name} 失败：{e.Message}", e); }
            });
            active.Add(task, (lane, file));
        }
        try
        {
            for (int lane = 0; lane < sessions.Length && next < files.Count; lane++) Start(lane);
            while (active.Count > 0)
            {
                var done = await Task.WhenAny(active.Keys).ConfigureAwait(false);
                var item = active[done];
                active.Remove(done);
                await done.ConfigureAwait(false);
                if (next < files.Count) Start(item.lane);
                yield return item.file;
            }
        }
        finally
        {
            // Wait for other lanes before closing sessions after a failure.
            await Task.WhenAll(active.Keys).ConfigureAwait(false);
        }
    }
}
