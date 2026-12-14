using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shit.Editor
{
    public readonly struct ModuleAsset
    {
        public readonly string Module, Path, Package, Address;
        public ModuleAsset(string module, string path, string package, string address) =>
            (Module, Path, Package, Address) = (module, path, package, address);
    }

    // Projects can supply their packer's actual addresses and filtering rules.
    public abstract class ModuleResourceProvider
    {
        private static readonly Lazy<ModuleResourceProvider> provider = new(() =>
        {
            var type = TypeCache.GetTypesDerivedFrom<ModuleResourceProvider>()
                .SingleOrDefault(t => !t.IsAbstract && !t.ContainsGenericParameters);
            return type == null ? null : (ModuleResourceProvider)Activator.CreateInstance(type, true);
        });

        internal static ModuleResourceProvider Current => provider.Value;
        public abstract IEnumerable<ModuleAsset> DiscoverAssets();
        public abstract bool IsIgnoredExtension(string extension);
        public abstract bool IsPackageName(string name);
    }

    internal sealed class ModuleGraphTab : IGraphViewTab
    {
        public string Title => "ModuleGraph";
        public VisualElement CreateContent() => new ModulePage();

        private sealed class ModuleNode : Node
        {
            readonly Action selectedModule;
            public Port Input, Output;
            public ModuleNode(Action selectedModule) => this.selectedModule = selectedModule;
            public override void SetPosition(Rect position)
            {
                base.SetPosition(position);
                style.height = StyleKeyword.Auto;
            }
            public override void OnSelected()
            {
                base.OnSelected();
                selectedModule();
            }
        }

        private sealed class GroupFrame : GraphElement
        {
            private readonly Action showDetails;
            public readonly GameModuleManifest Entry;
            private readonly VisualElement incoming = new VisualElement();
            private readonly VisualElement outgoing = new VisualElement();
            private readonly VisualElement header = new VisualElement();

            public float HeaderHeight => Mathf.Max(header.layout.height > 0 ? header.layout.height : 76,
                12 + 24 * Math.Max(incoming.childCount, outgoing.childCount));
            public float MinimumWidth => 240 + (incoming.childCount > 0 ? 236 : 0) + (outgoing.childCount > 0 ? 236 : 0);

            public GroupFrame(GameModuleManifest entry, string members, Action showDetails, Action relayout)
            {
                Entry = entry;
                this.showDetails = showDetails;
                userData = entry.ModulePath;
                capabilities = Capabilities.Selectable;
                // Keep the entire frame behind edges and cards. Only its header receives clicks.
                layer = -100;
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                AddToClassList("module-group-frame");
                header.tooltip = entry.ModulePath;
                header.AddToClassList("module-group-header");
                header.RegisterCallback<GeometryChangedEvent>(evt =>
                {
                    if (!Mathf.Approximately(evt.oldRect.height, evt.newRect.height)) relayout();
                });
                var identity = new VisualElement();
                identity.AddToClassList("module-group-identity");
                var title = new Label(entry.Name == entry.DisplayName ? entry.Name : $"{entry.DisplayName} · {entry.Name}") { pickingMode = PickingMode.Ignore };
                title.AddToClassList("module-group-title");
                identity.Add(title);
                var description = new Label(entry.Description) { pickingMode = PickingMode.Ignore };
                description.AddToClassList("module-group-description");
                identity.Add(description);
                identity.Add(new Label(members) { pickingMode = PickingMode.Ignore });
                incoming.AddToClassList("module-route-left");
                outgoing.AddToClassList("module-route-right");
                header.Add(incoming);
                header.Add(identity);
                header.Add(outgoing);
                Add(header);
            }

            public (Port input, Port output) AddPassage(bool entering, string label, string tooltip, VisualElement row)
            {
                row.AddToClassList("module-route-row");
                row.tooltip = tooltip;
                var caption = new Label(label) { pickingMode = PickingMode.Ignore };
                caption.AddToClassList("module-route-caption");
                var anchor = new VisualElement { pickingMode = PickingMode.Ignore };
                anchor.AddToClassList("module-route-anchor");
                anchor.style.width = anchor.style.height = 16;
                anchor.style.flexShrink = 0;
                // Both segments meet at one visible dot. GraphView needs opposite port directions.
                Port Attach(Direction direction)
                {
                    var port = MakePort(direction, tooltip);
                    port.style.position = Position.Absolute;
                    port.style.left = port.style.top = 0;
                    port.style.width = port.style.height = 16;
                    port.style.paddingLeft = port.style.paddingRight = 0;
                    var connector = port.Q("connector");
                    connector.style.position = Position.Absolute;
                    connector.style.left = connector.style.top = 3;
                    connector.style.width = connector.style.height = 10;
                    anchor.Add(port);
                    return port;
                }
                var input = Attach(Direction.Input);
                var output = Attach(Direction.Output);
                if (entering) row.Add(anchor);
                row.Add(caption);
                if (!entering) row.Add(anchor);
                (entering ? incoming : outgoing).Add(row);
                return (input, output);
            }

            public override void OnSelected()
            {
                base.OnSelected();
                AddToClassList("group-selected");
                showDetails();
            }

            public override void OnUnselected()
            {
                base.OnUnselected();
                RemoveFromClassList("group-selected");
            }
        }

        private sealed class DependencyGraph : GraphView
        {
            public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter adapter) => new List<Port>();
        }

        private sealed class RouteView
        {
            public readonly List<Edge> Segments = new List<Edge>();
            public readonly List<VisualElement> Rows = new List<VisualElement>();
            public readonly ModuleNode Provider, Consumer;

            public RouteView(ModuleNode provider, ModuleNode consumer) => (Provider, Consumer) = (provider, consumer);
        }

        private static Port MakePort(Direction direction, string tooltip)
        {
            var port = Port.Create<Edge>(Orientation.Horizontal, direction, Port.Capacity.Multi, typeof(GameModuleManifest));
            port.portName = string.Empty;
            port.tooltip = tooltip;
            port.pickingMode = PickingMode.Ignore;
            port.Query<VisualElement>().ForEach(child => child.pickingMode = PickingMode.Ignore);
            return port;
        }

        private sealed class ModulePage : VisualElement
        {
            private const float NodeWidth = 336;
            private const float ColumnSpacing = NodeWidth + 90;
            private const float RowGap = 20;
            private const float FramePadding = 36;
            private const float DetailWidth = 386;
            private readonly DependencyGraph graph = new DependencyGraph();
            private readonly ScrollView details = new ScrollView();
            private readonly Label summary = new Label();
            private readonly HashSet<(string module, bool inspector, string section)> expanded = new();
            private readonly Dictionary<string, ModuleNode> cards = new(StringComparer.Ordinal);
            private readonly Dictionary<string, GroupFrame> frames = new(StringComparer.Ordinal);
            private readonly List<RouteView> routes = new List<RouteView>();
            private RouteView traced;
            private RouteView pinned;
            private Dictionary<string, GameModuleManifest> packages;
            private ILookup<string, GameModuleManifest> dependents;
            private ILookup<string, GameModuleManifest> children;
            private Dictionary<string, int> dependencyColumns;
            private readonly IVisualElementScheduledItem layoutRows;
            private ILookup<string, ModuleAsset> assets;
            private string assetError;
            private bool initialViewSet;
            private string selected;
            private GameModuleManifest[] modules = Array.Empty<GameModuleManifest>();

            public ModulePage()
            {
                layoutRows = graph.schedule.Execute(LayoutRows);
                AddToClassList("module-graph-page");
                EnableInClassList("light", !EditorGUIUtility.isProSkin);
                var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath("facdc03726a5457c8448cb4f27d52e0a"));
                if (styleSheet != null) styleSheets.Add(styleSheet);
                style.flexGrow = 1;
                var tools = new Toolbar();
                summary.AddToClassList("module-summary");
                tools.style.flexShrink = 0;
                summary.style.flexGrow = 1;
                summary.style.unityTextAlign = TextAnchor.MiddleLeft;
                tools.Add(summary);
                void ToolButton(string text, Action action)
                {
                    var button = new ToolbarButton(action) { text = text };
                    tools.Add(button);
                }
                ToolButton("刷新", Refresh);
                ToolButton("100%", ResetView);
                ToolButton("适配画布", () => graph.FrameAll());
                Add(tools);
                var split = new TwoPaneSplitView(1, DetailWidth, TwoPaneSplitViewOrientation.Horizontal);
                split.style.flexGrow = 1;
                Add(split);
                details.AddToClassList("module-details");
                graph.style.flexGrow = 1;
                graph.SetupZoom(.25f, 3f);
                ResetView();
                graph.AddManipulator(new ContentDragger());
                graph.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Escape || pinned == null) return;
                    pinned = null;
                    Trace(null);
                    evt.StopPropagation();
                });
                var grid = new GridBackground();
                graph.Insert(0, grid);
                grid.StretchToParentSize();
                graph.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    if (!initialViewSet) graph.schedule.Execute(SetInitialView);
                });
                split.Add(graph);
                details.style.paddingLeft = details.style.paddingRight = 16;
                details.style.paddingTop = details.style.paddingBottom = 12;
                split.Add(details);
                var inspect = new ToolbarToggle { text = "模块详情", value = true };
                inspect.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue) split.UnCollapse();
                    else split.CollapseChild(1);
                });
                tools.Add(inspect);
                split.RegisterCallback<GeometryChangedEvent>(evt =>
                {
                    bool narrow = evt.newRect.width < 720;
                    var direction = narrow ? TwoPaneSplitViewOrientation.Vertical : TwoPaneSplitViewOrientation.Horizontal;
                    if (evt.newRect.width <= 0 || split.orientation == direction) return;
                    split.orientation = direction;
                    split.fixedPaneInitialDimension = narrow ? Mathf.Min(260, evt.newRect.height * .42f) : DetailWidth;
                });
                RegisterCallback<AttachToPanelEvent>(_ => { EditorApplication.projectChanged += Refresh; Refresh(); });
                RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.projectChanged -= Refresh);
            }

            private void ResetView() => graph.UpdateViewTransform(new Vector3(24, 24, 0), Vector3.one);

            private void LayoutRows()
            {
                if (children == null || cards.Count + frames.Count == 0) return;
                ArrangeChildren(string.Empty, 0);
                if (!initialViewSet) graph.schedule.Execute(SetInitialView);
            }

            private Dictionary<string, int> BuildDependencyColumns()
            {
                var columns = new Dictionary<string, int>(StringComparer.Ordinal);
                var indices = new Dictionary<string, int>(StringComparer.Ordinal);
                var stack = new Stack<string>();

                // Tarjan's traversal finishes providers first. A dependency cycle shares one column.
                int Visit(string name)
                {
                    int index = indices.Count;
                    indices.Add(name, index);
                    stack.Push(name);
                    int lowest = index;
                    foreach (string provider in packages[name].Dependencies)
                    {
                        if (!indices.TryGetValue(provider, out int providerIndex))
                            lowest = Math.Min(lowest, Visit(provider));
                        else if (!columns.ContainsKey(provider))
                            lowest = Math.Min(lowest, providerIndex);
                    }
                    if (lowest != index) return lowest;

                    var component = new List<string>();
                    int column = 0;
                    string member;
                    do
                    {
                        member = stack.Pop();
                        component.Add(member);
                        foreach (string provider in packages[member].Dependencies)
                            if (columns.TryGetValue(provider, out int providerColumn))
                                column = Math.Max(column, providerColumn + 1);
                    } while (member != name);
                    foreach (string package in component) columns.Add(package, column);
                    return lowest;
                }

                // Isolated packages can use spare space in their own group.
                foreach (var module in packages.Values)
                    if (module.Dependencies.Length > 0 && !indices.ContainsKey(module.Name)) Visit(module.Name);
                return columns;
            }

            private Rect ArrangeChildren(string groupPath, float top)
            {
                var members = children[groupPath];
                var nodes = members.Where(m => !m.IsGroup).ToArray();
                var connected = nodes.Where(m => dependencyColumns.ContainsKey(m.Name)).ToArray();
                var ranks = connected.Select(m => dependencyColumns[m.Name]).ToArray();
                int firstColumn = ranks.Length > 0 ? ranks.Min() : 0;
                int lastColumn = ranks.Length > 0 ? ranks.Max() : Math.Min(1, nodes.Length);
                var columnHeights = new float[lastColumn - firstColumn + 1];
                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity, bottom = top;

                void Include(Rect rect)
                {
                    minX = Mathf.Min(minX, rect.xMin);
                    maxX = Mathf.Max(maxX, rect.xMax);
                    bottom = Mathf.Max(bottom, rect.yMax);
                }
                void Place(GameModuleManifest module, int column)
                {
                    var card = cards[module.ModulePath];
                    float height = card.layout.height > 0 ? card.layout.height : 112;
                    var rect = new Rect(column * ColumnSpacing, top + columnHeights[column - firstColumn], NodeWidth, height);
                    card.style.left = rect.x;
                    card.style.top = rect.y;
                    columnHeights[column - firstColumn] += height + RowGap;
                    Include(rect);
                }

                foreach (var module in connected) Place(module, dependencyColumns[module.Name]);
                foreach (var module in nodes.Where(m => !dependencyColumns.ContainsKey(m.Name)))
                    Place(module, firstColumn + Array.IndexOf(columnHeights, columnHeights.Min()));
                foreach (var entry in members.Where(m => m.IsGroup))
                {
                    var frame = frames[entry.ModulePath];
                    float frameTop = bottom > top ? bottom + FramePadding : top;
                    var content = ArrangeChildren(entry.ModulePath, frameTop + frame.HeaderHeight + FramePadding);
                    var rect = new Rect(content.xMin - FramePadding, frameTop, Mathf.Max(NodeWidth, frame.MinimumWidth, content.width + 2 * FramePadding),
                        content.yMax - frameTop + (content.height > 0 ? FramePadding : 0));
                    frame.SetPosition(rect);
                    Include(rect);
                }
                return minX <= maxX ? Rect.MinMaxRect(minX, top, maxX, bottom) : new Rect(0, top, 0, 0);
            }

            private void SetInitialView()
            {
                if (initialViewSet || graph.layout.width <= 0 || graph.layout.height <= 0) return;
                var nodes = frames.Values.Cast<GraphElement>().Concat(cards.Values).ToList();
                if (nodes.Count == 0 || nodes.Any(n => !(n.layout.width > 0 && n.layout.height > 0))) return;
                Rect bounds = nodes[0].GetPosition();
                foreach (var node in nodes.Skip(1))
                {
                    Rect rect = node.GetPosition();
                    bounds.min = Vector2.Min(bounds.min, rect.min);
                    bounds.max = Vector2.Max(bounds.max, rect.max);
                }
                Vector2 space = graph.layout.size;
                float zoom = Mathf.Clamp(Mathf.Min((space.x - 48) / bounds.width, (space.y - 48) / bounds.height), graph.minScale, 1f);
                Vector2 margin = Vector2.Max(Vector2.one * 24, (space - bounds.size * zoom) / 2);
                graph.UpdateViewTransform(margin - bounds.min * zoom, Vector3.one * zoom);
                initialViewSet = true;
            }

            private void Refresh()
            {
                graph.ClearSelection();
                children = null;
                traced = null;
                pinned = null;
                routes.Clear();
                foreach (var edge in graph.edges.ToList()) graph.RemoveElement(edge);
                foreach (var node in graph.nodes.ToList()) graph.RemoveElement(node);
                foreach (var frame in frames.Values) graph.RemoveElement(frame);
                cards.Clear();
                frames.Clear();
                details.Clear();
                try
                {
                    modules = GameModuleCatalog.Discover();
                    assetError = null;
                    try { assets = ModuleResourceProvider.Current?.DiscoverAssets().OrderBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToLookup(a => a.Module); }
                    catch (Exception e) { assetError = e.Message; assets = null; }
                    packages = modules.Where(m => !m.IsGroup).ToDictionary(m => m.Name, StringComparer.Ordinal);
                    dependencyColumns = BuildDependencyColumns();
                    children = modules.OrderBy(m => m.ModulePath, StringComparer.Ordinal)
                        .ToLookup(m => m.GroupPath, StringComparer.Ordinal);
                    dependents = packages.Values.SelectMany(consumer => consumer.Dependencies.Select(provider => (provider, consumer)))
                        .ToLookup(link => link.provider, link => link.consumer, StringComparer.Ordinal);
                    // Parent frames are inserted first, so nested frames paint above their parent.
                    foreach (var group in modules.Where(m => m.IsGroup).OrderBy(m => m.ModulePath, StringComparer.Ordinal))
                    {
                        var members = children[group.ModulePath];
                        int subgroups = members.Count(m => m.IsGroup);
                        string count = $"{members.Count() - subgroups} 个模块包";
                        if (subgroups > 0) count += $" · {subgroups} 个子组";
                        var frame = new GroupFrame(group, count, () => Show(group), () => layoutRows.ExecuteLater(0));
                        frames.Add(group.ModulePath, frame);
                        graph.AddElement(frame);
                    }
                    foreach (var module in packages.Values)
                    {
                        var node = new ModuleNode(() => Show(module)) { title = module.DisplayName, userData = module.ModulePath, tooltip = module.Description };
                        node.AddToClassList("module-card");
                        GraphViewStyle.StyleNode(node, dependents.Contains(module.Name));
                        Color titleColor = EditorGUIUtility.isProSkin
                            ? new Color32(79, 99, 118, 255) : new Color32(207, 222, 234, 255);
                        node.titleContainer.style.backgroundColor = titleColor;
                        node.capabilities = Capabilities.Selectable;
                        var titleLabel = node.titleContainer.Q<Label>();
                        if (titleLabel != null) titleLabel.style.flexGrow = 1;
                        if (module.Dependencies.Length > 0)
                        {
                            node.Input = MakePort(Direction.Input, "输入 · 本模块直接依赖的模块");
                            node.Input.AddToClassList("module-title-port");
                            node.titleContainer.Insert(0, node.Input);
                        }
                        if (dependents.Contains(module.Name))
                        {
                            node.Output = MakePort(Direction.Output, "输出 · 直接依赖本模块的模块");
                            node.Output.AddToClassList("module-title-port");
                            node.titleContainer.Add(node.Output);
                        }
                        node.extensionContainer.Add(StyledLabel(module.ModulePath, "module-id"));
                        AddResources(node.extensionContainer, module, false);
                        node.RefreshExpandedState(); node.RefreshPorts();
                        node.SetPosition(new Rect(0, 0, NodeWidth, 0));
                        node.style.width = NodeWidth;
                        cards.Add(module.ModulePath, node);
                        node.RegisterCallback<GeometryChangedEvent>(evt =>
                        {
                            if (!Mathf.Approximately(evt.oldRect.height, evt.newRect.height)) layoutRows.ExecuteLater(0);
                        });
                        graph.AddElement(node);
                    }
                    foreach (var route in ModuleDependencyRoute.Build(modules)) DrawRoute(route);
                    summary.text = $"{modules.Length - packages.Count} 个模块组   ·   {packages.Count} 个模块包   ·   {packages.Values.Sum(m => m.Dependencies.Length)} 条依赖";
                    var current = modules.FirstOrDefault(m => m.ModulePath == selected) ?? modules.FirstOrDefault();
                    if (current != null) graph.AddToSelection(ElementFor(current));
                    else details.Add(StyledLabel("尚未发现模块清单", "detail-heading"));
                    LayoutRows();
                }
                catch (Exception error)
                {
                    children = null;
                    summary.text = "模块清单读取失败";
                    details.Clear();
                    details.Add(new HelpBox(error.Message, HelpBoxMessageType.Error));
                }
            }

            private GraphElement ElementFor(GameModuleManifest entry) =>
                entry.IsGroup ? frames[entry.ModulePath] : cards[entry.ModulePath];

            private void DrawRoute(ModuleDependencyRoute route)
            {
                var view = new RouteView(cards[route.Provider.ModulePath], cards[route.Consumer.ModulePath]);
                routes.Add(view);
                string label = route.Provider.Name + " → " + route.Consumer.Name;
                string tooltip = route.Consumer.ModulePath + " 依赖 " + route.Provider.ModulePath;
                var from = view.Provider.Output;
                foreach (var crossing in route.Crossings)
                {
                    var row = new VisualElement();
                    var passage = frames[crossing.Group.ModulePath].AddPassage(crossing.Entering, label,
                        tooltip + "\n单击固定整条连线，再次单击或按 Esc 取消", row);
                    view.Rows.Add(row);
                    Track(row);
                    row.RegisterCallback<MouseDownEvent>(evt =>
                    {
                        if (evt.button != 0) return;
                        pinned = pinned == view ? null : view;
                        Trace(pinned);
                        graph.Focus();
                        evt.StopPropagation();
                    });
                    Connect(passage.input);
                    from = passage.output;
                }
                Connect(view.Consumer.Input);

                void Connect(Port to)
                {
                    var edge = from.ConnectTo(to);
                    edge.tooltip = tooltip;
                    view.Segments.Add(edge);
                    graph.AddElement(edge);
                    Track(edge);
                }
                void Track(VisualElement element)
                {
                    element.RegisterCallback<MouseEnterEvent>(_ => { if (pinned == null) Trace(view); });
                    element.RegisterCallback<MouseLeaveEvent>(_ => { if (pinned == null && traced == view) Trace(null); });
                }
            }

            private void Trace(RouteView route)
            {
                if (traced == route) return;
                if (traced != null)
                {
                    traced.Provider.RemoveFromClassList("route-endpoint");
                    traced.Consumer.RemoveFromClassList("route-endpoint");
                }
                traced = route;
                foreach (var view in routes)
                {
                    bool active = view == route;
                    foreach (var edge in view.Segments) edge.style.opacity = route == null || active ? 1f : .13f;
                    foreach (var row in view.Rows) row.EnableInClassList("route-traced", active);
                }
                if (route == null) return;
                route.Provider.AddToClassList("route-endpoint");
                route.Consumer.AddToClassList("route-endpoint");
            }

            private Foldout Section(GameModuleManifest module, bool inspector, string key, string title, Action<VisualElement> populate)
            {
                var state = (module.ModulePath, inspector, key);
                var fold = new Foldout { text = title };
                fold.AddToClassList("resource-fold");
                if (key == "assets") GraphViewStyle.ApplyRegionBorder(fold.contentContainer, width: 2);
                fold.SetValueWithoutNotify(expanded.Contains(state));
                bool built = false;
                void Build()
                {
                    if (built) return;
                    populate(fold.contentContainer);
                    built = true;
                }
                fold.RegisterValueChangedCallback(evt =>
                {
                    if (evt.target != fold) return;
                    if (evt.newValue) { expanded.Add(state); Build(); }
                    else expanded.Remove(state);
                });
                if (fold.value) Build();
                return fold;
            }

            private void AddResources(VisualElement parent, GameModuleManifest module, bool inspector)
            {
                var files = assets?[module.Name].ToArray() ?? Array.Empty<ModuleAsset>();
                foreach (var bucket in new[] { "res", "raw" })
                {
                    var header = new VisualElement();
                    header.AddToClassList("suffix-heading");
                    header.Add(StyledLabel($"{bucket} 后缀", "suffix-caption"));
                    var menu = CreateSuffixMenu(module, parent, bucket);
                    header.Add(menu);
                    parent.Add(header);
                    var chips = new VisualElement();
                    chips.AddToClassList("module-chips");
                    foreach (string ext in module.Extensions(bucket)) Chip(chips, ext);
                    if (module.Extensions(bucket).Length == 0 && menu.enabledSelf)
                        chips.Add(StyledLabel("尚未选择后缀", "muted"));
                    if (chips.childCount > 0) parent.Add(chips);
                }
                if (!inspector && module.Collect.Count == 0 && files.Length == 0 && assetError == null)
                    return;
                string caption = assetError != null ? "引用资源（收集失败）" :
                    assets == null ? "引用资源" : $"引用资源（{files.Length}）";
                parent.Add(Section(module, inspector, "assets", caption, content =>
                {
                    if (assetError != null) { content.Add(new HelpBox(assetError, HelpBoxMessageType.Error)); return; }
                    if (assets == null) { content.Add(StyledLabel("项目未配置资源收集器", "muted")); return; }
                    if (files.Length == 0) content.Add(StyledLabel("当前收集规则未匹配到资源", "muted"));
                    foreach (var group in files.GroupBy(a => a.Package + " · " + Path.GetExtension(a.Path).ToLowerInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal))
                    {
                        var region = new VisualElement();
                        region.AddToClassList("asset-type-region");
                        GraphViewStyle.ApplyRegionBorder(region);
                        content.Add(region);
                        region.Add(StyledLabel($"{group.Key}   ·   {group.Count()}", "asset-group"));
                        foreach (var asset in group)
                        {
                            var entry = Section(module, inspector, asset.Package + "/" + asset.Path,
                                Path.GetFileName(asset.Path), body => ShowAsset(body, asset));
                            entry.tooltip = asset.Path + "\n" + asset.Package + " · " + asset.Address;
                            entry.AddToClassList("asset-entry");
                            region.Add(entry);
                        }
                    }
                }));
            }

            private static void ShowAsset(VisualElement body, ModuleAsset asset)
            {
                var address = StyledLabel(asset.Package + " · " + asset.Address.Replace("_", "_\u200b"), "asset-address");
                address.tooltip = asset.Address;
                body.Add(address);
                var path = new Button(() => Ping(asset.Path)) { text = asset.Path.Replace("/", "/\u200b"), tooltip = "在 Project 中定位\n" + asset.Path };
                path.AddToClassList("asset-path");
                body.Add(path);
                var references = AssetDatabase.GetDependencies(asset.Path, false)
                    .Where(p => p != asset.Path).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
                body.Add(StyledLabel($"直接依赖（{references.Length}）", "asset-group"));
                foreach (string reference in references)
                {
                    var button = new Button(() => Ping(reference)) { text = Path.GetFileName(reference), tooltip = reference };
                    button.AddToClassList("asset-path");
                    body.Add(button);
                }
            }

            private void Show(GameModuleManifest module)
            {
                bool changed = selected != module.ModulePath;
                selected = module.ModulePath;
                details.Clear();
                if (changed) details.scrollOffset = Vector2.zero;
                details.Add(StyledLabel(module.DisplayName, "detail-title"));
                details.Add(StyledLabel($"{(module.IsGroup ? "模块组" : "模块包")}   ·   {module.ModulePath}", "detail-id"));
                details.Add(StyledLabel(module.Description, "detail-text"));
                if (module.Features.Length > 0)
                {
                    details.Add(StyledLabel("功能", "detail-heading"));
                    foreach (string feature in module.Features) details.Add(StyledLabel("•  " + feature, "detail-text"));
                }
                if (!string.IsNullOrEmpty(module.GroupPath))
                    Relations("所属组", new[] { frames[module.GroupPath].Entry });
                if (module.IsGroup)
                {
                    details.Add(StyledLabel("组内成员", "detail-heading"));
                    var members = children[module.ModulePath];
                    if (members.Any(m => m.IsGroup)) Relations("子组", members.Where(m => m.IsGroup));
                    Relations("模块包", members.Where(m => !m.IsGroup));
                }
                else
                {
                    details.Add(StyledLabel("模块关系", "detail-heading"));
                    Relations("输入 · 本模块依赖", module.Dependencies.Select(name => packages[name]));
                    Relations("输出 · 依赖本模块", dependents[module.Name]);
                    details.Add(StyledLabel("模块资源", "detail-heading"));
                    AddResources(details, module, true);
                    details.Add(StyledLabel("项目目录", "detail-heading"));
                    foreach (var group in module.Folders.GroupBy(folder => Path.GetDirectoryName(folder.label)))
                    {
                        var row = new VisualElement();
                        row.AddToClassList("relation-row");
                        if (!string.IsNullOrEmpty(group.Key)) row.Add(StyledLabel(group.Key, "relation-caption"));
                        foreach (var folder in group)
                        {
                            var button = new Button(() => Ping(folder.path)) { text = Path.GetFileName(folder.label), tooltip = folder.path };
                            button.AddToClassList("folder-button");
                            row.Add(button);
                        }
                        details.Add(row);
                    }
                }
                var locate = new Button(() => Ping(module.ManifestPath)) { text = "定位 module.json", tooltip = module.ManifestPath };
                locate.AddToClassList("manifest-button");
                details.Add(locate);
            }

            private ToolbarMenu CreateSuffixMenu(GameModuleManifest module, VisualElement parent, string bucket)
            {
                var suffixes = new ToolbarMenu { text = "选择引用资源", tooltip = $"选择 assets/{bucket} 的收集后缀" };
                var present = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string folder in module.ResourceFolders.Where(path => Path.GetFileName(path) == bucket))
                    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        if (ext.Length > 1 && ext != ".meta" && !present.Contains(ext) &&
                            GameModuleCatalog.FindResourceOwner(file.Replace('\\', '/'))?.ModulePath == module.ModulePath)
                            present.Add(ext);
                    }
                var available = new SortedSet<string>(present, StringComparer.OrdinalIgnoreCase);
                available.UnionWith(module.Extensions(bucket));
                foreach (string ext in available)
                {
                    bool chosen = module.Extensions(bucket).Contains(ext, StringComparer.OrdinalIgnoreCase);
                    bool ignored = ModuleResourceProvider.Current?.IsIgnoredExtension(ext) == true;
                    string label = ignored ? ext + "（收集器忽略）" : present.Contains(ext) ? ext : ext + "（目录中暂无）";
                    suffixes.menu.AppendAction(label, _ => {
                        try { GameModuleCatalog.SetExtension(module.ManifestPath, bucket, ext, !chosen); Refresh(); }
                        catch (Exception e) { parent.Add(new HelpBox(e.Message, HelpBoxMessageType.Error)); }
                    }, ignored && !chosen ? DropdownMenuAction.Status.Disabled :
                        chosen ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
                }
                if (available.Count == 0)
                {
                    suffixes.text = "暂无可选资源";
                    suffixes.tooltip = $"assets/{bucket} 中暂无可选后缀";
                    suffixes.SetEnabled(false);
                }
                suffixes.AddToClassList("suffix-menu");
                return suffixes;
            }

            private static void Ping(string path) => EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));

            private static Label StyledLabel(string text, string className)
            {
                var label = new Label(text);
                label.AddToClassList(className);
                return label;
            }

            private static void Chip(VisualElement row, string value) => row.Add(StyledLabel(value, "format-chip"));

            private void Relations(string title, IEnumerable<GameModuleManifest> entries)
            {
                var row = new VisualElement();
                row.AddToClassList("relation-row");
                row.Add(StyledLabel(title, "relation-caption"));
                bool any = false;
                foreach (var entry in entries)
                {
                    any = true;
                    var target = ElementFor(entry);
                    var button = new Button(() =>
                    {
                        graph.ClearSelection();
                        graph.AddToSelection(target);
                        var scale = graph.contentViewContainer.resolvedStyle.scale.value;
                        graph.UpdateViewTransform(graph.layout.size / 2 - target.GetPosition().center * scale.x, scale);
                    }) { text = entry.DisplayName, tooltip = entry.ModulePath };
                    button.AddToClassList("relation-button");
                    row.Add(button);
                }
                if (!any) row.Add(StyledLabel("无", "muted"));
                details.Add(row);
            }
        }
    }
}
