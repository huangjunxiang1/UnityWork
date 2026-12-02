using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Renci.SshNet;
using Renci.SshNet.Common;

internal static class BundleUpload
{
    internal static Func<Remote> ConnectionFactory(string method, string url, string user, string password,
        string key, string path, int lanes)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("缺少上传服务器地址 url");
        if (method == "ftp")
        {
            if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeFtp)
                throw new ArgumentException("FTP 地址需要以 ftp:// 开头");
            return () => new Ftp(root, new NetworkCredential(user, password), lanes);
        }
        if (method != "ssh") throw new ArgumentException("上传方式必须为 ftp 或 ssh");
        if (!Uri.TryCreate("sftp://" + url, UriKind.Absolute, out var host) || host.AbsolutePath != "/")
            throw new ArgumentException("SSH 地址格式应为 host 或 host:port，目录请填写在 path 中");
        return () => new Sftp(host.IdnHost, host.Port < 0 ? 22 : host.Port, user, password, key, path);
    }

    internal static async IAsyncEnumerable<string> Run(string directory, int lanes, Func<Remote> connect)
    {
        var root = new DirectoryInfo(directory);
        var files = await Task.Run(() => CollectFiles(root)).ConfigureAwait(false);
        if (files.Count == 0)
        {
            yield return "版本目录为空，无待传文件";
            yield break;
        }

        var sessions = new Remote[Math.Min(lanes, files.Count)];
        var pending = new List<FileEntry>();
        try
        {
            yield return $"开始校验 {files.Count} 个文件，并发 {sessions.Length} 路";
            await Task.Run(() =>
            {
                sessions[0] = connect();
                foreach (var dir in files.Select(file => Parent(file.Name)).Distinct(StringComparer.Ordinal))
                    sessions[0].EnsureDirectory(dir);
            }).ConfigureAwait(false);
            int scanned = 0;
            var progress = System.Diagnostics.Stopwatch.StartNew();
            await foreach (var file in Process(files, sessions, connect, (remote, entry) =>
            {
                byte[] digest = remote.GetDigest(entry.Name, entry.Size);
                if (digest == null) return;
                // Keep the local file stable between the final comparison and removal.
                using var stream = new FileStream(entry.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length != entry.Size || !Digest(stream).SequenceEqual(digest)) return;
                File.Delete(entry.LocalPath);
                entry.Identical = true;
            }).ConfigureAwait(false))
            {
                if (!file.Identical) pending.Add(file);
                scanned++;
                if (progress.ElapsedMilliseconds >= 1000)
                {
                    yield return $"已校验 {scanned}/{files.Count}，已移除相同文件 {scanned - pending.Count}";
                    progress.Restart();
                }
            }

            long total = pending.Sum(file => file.Size);
            yield return $"校验完成：已移除相同文件 {files.Count - pending.Count}，待上传 {pending.Count} 个，共 {total:N0} 字节";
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
                    if (input.Length != entry.Size) throw new IOException("校验后本地文件大小发生变化");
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

    sealed class FileEntry
    {
        public string Name;
        public string LocalPath;
        public long Size;
        public bool Identical;
    }

    static List<FileEntry> CollectFiles(DirectoryInfo root)
    {
        if (!root.Exists) throw new DirectoryNotFoundException(root.FullName);
        // A version folder is pruned in place. Never follow a link into another output or the source tree.
        for (var parent = root; parent != null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException($"版本目录经过链接: {parent.FullName}");
        var files = new List<FileEntry>();
        void Visit(DirectoryInfo dir)
        {
            foreach (var entry in dir.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException($"版本目录包含链接: {entry.FullName}");
                if (entry is DirectoryInfo child) Visit(child);
                else if (entry is FileInfo file)
                    files.Add(new FileEntry { Name = Path.GetRelativePath(root.FullName, file.FullName).Replace(Path.DirectorySeparatorChar, '/'),
                        LocalPath = file.FullName, Size = file.Length });
            }
        }
        Visit(root);
        return files;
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

    static string Parent(string name) => name.Substring(0, Math.Max(0, name.LastIndexOf('/')));
    static byte[] Digest(Stream stream)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(stream);
    }

    internal abstract class Remote : IDisposable
    {
        public abstract byte[] GetDigest(string name, long localSize);
        public abstract void EnsureDirectory(string directory);
        protected abstract void Write(string name, Stream input);
        protected abstract void Replace(string staged, string name);
        protected abstract void Remove(string name);
        public abstract void Dispose();

        public void Publish(string name, Stream input)
        {
            // Stage alongside the destination so a dropped transfer leaves the published file intact.
            string staged = name.Substring(0, name.LastIndexOf('/') + 1) + ".rpc-" + Guid.NewGuid().ToString("N");
            try
            {
                Write(staged, input);
                Replace(staged, name);
            }
            catch
            {
                try { Remove(staged); } catch { /* Preserve the transfer error if disconnected. */ }
                throw;
            }
        }

        // Some servers can rename but cannot replace an existing file in one operation.
        protected void ReplaceWithBackup(string staged, string name, Action<string, string> rename)
        {
            string backup = staged + ".bak";
            rename(name, backup);
            try { rename(staged, name); }
            catch (Exception failure)
            {
                try { rename(backup, name); }
                catch (Exception rollback) { throw new IOException($"无法恢复远端文件 {name}，原文件保存在 {backup}", new AggregateException(failure, rollback)); }
                throw;
            }
            Remove(backup);
        }
    }

    sealed class Ftp : Remote
    {
        readonly Uri root;
        readonly NetworkCredential credentials;
        readonly HashSet<Uri> directories = new HashSet<Uri>();
        readonly Dictionary<string, HashSet<string>> listings = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        public Ftp(Uri root, NetworkCredential credentials, int lanes)
        {
            this.root = root;
            this.credentials = credentials;
            var point = ServicePointManager.FindServicePoint(root);
            if (point.ConnectionLimit < lanes) point.ConnectionLimit = lanes;
        }
        Uri Address(string name) => new Uri(root, string.Join("/", name.Split('/').Select(Uri.EscapeDataString)));
        FtpWebRequest Request(Uri uri, string method)
        {
            var request = (FtpWebRequest)WebRequest.Create(uri);
            request.Method = method;
            request.Credentials = credentials;
            request.UseBinary = true;
            request.UsePassive = true;
            request.Timeout = request.ReadWriteTimeout = 60000;
            return request;
        }
        static bool Unavailable(WebException error) =>
            error.Response is FtpWebResponse response && response.StatusCode == FtpStatusCode.ActionNotTakenFileUnavailable;

        public override byte[] GetDigest(string name, long localSize)
        {
            // RETR also works on servers that do not implement SIZE or HASH.
            FtpWebResponse response;
            try { response = (FtpWebResponse)Request(Address(name), WebRequestMethods.Ftp.DownloadFile).GetResponse(); }
            catch (WebException e) when (Unavailable(e))
            {
                e.Response.Dispose();
                // FTP uses 550 for both missing files and denied reads. Do not replace an unreadable file.
                string parent = Parent(name);
                if (!listings.TryGetValue(parent, out var names))
                {
                    var dir = Address(parent.Length == 0 ? "" : parent + "/");
                    using var list = Request(dir, WebRequestMethods.Ftp.ListDirectory).GetResponse();
                    using var reader = new StreamReader(list.GetResponseStream());
                    names = new HashSet<string>(StringComparer.Ordinal);
                    string line;
                    while ((line = reader.ReadLine()) != null)
                        names.Add(line.Substring(line.LastIndexOf('/') + 1));
                    listings.Add(parent, names);
                }
                if (names.Contains(name.Substring(name.LastIndexOf('/') + 1))) throw;
                return null;
            }
            using (response)
            {
                if (response.ContentLength >= 0 && response.ContentLength != localSize) return null;
                using var data = response.GetResponseStream();
                return Digest(data);
            }
        }
        public override void EnsureDirectory(string directory)
        {
            var dir = Address(directory.Length == 0 ? "" : directory + "/");
            if (dir.AbsolutePath == "/" || directories.Contains(dir)) return;
            void Ensure(Uri target)
            {
                if (target.AbsolutePath == "/" || directories.Contains(target)) return;
                Ensure(new Uri(target, "../"));
                try { using var made = Request(target, WebRequestMethods.Ftp.MakeDirectory).GetResponse(); }
                catch (WebException e) when (Unavailable(e))
                {
                    // MKD commonly returns 550 for an existing directory. Later requests verify access.
                    e.Response.Dispose();
                }
                directories.Add(target);
            }
            Ensure(dir);
        }
        protected override void Write(string name, Stream input)
        {
            var upload = Request(Address(name), WebRequestMethods.Ftp.UploadFile);
            upload.ContentLength = input.Length;
            using (var dest = upload.GetRequestStream()) input.CopyTo(dest);
            using var response = upload.GetResponse();
        }
        void Rename(string from, string to)
        {
            var request = Request(Address(from), WebRequestMethods.Ftp.Rename);
            request.RenameTo = to.Substring(to.LastIndexOf('/') + 1);
            using var response = request.GetResponse();
        }
        protected override void Replace(string staged, string name)
        {
            try { Rename(staged, name); }
            catch (WebException e) when (Unavailable(e) || (e.Response as FtpWebResponse)?.StatusCode == FtpStatusCode.ActionNotTakenFilenameNotAllowed)
            {
                e.Response.Dispose();
                // 550 can also mean a directory or denied access. Only move a readable file aside.
                using (Request(Address(name), WebRequestMethods.Ftp.DownloadFile).GetResponse()) { }
                ReplaceWithBackup(staged, name, Rename);
            }
        }
        protected override void Remove(string name)
        {
            using var response = Request(Address(name), WebRequestMethods.Ftp.DeleteFile).GetResponse();
        }
        public override void Dispose() { }
    }

    sealed class Sftp : Remote
    {
        readonly SftpClient client;
        readonly PrivateKeyFile keyFile;
        readonly string root;
        readonly HashSet<string> directories = new HashSet<string>(StringComparer.Ordinal);
        public Sftp(string host, int port, string user, string password, string key, string directory)
        {
            try
            {
                if (!string.IsNullOrEmpty(key) && File.Exists(key))
                {
                    keyFile = new PrivateKeyFile(key);
                    client = new SftpClient(host, port, user, keyFile);
                }
                else if (!string.IsNullOrEmpty(password)) client = new SftpClient(host, port, user, password);
                else throw new ArgumentException("SSH 需要密码或有效的私钥");
                client.OperationTimeout = TimeSpan.FromSeconds(60);
                client.Connect();
                directory = (directory ?? "").Replace('\\', '/');
                root = (directory.StartsWith("/") ? directory : client.WorkingDirectory + "/" + directory).TrimEnd('/');
            }
            catch { Dispose(); throw; }
        }
        string Address(string name) => root + "/" + name;
        public override byte[] GetDigest(string name, long localSize)
        {
            string path = Address(name);
            Renci.SshNet.Sftp.SftpFileAttributes attrs;
            try { attrs = client.GetAttributes(path); }
            catch (SftpPathNotFoundException) { return null; }
            if (!attrs.IsRegularFile) throw new IOException($"远端路径不是普通文件: {path}");
            if (attrs.Size != localSize) return null;
            using var data = client.OpenRead(path);
            return Digest(data);
        }
        public override void EnsureDirectory(string directory)
        {
            string current = "";
            foreach (var segment in Address(directory).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                current += "/" + segment;
                if (directories.Add(current) && !client.Exists(current)) client.CreateDirectory(current);
            }
        }
        protected override void Write(string name, Stream input) => client.UploadFile(input, Address(name), false);
        void Rename(string from, string to) => client.RenameFile(Address(from), Address(to));
        protected override void Replace(string staged, string name)
        {
            if (!client.Exists(Address(name)))
            {
                Rename(staged, name);
                return;
            }
            try { client.RenameFile(Address(staged), Address(name), true); }
            catch (SshException) when (client.IsConnected && client.Exists(Address(staged)))
            {
                ReplaceWithBackup(staged, name, Rename);
            }
        }
        protected override void Remove(string name) => client.DeleteFile(Address(name));
        public override void Dispose()
        {
            client?.Dispose();
            keyFile?.Dispose();
        }
    }
}
