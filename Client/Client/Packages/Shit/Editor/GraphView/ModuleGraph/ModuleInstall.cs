using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor.Compilation;

namespace Shit.Editor
{
    internal static class ModulesPackage
    {
        internal const string Manifest = ModuleInstall.Root + "package.json";
        const string DefaultMain = "Assets/Game/Assemblies/Game.Main/Game.Main.asmdef";

        static string Json(object value) => Newtonsoft.Json.JsonConvert.SerializeObject(value, Newtonsoft.Json.Formatting.Indented);

        static string Assembly(string name, params string[] references)
        {
            bool test = name == "Game.Test";
            var defines = new List<object>();
            var assemblies = new List<string>(references);
#if !UNITY_6000_7_OR_NEWER
            if (name == "Game.Main" || name == "Game.HotFix")
            {
                assemblies.Add("Unity.Collections");
                defines.Add(new { name = "com.unity.collections", expression = "1.0.0", define = "Native" });
            }
#endif
#if !UNITY_6000_6_OR_NEWER
            if (name == "Game.Main")
            {
                assemblies.Add("Unity.Burst");
                defines.Add(new { name = "com.unity.burst", expression = "1.0.0", define = "Burst" });
            }
#endif
#if UNITY_6000_5_OR_NEWER
            assemblies.Remove("Unity.Mathematics");
#endif
            return Json(new
            {
                name, references = assemblies, versionDefines = defines,
                includePlatforms = name == "Game.Main" || name == "Game.HotFix" ? Array.Empty<string>() : new[] { "Editor" },
                allowUnsafeCode = !test, autoReferenced = !test,
                overrideReferences = true,
                precompiledReferences = test ? new[] { "Newtonsoft.Json.dll", "nunit.framework.dll" } : new[] { "Newtonsoft.Json.dll" }
            });
        }

        static readonly Dictionary<string,string> files = new()
        {
            [ModuleInstall.Root+"Game.HotFix.asmref"] = Json(new { reference = "Game.HotFix" }),
            [DefaultMain] = Assembly("Game.Main", "Shit.Runtime", "Unity.Mathematics"),
            [ModuleInstall.Root+"Assemblies/Game.HotFix/Game.HotFix.asmdef"] = Assembly("Game.HotFix", "Shit.Runtime", "Game.Main", "Unity.Mathematics"),
            [ModuleInstall.Root+"Assemblies/Game.Editor/Game.Editor.asmdef"] = Assembly("Game.Editor", "Shit.Runtime", "Shit.Editor", "Game.Main", "Game.HotFix", "Unity.Mathematics"),
            [ModuleInstall.Root+"Assemblies/Game.Test/Game.Test.asmdef"] = Assembly("Game.Test", "Shit.Runtime", "Game.Main", "Game.HotFix", "Unity.Mathematics", "UnityEngine.TestRunner", "UnityEditor.TestRunner"),
            [ModuleInstall.Root+"AssemblyInfo/main/Game.Main.asmref"] = Json(new { reference = "Game.Main" }),
            [ModuleInstall.Root+"AssemblyInfo/main/AssemblyInfo.cs"] = "[assembly: AssemblyInfoInShitRuntime]\n[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Game.Editor\")]\n",
            [ModuleInstall.Root+"AssemblyInfo/hotfix/AssemblyInfo.cs"] = "[assembly: AssemblyInfoInShitRuntime(100)]\n",
            [ModuleInstall.ConfigPath] = "<configuration>\n  <moduleSources />\n</configuration>\n",
            [Manifest] = Json(new
            {
                name = "shit.modules", displayName = "Shit Modules", version = "1.0.0"
            })
        };

        static bool Installed(string path)
        {
            if (File.Exists(path)) return true;
            if (path != DefaultMain) return false;
            var existing = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName("Game.Main");
            return File.Exists(existing) || (existing?.StartsWith("Packages/", StringComparison.Ordinal) == true &&
                File.Exists(ModulePaths.Physical(existing)));
        }

        internal static bool Complete => File.Exists(ModuleInstall.Local+"module.json") &&
            File.Exists(ModuleInstall.Remote+"module.json") && files.Keys.All(Installed);

        internal static void Install()
        {
            ModuleInstall.MigrateLegacy();
            ModuleInstall.EnsureRoot();
            foreach (var item in files)
            {
                if (Installed(item.Key)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(item.Key));
                using var stream = new FileStream(item.Key, FileMode.CreateNew, FileAccess.Write);
                using var writer = new StreamWriter(stream);
                writer.Write(item.Value);
            }
        }
    }

