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
        readonly VisualElement rows = new VisualElement();
        readonly ScrollView results = new ScrollView();
        readonly Label status = new Label();

        readonly List<string> report = new List<string>();

        readonly Dictionary<string,Foldout> folders = new(StringComparer.Ordinal);
        readonly Action refreshGraph;
        readonly Button installPackage = new Button();
        internal bool Busy => busy;

        void UpdatePackageButton()
        {
            bool complete = ModulesPackage.Complete;
            installPackage.style.display = complete && ModulePaths.ManagedPackageRegistered ? DisplayStyle.None : DisplayStyle.Flex;
            installPackage.text = complete ? "重新注册 Modules" :
                File.Exists(ModulesPackage.Manifest) ? "补全 Modules" : "安装 Modules";
            installPackage.SetEnabled(!busy);
        }

        void InstallPackage()
        {
            if (busy) return;
            try
            {
                ModulesPackage.Install();
                saved = ReadConfig().Element("moduleSources");
                GameModuleCatalog.Invalidate();
                UnityEditor.PackageManager.Client.Resolve();
                AssetDatabase.Refresh();
                refreshGraph();
            }
            catch (Exception e) { status.text = "Modules 安装失败  " + e.Message; }
            finally { UpdatePackageButton(); }
        }

        bool refreshPending;
        internal void RefreshInstalled()
        {
            UpdatePackageButton();
            if (busy) { refreshPending = true; return; }
            Scan();
        }

        public ModuleSourcesPanel(Action<GameModuleManifest> inspect, Action refreshGraph)
        {
            this.refreshGraph = refreshGraph;
            this.inspect=inspect;
            AddToClassList("module-sources");
            installPackage.clicked += InstallPackage;
            installPackage.tooltip = "补全包和程序集，按安装记录迁移旧 Modules 目录并保留 .meta";
            installPackage.AddToClassList("install-modules");
            Add(installPackage);
            UpdatePackageButton();
            try
            {
                saved = ReadConfig().Element("moduleSources");
                sources = saved?.Elements("add").Select(item => new ModuleSource
                {
                    Address = ModuleSource.FromConfig((string)item.Attribute("url") ?? throw new InvalidDataException("模块来源缺少 url。"),
                        (string)item.Attribute("root"), (string)item.Attribute("branch"))
                }).ToList() ?? new List<ModuleSource>();
            }
            catch (Exception e)
            {
                Add(new HelpBox($"无法读取 {ConfigPath}  {e.Message}", HelpBoxMessageType.Error));
                return;
            }

            Add(controls);
            var settings = new VisualElement();
            settings.AddToClassList("source-settings");

            controls.Add(settings);
            var tools = Row(settings);
            tools.AddToClassList("package-tools");
            var repositories = new Button();
            repositories.AddToClassList("repository-toggle");
            tools.Add(repositories);
            void Expand(bool show)
            {
                rows.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                repositories.text = show ? "Git 仓库  ·  收起" : "Git 仓库  ·  展开";
            }
            repositories.clicked += () => Expand(rows.style.display.value == DisplayStyle.None);
            Expand(sources.Count == 0);
            tools.Add(new Button(() =>
            {
                Expand(true);
                var source = new ModuleSource();
                sources.Add(source);
                AddSource(source);
            }) { text="＋ 添加" });
            controls.style.flexShrink = 0;
            settings.style.flexShrink = 0;
            rows.style.flexShrink = 0;
            settings.Add(rows);
            if (sources.Count == 0) sources.Add(new ModuleSource());
            foreach (var source in sources) AddSource(source);
            var more = new Button(() =>
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("全部展开"),false,()=> { foreach (var f in folders.Values) f.value=true; });
                menu.AddItem(new GUIContent("全部收起"),false,()=> { foreach (var f in folders.Values) f.value=false; });
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("复制结果"),false,()=>EditorGUIUtility.systemCopyBuffer=string.Join("\n",report));
                menu.ShowAsContext();
            }) { text="···", tooltip="更多操作" };
            tools.Add(more);
            status.AddToClassList("source-message");
            Add(status);
            results.style.flexGrow = 1;
            results.style.minHeight = 0;
            Add(results);
            schedule.Execute(()=> { if (!busy && statuses.Count==0) Scan(); });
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
            if (!File.Exists(ModuleInstall.CurrentConfig)) return new XElement("configuration");
            var config = XElement.Load(ModuleInstall.CurrentConfig);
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
                    var url = source.Address.Trim();
                    if (url.Length == 0) continue;
                    source.Parse();
                    entries.Add(new XElement("add", new XAttribute("url",url)));
                }
                if (XNode.DeepEquals(entries,saved)) return;
                if (current == null) config.Add(entries);
                else current.ReplaceWith(entries);
                Directory.CreateDirectory(ModuleInstall.Root);
                config.Save(ModuleInstall.CurrentConfig);
                saved = entries;
                Scan();
            }
            catch (Exception e) { status.text = "未保存  "+e.Message; }
        }

        void AddSource(ModuleSource source)
        {
            var box = new VisualElement();
            box.AddToClassList("source-card");
            rows.Add(box);
            var header = Row(box);
            header.AddToClassList("repository-actions");
            header.Add(new Label("Git 地址"));
            var refresh = RepositoryButton("Refresh", "刷新此仓库的模块目录", () => Scan(source));
            void UpdateRefresh() => refresh.SetEnabled(!string.IsNullOrWhiteSpace(source.Address));
            UpdateRefresh();
            header.Add(refresh);
            var remove = RepositoryButton("TreeEditor.Trash", "移除此 Git 来源，保留已安装模块", ()=>
            {
                if (!string.IsNullOrWhiteSpace(source.Address) &&
                    !EditorUtility.DisplayDialog("移除 Git 来源",source.Address+"\n\n已安装的模块和本地文件将保留。","移除","取消")) return;
                sources.Remove(source);
                box.RemoveFromHierarchy();
                if (sources.Count == 0)
                {
                    var blank = new ModuleSource();
                    sources.Add(blank);
                    AddSource(blank);
                }
                Save();
            });
            remove.AddToClassList("repository-remove");
            header.Add(remove);
            const string hint = "https://host/repo.git?path=/目录#分支";
            var field = new TextField { value=source.Address, isDelayed=true, multiline=true };
            field.style.whiteSpace = WhiteSpace.Normal;
            field.style.minHeight = 36;
            field.tooltip = source.Address.Length == 0 ? hint : source.Address;
            field.RegisterValueChangedCallback(evt=>
            {
                source.Address=evt.newValue.Trim();
                UpdateRefresh();
                field.tooltip=source.Address.Length == 0 ? hint : source.Address;
                Save();
            });
            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                evt.StopImmediatePropagation();
                field.Blur();
            }, TrickleDown.TrickleDown);
            box.Add(field);
        }

        static Button RepositoryButton(string icon, string hint, Action click)
        {
            var button = new Button(click) { tooltip = hint };
            var texture = EditorGUIUtility.IconContent(icon).image as Texture2D;
            if (texture != null && texture.width > 0 && texture.height > 0)
            {
                var glyph = new VisualElement { pickingMode = PickingMode.Ignore };
                glyph.style.width = glyph.style.height = 16;
                glyph.style.flexShrink = 0;
                glyph.style.backgroundImage = new StyleBackground(texture);
                glyph.style.unityBackgroundImageTintColor = Color.white;
                button.Add(glyph);
            }
            else
                button.text = hint.Substring(0, 2);
            return button;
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


        static GameModuleManifest[] ReadInstalled(bool refresh = false)
        {
            if (refresh) GameModuleCatalog.Invalidate();
            try { return GameModuleCatalog.Discover(); }
            catch (InvalidDataException)
            {
                // Keep the package list available to repair missing dependencies.
                return ModulePaths.Manifests().Select(path =>
                    GameModuleCatalog.Parse(path, File.ReadAllText(GameModuleCatalog.PhysicalPath(path)), out _)).ToArray();
            }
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

        sealed class StateIcon : VisualElement
        {
            // Keep the two original PNGs independent of the editor's texture importer.
            static readonly Dictionary<string, Texture2D> textures = new();

            static StateIcon()
            {
                AssemblyReloadEvents.beforeAssemblyReload += () =>
                {
                    foreach (var icon in textures.Values) UnityEngine.Object.DestroyImmediate(icon);
                    textures.Clear();
                };
            }

            static Texture2D LoadIcon(string file)
            {
                var folder = Path.GetDirectoryName(GameModuleCatalog.ScriptPath()).Replace('\\', '/');
                string path = $"{folder}/Icons/{file}.png";
                if (textures.TryGetValue(path, out var cached) && cached != null) return cached;
                string physical = ModulePaths.Physical(path);
                if (File.Exists(physical))
                {
                    var data = File.ReadAllBytes(physical);
                    var icon = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                        { name = file, hideFlags = HideFlags.HideAndDontSave };
                    if (icon.LoadImage(data, false)) return textures[path] = icon;
                    UnityEngine.Object.DestroyImmediate(icon);
                }
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }

            public StateIcon()
            {
                AddToClassList("package-symbol");
                pickingMode = PickingMode.Ignore;
                style.unityBackgroundImageTintColor = Color.white;
            }

            public void Set(string state)
            {
                style.visibility = state == "missing" ? Visibility.Hidden : Visibility.Visible;
                if (state == "missing") return;
                string file = state == "primary" ? "Installed" : "Dependency";
                style.backgroundImage = new StyleBackground(LoadIcon(file));
            }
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
            var versionLabel=Text(item,module.Version ?? "—","package-version");

            var page=new VisualElement();
            page.AddToClassList("package-inspector");
            var action=Row(page);
            action.AddToClassList("package-actions");
            action.style.flexDirection=FlexDirection.Row;
            action.style.flexWrap=Wrap.NoWrap;
            action.style.alignItems=Align.Stretch;
            VisualElement gap=null;
            void FitGap()
            {
                if (gap?.parent!=action || !(action.contentRect.width>0)) return;
                // Leave the odd device pixel in the gap so both hit areas stay equal.
                float scale=EditorGUIUtility.pixelsPerPoint;
                int pixels=Mathf.RoundToInt(action.contentRect.width*scale);
                int spacing=Mathf.RoundToInt(6*scale);
                gap.style.width=(spacing+((pixels-spacing)&1))/scale;
            }
            action.RegisterCallback<GeometryChangedEvent>(_=>FitGap());
            void AddAction(Button button,string caption)
            {
                if (action.childCount>0)
                {
                    gap=new VisualElement { pickingMode=PickingMode.Ignore };
                    gap.style.width=6;
                    gap.style.flexShrink=0;
                    action.Add(gap);
                    FitGap();
                }
                var slot=new VisualElement();
                slot.style.flexGrow=1;
                slot.style.flexBasis=0;
                slot.style.minWidth=0;
                slot.style.height=32;
                action.Add(slot);
                slot.Add(button);
                button.StretchToParentSize();
                var b=button.style;
                b.minWidth=0;
                b.minHeight=0;
                b.marginLeft=b.marginRight=b.marginTop=b.marginBottom=0;
                b.paddingLeft=b.paddingRight=b.paddingTop=b.paddingBottom=0;
                b.flexDirection=FlexDirection.Row;
                b.flexWrap=Wrap.NoWrap;
                b.alignItems=Align.Center;
                b.justifyContent=Justify.Center;
                var label=Text(button,caption,"package-action-label").style;
                label.height=24;
                label.marginLeft=label.marginRight=label.marginTop=label.marginBottom=0;
                label.paddingLeft=label.paddingRight=label.paddingTop=label.paddingBottom=0;
                label.unityTextAlign=TextAnchor.MiddleCenter;
                label.whiteSpace=WhiteSpace.NoWrap;
            }
            var versions=new VisualElement();
            page.Add(versions);
            if (git!=null)
                Text(page,git.SourceUrl,"detail-text");
            entries.Add((module,git,item,page));
            item.clicked+=()=>Select(module);
            int line=report.Count;
            report.Add("");
            statuses.Add(state =>
            {
                action.Clear();
                gap=null;
                bool present=state.Present(id);
                bool direct=present && state.Direct(id);
                bool managed=state.Managed(id);
                var releases=git?.Choices(id).ToList();
                bool published=releases!=null && releases.Count>0;
                versionLabel.text=(present ? state.Version(id) : published ? releases[0].Key : module.Version) ?? "—";
                versions.Clear();
                DropdownField picker=null;
                if (published && (!present || managed))
                    picker=VersionPicker(versions,module,git,state,releases);

                var users=state.Users(id);
                string key=!present ? "missing" : direct ? "primary" : "dependency";
                icon.Set(key);
                action.style.display=present && !managed ? DisplayStyle.None : DisplayStyle.Flex;
                string badge=!present ? "未安装" : direct ? "安装包" : "依赖包";
                string reason=!present ? "安装时会自动补齐缺失的依赖。" :
                    !managed ? "由项目或其他包管理" : direct ? "直接安装，移除前会检查依赖关系。" : "由其他模块引入，仍有引用时不能移除。";
                item.tooltip=badge+"  ·  "+path+"\n"+module.Description;
                report[line]=badge+"  "+reason+"\n被依赖  "+string.Join("、",users);
                if (!present || managed && !direct)
                {
                    var add=new Button(()=>
                    {
                        if (present || picker==null) Change(module,git,true);
                        else Change(module,git,true,releases[picker.index].Value,picker.value);
                    });
                    add.AddToClassList("package-add");
                    AddAction(add,present ? "设为安装包" : "下载安装");
                }
                if (managed)
                {
                    var release=new Button(()=>Change(module,git,false))
                        { tooltip=users.Length>0 ? "被依赖  "+string.Join("、",users) : "移除" };
                    if (users.Length>0)
                    {
                        var dependencyIcon = new StateIcon();
                        dependencyIcon.Set("dependency");
                        dependencyIcon.style.width=dependencyIcon.style.height=20;
                        dependencyIcon.style.marginLeft=0;
                        dependencyIcon.style.marginRight=3;
                        release.Add(dependencyIcon);
                    }
                    if (!direct && users.Length>0)
                    {
                        release.tooltip="仍被以下模块依赖，无法移除："+string.Join("、",users);
                        release.SetEnabled(false);
                        release.style.opacity=1f;
                    }
                    release.AddToClassList("package-release");
                    AddAction(release,"移除");
                }
            });
            return item;
        }

        ModuleInstall installed;
        internal string DisplayVersion(GameModuleManifest module) => installed?.Version(module.Name)
            ?? entries.FirstOrDefault(x=>x.manifest==module).git?.Choices(module.Name).FirstOrDefault().Key
            ?? module.Version ?? "未标版本";
        internal void AppendInstallState(VisualElement header,GameModuleManifest module)
        {
            if (module.IsGroup || installed?.Present(module.Name)!=true) return;
            bool direct=installed.Direct(module.Name);
            var icon=new StateIcon();
            icon.Set(direct ? "primary" : "dependency");
            header.Add(icon);
            var badge=Text(header,direct ? "安装包" : "依赖包","source-state");
            badge.AddToClassList(direct ? "source-primary" : "source-dependency");
            badge.tooltip=installed.Commit(module.Name) ?? "本地";
        }
        internal string[] Users(string name) => installed?.Users(name) ?? Array.Empty<string>();

        DropdownField VersionPicker(VisualElement parent,GameModuleManifest module,ModuleGit git,ModuleInstall state,
            List<KeyValuePair<string,string>> releases)
        {
            string current=state.Commit(module.Name);
            int index=releases.FindIndex(x=>x.Value==current && x.Key==state.Version(module.Name));
            if (index<0) index=releases.FindIndex(x=>x.Value==current);
            var picker=new DropdownField(releases.Select(x=>x.Key).ToList(),Math.Max(0,index));
            parent.style.flexDirection=FlexDirection.Row;
            parent.style.alignItems=Align.Center;
            picker.style.flexGrow=1;
            picker.style.flexShrink=1;
            picker.style.flexBasis=0;
            picker.style.minWidth=0;
            picker.style.height=32;
            picker.style.marginLeft=picker.style.marginRight=0;
            parent.Add(picker);
            if (!state.Present(module.Name)) return picker;
            var apply=new Button(()=>Change(module,git,true,releases[picker.index].Value,picker.value)) { text="切换版本" };
            apply.style.flexGrow=apply.style.flexShrink=0;
            apply.style.width=88;
            apply.style.height=32;
            apply.style.marginLeft=6;
            apply.style.marginRight=0;
            parent.Add(apply);
            void UpdateChoice() => apply.SetEnabled(current!=releases[picker.index].Value || picker.value!=state.Version(module.Name));
            picker.RegisterValueChangedCallback(_=>UpdateChoice());
            UpdateChoice();
            return picker;
        }

        async void Change(GameModuleManifest module,ModuleGit git,bool install,string revision=null,string version=null)
        {
            if (busy) return;
            if (install && (!ModulesPackage.Complete || !ModulePaths.ManagedPackageRegistered))
            {
                UpdatePackageButton();
                status.text = "请先点击上方的「" + installPackage.text + "」。";
                return;
            }
            busy=true;
            controls.SetEnabled(false);
            results.SetEnabled(false);
            try
            {
                var plan = new ModuleInstall(ReadConfig(), ReadInstalled(refresh: true));
                if (revision!=null)
                {
                    status.text="正在读取目标版本  "+module.Name;
                    var target=await Task.Run(()=>git.SelectVersion(revision,version));
                    if (panel==null) return;
                    var choices=target.Manifests.Select(p=>(module:GameModuleCatalog.Parse(p.Key,p.Value,out _),git:target))
                        .Where(x=>!x.module.IsGroup).ToList();
                    var selected=choices.SingleOrDefault(x=>x.module.Name==module.Name).module;
                    if (selected==null) throw new IOException("此版本不包含模块 "+module.Name);
                    choices.AddRange(available.Where(x=>x.git.SourceUrl!=git.SourceUrl));
                    plan.Install(selected,target,choices,true);
                }
                else if (install) plan.Install(module,git,available);
                else plan.Release(module.Name);
                if (!ModuleChangeWindow.Confirm(plan,module.Name,install)) { status.text="已取消变更"; return; }
                status.text="正在处理 "+module.Name;
                await Task.Run(plan.Prepare);
                if (panel==null) return;
                plan.Apply(ReadConfig());
                if (plan.FilesChanged)
                {
                    GameModuleCatalog.Invalidate();
                    AssetDatabase.Refresh();
                    refreshGraph();
                }
                busy=false;
                Scan();
            }
            catch (Exception e) { status.text="模块操作失败  "+e.Message; }
            finally { busy=false; controls.SetEnabled(true); results.SetEnabled(true); }
        }

        static void Header(Foldout fold)
        {
            fold.contentContainer.style.marginLeft = 0;
            fold.contentContainer.style.paddingLeft = 18;
            var toggle = fold.Q<Toggle>();
            toggle.style.marginLeft = 0;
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

        async void Scan(ModuleSource refreshSource = null)
        {
            if (busy) return;
            refreshPending = false;
            var active = sources.Where(s=>!string.IsNullOrWhiteSpace(s.Address)).ToList();
            active.Add(null);
            ResetInspector();
            results.Clear();
            report.Clear();
            var collapsed = new HashSet<string>(folders.Where(p => !p.Value.value).Select(p => p.Key), StringComparer.Ordinal);
            folders.Clear();
            statuses.Clear();
            available.Clear();
            controls.SetEnabled(false);
            var found = new List<(GameModuleManifest module,int source)>();
            int failed = 0, missing = 0;
            var installedNames = new HashSet<string>(StringComparer.Ordinal);
            var listed = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                busy=true;
                var localModules = ReadInstalled();
                var localState = new ModuleInstall(ReadConfig(), localModules);
                results.SetEnabled(false);
                string cache = Path.GetFullPath("Library/ModuleManager/Repositories");
                var tree = new VisualElement();
                var counts = new Dictionary<string,int>(StringComparer.Ordinal);
                var items = new List<(string name, Button item, string parent)>();
                var repositoryRoots = new Dictionary<string,string>(StringComparer.Ordinal);
                results.Add(tree);
                for (int i=0;i<active.Count;i++)
                {
                    var source = active[i];
                    bool localOnly = source == null;
                    bool refresh = !localOnly && source == refreshSource;
                    int sourceNumber = i;
                    status.text = localOnly ? "正在读取已安装模块" : $"正在读取仓库  {i+1} / {active.Count-1}";
                    var box = results;
                    try
                    {
                        if (!localOnly)
                        {
                            source.Parse();
                            report.Add(source.Address);
                        }
                        ModuleGit git = null;
                        if (!localOnly)
                        {
                            try
                            {
                                git = refresh ? await Task.Run(()=>ModuleGit.Open(cache,source,true)) : ModuleGit.Open(cache,source,false);
                            }
                            catch (Exception e) when (refresh)
                            {
                                failed++;
                                Line(box,"刷新失败  "+e.Message);
                                git = ModuleGit.Open(cache,source,false);
                                if (git != null) Line(box,"显示上次缓存");
                            }
                            if (panel == null) return;
                            if (git == null) { missing++; continue; }

                        }
                        var manifests = localOnly
                            ? localModules.Where(m => m.ManifestPath.StartsWith(ModuleInstall.Root, StringComparison.Ordinal))
                                .Select(m => (path: m.ManifestPath, module: m, json: (string)null))
                            : git.Manifests.Select(p => (path: p.Key, module: (GameModuleManifest)null, json: p.Value));
                        if (panel == null) return;
                        if (!localOnly) report.Add("提交 "+git.Commit);
                        string rootKey=localOnly ? "local" : "git:"+git.SourceUrl;
                        if (folders.ContainsKey(rootKey)) continue;
                        if (!localOnly) repositoryRoots[git.SourceUrl]=rootKey;
                        var titleParts=localOnly ? null : git.SourceUrl.Split('?','#')[0].TrimEnd('/','\\').Replace('\\','/').Split('/');
                        string rootName=localOnly ? "本地" : string.Join("/",titleParts.Skip(Math.Max(0,titleParts.Length-2)));
                        if (rootName.EndsWith(".git",StringComparison.OrdinalIgnoreCase)) rootName=rootName.Substring(0,rootName.Length-4);
                        if (!localOnly && active.Count(s=>s!=null && s.Address.Split('?','#')[0]==git.SourceUrl.Split('?','#')[0])>1)
                            rootName+="  ·  "+(i+1);
                        var root=new Foldout { text=rootName, value=!collapsed.Contains(rootKey), tooltip=git?.SourceUrl ?? "本地模块" };
                        Header(root);
                        tree.Add(root);
                        folders.Add(rootKey,root);
                        counts.Add(rootKey,0);
                        var groups = new Dictionary<string,string>();
                        foreach (var entry in manifests
                            // A child folder can sort before its parent's module.json.
                            .OrderBy(p => p.path.Count(c => c == '/'))
                            .ThenBy(p => p.path, StringComparer.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var m = entry.module ?? GameModuleCatalog.Parse(entry.path, entry.json, out _);
                                string dir = m.DirectoryPath;
                                var parent = groups.Keys.Where(k=>dir.StartsWith(k+"/",StringComparison.Ordinal)).OrderByDescending(k=>k.Length).FirstOrDefault();
                                if (entry.module == null || m.ModulePath == null) m.GroupPath = parent ?? "";
                                string prefix = (parent == null ? rootKey : groups[parent])+" / ";
                                if (m.IsGroup)
                                {
                                    string key = prefix + m.Name;
                                    groups[dir] = key;
                                    if (folders.ContainsKey(key)) continue;
                                    var group = new Foldout { text=m.Name, value=!collapsed.Contains(key), tooltip=dir+"\n"+m.Description };
                                    Header(group);
                                    var toggle = group.Q<Toggle>();
                                    entries.Add((m,git,toggle,null));
                                    toggle.RegisterCallback<MouseDownEvent>(evt=> { if (evt.button==0) Select(m); },TrickleDown.TrickleDown);
                                    VisualElement container = parent == null ? root : folders[groups[parent]];
                                    container.Add(group);
                                    folders.Add(key,group);
                                    counts.Add(key,0);
                                    continue;
                                }
                                if (localOnly)
                                {
                                    installedNames.Add(m.Name);
                                    if (listed.Contains(m.Name)) continue;
                                }
                                else
                                {
                                    available.Add((m,git));
                                    var origin=localState.Source(m.Name);
                                    if (localState.Present(m.Name) && (!localState.Managed(m.Name) ||
                                        origin!=git.SourceUrl || listed.Contains(m.Name))) continue;
                                    listed.Add(m.Name);
                                }
                                string itemRoot=rootKey;
                                string itemParent=parent == null ? rootKey : groups[parent];
                                if (localOnly && localState.Managed(m.Name))
                                {
                                    var repo=m.ManifestPath.Substring(ModuleInstall.Remote.Length).Split('/')[0];
                                    string sourceUrl=localState.Source(m.Name);
                                    if (string.IsNullOrEmpty(sourceUrl) || !repositoryRoots.TryGetValue(sourceUrl,out itemRoot))
                                        itemRoot="installed:"+repo;
                                    if (!folders.ContainsKey(itemRoot))
                                    {
                                        var offline=new Foldout { text=repo, value=!collapsed.Contains(itemRoot), tooltip=sourceUrl ?? repo };
                                        Header(offline);
                                        tree.Add(offline);
                                        folders.Add(itemRoot,offline);
                                        counts.Add(itemRoot,0);
                                    }
                                    itemParent=itemRoot;
                                    parent=null;
                                }
                                counts[itemRoot]++;
                                found.Add((m,sourceNumber));
                                string title = m.Name+"   "+(m.Version ?? "未标版本");
                                var item = PackageRow(m,git,prefix+m.Name);
                                items.Add((m.Name,item,itemParent));
                                for (var path = dir; parent!=null && path.Length > 0;)
                                {
                                    if (groups.TryGetValue(path, out var key)) counts[key]++;
                                    int slash = path.LastIndexOf('/');
                                    if (slash < 0) break;
                                    path = path.Substring(0,slash);
                                }
                                report.Add(title+"  "+prefix+m.Name);
                                report.Add(m.Description);
                                report.AddRange(m.Features);
                                if (m.Dependencies.Length>0) report.Add("依赖  "+string.Join("、",m.Dependencies));
                            }
                            catch (Exception e) { Line(box,entry.path+"  "+e.Message); }
                        }

                    }
                    catch (Exception e) { failed++; Line(box,"扫描失败  "+e.Message); }
                }
                foreach (var pair in folders)
                {
                    pair.Value.text += "   ·   " + counts[pair.Key];
                    if (counts[pair.Key] == 0) pair.Value.style.display = DisplayStyle.None;
                }
                foreach (var row in items.OrderBy(r => r.name, StringComparer.OrdinalIgnoreCase))
                {
                    VisualElement parent = row.parent == null ? tree : folders[row.parent];
                    parent.Add(row.item);
                }
                installed = localState;
                foreach (var update in statuses) update(localState);
                inspect(null);
                foreach (var group in found.GroupBy(p=>p.module.Name).Where(g=>g.Count()>1))
                    Line(results,"同名模块  "+group.Key+"  "+string.Join("、",group.Select(p=>$"[{p.source}] {p.module.ManifestPath}")));
                status.text = $"{found.Count} 个模块";
                if (failed > 0) status.text += $"  ·  {failed} 个仓库扫描失败";
                if (missing > 0) status.text += "  ·  点击仓库刷新图标获取目录";
                if (installedNames.Count > 0 && !ModulePaths.ManagedPackageRegistered)
                    status.text += "  ·  Unity 尚未注册 shit.modules";
            }
            catch (Exception e) { status.text="读取模块状态失败  "+e.Message; }
            finally
            {
                busy=false;
                controls.SetEnabled(true);
                results.SetEnabled(true);
                UpdatePackageButton();
                if (refreshPending) schedule.Execute(RefreshInstalled);
            }
        }
    }
}
