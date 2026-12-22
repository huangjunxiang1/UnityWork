using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static BuildTransfer;

internal static class BundleUpload
{
    internal static async IAsyncEnumerable<string> Run(string directory, int lanes, Func<Remote> connect)
    {
        var root = new DirectoryInfo(directory);
        var files = await Task.Run(() =>
        {
            var collected = CollectFiles(root);
            // 旧构建或从 YooAsset 窗口直接生成的版本也可能包含报告。
            collected.RemoveAll(file =>
            {
                if (!YooAssetPackageBuilder.IsBuildReport(file.Name)) return false;
                File.Delete(file.LocalPath);
                return true;
            });
            return collected;
        }).ConfigureAwait(false);
        if (files.Count == 0)
        {
            yield return "版本目录为空，无待传文件";
            yield break;
        }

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
                        if (exists && !file.Name.EndsWith(".version", StringComparison.OrdinalIgnoreCase))
                            File.Delete(file.LocalPath);
                        else
                            pending.Add(file);
                        scanned++;
                    }
                }).ConfigureAwait(false);
                if (progress.ElapsedMilliseconds >= 1000)
                {
                    yield return $"已比对 {scanned}/{files.Count}，已移除本地同名文件 {scanned - pending.Count}";
                    progress.Restart();
                }
            }

            long total = pending.Sum(file => file.Size);
            yield return $"文件名比对完成：已移除本地同名文件 {files.Count - pending.Count}，待上传 {pending.Count} 个，共 {total:N0} 字节";
            if (pending.Count == 0) yield break;

            int completed = 0;
            long bytes = 0;
            // A client may start loading as soon as it sees the new YooAsset version.
            foreach (var phase in pending.GroupBy(file => file.Name.EndsWith(".version", StringComparison.OrdinalIgnoreCase))
                .OrderBy(group => group.Key))
            {
                await foreach (var file in Process(phase.ToList(), sessions, connect, (remote, entry) =>
                {
                    using var input = File.OpenRead(entry.LocalPath);
                    if (input.Length != entry.Size) throw new IOException("扫描后本地文件大小发生变化");
                    remote.Publish(entry.Name, input);
                }).ConfigureAwait(false))
                {
                    bytes += file.Size;
                    yield return $"上传成功={++completed}/{pending.Count} [{bytes:N0}/{total:N0} 字节] -> {file.Name}";
                }
            }
        }
        finally
        {
            foreach (var session in sessions) session?.Dispose();
        }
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
            // A failed or disposed iterator must join its other lanes before their sessions close.
            await Task.WhenAll(active.Keys).ConfigureAwait(false);
        }
    }
}
