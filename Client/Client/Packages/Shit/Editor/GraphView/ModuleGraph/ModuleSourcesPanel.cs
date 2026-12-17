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
        const string ConfigPath = ModuleInstall.ConfigPath;
        XElement saved;
        readonly List<ModuleSource> sources;
        readonly VisualElement controls = new VisualElement();
        readonly ScrollView rows = new ScrollView();
        readonly ScrollView results = new ScrollView();
        readonly Label status = new Label();
        readonly Button localTab = new Button { text="已安装" };
        readonly Button remoteTab = new Button { text="Git 仓库" };
        readonly List<string> report = new List<string>();
        readonly DropdownField view = new DropdownField(new List<string> { "分组平铺", "目录树", "平铺列表" }, 0);
        readonly List<Action> layouts = new List<Action>();
        readonly List<Foldout> folders = new List<Foldout>();

        public ModuleSourcesPanel(Action<GameModuleManifest> inspect)
        {
            this.inspect=inspect;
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
            var settings = new VisualElement();
            settings.style.display = sources.Count==0 ? DisplayStyle.Flex : DisplayStyle.None;
            settings.AddToClassList("source-settings");

            var header = Row(settings);
            header.Add(new Label("Git 模块来源") { style = { flexGrow=1, fontSize=16, unityFontStyleAndWeight=FontStyle.Bold } });
            header.Add(new Button(() =>
            {
                var source = new ModuleSource();
                sources.Add(source);
                AddSource(source);
                rows.schedule.Execute(()=>{if (rows.contentContainer.childCount>0) rows.ScrollTo(rows.contentContainer[rows.contentContainer.childCount-1]);});
            }) { text="＋ 添加" });
            rows.style.maxHeight = 260;
            settings.Add(rows);
            foreach (var source in sources) AddSource(source);
            var actions = Row(controls);
            actions.AddToClassList("package-tabs");
            localTab.clicked += () => Scan(true);
            remoteTab.clicked += () => Scan(false);
            remoteTab.tooltip = "扫描已启用仓库";
            actions.Add(localTab);
            actions.Add(remoteTab);
            var modes = Row(controls);
            modes.AddToClassList("package-tools");
            view.style.flexGrow = 1;
            view.RegisterValueChangedCallback(_ =>
            {
                foreach (var layout in layouts) layout();
                results.scrollOffset = Vector2.zero;
            });
            modes.Add(view);
            var settingsButton = new Button(() => settings.style.display =
                settings.style.display.value == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None)
                { text="仓库设置" };
            modes.Add(settingsButton);
            var more = new Button(() =>
            {
                var menu = new GenericMenu();
                if (view.index != 2)
                {
                    menu.AddItem(new GUIContent("全部展开"),false,()=>folders.ForEach(f=>f.value=true));
                    menu.AddItem(new GUIContent("全部收起"),false,()=>folders.ForEach(f=>f.value=false));
                    menu.AddSeparator("");
                }
                menu.AddItem(new GUIContent("刷新"),false,()=>Scan(localView));
                menu.AddItem(new GUIContent("复制结果"),false,()=>EditorGUIUtility.systemCopyBuffer=string.Join("\n",report));
                menu.ShowAsContext();
            }) { text="···", tooltip="更多操作" };
            modes.Add(more);
            controls.Add(settings);
            status.AddToClassList("source-message");
            Add(status);
            results.style.flexGrow = 1;
            results.style.minHeight = 0;
            Add(results);
            schedule.Execute(()=> { if (!busy && statuses.Count==0) Scan(true); });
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
                ModuleInstall.EnsureRoot();
                config.Save(ConfigPath);
                saved = entries;
                if (!localView)
                {
                    ResetInspector();
                    results.Clear();
                    available.Clear();
                    statuses.Clear();
                    layouts.Clear();
                    folders.Clear();
                    report.Clear();
                }
                status.text = localView ? "" : "仓库已保存，请重新扫描";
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

        readonly List<(GameModuleManifest module,ModuleGit git)> available = new();
        readonly List<Action<ModuleInstall>> statuses = new();
        bool busy;
        bool localView;

        static ModuleInstall ReadInstalled()
        {
            var modules = ModulePaths.Manifests().Select(path =>
                GameModuleCatalog.Parse(path,File.ReadAllText(GameModuleCatalog.PhysicalPath(path)),out _));
            return new ModuleInstall(ReadConfig(),modules);
        }

        readonly Action<GameModuleManifest> inspect;
        readonly List<(GameModuleManifest manifest, ModuleGit git, VisualElement row, VisualElement actions)> entries = new();
        VisualElement selection;
        GameModuleManifest requested;

        internal void ClearSelection()
        {
            selection?.RemoveFromClassList("package-selected");
            selection=null;
        }

        void ResetInspector()
        {
            ClearSelection();
            entries.Clear();
            inspect(null);
        }

        void Select(GameModuleManifest module)
        {
            requested=module;
            try { inspect(module); }
            finally { requested=null; }
        }

        internal VisualElement SelectRow(GameModuleManifest module)
        {
            ClearSelection();
            var choice=entries.FirstOrDefault(e=>e.manifest==(requested ?? module));
            if (choice.row==null)
                choice=entries.FirstOrDefault(e=>e.manifest.ManifestPath==module.ManifestPath);
            if (choice.row==null && module.IsGroup)
                choice=entries.FirstOrDefault(e=>e.manifest.IsGroup && e.manifest.ManifestPath?.EndsWith("/"+module.ManifestPath,StringComparison.Ordinal)==true);
            if (choice.row==null && !module.IsGroup)
            {
                var matches=entries.Where(e=>!e.manifest.IsGroup && e.manifest.Name==module.Name).Take(2).ToArray();
                if (matches.Length==1) choice=matches[0];
            }
            if (choice.row==null) return null;
            selection=choice.row;
            selection.AddToClassList("package-selected");
            if (requested==null)
            {
                for (var parent=selection.parent; parent!=null; parent=parent.parent)
                    if (parent is Foldout folder) folder.value=true;
                var row=selection;
                results.schedule.Execute(()=> { if (selection==row && row.panel!=null) results.ScrollTo(row); });
            }
            return choice.actions;
        }

        internal IEnumerable<GameModuleManifest> Members(GameModuleManifest group)
        {
            var source=entries.FirstOrDefault(e=>e.manifest==group).git;
            return entries.Where(e=>e.git==source && e.manifest.GroupPath==group.DirectoryPath)
                .Select(e=>e.manifest);
        }
        static Label Text(VisualElement parent,string value,string style)
        {
            var label = new Label(value) { enableRichText=false, pickingMode=PickingMode.Ignore };
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        // Draw installed states as vectors so they stay sharp on scaled editor displays.
        sealed class StateIcon : VisualElement
        {
            string state;
            public StateIcon()
            {
                AddToClassList("package-symbol");
                pickingMode=PickingMode.Ignore;
#if UNITY_2022_2_OR_NEWER
                generateVisualContent+=Draw;
#else
                Add(new Label { style = { unityTextAlign = TextAnchor.MiddleCenter, flexGrow = 1 } });
#endif
            }
            public void Set(string value)
            {
                state=value;
#if !UNITY_2022_2_OR_NEWER
                this.Q<Label>().text = value == "primary" ? "装" : "依";
#endif
                style.display = value=="missing" ? DisplayStyle.None : DisplayStyle.Flex;
                foreach (string key in new[]{"primary","dependency","missing"})
                    EnableInClassList("source-"+key,key==value);
                MarkDirtyRepaint();
            }
#if UNITY_2022_2_OR_NEWER
            void Draw(MeshGenerationContext context)
            {
                var p=context.painter2D;
                p.strokeColor=resolvedStyle.color;
                p.lineWidth=1.8f;
                p.lineCap=LineCap.Round;
                p.lineJoin=LineJoin.Round;
                void Line(params Vector2[] points)
                {
                    p.BeginPath();
                    p.MoveTo(points[0]);
                    for (int i=1;i<points.Length;i++) p.LineTo(points[i]);
                    p.Stroke();
                }
                void Ring(int x,int y,float radius)
                {
                    p.BeginPath();
                    p.Arc(new Vector2(x,y),radius,0,360);
                    p.Stroke();
                }
                if (state=="primary")
                {
                    Ring(13,13,8);
                    Line(new Vector2(9,13),new Vector2(12,16),new Vector2(17,10));
                }
                else if (state=="dependency")
                {
                    Line(new Vector2(13,10),new Vector2(13,13));
                    Line(new Vector2(7,16),new Vector2(7,13),new Vector2(19,13),new Vector2(19,16));
                    Ring(13,7,2.5f); Ring(7,18,2.4f); Ring(19,18,2.4f);
                }
            }
#endif
        }

        internal static void Relations(VisualElement parent,string title,string[] names)
        {
            Text(parent,$"{title}   {names.Length}","detail-heading");
            if (names.Length == 0) Text(parent,"无","muted");
            foreach (var name in names.OrderBy(n=>n,StringComparer.OrdinalIgnoreCase))
                Text(parent,name,"package-relation");
        }

        Button PackageRow(GameModuleManifest module,ModuleGit git,string path)
        {
            string id=module.Name;
            var item=new Button();
            item.AddToClassList("package-row");
            var icon=new StateIcon();
            item.Add(icon);
            var copy=new VisualElement { pickingMode=PickingMode.Ignore };
            copy.AddToClassList("package-copy");
            item.Add(copy);
            Text(copy,id,"package-name");
            Text(item,module.Version ?? "—","package-version");

            var page=new VisualElement();
            page.AddToClassList("package-inspector");
            var top=Row(page);
            var mark=new StateIcon();
            top.Add(mark);
            var badge=Text(top,"","source-state");
            if (git!=null) Text(top,"Git  "+(module.Version ?? "—"),"package-version");
            var action=Row(page);
            var reason=Text(page,"","package-note");
            if (git!=null)
                Text(page,git.SourceUrl+"  @ "+git.Commit.Substring(0,8),"detail-text");
            entries.Add((module,git,item,page));
            item.clicked+=()=>Select(module);
            int line=report.Count;
            report.Add("");
            statuses.Add(state =>
            {
                action.Clear();
                bool present=state.Present(id);
                bool direct=present && state.Direct(id);
                bool managed=state.Managed(id);
                var users=state.Users(id);
                string key=!present ? "missing" : direct ? "primary" : "dependency";
                icon.Set(key);
                mark.Set(key);
                badge.text=!present ? "未安装" : direct ? "安装包" : "依赖包";
                foreach (string style in new[]{"primary","dependency","missing"})
                    badge.EnableInClassList("source-"+style,key==style);

                reason.text=!present ? "安装时会自动补齐缺失的依赖。" :
                    !managed ? "由项目或其他包管理" : direct ? "直接安装，移除前会检查依赖关系。" : "由其他模块引入，仍有引用时不能移除。";
                item.tooltip=badge.text+"  ·  "+path+"\n"+module.Description;
                report[line]=badge.text+"  "+reason.text+"\n被依赖  "+string.Join("、",users);
                if (!present || managed && !direct)
                {
                    var add=new Button(()=>Change(module,git,true)){text=present ? "设为安装包" : "下载安装"};
                    add.AddToClassList("package-add");
                    action.Add(add);
                }
                if (managed)
                {
                    var release=new Button(()=>Change(module,git,false))
                        { tooltip=users.Length>0 ? "被依赖  "+string.Join("、",users) : "移除" };
                    if (users.Length>0)
                    {
                        var dependencyIcon = new StateIcon();
                        dependencyIcon.Set("dependency");
                        release.Add(dependencyIcon);
                    }
                    Text(release,"移除","release-label");
                    release.SetEnabled(direct || users.Length==0);
                    release.AddToClassList("package-release");
                    action.Add(release);
                }
            });
            return item;
        }

        ModuleInstall installed;
        internal string[] Users(string name) => installed?.Users(name) ?? Array.Empty<string>();

        void UpdateStates()
        {
            var state=installed=ReadInstalled();
            foreach (var update in statuses) update(state);
        }

        async void Change(GameModuleManifest module,ModuleGit git,bool install)
        {
            if (busy) return;
            busy=true;
            controls.SetEnabled(false);
            results.SetEnabled(false);
            try
            {
                var plan=ReadInstalled();
                if (install) plan.Install(module,git,available);
                else plan.Release(module.Name);
                if (!EditorUtility.DisplayDialog("确认模块变更",plan.Preview,"应用","取消")) return;
                status.text="正在处理 "+module.Name;
                await Task.Run(plan.Prepare);
                if (panel==null) return;
                plan.Apply(ReadConfig());
                if (plan.FilesChanged)
                {
                    GameModuleCatalog.Invalidate();
                    AssetDatabase.Refresh();
                }
                if (git == null && plan.FilesChanged)
                {
                    busy=false;
                    Scan(true);
                }
                else
                {
                    UpdateStates();
                    status.text="";
                }
            }
            catch (Exception e) { status.text="模块操作失败  "+e.Message; }
            finally { busy=false; controls.SetEnabled(true); results.SetEnabled(true); }
        }

        static void Header(Foldout fold)
        {
            var toggle = fold.Q<Toggle>();
            toggle.AddToClassList("source-folder");
            var caption = toggle.Q<Label>();
            if (caption == null) return;
            var row = caption.parent;
            row.AddToClassList("source-caption-row");
            caption.enableRichText = false;
            caption.AddToClassList("source-caption");
            var icon = new Image { image=EditorGUIUtility.IconContent("Folder Icon").image, pickingMode=PickingMode.Ignore };
            icon.AddToClassList("source-folder-icon");
            row.Insert(row.IndexOf(caption),icon);
        }

        async void Scan(bool localOnly)
        {
            if (busy) return;
            localTab.text="已安装";
            remoteTab.text="Git 仓库";
            var active = sources.Where(s=>s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToArray();
            ResetInspector();
            localView = localOnly;
            localTab.EnableInClassList("tab-active",localOnly);
            remoteTab.EnableInClassList("tab-active",!localOnly);
            if (localOnly) active = new[]{new ModuleSource()};
            results.Clear();
            report.Clear();
            layouts.Clear();
            folders.Clear();
            statuses.Clear();
            available.Clear();
            if (active.Length==0) { status.text="请填写并启用仓库"; return; }
            controls.SetEnabled(false);
            var found = new List<(GameModuleManifest module,int source)>();
            int failed = 0;
            try
            {
                busy=true;
                results.SetEnabled(false);
                string cache = Path.GetFullPath("Library/ModuleManager/Repositories");
                for (int i=0;i<active.Length;i++)
                {
                    var source = active[i];
                    status.text = $"正在扫描  {i+1} / {active.Length}";
                    var box = new VisualElement();
                    box.AddToClassList("source-card");
                    results.Add(box);
                    if (!localOnly && !ModuleGit.ValidUrl(source.Url.Trim()))
                    {
                        Line(box,$"[{i+1}] 地址无效，请检查路径或移除凭据。");
                        failed++;
                        continue;
                    }
                    if (!localOnly)
                    {
                        report.Add(source.Url+"  "+source.Branch+"  "+source.Root);
                        Text(box,$"[{i+1}]  {source.Url.TrimEnd('/').Split('/').Last()}   /   {(source.Branch.Length==0 ? "HEAD" : source.Branch)}","source-origin").tooltip=source.Url;
                    }
                    try
                    {
                        ModuleGit git = localOnly ? null : await Task.Run(()=>new ModuleGit(cache,source));
                        var manifests = localOnly
                            ? ModulePaths.Manifests().Where(path=>path.StartsWith(ModuleInstall.Root,StringComparison.Ordinal))
                                .ToDictionary(path=>path,path=>File.ReadAllText(GameModuleCatalog.PhysicalPath(path)))
                            : git.Manifests;
                        if (panel == null) return;
                        if (!localOnly) report.Add("提交 "+git.Commit);
                        var groups = new Dictionary<string,string>();
                        var containers = new Dictionary<string,Foldout>();
                        var headers = new List<(Foldout group, Toggle toggle, int depth)>();
                        var direct = new Dictionary<string,VisualElement>();
                        var depths = new Dictionary<string,int>();
                        var counts = new Dictionary<string,int>();
                        var loose = new VisualElement();
                        var looseTitle = new Label();
                        looseTitle.AddToClassList("source-loose");
                        loose.Add(looseTitle);
                        var tree = new VisualElement();
                        var flat = new VisualElement();
                        var items = new List<(string name, Button item, VisualElement parent)>();
                        var summary = new Label {tooltip=git?.Commit ?? ModuleInstall.Root};
                        summary.AddToClassList("detail-id");
                        if (!localOnly) box.Add(summary);
                        box.Add(tree);
                        box.Add(flat);
                        foreach (var entry in manifests
                            // A child folder can sort before its parent's module.json.
                            .OrderBy(p => p.Key.Count(c => c == '/'))
                            .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var m = GameModuleCatalog.Parse(entry.Key,entry.Value,out _);
                                string dir = entry.Key.Substring(0,entry.Key.LastIndexOf('/'));
                                var parent = groups.Keys.Where(k=>dir.StartsWith(k+"/",StringComparison.Ordinal)).OrderByDescending(k=>k.Length).FirstOrDefault();
                                m.GroupPath = parent ?? "";
                                string prefix = parent == null ? "" : groups[parent]+" / ";
                                int depth = parent == null ? 0 : depths[parent] + 1;
                                VisualElement container = parent == null ? tree : containers[parent];
                                if (m.IsGroup)
                                {
                                    groups[dir] = prefix+m.Name;
                                    var group = new Foldout { text=m.Name, value=true, tooltip=dir+"\n"+m.Description };
                                    Header(group);
                                    var toggle = group.Q<Toggle>();
                                    entries.Add((m,git,toggle,null));
                                    toggle.RegisterCallback<MouseDownEvent>(evt=> { if (evt.button==0) Select(m); },TrickleDown.TrickleDown);
                                    container.Add(group);
                                    containers.Add(dir,group);
                                    var members = new VisualElement();
                                    group.Add(members);
                                    direct.Add(dir,members);
                                    depths.Add(dir,depth);
                                    counts.Add(dir,0);
                                    headers.Add((group,toggle,depth));
                                    folders.Add(group);
                                    continue;
                                }
                                found.Add((m,i+1));
                                string title = m.Name+"   "+(m.Version ?? "未标版本");
                                if (!localOnly) available.Add((m,git));
                                var item = PackageRow(m,git,prefix+m.Name);
                                items.Add((m.Name,item,parent == null ? loose : direct[parent]));
                                for (var path = dir; path.Length > 0;)
                                {
                                    if (counts.ContainsKey(path)) counts[path]++;
                                    int slash = path.LastIndexOf('/');
                                    if (slash < 0) break;
                                    path = path.Substring(0,slash);
                                }
                                report.Add(title+"  "+prefix+m.Name);
                                report.Add(m.Description);
                                report.AddRange(m.Features);
                                if (m.Dependencies.Length>0) report.Add("依赖  "+string.Join("、",m.Dependencies));
                            }
                            catch (Exception e) { Line(box,entry.Key+"  "+e.Message); }
                        }
                        foreach (var pair in containers)
                            pair.Value.text += "   ·   " + counts[pair.Key];
                        int looseCount = items.Count(row => row.parent == loose);
                        looseTitle.text = $"未分组   ·   {looseCount}";
                        if (looseCount > 0) tree.Add(loose);
                        var sorted = items.OrderBy(row => row.name,StringComparer.OrdinalIgnoreCase).ToArray();
                        int memberIndent = 18 + 16 * Math.Min(6,depths.Values.DefaultIfEmpty(0).Max());
                        void Layout()
                        {
                            bool combined = view.index == 0;
                            bool grouped = view.index != 2;
                            tree.style.display = grouped ? DisplayStyle.Flex : DisplayStyle.None;
                            flat.style.display = grouped ? DisplayStyle.None : DisplayStyle.Flex;
                            looseTitle.style.display = combined && groups.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                            foreach (var members in direct.Values)
                                members.style.marginLeft = combined ? new StyleLength(memberIndent) : new StyleLength(StyleKeyword.Null);
                            foreach (var header in headers)
                            {
                                header.group.contentContainer.EnableInClassList("source-aligned",combined);
                                header.toggle.style.marginLeft = combined
                                    ? new StyleLength(Math.Min(header.depth,6) * 16)
                                    : new StyleLength(StyleKeyword.Null);
                            }
                            foreach (var row in sorted)
                            {
                                var target = grouped ? row.parent : flat;
                                if (row.item.parent != target.contentContainer)
                                    target.Add(row.item);
                            }
                        }
                        layouts.Add(Layout);
                        Layout();
                        summary.text=$"{groups.Count} 组  ·  {found.Count(p=>p.source==i+1)} 个模块"+(localOnly ? "" : "  ·  "+git.Commit.Substring(0,8));
                        report.Add(summary.text);
                    }
                    catch (Exception e) { failed++; Line(box,"扫描失败  "+e.Message); }
                }
                UpdateStates();
                inspect(null);
                foreach (var group in found.GroupBy(p=>p.module.Name).Where(g=>g.Count()>1))
                    Line(results,"同名模块  "+group.Key+"  "+string.Join("、",group.Select(p=>$"[{p.source}] {p.module.ManifestPath}")));
                localTab.text=localOnly ? $"已安装  {found.Count}" : "已安装";
                remoteTab.text=localOnly ? "Git 仓库" : $"Git 仓库  {found.Count}";
                status.text=failed>0 ? $"{failed} 个仓库扫描失败" : found.Count==0 ? "未发现模块" : "";
            }
            catch (Exception e) { status.text="读取模块状态失败  "+e.Message; }
            finally { busy=false; controls.SetEnabled(true); results.SetEnabled(true); }
        }
    }
}
