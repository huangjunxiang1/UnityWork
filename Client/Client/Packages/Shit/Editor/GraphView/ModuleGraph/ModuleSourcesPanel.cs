using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shit.Editor
{
    internal sealed class ModuleSourcesPanel : VisualElement
    {
        const string ConfigPath = "Packages/shit.modules/Modules.config";
        XElement saved;
        readonly List<ModuleSource> sources;
        readonly VisualElement controls = new VisualElement();
        readonly ScrollView rows = new ScrollView();
        readonly ScrollView results = new ScrollView();
        readonly Label status = new Label("扫描仓库以查看已提交的模块");
        readonly List<string> report = new List<string>();
        readonly DropdownField view = new DropdownField(new List<string> { "模块组", "平铺列表" }, 0);
        readonly List<Action> layouts = new List<Action>();
        readonly List<Foldout> folders = new List<Foldout>();

        public ModuleSourcesPanel()
        {
            AddToClassList("module-sources");
            try
            {
                saved = ReadConfig().Element("moduleSources");
                sources = saved?.Elements("add").Select(item => new ModuleSource
                {
                    Url = (string)item.Attribute("url") ?? throw new InvalidDataException("模块来源缺少 url。"),
                    Branch = (string)item.Attribute("branch") ?? "",
                    Root = (string)item.Attribute("root") ?? "",
                    Enabled = (bool?)item.Attribute("enabled") ?? true
                }).ToList() ?? new List<ModuleSource>();
            }
            catch (Exception e)
            {
                Add(new HelpBox($"无法读取 {ConfigPath}  {e.Message}", HelpBoxMessageType.Error));
                return;
            }

            Add(controls);
            var header = Row(controls);
            header.Add(new Label("Git 模块来源") { style = { flexGrow=1, fontSize=16, unityFontStyleAndWeight=FontStyle.Bold } });
            header.Add(new Button(() =>
            {
                var source = new ModuleSource();
                sources.Add(source);
                AddSource(source);
                rows.schedule.Execute(()=>{if (rows.contentContainer.childCount>0) rows.ScrollTo(rows.contentContainer[rows.contentContainer.childCount-1]);});
            }) { text="＋ 添加" });
            rows.style.maxHeight = 260;
            controls.Add(rows);
            foreach (var source in sources) AddSource(source);
            var scan = new Button(Scan) { text="扫描已启用仓库" };
            scan.AddToClassList("manifest-button");
            controls.Add(scan);
            var modes = Row(this);
            view.style.flexGrow = 1;
            view.RegisterValueChangedCallback(_ =>
            {
                foreach (var layout in layouts) layout();
                modes.EnableInClassList("flat-view",view.index != 0);
                results.scrollOffset = Vector2.zero;
            });
            modes.Add(view);
            modes.Add(new Button(()=>folders.ForEach(f=>f.value=true)) { text="全部展开" });
            modes.Add(new Button(()=>folders.ForEach(f=>f.value=false)) { text="全部收起" });
            var summary = Row(this);
            status.AddToClassList("source-message");
            status.style.flexGrow = 1;
            summary.Add(status);
            summary.Add(new Button(()=>EditorGUIUtility.systemCopyBuffer=string.Join("\n",report)) { text="复制结果" });
            results.style.flexGrow = 1;
            results.style.minHeight = 0;
            Add(results);
        }

        static VisualElement Row(VisualElement parent)
        {
            var row = new VisualElement();
            row.AddToClassList("source-row");
            parent.Add(row);
            return row;
        }

        static XElement ReadConfig()
        {
            if (!File.Exists(ConfigPath)) return new XElement("configuration");
            var config = XElement.Load(ConfigPath);
            if (config.Name != "configuration") throw new InvalidDataException("根节点应为 configuration。");
            return config;
        }

        void Save()
        {
            try
            {
                var config = ReadConfig();
                var current = config.Element("moduleSources");
                if (!XNode.DeepEquals(saved,current))
                    throw new IOException("仓库列表已在外部修改，请重新打开 GraphView。");
                var entries = new XElement("moduleSources");
                foreach (var source in sources)
                {
                    var url = source.Url.Trim();
                    if (url.Length == 0) continue;
                    if (!ModuleGit.ValidUrl(url)) throw new InvalidDataException("请检查仓库地址，勿包含凭据。");
                    entries.Add(new XElement("add", new XAttribute("url",url),
                        new XAttribute("branch",source.Branch.Trim()), new XAttribute("root",source.Root.Trim()),
                        new XAttribute("enabled",source.Enabled)));
                }
                if (XNode.DeepEquals(entries,saved)) return;
                if (current == null) config.Add(entries);
                else current.ReplaceWith(entries);
                config.Save(ConfigPath);
                saved = entries;
                status.text = "仓库列表已保存到 shit.modules/Modules.config";
            }
            catch (Exception e) { status.text = "未保存  "+e.Message; }
        }

        void AddSource(ModuleSource source)
        {
            var box = new VisualElement();
            box.AddToClassList("source-card");
            rows.Add(box);
            var header = Row(box);
            var enabled = new Toggle("启用") { value=source.Enabled, style={ flexGrow=1 } };
            enabled.RegisterValueChangedCallback(evt=>{source.Enabled=evt.newValue; Save();});
            header.Add(enabled);
            header.Add(new Button(()=>{sources.Remove(source); box.RemoveFromHierarchy(); Save();}) {text="移除"});
            void Field(string label,string value,string tip,Action<string> set)
            {
                var field = new TextField(label) { value=value, tooltip=tip, isDelayed=true };
                field.RegisterValueChangedCallback(evt=>{set(evt.newValue); Save();});
                box.Add(field);
            }
            Field("地址",source.Url,"HTTPS、SSH 或本地仓库绝对路径",v=>source.Url=v);
            Field("分支",source.Branch,"留空使用 HEAD",v=>source.Branch=v);
            Field("目录",source.Root,"仓库相对路径，留空自动识别模块目录",v=>source.Root=v);
        }

        void Line(VisualElement parent,string text)
        {
            report.Add(text);
            var label = new Label(text) { enableRichText=false };
            label.AddToClassList("source-message");
            parent.Add(label);
        }

        async void Scan()
        {
            var active = sources.Where(s=>s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToArray();
            results.Clear();
            report.Clear();
            layouts.Clear();
            folders.Clear();
            if (active.Length==0) { status.text="请填写并启用仓库"; return; }
            controls.SetEnabled(false);
            var found = new List<(GameModuleManifest module,int source)>();
            int failed = 0;
            try
            {
                string cache = Path.GetFullPath("Library/ModuleManager/Repositories");
                for (int i=0;i<active.Length;i++)
                {
                    var source = active[i];
                    status.text = $"正在扫描  {i+1} / {active.Length}";
                    var box = new VisualElement();
                    box.AddToClassList("source-card");
                    results.Add(box);
                    if (!ModuleGit.ValidUrl(source.Url.Trim()))
                    {
                        Line(box,$"[{i+1}] 地址无效，请检查路径或移除凭据。");
                        failed++;
                        continue;
                    }
                    Line(box,$"[{i+1}]  {source.Url}  {(source.Branch.Length==0 ? "HEAD" : source.Branch)}  {source.Root}");
                    try
                    {
                        var git = await Task.Run(()=>new ModuleGit(cache,source));
                        if (panel == null) return;
                        report.Add("提交 "+git.Commit);
                        var groups = new Dictionary<string,string>();
                        var containers = new Dictionary<string,Foldout>();
                        var tree = new VisualElement();
                        var flat = new VisualElement();
                        var items = new List<(string name, Foldout item, VisualElement parent)>();
                        var summary = new Label {tooltip=git.Commit};
                        summary.AddToClassList("detail-id");
                        box.Add(summary);
                        box.Add(tree);
                        box.Add(flat);
                        foreach (var entry in git.Manifests.OrderBy(p=>p.Key,StringComparer.Ordinal))
                        {
                            try
                            {
                                var m = GameModuleCatalog.Parse(entry.Key,entry.Value,out _);
                                string dir = entry.Key.Substring(0,entry.Key.LastIndexOf('/'));
                                var parent = groups.Keys.Where(k=>dir.StartsWith(k+"/",StringComparison.Ordinal)).OrderByDescending(k=>k.Length).FirstOrDefault();
                                string prefix = parent == null ? "" : groups[parent]+" / ";
                                VisualElement container = parent == null ? tree : containers[parent];
                                if (m.IsGroup)
                                {
                                    groups[dir] = prefix+m.Name;
                                    var group = new Foldout { text=m.DisplayName, value=parent==null, tooltip=dir+"\n"+m.Description };
                                    var toggle = group.Q<Toggle>();
                                    toggle.AddToClassList("source-folder");
                                    var icon = new Image { image=EditorGUIUtility.IconContent("Folder Icon").image, pickingMode=PickingMode.Ignore };
                                    icon.AddToClassList("source-folder-icon");
                                    var caption = toggle.Q<Label>();
                                    if (caption != null) caption.parent.Insert(caption.parent.IndexOf(caption),icon);
                                    container.Add(group);
                                    containers.Add(dir,group);
                                    folders.Add(group);
                                    continue;
                                }
                                found.Add((m,i+1));
                                string title = m.DisplayName+"   "+(m.Version ?? "未标版本");
                                var item = new Foldout {text=title,value=false,tooltip=entry.Key};
                                items.Add((m.Name,item,container));
                                report.Add(title);
                                Line(item,prefix+m.Name);
                                Line(item,m.Description);
                                if (m.Dependencies.Length>0) Line(item,"依赖  "+string.Join("、",m.Dependencies));
                            }
                            catch (Exception e) { Line(box,entry.Key+"  "+e.Message); }
                        }
                        void Layout()
                        {
                            bool grouped = view.index == 0;
                            tree.style.display = grouped ? DisplayStyle.Flex : DisplayStyle.None;
                            flat.style.display = grouped ? DisplayStyle.None : DisplayStyle.Flex;
                            foreach (var row in items.OrderBy(r=>r.name,StringComparer.OrdinalIgnoreCase))
                                (grouped ? row.parent : flat).Add(row.item);
                        }
                        layouts.Add(Layout);
                        Layout();
                        summary.text=$"{groups.Count} 组  ·  {found.Count(p=>p.source==i+1)} 个模块  ·  {git.Commit.Substring(0,8)}";
                        report.Add(summary.text);
                    }
                    catch (Exception e) { failed++; Line(box,"扫描失败  "+e.Message); }
                }
                foreach (var group in found.GroupBy(p=>p.module.Name).Where(g=>g.Count()>1))
                    Line(results,"同名模块  "+group.Key+"  "+string.Join("、",group.Select(p=>$"[{p.source}] {p.module.ManifestPath}")));
                status.text=$"{active.Length} 个仓库  ·  {found.Count} 个模块"+(failed>0 ? $"  ·  {failed} 失败" : "");
            }
            finally { controls.SetEnabled(true); }
        }
    }
}
