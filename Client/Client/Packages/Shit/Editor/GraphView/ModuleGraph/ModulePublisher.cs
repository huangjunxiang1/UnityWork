using System;
using System.IO;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine.UIElements;

namespace Shit.Editor
{
    internal sealed class ModulePublisher
    {
        readonly string folder, remote, branch, commit, tag;
        readonly string version;
        readonly bool updateManifest;
        string Ref => "refs/tags/"+tag;
        string Git(params string[] args) => ModuleGit.WorkTree(folder,args);

        internal ModulePublisher(string folder,string module,string version)
        {
            this.folder=folder;
            this.version=version;
            if (!ModuleGit.IsVersion(version)) throw new ArgumentException("请输入三段版本号，例如 1.0.1");
            if (!Regex.IsMatch(module,@"\A[\p{L}\p{N}_][\p{L}\p{N}_.-]*\z"))
                throw new ArgumentException("模块名不能用作 Git 标签。");
            tag=module+"/v"+version;
            Git("check-ref-format",Ref);
            remote=Git("remote","get-url","--push","--all","origin");
            if (!ModuleGit.ValidUrl(remote) || remote.StartsWith("-",StringComparison.Ordinal))
                throw new InvalidOperationException("请配置单一且不含凭据的 origin 推送地址。");
            branch=Git("branch","--show-current");
            if (branch.Length==0) throw new InvalidOperationException("请先切换到已推送的分支。");
            commit=Git("rev-parse","--verify","HEAD^{commit}");
            Verify();
            var manifest=JObject.Parse(Git("show",commit+":./module.json"));
            updateManifest=(string)manifest["version"]!=version;
            Git("push","--dry-run","--no-verify","--no-follow-tags","--recurse-submodules=no",remote,commit+":"+Ref);
        }

        void Verify()
        {
            if (Git("rev-parse","HEAD")!=commit || Git("branch","--show-current")!=branch ||
                Git("remote","get-url","--push","--all","origin")!=remote)
                throw new InvalidOperationException("分支、提交或仓库已改变，请重新确认。");
            if (Git("status","--porcelain","--untracked-files=all","--",".").Length!=0)
                throw new InvalidOperationException("当前模块还有未提交的修改，请先自行提交并推送。其他目录的修改不受影响。");
            Git("cat-file","-e",commit+":./module.json");
            if (Git("tag","--list",tag).Length!=0) throw new InvalidOperationException("本地标签已存在  "+tag);
            var head="refs/heads/"+branch;
            var refs=Git("ls-remote","--refs",remote,head,Ref).Replace("\r","").Split('\n');
            if (Array.Exists(refs,line=>line.EndsWith("\t"+Ref,StringComparison.Ordinal)))
                throw new InvalidOperationException("远程标签已存在  "+tag);
            if (Array.IndexOf(refs,commit+"\t"+head)<0)
                throw new InvalidOperationException("当前 HEAD 与 origin 上的同名分支不一致，请先自行同步并推送。");
        }

        internal static void SyncVersion(string path,string number)
        {
            if (!ModuleGit.IsVersion(number)) throw new ArgumentException("模块版本号无效。");
            var json=JObject.Parse(File.ReadAllText(path));
            if ((string)json["version"]==number) return;
            json["version"]=number;
            File.WriteAllText(path,json.ToString()+"\n");
        }

        internal void Publish()
        {
            Verify();
            string target=commit;
            if (updateManifest)
            {
                SyncVersion(Path.Combine(folder,"module.json"),version);
                Git("commit","--only","-m","Release "+tag,"--","module.json");
                target=Git("rev-parse","HEAD");
                if (Git("rev-parse","HEAD^")!=commit || Git("branch","--show-current")!=branch ||
                    Git("diff","--relative","--name-only",commit,target,"--",".")!="module.json" ||
                    (string)JObject.Parse(Git("show",target+":./module.json"))["version"]!=version)
                    throw new IOException("版本提交校验失败，未推送。");
                Git("push","--atomic","--no-follow-tags","--recurse-submodules=no",remote,
                    target+":refs/heads/"+branch,target+":"+Ref);
            }
            else Git("push","--no-follow-tags","--recurse-submodules=no",remote,target+":"+Ref);
            try { Git("tag","--no-sign",tag,target); }
            catch (Exception e) { throw new IOException("远程标签已发布，本地标签未创建。"+e.Message); }
        }

        internal static void AddControls(VisualElement parent,GameModuleManifest module)
        {
            var fold=new Foldout { text="发布版本", value=false };
            var version=new TextField("版本号") { value=module.Version ?? "1.0.0" };
            var note=new Label { enableRichText=false };
            note.AddToClassList("detail-text");
            var check=new Button { text="检查并预览标签" };
            fold.Add(version);
            fold.Add(check);
            fold.Add(note);
            parent.Add(fold);
            version.RegisterValueChangedCallback(_=>note.text="");
            check.clicked+=async ()=>
            {
                version.SetEnabled(false);
                check.SetEnabled(false);
                note.text="正在核对 origin 和已推送的提交…";
                try
                {
                    var folder=Path.GetFullPath(ModulePaths.Physical(module.DirectoryPath));
                    string number=version.value.Trim();
                    var plan=await Task.Run(()=>new ModulePublisher(folder,module.Name,number));
                    if (fold.panel==null) return;
                    var preview=$"{plan.tag}\n\n仓库  {plan.remote}\n分支  {plan.branch}\n提交  {plan.commit}\n目录  {module.DirectoryPath}\n\n"+
                        (plan.updateManifest ? $"仅提交当前模块的 module.json 版本更新至 {number}，同时推送分支和标签。" : "清单版本一致，仅推送标签。");
                    if (!EditorUtility.DisplayDialog("确认发布模块版本",preview,"发布标签","取消"))
                    {
                        note.text="已取消，未创建标签。";
                        return;
                    }
                    note.text="正在发布 "+plan.tag;
                    try { await Task.Run(plan.Publish); }
                    finally
                    {
                        GameModuleCatalog.Invalidate();
                        AssetDatabase.ImportAsset(module.ManifestPath);
                    }
                    note.text="已发布 "+plan.tag+"，刷新对应 Git 来源后可选择此版本。";
                }
                catch (Exception e) { note.text=e.Message; }
                finally { version.SetEnabled(true); check.SetEnabled(true); }
            };
        }
    }
}