    internal sealed class ModuleInstall
    {
        internal const string Root = "Packages/shit.modules/";
        internal const string Local = Root+"LocalModules/";
        internal const string Remote = Root+"RemoteModules/";
        internal const string Legacy = Root+"Modules/";
        internal const string ConfigPath = Root+"Modules.config";
        internal static string CurrentConfig => !File.Exists(ConfigPath) && File.Exists(Legacy+"Modules.config")
            ? Legacy+"Modules.config" : ConfigPath;

        internal static string Repository(string address)
        {
            var url=new ModuleSource { Address=address }.Parse().url;
            var name=url.Replace('\\','/').TrimEnd('/').Split('/').Last().Split(':').Last();
            if (name.EndsWith(".git",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
            ModuleGit.CheckPath(name);
            if (name.StartsWith(".") || name.EndsWith("~") || name.EndsWith(".framework",StringComparison.OrdinalIgnoreCase))
                throw new IOException("无效仓库目录 "+name);
            return name;
        }

        static string Destination(GameModuleManifest module,ModuleGit git) =>
            Remote+Repository(git.SourceUrl)+"/"+Folder(module);
        readonly XElement config;
        readonly Dictionary<string,GameModuleManifest> local;
        readonly Dictionary<string,XElement> records;
        readonly List<(GameModuleManifest module,ModuleGit git)> downloads = new();
        readonly List<string> removals = new();
        readonly List<string> changes = new();
        readonly string staging = "Library/ModuleManager/Changes/"+Guid.NewGuid().ToString("N");
        readonly XElement next;
        internal IReadOnlyList<(GameModuleManifest module, ModuleGit git)> Downloads => downloads;
        internal IReadOnlyList<string> Changes => changes;
        internal bool FilesChanged => downloads.Count+removals.Count > 0;

        internal ModuleInstall(XElement config,IEnumerable<GameModuleManifest> installed)
        {
            this.config = config;
            local = installed.Where(m=>!m.IsGroup).ToDictionary(m=>m.Name,StringComparer.Ordinal);
            next = new XElement(config);
            if (next.Element("modules")==null) next.Add(new XElement("modules"));
            records = next.Element("modules").Elements("add").ToDictionary(e=>(string)e.Attribute("id"),StringComparer.Ordinal);
        }

        internal bool Present(string id) => local.ContainsKey(id);
        internal string Source(string id) => records.TryGetValue(id,out var entry) ? (string)entry.Attribute("source") : null;
        internal string Commit(string id) => records.TryGetValue(id,out var entry) ? (string)entry.Attribute("commit") : null;
        internal string Version(string id) => local.TryGetValue(id,out var m)
            ? (Managed(id) && records.TryGetValue(id,out var e) ? (string)e.Attribute("version") : null) ?? m.Version : null;
        internal string Replacement { get; private set; }
        internal string PlannedVersion(string id) => (string)records[id].Attribute("version");
        internal bool Managed(string id) => Present(id) && local[id].ManifestPath.StartsWith(Remote,StringComparison.Ordinal);
        // Existing source folders are kept until explicitly released by the operator.
        internal bool Direct(string id) => !Managed(id) || !records.TryGetValue(id,out var entry) ||
            ((bool?)entry.Attribute("direct") ?? true);
        internal string[] Users(string id) => local.Values.Where(m=>m.Dependencies.Contains(id))
            .Select(m=>m.Name).OrderBy(n=>n,StringComparer.Ordinal).ToArray();

        void Record(string id,bool direct,ModuleGit git=null,string path=null,string version=null)
        {
            if (!records.TryGetValue(id,out var entry))
            {
                entry = new XElement("add",new XAttribute("id",id));
                next.Element("modules").Add(entry);
                records.Add(id,entry);
            }
            entry.SetAttributeValue("direct",direct);
            if (git == null) return;
            entry.SetAttributeValue("source",git.SourceUrl);
            entry.SetAttributeValue("commit",git.Commit);
            entry.SetAttributeValue("version",version);
            entry.SetAttributeValue("manifest",path);
        }

        static string Folder(GameModuleManifest module)
        {
            var name = module.DirectoryPath.Split('/').Last();
            ModuleGit.CheckPath(name);
            if (name.StartsWith(".") || name.EndsWith("~") || name.EndsWith(".framework",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Unity 无法正常导入目录 "+name);
            return name;
        }

        internal void Install(GameModuleManifest selected,ModuleGit source,
            List<(GameModuleManifest module,ModuleGit git)> available, bool replace=false)
        {
            bool switching = replace && Present(selected.Name);
            if (switching)
            {
                var old = local[selected.Name];
                if (!Managed(selected.Name) || old.DirectoryPath != Destination(selected,source) ||
                    Directory.EnumerateFiles(old.DirectoryPath,"module.json",SearchOption.AllDirectories).Skip(1).Any())
                    throw new IOException("仅支持切换同目录且不含子模块的受管模块");
                Replacement = old.DirectoryPath;
                changes.Add($"将替换整个目录及本地修改  {Version(selected.Name)} → {source.ReleaseVersion ?? selected.Version}\n备份位置  {staging}/previous");
            }
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Resolve(GameModuleManifest module,ModuleGit git)
            {
                if (!visited.Add(module.Name)) return;
                bool replacing = switching && module.Name == selected.Name;
                if (!replacing && local.TryGetValue(module.Name,out var existing)) module = existing;
                else
                {
                    if (git == null) throw new IOException("缺少来源 "+module.Name);
                    string folder = Folder(module);
                    if (!folders.Add(folder)) throw new IOException("安装目录重名 "+folder);
                    if (!replacing) CheckFree(Destination(module,git));
                    downloads.Add((module,git));
                    var version=module.Name==selected.Name ? git.ReleaseVersion : null;
                    version??=git.Choices(module.Name).FirstOrDefault(x=>x.Value==git.Commit).Key;
                    Record(module.Name,replacing ? Direct(module.Name) : module.Name==selected.Name,git,module.ManifestPath,version);
                }
                foreach (var id in module.Dependencies)
                {
                    if (visited.Contains(id)) continue;
                    if (local.TryGetValue(id,out var found)) { Resolve(found,git); continue; }
                    var choices = available.Where(x=>x.module.Name==id).ToArray();
                    var same = choices.Where(x=>x.git==git).ToArray();
                    if (same.Length==1) choices=same;
                    if (choices.Length!=1) throw new IOException(choices.Length==0 ? "找不到依赖 "+id : "依赖来源不唯一，请先单独安装 "+id);
                    Resolve(choices[0].module,choices[0].git);
                }
            }
            if (Present(selected.Name) && !Managed(selected.Name)) throw new IOException("该模块由项目或其他包管理");
            if (!switching) Record(selected.Name,true);
            Resolve(selected,source);
        }

        internal void Release(string id)
        {
            if (!Managed(id)) throw new IOException("只能移除远程安装的模块");
            var keep = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string name)
            {
                if (local.TryGetValue(name,out var module) && keep.Add(name))
                    foreach (var dependency in module.Dependencies) Visit(dependency);
            }
            foreach (var key in local.Keys)
                if (key!=id && Direct(key)) Visit(key);
            if (keep.Contains(id))
            {
                string users = string.Join("、",Users(id));
                if (!Direct(id)) throw new IOException("仍被依赖，无法移除  "+users);
                Record(id,false);
                changes.Add("移除直接安装记录，保留为依赖包  "+id+"\n被依赖  "+users);
                return;
            }
            // Only prune dependencies reachable from this removal, never unrelated local folders.
            void Remove(string name)
            {
                if (!Managed(name) || !keep.Add(name)) return;
                string dir = local[name].DirectoryPath;
                if (Directory.EnumerateFiles(dir,"module.json",SearchOption.AllDirectories).Skip(1).Any())
                    throw new IOException("目录内还有其他模块 "+dir);
                removals.Add(dir);
                changes.Add("移出  "+dir);
                if (records.TryGetValue(name,out var entry)) entry.Remove();
                foreach (var dep in local[name].Dependencies) Remove(dep);
            }
            Remove(id);
            changes.Add("含本地修改和 .meta 的完整备份将保留在 "+staging);
        }

        static void CheckFree(string path)
        {
            if (File.Exists(path) || Directory.Exists(path) || File.Exists(path+".meta") || Directory.Exists(path+".meta"))
                throw new IOException("目标已存在，不会覆盖 "+path);
        }

        internal void Prepare()
        {
            foreach (var item in downloads)
            {
                string dir = staging+"/incoming/"+Folder(item.module);
                item.git.Export(item.module.ManifestPath,dir);
                if (!File.Exists(dir+"/module.json")) throw new IOException("下载缺少清单 "+item.module.Name);
                var version=PlannedVersion(item.module.Name);
                if (version!=null) ModulePublisher.SyncVersion(dir+"/module.json",version);
            }
        }

        internal static void EnsureRoot()
        {
            EnsureGroup(Local,"本地模块","本地维护的通用模块");
            EnsureGroup(Remote,"远程模块","按 Git 仓库存放下载的模块。");
        }

        static void EnsureGroup(string path,string title,string description)
        {
            if (File.Exists(path+"module.json")) return;
            Directory.CreateDirectory(path);
            var group = new
            {
                schemaVersion = 2, name = "", type = "group",
                displayName = title, description
            };
            File.WriteAllText(path+"module.json",Newtonsoft.Json.JsonConvert.SerializeObject(group,Newtonsoft.Json.Formatting.Indented));
        }

        internal static void MigrateLegacy()
        {
            string old=Legacy.TrimEnd('/');
            if (!Directory.Exists(old)) return;
            string target=Local.TrimEnd('/');
            CheckFree(target);
            string config=Legacy+"Modules.config";
            if (File.Exists(config)) CheckFree(ConfigPath);
            var moves=new List<(string from,string to)>();
            var records=File.Exists(config) ? XElement.Load(config).Element("modules") : null;
            foreach (var item in records?.Elements("add") ?? Enumerable.Empty<XElement>())
            {
                string url=(string)item.Attribute("source");
                string manifest=(string)item.Attribute("manifest");
                if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(manifest)) continue;
                ModuleGit.CheckPath(manifest);
                string folder=manifest.Split('/').Reverse().Skip(1).First();
                string from=Legacy+folder;
                if (!File.Exists(from+"/module.json")) continue;
                var m=GameModuleCatalog.Parse(from+"/module.json",File.ReadAllText(from+"/module.json"),out _);
                if (m.IsGroup || m.Name!=(string)item.Attribute("id")) throw new IOException("安装记录与目录不匹配 "+from);
                var to=Remote+Repository(url)+"/"+folder;
                CheckFree(to);
                moves.Add((from,to));
            }
            var undo=new Stack<Action>();
            void Move(string from,string to,bool directory)
            {
                if (directory) Directory.Move(from,to);
                else File.Move(from,to);
                undo.Push(()=> { if (directory) Directory.Move(to,from); else File.Move(to,from); });
                if (directory && File.Exists(from+".meta")) Move(from+".meta",to+".meta",false);
            }
            try
            {
                foreach (var move in moves)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(move.to));
                    Move(move.from,move.to,true);
                }
                if (File.Exists(config)) Move(config,ConfigPath,false);
                if (File.Exists(config+".meta")) Move(config+".meta",ConfigPath+".meta",false);
                Move(old,target,true);
            }
            catch
            {
                while (undo.Count>0) undo.Pop()();
                throw;
            }
        }

