using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Shit.Editor
{
    [Serializable]
    internal sealed class ModuleSource
    {
        public string Address = "";

        public static string FromConfig(string url, string root, string branch)
        {
            root = (root ?? "").Trim().Replace('\\','/').Trim('/');
            branch = (branch ?? "").Trim();
            return url.Trim() + (root.Length == 0 ? "" : "?path=/" + string.Join("/", root.Split('/').Select(Uri.EscapeDataString)))
                + (branch.Length == 0 ? "" : "#" + branch);
        }

        public (string url, string root, string branch) Parse()
        {
            var parts = Address.Trim().Split('#');
            var query = parts[0].Split('?');
            if (parts.Length > 2 || query.Length > 2 || !ModuleGit.ValidUrl(query[0]))
                throw new ArgumentException("请检查 Git 地址，勿包含密码或凭据。");
            if (query.Length == 2 && (!query[1].StartsWith("path=", StringComparison.Ordinal) || query[1].Contains("&")))
                throw new ArgumentException("目录请使用 ?path=/目录，分支放在最后。");
            string root = query.Length == 1 ? "" : Uri.UnescapeDataString(query[1].Substring(5)).Replace('\\','/').Trim('/');
            if (root.Split('/').Any(x=>x==".." || x==".") || root.Any(char.IsControl))
                throw new ArgumentException("无效的仓库相对目录。");
            string branch = parts.Length == 1 ? "" : parts[1];
            if (parts.Length == 2 && (!Regex.IsMatch(branch,@"\A[\p{L}\p{N}_][\p{L}\p{N}_./-]*\z") || branch.Contains("..")))
                throw new ArgumentException("请在 # 后填写分支短名。");
            return (query[0], root, branch);
        }
    }

    // Work with committed Git objects only. No checkout and no changes to the source repository.
    internal sealed class ModuleGit
    {
        readonly string directory;
        readonly bool local;
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        public string SourceUrl { get; }
        public string Commit { get; private set; }
        internal Dictionary<string,string> Versions { get; } = new Dictionary<string,string>();
        internal string ReleaseVersion { get; private set; }

        internal IEnumerable<KeyValuePair<string,string>> Choices(string module)
        {
            string prefix="标签  "+module+"/v";
            var releases=Versions.Where(x=>x.Key.StartsWith(prefix,StringComparison.Ordinal))
                .Select(x=>new KeyValuePair<string,string>(x.Key.Substring(prefix.Length),x.Value))
                .Where(x=>IsVersion(x.Key)).OrderByDescending(x=>new Version(x.Key));
            return releases.Concat(Versions.Where(x=>x.Key.StartsWith("分支  ",StringComparison.Ordinal) ||
                (x.Key.StartsWith("标签  ",StringComparison.Ordinal) && !x.Key.Contains("/")))
                .OrderBy(x=>x.Key,StringComparer.Ordinal));
        }

        internal static bool IsVersion(string value) =>
            Regex.IsMatch(value ?? "",@"\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z") &&
            Version.TryParse(value,out _);

        internal ModuleGit SelectVersion(string commit,string version)
        {
            var selected=commit==Commit ? (ModuleGit)MemberwiseClone() : At(commit);
            selected.ReleaseVersion=version;
            return selected;
        }
        internal ModuleGit At(string commit)
        {
            if (!Regex.IsMatch(commit, @"\A[0-9a-fA-F]{40}([0-9a-fA-F]{24})?\z"))
                throw new ArgumentException("请输入完整的 Git 提交号");
            return new ModuleGit(Path.GetDirectoryName(directory), new ModuleSource { Address=SourceUrl }, null, commit.ToLowerInvariant());
        }
        public readonly Dictionary<string,string> Manifests = new Dictionary<string,string>(StringComparer.Ordinal);

        public static bool ValidUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || url.Any(char.IsControl) || url.Contains("\"")) return false;
            if (Path.IsPathFullyQualified(url)) return true;
            if (Regex.IsMatch(url,@"\A[\w.]+@[\w.-]+:[\w./-]+\z")) return true;
            return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Query == "" && u.Fragment == "" &&
                ((u.Scheme == "https" && u.UserInfo.Length == 0) ||
                 (u.Scheme == "ssh" && !u.UserInfo.Contains(":")) || (u.IsFile && u.IsLoopback && u.UserInfo.Length == 0));
        }

        sealed class Snapshot
        {
            public string Commit;
            public Dictionary<string,string> Versions;
            public Dictionary<string,string> Manifests;
        }

        internal static ModuleGit Open(string cache, ModuleSource source, bool refresh)
        {
            source.Parse();
            using var hash = SHA256.Create();
            var key = BitConverter.ToString(hash.ComputeHash(Utf8.GetBytes(source.Address.Trim()))).Replace("-","");
            var file = Path.Combine(cache, key + ".json");
            if (!refresh)
            {
                if (!File.Exists(file)) return null;
                var snapshot = Newtonsoft.Json.JsonConvert.DeserializeObject<Snapshot>(File.ReadAllText(file));
                if (snapshot?.Manifests == null || !Regex.IsMatch(snapshot.Commit ?? "", @"\A[0-9a-f]{40}([0-9a-f]{24})?\z"))
                    throw new InvalidDataException("目录缓存无效，请刷新 Git。");
                return new ModuleGit(cache, source, snapshot);
            }
            var git = new ModuleGit(cache, source, null);
            Directory.CreateDirectory(cache);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Newtonsoft.Json.JsonConvert.SerializeObject(
                    new Snapshot { Commit = git.Commit, Manifests = git.Manifests, Versions = git.Versions }), Utf8);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return git;
        }

        ModuleGit(string cache,ModuleSource source, Snapshot snapshot, string pinned = null)
        {
            var (url, root, branch) = source.Parse();
            SourceUrl = source.Address.Trim();
            string revision = branch.Length == 0 ? "HEAD" : "refs/heads/" + branch;
            if (pinned != null) revision = pinned;
            local = Path.IsPathFullyQualified(url);
            if (local) directory = url;
            else
            {
                using var digest = SHA256.Create();
                string repo = BitConverter.ToString(digest.ComputeHash(Utf8.GetBytes(url+"\n"+branch))).Replace("-","").Substring(0,24);
                directory = Path.Combine(cache,repo);
            }
            if (snapshot != null)
            {
                Commit = snapshot.Commit;
                if (snapshot.Versions != null)
                    foreach (var pair in snapshot.Versions) Versions[pair.Key] = pair.Value;
                foreach (var entry in snapshot.Manifests) Manifests.Add(entry.Key,entry.Value);
                return;
            }
            if (local)
            {
                if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
                if (Run("rev-parse","--show-prefix").Trim().Length > 0) throw new Exception("请选择 Git 仓库根目录。");
                Commit = Run("rev-parse","--verify",revision+"^{commit}").Trim();
            }
            else
            {
                Directory.CreateDirectory(directory);
                Run("init","--bare","--quiet",".");
                Run("config","remote.origin.url",url);
                Run("config","remote.origin.promisor","true");
                Run("config","remote.origin.partialclonefilter","blob:none");
                // Probe before fetching. Git otherwise silently downloads every blob on unsupported servers.
                Execute(null,true,"-c","protocol.version=2","ls-remote","--exit-code","origin",pinned == null ? revision : "HEAD");
                Run("fetch","--no-tags","--depth=1","--filter=blob:none","--no-recurse-submodules","origin",revision);
                Commit = Run("rev-parse","--verify","FETCH_HEAD^{commit}").Trim();
            }
            if (pinned != null && Commit != pinned) throw new IOException("Git 提交与所选版本不一致");
            if (pinned == null)
            {
                var refs = local
                    ? Run("for-each-ref","--format=%(objectname)%09%(refname)%0a%(*objectname)%09%(refname)^{}","refs/heads","refs/tags")
                    : Run("ls-remote","--heads","--tags","origin");
                foreach (var line in refs.Split('\n'))
                {
                    var parts = line.TrimEnd('\r').Split('\t');
                    if (parts.Length != 2 || parts[0].Length==0) continue;
                    var key = parts[1].Replace("refs/tags/","标签  ").Replace("refs/heads/","分支  ").Replace("^{}","");
                    Versions[key] = parts[0];
                }
            }
            var files = new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var entry in Run("ls-tree","-r","-z",Commit).Split('\0'))
            {
                int tab = entry.IndexOf('\t');
                if (tab < 0 || !entry.StartsWith("100",StringComparison.Ordinal)) continue;
                string path = entry.Substring(tab+1);
                if (!path.EndsWith("/module.json",StringComparison.Ordinal) || path.Any(char.IsControl)) continue;
                if (root.Length > 0)
                {
                    if (!path.StartsWith(root+"/",StringComparison.Ordinal)) continue;
                }
                else if (!Regex.IsMatch(path,@"^(?:(?:[^/]+/)*(?:Packages/[^/]+|Assets)|Core|GamePlay)/")) continue;
                files[path] = entry.Substring(0,tab).Split(' ')[2];
            }
            if (files.Count == 0) return;
            var content = new Dictionary<string,string>();
            ReadBlobs(files.Values.Distinct().ToArray(),(id,data,pos,size)=>
                content[id] = Utf8.GetString(data,pos,size).TrimStart('\uFEFF'));
            foreach (var pair in files) Manifests.Add(pair.Key,content[pair.Value]);
        }

        internal static void CheckPath(string relative)
        {
            foreach (var part in relative.Split('/'))
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains("\\") || part.Contains(":") ||
                    part.Any(char.IsControl) || part.Equals(".git",StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(part,@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)",RegexOptions.IgnoreCase))
                    throw new InvalidDataException("不安全的 Git 路径 "+relative);
        }

        // Export regular blobs from the exact tree used by the preview. Never check out the repository.
        internal void Export(string manifest,string target)
        {
            if (!Manifests.ContainsKey(manifest)) throw new IOException("请重新扫描模块");
            string root = manifest.Substring(0,manifest.LastIndexOf('/'));
            CheckPath(root);
            var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Run("ls-tree","-r","-z",Commit).Split('\0'))
            {
                int tab = entry.IndexOf('\t');
                if (tab < 0) continue;
                string path = entry.Substring(tab+1);
                bool meta = path == root+".meta";
                if (!meta && !path.StartsWith(root+"/",StringComparison.Ordinal)) continue;
                if (!entry.StartsWith("100",StringComparison.Ordinal))
                    throw new IOException("不支持符号链接或子仓库 "+path);
                string relative = meta ? null : path.Substring(root.Length+1);
                if (!meta)
                {
                    CheckPath(relative);
                    if (relative.EndsWith("/module.json",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("模块内含其他模块，不能整体安装 "+root);
                }
                files.Add(meta ? target+".meta" : Path.Combine(target,relative),entry.Substring(0,tab).Split(' ')[2]);
            }
            var byId = files.ToLookup(p=>p.Value,p=>p.Key);
            ReadBlobs(byId.Select(g=>g.Key).ToArray(),(id,data,start,length)=>
            {
                foreach (var file in byId[id])
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using var stream = new FileStream(file,FileMode.CreateNew,FileAccess.Write);
                    stream.Write(data,start,length);
                }
            });
        }

        void ReadBlobs(string[] ids,Action<string,byte[],int,int> consume)
        {
            var request = string.Join("\n",ids)+"\n";
            if (!local)
            {
                var missing = Utf8.GetString(Execute(request,false,"cat-file","--batch-check"))
                    .Split('\n').Where(l=>l.EndsWith(" missing",StringComparison.Ordinal)).Select(l=>l.Split(' ')[0]).ToArray();
                if (missing.Length > 0)
                    Execute(string.Join("\n",missing)+"\n",false,"fetch","--no-tags","--no-write-fetch-head",
                        "--no-recurse-submodules","--filter=blob:none","--stdin","origin");
            }
            byte[] data = Execute(request,false,"cat-file","--batch");
            int pos = 0;
            foreach (string id in ids)
            {
                int newline = Array.IndexOf(data,(byte)10,pos);
                if (newline < 0) throw new InvalidDataException("清单批量读取不完整。");
                var header = Utf8.GetString(data,pos,newline-pos).Split(' ');
                pos = newline+1;
                if (header.Length != 3 || header[0]!=id || header[1]!="blob" || !int.TryParse(header[2],out int size) ||
                    size<0 || size>=data.Length-pos) throw new InvalidDataException("无法获取清单 "+id);
                consume(id,data,pos,size);
                pos += size+1;
            }
        }

        string Run(params string[] args) => Utf8.GetString(Execute(null,false,args));

        byte[] Execute(string input,bool probe,params string[] args)
            => ExecuteIn(directory,input,probe,args);

        internal static string WorkTree(string folder,params string[] args)
            => Utf8.GetString(ExecuteIn(folder,null,false,args)).TrimEnd('\r','\n');

        static byte[] ExecuteIn(string directory,string input,bool probe,params string[] args)
        {
            if (args.Any(a=>a.Contains("\"") || a.Any(char.IsControl)))
                throw new ArgumentException("Git 参数包含无效字符");
            var info = new ProcessStartInfo("git",string.Join(" ",args.Select(a=>"\""+a+"\"")))
            {
                WorkingDirectory=directory, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardErrorEncoding=Utf8
            };
            foreach (string key in new[]{"GIT_DIR","GIT_WORK_TREE","GIT_INDEX_FILE","GIT_COMMON_DIR","GIT_OBJECT_DIRECTORY"})
                info.EnvironmentVariables.Remove(key);
            info.EnvironmentVariables["GIT_TERMINAL_PROMPT"]="0";
            info.EnvironmentVariables["GIT_OPTIONAL_LOCKS"]="0";
            info.EnvironmentVariables["GIT_NO_LAZY_FETCH"]="1";
            if (probe) info.EnvironmentVariables["GIT_TRACE_PACKET"]="1";
            using var process = Process.Start(info);
            using var bytes = new MemoryStream();
            var output = process.StandardOutput.BaseStream.CopyToAsync(bytes);
            var error = process.StandardError.ReadToEndAsync();
            var writer = Task.Run(() =>
            {
                if (input != null)
                {
                    var request = Utf8.GetBytes(input);
                    process.StandardInput.BaseStream.Write(request,0,request.Length);
                }
                process.StandardInput.Close();
            });
            if (!process.WaitForExit(90000))
            {
                process.Kill();
                throw new TimeoutException("Git 超时 "+args[0]);
            }
            output.GetAwaiter().GetResult();
            var message = error.Result;
            if (process.ExitCode != 0)
                throw new Exception(probe ? "Git 连接失败，请核对仓库、凭据和分支。" : message.Trim());
            writer.GetAwaiter().GetResult();
            if (probe && !Regex.IsMatch(message,@"< fetch=[^\r\n]*\bfilter\b"))
                throw new Exception("远端未声明 Git 部分克隆支持，已停止以避免下载全部资源。");
            return bytes.ToArray();
        }
    }
}
