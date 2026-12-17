using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Shit.Editor
{
    internal sealed class ModuleInstall
    {
        internal const string Root = "Packages/shit.modules/Modules/";
        internal const string ConfigPath = Root+"Modules.config";
        readonly XElement config;
        readonly Dictionary<string,GameModuleManifest> local;
        readonly Dictionary<string,XElement> records;
        readonly List<(GameModuleManifest module,ModuleGit git)> downloads = new();
        readonly List<string> removals = new();
        readonly List<string> changes = new();
        readonly string staging = "Library/ModuleManager/Changes/"+Guid.NewGuid().ToString("N");
        readonly XElement next;
        internal string Preview => string.Join("\n",changes);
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
        internal bool Managed(string id) => Present(id) && local[id].ManifestPath.StartsWith(Root,StringComparison.Ordinal);
        // Existing source folders are kept until explicitly released by the operator.
        internal bool Direct(string id) => !Managed(id) || !records.TryGetValue(id,out var entry) ||
            ((bool?)entry.Attribute("direct") ?? true);
        internal string[] Users(string id) => local.Values.Where(m=>m.Dependencies.Contains(id))
            .Select(m=>m.Name).OrderBy(n=>n,StringComparer.Ordinal).ToArray();

        void Record(string id,bool direct,ModuleGit git=null,string path=null)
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
            List<(GameModuleManifest module,ModuleGit git)> available)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Resolve(GameModuleManifest module,ModuleGit git)
            {
                if (!visited.Add(module.Name)) return;
                if (local.TryGetValue(module.Name,out var existing)) module = existing;
                else
                {
                    if (git == null) throw new IOException("缺少来源 "+module.Name);
                    string folder = Folder(module);
                    if (!folders.Add(folder)) throw new IOException("安装目录重名 "+folder);
                    CheckFree(Root+folder);
                    downloads.Add((module,git));
                    Record(module.Name,module.Name==selected.Name,git,module.ManifestPath);
                    changes.Add("下载 "+module.Name+"  "+git.SourceUrl+" @ "+git.Commit.Substring(0,8));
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
            changes.Add("安装包  "+selected.Name);
            Record(selected.Name,true);
            Resolve(selected,source);
        }

        internal void Release(string id)
        {
            if (!Managed(id)) throw new IOException("只能移除本地通用模块");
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
                string dir = staging+"/"+Folder(item.module);
                item.git.Export(item.module.ManifestPath,dir);
                if (!File.Exists(dir+"/module.json")) throw new IOException("下载缺少清单 "+item.module.Name);
            }
        }

        internal static void EnsureRoot()
        {
            if (Directory.Exists(Root)) return;
            Directory.CreateDirectory(Root);
            var group = new
            {
                schemaVersion = 2, name = "", type = "group",
                displayName = "通用模块包", description = "跨项目共享包"
            };
            File.WriteAllText(Root+"module.json",Newtonsoft.Json.JsonConvert.SerializeObject(group,Newtonsoft.Json.Formatting.Indented));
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
                foreach (var item in downloads)
                {
                    string folder = Folder(item.module);
                    Move(staging+"/"+folder,Root+folder);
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