        internal void Apply(XElement current)
        {
            if (!XNode.DeepEquals(config,current)) throw new IOException("配置已改变，请重新扫描");
            var rollback = new Stack<Action>();
            void Move(string from,string to)
            {
                CheckFree(to);
                Directory.Move(from,to);
                rollback.Push(()=>Directory.Move(to,from));
                if (!File.Exists(from+".meta")) return;
                File.Move(from+".meta",to+".meta");
                rollback.Push(()=>File.Move(to+".meta",from+".meta"));
            }
            EnsureRoot();
            Directory.CreateDirectory(staging);
            string temp=staging+"/Modules.config";
            next.Save(temp);
            try
            {
                if (Replacement != null) Move(Replacement,staging+"/previous");
                foreach (var item in downloads)
                {
                    string folder = Folder(item.module);
                    string destination=Destination(item.module,item.git);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    Move(staging+"/incoming/"+folder,destination);
                }
                foreach (var dir in removals) Move(dir,staging+"/"+Path.GetFileName(dir));
                if (File.Exists(ConfigPath)) File.Replace(temp,ConfigPath,staging+"/previous.config");
                else File.Move(temp,ConfigPath);
            }
            catch
            {
                while (rollback.Count>0) rollback.Pop()();
                throw;
            }
        }
    }
}
