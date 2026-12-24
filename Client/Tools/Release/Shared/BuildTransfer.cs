#nullable disable
#pragma warning disable SYSLIB0014
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Renci.SshNet;
using Renci.SshNet.Common;

internal static class BuildTransfer
{
    internal static Func<Remote> ConnectionFactory(Func<string, string> get, int lanes, string subdirectory = "")
    {
        string url = get("host");
        string path = get("path") ?? "";
        if (!string.IsNullOrEmpty(subdirectory))
            path = string.IsNullOrEmpty(path) ? subdirectory : path.TrimEnd('/') + "/" + subdirectory;
        if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("缺少上传服务器地址 url");
        if (get("method") == "ftp")
        {
            if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeFtp)
                throw new ArgumentException("FTP 地址需要以 ftp:// 开头");
            var directory = (path.StartsWith("/") ? "/" : "") +
                string.Join("/", path.TrimStart('/').Split('/').Select(Uri.EscapeDataString)) + "/";
            var destination = string.IsNullOrEmpty(path) ? root : new Uri(root, directory);
            return () => new Ftp(destination, new NetworkCredential(get("username"), get("password")), lanes);
        }
        if (get("method") != "ssh") throw new ArgumentException("上传方式必须为 ftp 或 ssh");
        if (!Uri.TryCreate("sftp://" + url, UriKind.Absolute, out var host) || host.AbsolutePath != "/")
            throw new ArgumentException("SSH 地址格式应为 host 或 host:port，目录请填写在 path 中");
        return () => new Sftp(host.IdnHost, host.Port < 0 ? 22 : host.Port, get("username"), get("password"), get("sshKey"), path);
    }

    internal sealed class FileEntry
    {
        public string Name;
        public string LocalPath;
        public long Size;
    }

    internal static List<FileEntry> CollectFiles(DirectoryInfo root)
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

    internal static string Parent(string name) => name.Substring(0, Math.Max(0, name.LastIndexOf('/')));

    internal static void Copy(Stream source, Stream destination, Action<long> progress)
    {
        if (progress == null) { source.CopyTo(destination); return; }
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(131072);
        try
        {
            long copied = 0;
            int count;
            while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
            {
                destination.Write(buffer, 0, count);
                progress(copied += count);
            }
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    internal abstract class Remote : IDisposable
    {
        // Directory entry name -> whether it is a regular file that can match a local output.
        public abstract Dictionary<string, bool> ListEntries(string directory);
        public abstract IEnumerable<string> Directories(string directory);
        public abstract void EnsureDirectory(string directory);
        public abstract string ReadText(string name);
        protected abstract void Write(string name, Stream input, Action<long> progress);
        protected abstract void Replace(string staged, string name);
        protected abstract void Remove(string name);
        internal void RemovePublishedFile(string name) => Remove(name);
        public abstract void Dispose();

        public void Publish(string name, Stream input, Action<long> progress = null)
        {
            // Stage alongside the destination so a dropped transfer leaves the published file intact.
            string staged = name.Substring(0, name.LastIndexOf('/') + 1) + ".release-" + Guid.NewGuid().ToString("N");
            try
            {
                Write(staged, input, progress);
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
        // FTP LIST has no standard wire format. Recognize Unix and Windows/IIS file types
        // so that a directory or a symlink can never cause a local file to be removed.
        static readonly Regex UnixEntry = new Regex(@"^(?<kind>[-dlbcps])[rwxstST-]{9}[+@.]?\s+\d+\s+.*?\s+\d+\s+\S+\s+\d+\s+(?:\d{1,2}:\d{2}(?::\d{2})?|\d{4}) (?<name>.+)$");
        static readonly Regex WindowsEntry = new Regex(@"^\d{2}[-/]\d{2}[-/]\d{2,4}\s+\d{1,2}:\d{2}(?:\s*[AP]M)?\s+(?<kind><[^>]+>|\d+)\s+(?<name>.+)$", RegexOptions.IgnoreCase);
        public Ftp(Uri root, NetworkCredential credentials, int lanes)
        {
            this.root = root;
            this.credentials = credentials;
            var point = ServicePointManager.FindServicePoint(root);
            if (point.ConnectionLimit < lanes) point.ConnectionLimit = lanes;
        }
        Uri Address(string name) => new Uri(root, string.Join("/", name.Split('/').Select(Uri.EscapeDataString)));
        public override string ReadText(string name)
        {
            using var response = Request(Address(name), WebRequestMethods.Ftp.DownloadFile).GetResponse();
            using var reader = new StreamReader(response.GetResponseStream());
            return reader.ReadToEnd();
        }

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

        public override Dictionary<string, bool> ListEntries(string directory)
        {
            return Entries(directory).ToDictionary(x => x.name, x => x.regular, StringComparer.Ordinal);
        }
        public override IEnumerable<string> Directories(string directory) =>
            Entries(directory).Where(x => x.folder).Select(x => x.name);
        IEnumerable<(string name, bool regular, bool folder)> Entries(string directory)
        {
            var dir = Address(directory.Length == 0 ? "" : directory + "/");
            using var response = Request(dir, WebRequestMethods.Ftp.ListDirectoryDetails).GetResponse();
            using var reader = new StreamReader(response.GetResponseStream());
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0 || Regex.IsMatch(line, @"^total\s+\d+$")) continue;
                var match = UnixEntry.Match(line);
                if (!match.Success) match = WindowsEntry.Match(line);
                if (!match.Success) throw new IOException($"无法识别 FTP 目录清单 {dir.AbsolutePath}: {line}");
                string name = match.Groups["name"].Value;
                char kind = match.Groups["kind"].Value[0];
                int arrow = kind == 'l' ? name.IndexOf(" -> ", StringComparison.Ordinal) : -1;
                if (arrow >= 0) name = name.Substring(0, arrow);
                yield return (name, kind == '-' || char.IsDigit(kind), kind == 'd' ||
                    match.Groups["kind"].Value.Equals("<DIR>", StringComparison.OrdinalIgnoreCase));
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
        protected override void Write(string name, Stream input, Action<long> progress)
        {
            var upload = Request(Address(name), WebRequestMethods.Ftp.UploadFile);
            upload.ContentLength = input.Length;
            using (var dest = upload.GetRequestStream()) Copy(input, dest, progress);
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
                if (!ListEntries(Parent(name)).TryGetValue(Path.GetFileName(name), out bool isFile) || !isFile) throw;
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
        public override string ReadText(string name) => client.ReadAllText(Address(name));
        public override IEnumerable<string> Directories(string directory) =>
            client.ListDirectory(Address(directory)).Where(e => e.IsDirectory && !e.IsSymbolicLink).Select(e => e.Name);
        string Address(string name) => root + "/" + name;
        public override Dictionary<string, bool> ListEntries(string directory)
        {
            return client.ListDirectory(Address(directory)).ToDictionary(entry => entry.Name,
                entry => entry.IsRegularFile, StringComparer.Ordinal);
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
        protected override void Write(string name, Stream input, Action<long> progress) =>
            client.UploadFile(input, Address(name), false, progress == null ? null : bytes => progress((long)bytes));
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
