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

        public static ModuleResourceProvider Current => provider.Value;
        public static Dictionary<string, string> GenerateAddresses() =>
            (Current ?? throw new InvalidOperationException("未注册模块资源收集器。")).GenerateReferences();
        protected abstract Dictionary<string, string> GenerateReferences();
        public abstract void ValidateCollection();
        public abstract IEnumerable<ModuleAsset> DiscoverAssets(Action<string, string> report = null);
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

            public VisualElement Header => header;
            public const int RowHeight = 32;
            public float HeaderHeight => header.layout.height > 0 ? header.layout.height : 76;
            private float LeftWidth => PortColumnWidth(incoming);
            private float RightWidth => PortColumnWidth(outgoing);
            public float MinimumWidth => 256 + LeftWidth + RightWidth;
            public float MinimumBodyHeight => RowHeight * Math.Max(incoming.childCount, outgoing.childCount) + 12;

            public Rect FitContent(Rect content, float padding)
            {
                float height = Mathf.Max(content.height + 2 * padding, MinimumBodyHeight);
                var rect = new Rect(content.xMin - padding - LeftWidth, content.yMin - HeaderHeight - padding,
                    content.width + 2 * padding + LeftWidth + RightWidth, height + HeaderHeight);
                AlignPorts(incoming, rect);
                AlignPorts(outgoing, rect);
                return rect;
            }

            private void AlignPorts(VisualElement column, Rect frame)
            {
                if (column.childCount == 0) return;
                column.style.top = HeaderHeight;
                float Target(ModuleNode node)
                {
                    float height = node.titleContainer.layout.height;
                    return node.style.top.value.value + (height > 0 ? height : 38) * .5f - frame.yMin - HeaderHeight;
                }

                // Offset rows from their natural positions, keeping each fan together when cards cross.
                float next = 6;
                int remaining = column.childCount;
                var rows = column.Children().Select((row, index) => (row, index));
                foreach (var group in rows.GroupBy(item => (ModuleNode)item.row.userData).OrderBy(g => Target(g.Key)))
                {
                    float desired = Target(group.Key) - group.Count() * RowHeight * .5f;
                    float limit = frame.height - HeaderHeight - 6 - remaining * RowHeight;
                    next = Mathf.Clamp(desired, next, limit);
                    foreach (var item in group)
                    {
                        item.row.style.top = next - item.index * RowHeight;
                        next += RowHeight;
                        remaining--;
                    }
                }
            }

            private static float PortColumnWidth(VisualElement column) =>
                column.childCount == 0 ? 0 : column.layout.width > 0 ? Mathf.Ceil(column.layout.width) : 256;

            public GroupFrame(GameModuleManifest entry, string members, Action showDetails, Action relayout)
            {
                Entry = entry;
                this.showDetails = showDetails;
                userData = entry.ModulePath;
                capabilities = Capabilities.Selectable;
                // The frame background passes clicks through to the canvas.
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
                // The natural column width includes the longest caption and its fan-out gutter.
                void ColumnResized(GeometryChangedEvent evt)
                {
                    if (!Mathf.Approximately(evt.oldRect.width, evt.newRect.width)) relayout();
                }
                incoming.RegisterCallback<GeometryChangedEvent>(ColumnResized);
                outgoing.RegisterCallback<GeometryChangedEvent>(ColumnResized);
                header.Add(identity);
                Add(header);
                incoming.pickingMode = outgoing.pickingMode = PickingMode.Ignore;
                Add(incoming);
                Add(outgoing);
            }

            public static (Port input, Port output) AddJunction(VisualElement row, bool entering, float y)
            {
                var anchor = new VisualElement { pickingMode = PickingMode.Ignore };
                anchor.style.position = Position.Absolute;
                anchor.style.width = anchor.style.height = 16;
                anchor.style.top = y;
                if (entering) anchor.style.left = 60;
                else anchor.style.right = 60;
                row.Add(anchor);
                return AttachPorts(anchor, "");
            }

            private static (Port input, Port output) AttachPorts(VisualElement anchor, string tooltip)
            {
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
                return (Attach(Direction.Input), Attach(Direction.Output));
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
                var (input, output) = AttachPorts(anchor, tooltip);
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

        // A single non-interactive overlay follows the active node without affecting layout.
        private sealed class SelectionGlow : VisualElement
        {
            readonly GraphElement target;
            readonly Color accent;

            internal SelectionGlow(GraphElement target)
            {
                this.target = target;
                accent = target is GroupFrame ? new Color32(213,150,255,255) : new Color32(62,222,244,255);
                pickingMode = PickingMode.Ignore;
                this.StretchToParentSize();
#if UNITY_2022_2_OR_NEWER
                generateVisualContent += Draw;
                schedule.Execute(() =>
                {
                    if (!target.selected) RemoveFromHierarchy();
                    else MarkDirtyRepaint();
                }).Every(33);
#else
                style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = accent;
                style.borderLeftWidth = style.borderRightWidth = style.borderTopWidth = style.borderBottomWidth = 3;
                schedule.Execute(() => { if (!target.selected) RemoveFromHierarchy(); }).Every(100);
#endif
            }

#if UNITY_2022_2_OR_NEWER
            void Draw(MeshGenerationContext context)
            {
                float zoom = Mathf.Max(.25f, Mathf.Abs(worldTransform.m00));
                float inset = 2f / zoom;
                float w = contentRect.width - 2*inset, h = contentRect.height - 2*inset;
                if (!(w > 0 && h > 0)) return;
                float perimeter = 2*(w+h);
                Vector2 Point(float offset)
                {
                    float d = Mathf.Repeat(offset,perimeter);
                    if (d <= w) return new Vector2(inset+d,inset);
                    if (d <= w+h) return new Vector2(inset+w,inset+d-w);
                    if (d <= 2*w+h) return new Vector2(inset+2*w+h-d,inset+h);
                    return new Vector2(inset,inset+perimeter-d);
                }
                var pen = context.painter2D;
                pen.lineCap = LineCap.Round;
                pen.lineJoin = LineJoin.Round;
                void Stroke(float start,float length,float width,Color color)
                {
                    pen.strokeColor = color;
                    pen.lineWidth = width / zoom;
                    pen.BeginPath();
                    pen.MoveTo(Point(start));
                    float end = start + length;
                    void Corner(float pos) { if (pos > start && pos < end) pen.LineTo(Point(pos)); }
                    Corner(w); Corner(w+h); Corner(2*w+h); Corner(perimeter);
                    Corner(perimeter+w); Corner(perimeter+w+h); Corner(perimeter+2*w+h);
                    pen.LineTo(Point(end));
                    pen.Stroke();
                }
                Color tint = accent;
                tint.a = .18f;
                Stroke(0,perimeter,10,tint);
                Stroke(0,perimeter,2,accent);
                float head = (float)(EditorApplication.timeSinceStartup % 3.6 / 3.6)*perimeter;
                float step = Mathf.Min(150/zoom,perimeter*.22f)/16;
                for (int i=0;i<16;i++)
                {
                    float start = Mathf.Repeat(head+(i-16)*step,perimeter);
                    var color = Color.Lerp(accent,Color.white,i/15f);
                    color.a = (i+1)/16f;
                    Stroke(start,step,4,color);
                    Stroke(Mathf.Repeat(start+perimeter*.5f,perimeter),step,4,color);
                }
            }
#endif
        }


        private sealed class DependencyGraph : GraphView
        {
            public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter adapter) => new List<Port>();
        }

        private sealed class RouteView
        {
            public readonly List<Edge> Segments = new List<Edge>();
            public Edge Start, End, StartTrunk, EndTrunk;
            public IEnumerable<Edge> Ordered()
            {
                if (StartTrunk != null) yield return StartTrunk;
                if (Start != null) yield return Start;
                foreach (var edge in Segments) yield return edge;
                if (End != null) yield return End;
                if (EndTrunk != null) yield return EndTrunk;
            }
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
            private readonly Label emptyGraph = new Label("尚未发现模块\n\n在 Project 窗口右键文件夹，选择「创建模组」\n或在左侧「Git 仓库」添加 Git 来源，再点击「刷新 Git」");
#if UNITY_7000_0_OR_NEWER
            private Font moduleFont;
#endif
            private readonly ScrollView details = new ScrollView();
            private readonly ModuleSourcesPanel sources;
            private readonly ToolbarToggle inspect = new ToolbarToggle { text = "模块详情", value = true };
            private SelectionGlow glow;
            private readonly List<(Label label, int size)> titles = new();
            private float titleScale;
            private readonly Label summary = new Label();
            private readonly HashSet<(string module, bool inspector, string section)> expanded = new();
            private readonly Dictionary<string, ModuleNode> cards = new(StringComparer.Ordinal);
            private readonly Dictionary<string, GroupFrame> frames = new(StringComparer.Ordinal);
            private readonly Dictionary<string, Vector2> offsets = new(StringComparer.Ordinal);
            private const string LayoutPath = "Library/ModuleGraphLayout.json";
            private bool layoutDirty;

            [Serializable]
            private sealed class SavedLayout
            {
                public List<string> paths = new();
                public List<Vector2> offsets = new();
            }
            private readonly Dictionary<string, Rect> automaticRects = new(StringComparer.Ordinal);
            private readonly List<RouteView> routes = new List<RouteView>();
            private RouteView traced;
            private RouteView pinned;
            private Dictionary<string, GameModuleManifest> packages;
            private ILookup<string, GameModuleManifest> dependents;
            private ILookup<string, GameModuleManifest> children;
            private Dictionary<string, int> dependencyColumns;
            private readonly IVisualElementScheduledItem layoutRows;
            private ILookup<string, ModuleAsset> assets;
            private readonly Dictionary<string, HashSet<string>> assetErrors = new();
            private readonly VisualElement collectionWarnings = new();

            private void ReportCollectionError(string path, string message)
            {
                var owner = string.IsNullOrEmpty(path) ? null : GameModuleCatalog.FindModule(path);
                if (owner == null)
                {
                    collectionWarnings.Add(new HelpBox(message, HelpBoxMessageType.Error));
                    return;
                }
                if (!assetErrors.TryGetValue(owner.Name, out var errors))
                    assetErrors[owner.Name] = errors = new HashSet<string>();
                errors.Add(message);
            }
            private bool initialViewSet;
            private string selected;
            private GameModuleManifest[] modules = Array.Empty<GameModuleManifest>();

            public ModulePage()
            {
                layoutRows = graph.schedule.Execute(LayoutRows);
                AddToClassList("module-graph-page");
                EnableInClassList("light", !EditorGUIUtility.isProSkin);
                var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(Path.ChangeExtension(GameModuleCatalog.ScriptPath(), ".uss"));
                if (styleSheet != null) styleSheets.Add(styleSheet);
                style.flexGrow = 1;
                var tools = new Toolbar();
                var sourcesToggle = new ToolbarToggle { text = "模块来源", value = true };
                tools.Add(sourcesToggle);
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
                ToolButton("刷新", RefreshCatalog);
                ToolButton("重置布局", () =>
                {
                    File.Delete(LayoutPath);
                    layoutDirty = false;
                    offsets.Clear();
                    LayoutRows();
                    graph.schedule.Execute(() => graph.FrameAll());
                });
                ToolButton("100%", ResetView);
                ToolButton("适配画布", () => graph.FrameAll());
                Add(tools);
                Add(collectionWarnings);
                var workspace = new TwoPaneSplitView(0, 320, TwoPaneSplitViewOrientation.Horizontal);
                workspace.style.flexGrow = 1;
                Add(workspace);
                sources = new ModuleSourcesPanel(SelectModule, QueueProjectRefresh);
                // Unregistered downloads do not trigger Unity's projectChanged event.
                schedule.Execute(CheckInstalledFiles).Every(1000);
                workspace.Add(sources);
                var split = new TwoPaneSplitView(1, DetailWidth, TwoPaneSplitViewOrientation.Horizontal);
                split.style.flexGrow = 1;
                split.style.minWidth = 0;
                workspace.Add(split);
                sourcesToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue) workspace.UnCollapse();
                    else workspace.CollapseChild(0);
                });
                details.AddToClassList("module-details");
                graph.style.flexGrow = 1;
                graph.SetupZoom(.25f, 3f);
                graph.viewTransformChanged += _ => ResizeTitles();
                ResetView();
                graph.AddManipulator(new ContentDragger());
                graph.RegisterCallback<MouseDownEvent>(evt =>
                {
                    if (evt.button != 0 || evt.target is not VisualElement hit) return;
                    if (hit is GraphElement || hit.GetFirstAncestorOfType<GraphElement>() != null) return;
                    graph.ClearSelection();
                    if (glow?.parent != null) glow.RemoveFromHierarchy();
                    glow = null;
                    focusNode = null;
                    pinned = null;
                    Trace(null);
                    selected = null;
                    sources.ClearSelection();
                    details.Clear();
                }, TrickleDown.TrickleDown);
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
                emptyGraph.pickingMode = PickingMode.Ignore;
                emptyGraph.style.display = DisplayStyle.None;
                emptyGraph.style.unityTextAlign = TextAnchor.MiddleCenter;
                emptyGraph.style.whiteSpace = WhiteSpace.Normal;
                emptyGraph.style.fontSize = 15;
                emptyGraph.StretchToParentSize();
                graph.hierarchy.Add(emptyGraph);
                graph.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    if (!initialViewSet) graph.schedule.Execute(SetInitialView);
                });
                split.Add(graph);
                details.style.paddingLeft = details.style.paddingRight = 16;
                details.style.paddingTop = details.style.paddingBottom = 12;
                split.Add(details);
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
                RegisterCallback<AttachToPanelEvent>(_ =>
                {
                    UnityEditor.PackageManager.Events.registeredPackages += PackagesChanged;
                    EditorApplication.projectChanged += QueueProjectRefresh;
                    RefreshProject();
                });
                RegisterCallback<DetachFromPanelEvent>(_ =>
                {
                    UnityEditor.PackageManager.Events.registeredPackages -= PackagesChanged;
                    SaveLayout();
                    EditorApplication.projectChanged -= QueueProjectRefresh;
                    EditorApplication.delayCall -= RefreshProject;
#if UNITY_7000_0_OR_NEWER
                    ReleaseFont();
#endif
                });
            }

            private void PackagesChanged(UnityEditor.PackageManager.PackageRegistrationEventArgs _) => QueueProjectRefresh();

            private DateTime installedRootTime;
            private string[] installedFiles = Array.Empty<string>();

            private void CheckInstalledFiles()
            {
                if (EditorApplication.isUpdating || EditorApplication.isCompiling || sources.Busy) return;
                if (Directory.GetLastWriteTimeUtc(ModuleInstall.Root) != installedRootTime ||
                    installedFiles.Any(path => !File.Exists(path)))
                    RefreshCatalog();
            }

            private void RefreshCatalog()
            {
                GameModuleCatalog.Invalidate();
                Refresh();
                sources.RefreshInstalled();
            }

            private void QueueProjectRefresh()
            {
                EditorApplication.delayCall -= RefreshProject;
                EditorApplication.delayCall += RefreshProject;
            }

#if UNITY_7000_0_OR_NEWER
            private void ReleaseFont()
            {
                style.unityFontDefinition = StyleKeyword.Null;
                if (moduleFont != null) UnityEngine.Object.DestroyImmediate(moduleFont);
                moduleFont = null;
            }

#endif

            private void RefreshProject()
            {
                if (panel == null) return;
                if (EditorApplication.isUpdating || EditorApplication.isCompiling)
                {
                    QueueProjectRefresh();
                    return;
                }
#if UNITY_7000_0_OR_NEWER
                ReleaseFont();
                // Use one CJK face for the page so Chinese glyphs share the primary font atlas.
                string[] families = { "Microsoft YaHei", "微软雅黑", "PingFang SC", "Noto Sans CJK SC", "Source Han Sans SC" };
                var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
                string family = families.FirstOrDefault(installed.Contains);
                if (family != null)
                {
                    moduleFont = Font.CreateDynamicFontFromOSFont(family, 16);
                    if (moduleFont != null)
                        style.unityFontDefinition = FontDefinition.FromFont(moduleFont);
                }
#endif
                RefreshCatalog();
            }

            private void ResizeTitles()
            {
                float scale = Mathf.Max(.25f, graph.viewTransform.scale.x);
                if (Mathf.Approximately(titleScale, scale)) return;
                titleScale = scale;
                foreach (var (label, size) in titles)
                {
                    float pixels = Mathf.Clamp(size * scale, size - 4, size + 5);
                    label.style.fontSize = Mathf.RoundToInt(pixels / scale);
                }
            }

            private void ResetView() => graph.UpdateViewTransform(new Vector3(24, 24, 0), Vector3.one);

            private void LayoutRows()
            {
                if (children == null || cards.Count + frames.Count == 0) return;
                automaticRects.Clear();
                ArrangeChildren(string.Empty, 0);
                ApplyOffsets();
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
                    automaticRects[module.ModulePath] = rect;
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
                        Mathf.Max(frame.HeaderHeight + frame.MinimumBodyHeight, content.yMax - frameTop + (content.height > 0 ? FramePadding : 0)));
                    automaticRects[entry.ModulePath] = rect;
                    Include(rect);
                }
                return minX <= maxX ? Rect.MinMaxRect(minX, top, maxX, bottom) : new Rect(0, top, 0, 0);
            }

            private void SaveLayout()
            {
                if (!layoutDirty) return;
                var saved = new SavedLayout();
                foreach (var pair in offsets)
                {
                    saved.paths.Add(pair.Key);
                    saved.offsets.Add(pair.Value);
                }
                try
                {
                    File.WriteAllText(LayoutPath, JsonUtility.ToJson(saved, true));
                    layoutDirty = false;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    Debug.LogWarning($"无法保存模块布局：{error.Message}");
                }
            }

            private void RestoreLayout()
            {
                if (layoutDirty || !File.Exists(LayoutPath)) return;
                SavedLayout saved;
                try { saved = JsonUtility.FromJson<SavedLayout>(File.ReadAllText(LayoutPath)); }
                catch (Exception error) when (error is ArgumentException || error is IOException || error is UnauthorizedAccessException)
                {
                    Debug.LogWarning($"无法读取模块布局：{error.Message}");
                    return;
                }
                if (saved?.paths == null || saved.offsets == null || saved.paths.Count != saved.offsets.Count) return;
                offsets.Clear();
                for (int i = 0; i < saved.paths.Count; i++)
                {
                    string path = saved.paths[i];
                    if (string.IsNullOrEmpty(path)) continue;
                    if (path == ModuleInstall.Legacy.TrimEnd('/') || path == ModuleInstall.Root.TrimEnd('/'))
                        path = ModuleInstall.Local.TrimEnd('/');
                    else if (path.StartsWith(ModuleInstall.Root,StringComparison.Ordinal) &&
                             !path.StartsWith(ModuleInstall.Local,StringComparison.Ordinal) &&
                             !path.StartsWith(ModuleInstall.Remote,StringComparison.Ordinal) &&
                             !modules.Any(m=>m.ModulePath==path))
                    {
                        string suffix=path.Substring(path.StartsWith(ModuleInstall.Legacy,StringComparison.Ordinal)
                            ? ModuleInstall.Legacy.Length : ModuleInstall.Root.Length);
                        var candidates=modules.Where(m=>m.ModulePath.StartsWith(ModuleInstall.Root,StringComparison.Ordinal) &&
                            m.ModulePath.EndsWith("/"+suffix,StringComparison.Ordinal)).Take(2).ToArray();
                        if (candidates.Length==1) path=candidates[0].ModulePath;
                    }
                    // Layouts made before project-wide discovery used root-relative keys.
                    if (!path.StartsWith("Assets/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal))
                    {
                        var matches = modules.Where(m => m.ModulePath.EndsWith("/" + path, StringComparison.Ordinal)).Take(2).ToArray();
                        if (matches.Length != 1) continue;
                        path = matches[0].ModulePath;
                    }
                    offsets[path] = saved.offsets[i];
                }
            }

            private void EnableDrag(VisualElement handle, GraphElement element, string path)
            {
                Vector2 start = default, original = default;
                handle.RegisterCallback<MouseDownEvent>(evt =>
                {
                    if (evt.button != 0 || evt.altKey) return;
                    start = graph.contentViewContainer.WorldToLocal(evt.mousePosition);
                    offsets.TryGetValue(path, out original);
                    graph.ClearSelection();
                    graph.AddToSelection(element);
                    handle.CaptureMouse();
                    evt.StopPropagation();
                });
                handle.RegisterCallback<MouseMoveEvent>(evt =>
                {
                    if (!handle.HasMouseCapture()) return;
                    Vector2 current = graph.contentViewContainer.WorldToLocal(evt.mousePosition);
                    offsets[path] = original + current - start;
                    layoutDirty = true;
                    ApplyOffsets();
                    evt.StopPropagation();
                });
                handle.RegisterCallback<MouseCaptureOutEvent>(_ => SaveLayout());
                handle.RegisterCallback<MouseUpEvent>(evt =>
                {
                    if (evt.button != 0 || !handle.HasMouseCapture()) return;
                    handle.ReleaseMouse();
                    SaveLayout();
                    evt.StopPropagation();
                });
            }

            // Apply manual displacements after layout so moving one group never shifts its siblings.
            private void ApplyOffsets()
            {
                foreach (var root in children[string.Empty])
                    PlaceBranch(root, Vector2.zero);
            }

            private Rect PlaceBranch(GameModuleManifest module, Vector2 parentOffset)
            {
                string path = module.ModulePath;
                offsets.TryGetValue(path, out var localOffset);
                Vector2 offset = parentOffset + localOffset;
                Rect rect = automaticRects[path];
                rect.position += offset;
                if (!module.IsGroup)
                {
                    var card = cards[path];
                    card.style.left = rect.x;
                    card.style.top = rect.y;
                    return rect;
                }

                var frame = frames[path];
                Rect? bounds = null;
                foreach (var child in children[path])
                {
                    Rect childRect = PlaceBranch(child, offset);
                    bounds = bounds.HasValue ? Rect.MinMaxRect(
                        Mathf.Min(bounds.Value.xMin, childRect.xMin), Mathf.Min(bounds.Value.yMin, childRect.yMin),
                        Mathf.Max(bounds.Value.xMax, childRect.xMax), Mathf.Max(bounds.Value.yMax, childRect.yMax)) : childRect;
                }
                if (bounds.HasValue)
                {
                    Rect content = bounds.Value;
                    rect = frame.FitContent(content, FramePadding);
                }
                frame.SetPosition(rect);
                return rect;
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
                installedRootTime = Directory.GetLastWriteTimeUtc(ModuleInstall.Root);
                installedFiles = Array.Empty<string>();
                modules = Array.Empty<GameModuleManifest>();
                graph.ClearSelection();
                children = null;
                focusNode = null;
                StopFlow();
                traced = null;
                pinned = null;
                routes.Clear();
                foreach (var edge in graph.edges.ToList()) graph.RemoveElement(edge);
                foreach (var node in graph.nodes.ToList()) graph.RemoveElement(node);
                foreach (var frame in frames.Values) graph.RemoveElement(frame);
                cards.Clear();
                frames.Clear();
                sources.ClearSelection();
                titles.Clear();
                titleScale = 0;
                details.Clear();
                try
                {
                    SaveLayout();
                    emptyGraph.style.display = DisplayStyle.None;
                    modules = GameModuleCatalog.Discover();
                    installedFiles = modules.Where(m => m.ManifestPath.StartsWith(ModuleInstall.Root, StringComparison.Ordinal))
                        .Select(m => ModulePaths.Physical(m.ManifestPath)).ToArray();
                    emptyGraph.style.display = modules.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    RestoreLayout();
                    assetErrors.Clear();
                    collectionWarnings.Clear();
                    try { assets = ModuleResourceProvider.Current?.DiscoverAssets(ReportCollectionError).OrderBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToLookup(a => a.Module); }
                    catch (Exception e) { ReportCollectionError(null, e.Message); assets = null; }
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
                        titles.Add((frame.Header.Q<Label>(className: "module-group-title"),20));
                        EnableDrag(frame.Header, frame, group.ModulePath);
                        graph.AddElement(frame);
                    }
                    foreach (var module in packages.Values)
                    {
                        var node = new ModuleNode(() => Show(module)) { title = module.DisplayName, userData = module.ModulePath, tooltip = module.Description };
                        node.AddToClassList("module-card");
                        GraphViewStyle.StyleNode(node, dependents.Contains(module.Name));
                        node.titleContainer.style.backgroundColor = StyleKeyword.Null;
                        node.capabilities = Capabilities.Selectable;
                        var titleLabel = node.titleContainer.Q<Label>();
                        titleLabel?.AddToClassList("module-card-title");
                        if (titleLabel != null) titles.Add((titleLabel,17));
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
                        node.extensionContainer.Add(StyledLabel(module.Name, "module-id"));
                        AddResources(node.extensionContainer, module, false);
                        node.RefreshExpandedState(); node.RefreshPorts();
                        node.SetPosition(new Rect(0, 0, NodeWidth, 0));
                        node.style.width = NodeWidth;
                        cards.Add(module.ModulePath, node);
                        EnableDrag(node.titleContainer, node, module.ModulePath);
                        node.RegisterCallback<GeometryChangedEvent>(evt =>
                        {
                            if (!Mathf.Approximately(evt.oldRect.height, evt.newRect.height)) layoutRows.ExecuteLater(0);
                        });
                        graph.AddElement(node);
                    }
                    ResizeTitles();
                    var ends = new List<RouteEnd>();
                    foreach (var route in ModuleDependencyRoute.Build(modules)) DrawRoute(route, ends);
                    DrawEnds(ends);
                    summary.text = $"{modules.Length - packages.Count} 个模块组   ·   {packages.Count} 个模块包   ·   {packages.Values.Sum(m => m.Dependencies.Length)} 条依赖";
                    var current = modules.FirstOrDefault(m => m.ModulePath == selected);
                    if (current != null) graph.AddToSelection(ElementFor(current));
                    else if (modules.Length == 0)
                    {
                        selected = null;
                        details.Add(StyledLabel("尚未发现模块清单", "detail-heading"));
                    }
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

            private sealed class RouteEnd
            {
                public RouteView View;
                public VisualElement Row;
                public Port Module, Boundary;
                public bool Entering;
            }

            private void DrawEnds(List<RouteEnd> ends)
            {
                // Keep each fan contiguous even when incoming routes arrived in provider order.
                foreach (var side in ends.GroupBy(end => end.Row.parent))
                {
                    foreach (var bundle in side.GroupBy(end => end.Module))
                    {
                        var branches = bundle.ToArray();
                        var first = branches[0];
                        bool entering = first.Entering;
                        if (branches.Length == 1)
                        {
                            ConnectEnd(first, first.Module);
                            continue;
                        }
                        foreach (var branch in branches)
                        {
                            branch.Row.BringToFront();
                            branch.Row.AddToClassList(entering ? "fan-in" : "fan-out");
                        }
                        var junction = GroupFrame.AddJunction(first.Row, entering, branches.Length * GroupFrame.RowHeight * .5f - 8);
                        var trunk = entering ? junction.output.ConnectTo(first.Module) : first.Module.ConnectTo(junction.input);
                        graph.AddElement(trunk);
                        trunk.tooltip = string.Join("\n", branches.Select(branch => branch.Row.tooltip.Split('\n')[0]));
                        var views = branches.Select(branch => branch.View).ToArray();
                        trunk.RegisterCallback<MouseEnterEvent>(_ => { if (CanPreviewRoute) Trace(null, views); });
                        trunk.RegisterCallback<MouseLeaveEvent>(_ => { if (CanPreviewRoute) Trace(null); });
                        trunk.RegisterCallback<MouseDownEvent>(evt =>
                        {
                            if (evt.button != 0) return;
                            evt.StopImmediatePropagation();
                            var menu = new GenericMenu();
                            foreach (var branch in branches)
                            {
                                var candidate = branch.View;
                                var label = branch.Row.tooltip.Split('\n')[0];
                                menu.AddItem(new GUIContent(label), pinned == candidate, () => Pin(candidate));
                            }
                            menu.ShowAsContext();
                        }, TrickleDown.TrickleDown);
                        foreach (var branch in branches)
                        {
                            if (entering) branch.View.EndTrunk = trunk;
                            else branch.View.StartTrunk = trunk;
                            ConnectEnd(branch, entering ? junction.input : junction.output);
                        }
                    }
                }
            }

            private void ConnectEnd(RouteEnd end, Port inner)
            {
                var edge = end.Entering ? end.Boundary.ConnectTo(inner) : inner.ConnectTo(end.Boundary);
                edge.tooltip = end.Row.tooltip.Split('\n')[0];
                if (end.Entering) end.View.End = edge;
                else end.View.Start = edge;
                graph.AddElement(edge);
                Track(edge, end.View);
            }

            private void DrawRoute(ModuleDependencyRoute route, List<RouteEnd> ends)
            {
                var view = new RouteView(cards[route.Provider.ModulePath], cards[route.Consumer.ModulePath]);
                routes.Add(view);
                string label = route.Provider.Name + " → " + route.Consumer.Name;
                string tooltip = route.Consumer.ModulePath + " 依赖 " + route.Provider.ModulePath;
                var from = view.Provider.Output;
                for (int i = 0; i < route.Crossings.Length; i++)
                {
                    var crossing = route.Crossings[i];
                    var row = new VisualElement { userData = crossing.Entering ? view.Consumer : view.Provider };
                    var passage = frames[crossing.Group.ModulePath].AddPassage(crossing.Entering, label,
                        tooltip + "\n单击固定整条连线，再次单击或按 Esc 取消", row);
                    view.Rows.Add(row);
                    Track(row, view);
                    if (i == 0 && !crossing.Entering)
                        ends.Add(new RouteEnd { View = view, Row = row, Module = from, Boundary = passage.input });
                    else
                        Connect(passage.input);
                    from = passage.output;
                    if (i == route.Crossings.Length - 1 && crossing.Entering)
                    {
                        ends.Add(new RouteEnd { View = view, Row = row, Module = view.Consumer.Input, Boundary = from, Entering = true });
                        return;
                    }
                }
                Connect(view.Consumer.Input);

                void Connect(Port to)
                {
                    var edge = from.ConnectTo(to);
                    edge.tooltip = tooltip;
                    view.Segments.Add(edge);
                    graph.AddElement(edge);
                    Track(edge, view);
                }
            }

            private void Pin(RouteView view)
            {
                if (!routes.Contains(view)) return;
                graph.ClearSelection();
                pinned = pinned == view ? null : view;
                Trace(pinned);
                graph.Focus();
            }

            bool CanPreviewRoute => pinned == null && focusNode?.selected != true;

            private void Track(VisualElement element, RouteView view)
            {
                element.RegisterCallback<MouseDownEvent>(evt =>
                {
                    if (evt.button != 0) return;
                    evt.StopImmediatePropagation();
                    Pin(view);
                }, TrickleDown.TrickleDown);
                element.RegisterCallback<MouseEnterEvent>(_ => { if (CanPreviewRoute) Trace(view); });
                element.RegisterCallback<MouseLeaveEvent>(_ => { if (CanPreviewRoute && traced == view) Trace(null); });
            }

            // GraphView keeps its rounded polyline private. Fall back to the public control points.
            static readonly System.Reflection.FieldInfo renderPoints = typeof(EdgeControl).GetField(
                "m_RenderPoints", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            sealed class Trail : VisualElement
            {
                readonly List<Vertex> vertices = new();
                readonly Color accent;
                public Trail(bool incoming)
                {
                    accent = incoming ? new Color32(39,236,190,255) : new Color32(255,165,66,255);
                    pickingMode = PickingMode.Ignore;
                    this.StretchToParentSize();
                    generateVisualContent += Draw;
                }

                public void Begin() { vertices.Clear(); MarkDirtyRepaint(); }

                public void Segment(Vector2 a, Vector2 b, float phase, float zoom, bool incoming)
                {
                    var delta=b-a;
                    float length=delta.magnitude;
                    var normal=new Vector2(-delta.y,delta.x)/length/zoom;
                    int count=Mathf.Clamp(Mathf.CeilToInt(length*zoom/3),1,1024);
                    for (int i=0;i<count && vertices.Count<65520;i++)
                    {
                        float start=i/(float)count, end=(i+1)/(float)count;
                        float d=Mathf.Repeat((phase-length*start)*zoom*(incoming ? -1 : 1),180);
                        if (d>48) continue;
                        float t=1-d/48;
                        var tint=Color.Lerp(accent,Color.white,t*t);
                        tint.a=t*t;
                        var p=a+delta*start;
                        var q=a+delta*end;
                        Quad(p,q,normal*(3+5*t),new Color(accent.r,accent.g,accent.b,.22f*t*t));
                        Quad(p,q,normal*(.7f+2.1f*t),tint);
                    }
                }

                void Quad(Vector2 p,Vector2 q,Vector2 n,Color32 color)
                {
                    void AddPoint(Vector2 v) => vertices.Add(new Vertex { position=new Vector3(v.x,v.y,Vertex.nearZ), tint=color });
                    AddPoint(p-n); AddPoint(q-n); AddPoint(q+n); AddPoint(p+n);
                }

                void Draw(MeshGenerationContext context)
                {
                    if (vertices.Count==0) return;
                    var mesh=context.Allocate(vertices.Count,vertices.Count/4*6);
                    foreach (var v in vertices) mesh.SetNextVertex(v);
                    for (int i=0;i<vertices.Count;i+=4)
                    {
                        mesh.SetNextIndex((ushort)i); mesh.SetNextIndex((ushort)(i+1)); mesh.SetNextIndex((ushort)(i+2));
                        mesh.SetNextIndex((ushort)i); mesh.SetNextIndex((ushort)(i+2)); mesh.SetNextIndex((ushort)(i+3));
                    }
                }
            }
            readonly Dictionary<Edge,Trail> pulses = new();
            readonly List<(Edge[] edges,bool incoming)> paths = new();
            readonly HashSet<Edge> painted = new();
            IVisualElementScheduledItem animation;
            ModuleNode focusNode;
            readonly List<RelationFrame> relationFrames = new();

            void StopFlow()
            {
                animation?.Pause();
                foreach (var frame in relationFrames) frame.RemoveFromHierarchy();
                relationFrames.Clear();
                foreach (var trail in pulses.Values) trail.RemoveFromHierarchy();
                pulses.Clear();
                paths.Clear();
            }

            void Animate()
            {
                if (focusNode == null || !focusNode.selected)
                {
                    focusNode = null;
                    Trace(null);
                    return;
                }
                painted.Clear();
                float zoom = Mathf.Max(.05f,graph.viewTransform.scale.x);
                foreach (var frame in relationFrames) frame.SetZoom(zoom);
                float spacing = 180f / zoom;
                float phase = (float)(EditorApplication.timeSinceStartup % 1.6 / 1.6) * spacing;
                foreach (var path in paths)
                {
                    // Measure outwards from the selection so shared trunks have the same phase.
                    float distance = path.incoming ? spacing-phase : phase;
                    foreach (var edge in path.edges)
                    {
                        var control = edge.edgeControl;
                        var points = renderPoints?.GetValue(control) as IList<Vector2>;
                        if (points == null || points.Count < 2) points = control.controlPoints;
                        if (points == null || points.Count < 2) continue;
                        bool draw = painted.Add(edge);
                        var trail = pulses[edge];
                        if (draw) trail.Begin();
                        var origin = (path.incoming ? edge.input : edge.output).worldBound.center;
                        bool reverse = (control.LocalToWorld(points[0])-origin).sqrMagnitude >
                            (control.LocalToWorld(points[points.Count-1])-origin).sqrMagnitude;
                        int step = reverse ? -1 : 1;
                        for (int i=reverse ? points.Count-1 : 0; i+step>=0 && i+step<points.Count; i+=step)
                        {
                            var a=points[i];
                            var b=points[i+step];
                            float length=Vector2.Distance(a,b);
                            if (!(length>0) || float.IsInfinity(length)) continue;
                            if (draw) trail.Segment(a,b,distance,zoom,path.incoming);
                            distance=Mathf.Repeat(distance-length,spacing);
                        }
                    }
                }
            }

            void Trace(RouteView route, RouteView[] bundle = null)
            {
                StopFlow();
                traced = route;
                bool clear = route == null && bundle == null;
                bool selectedFlow = clear && focusNode != null && focusNode.selected;
                foreach (var node in cards.Values)
                {
                    node.style.opacity = selectedFlow && node!=focusNode ? .38f : 1f;
                }
                foreach (var view in routes)
                {
                    view.Provider.RemoveFromClassList("route-endpoint");
                    view.Consumer.RemoveFromClassList("route-endpoint");
                    foreach (var edge in view.Ordered())
                    {
                        edge.style.opacity = clear && !selectedFlow ? 1f : .13f;
                        edge.RemoveFromClassList("flow-in");
                        edge.RemoveFromClassList("flow-out");
                        edge.RemoveFromClassList("route-active");
                    }
                    foreach (var row in view.Rows) row.RemoveFromClassList("route-traced");
                }
                if (selectedFlow)
                {
                    foreach (var view in routes)
                    {
                        bool incoming = view.Consumer == focusNode;
                        if (!incoming && view.Provider != focusNode) continue;
                        string css = incoming ? "flow-in" : "flow-out";
                        var related = incoming ? view.Provider : view.Consumer;
                        related.style.opacity=1;
                        if (related!=focusNode)
                        {
                            var frame=new RelationFrame(incoming);
                            frame.SetZoom(graph.viewTransform.scale.x);
                            related.hierarchy.Add(frame);
                            relationFrames.Add(frame);
                        }
                        var edges = view.Ordered().ToArray();
                        if (incoming) Array.Reverse(edges);
                        paths.Add((edges,incoming));
                        foreach (var edge in edges)
                        {
                            edge.style.opacity=1;
                            edge.AddToClassList(css);
                            if (pulses.ContainsKey(edge)) continue;
                            var trail=new Trail(incoming);
                            edge.edgeControl.Add(trail);
                            pulses.Add(edge,trail);
                        }
                    }
                    if (animation==null) animation=schedule.Execute(Animate).Every(33);
                    else animation.Resume();
                    return;
                }
                if (clear) return;
                foreach (var view in bundle ?? new[] { route })
                {
                    view.Provider.AddToClassList("route-endpoint");
                    view.Consumer.AddToClassList("route-endpoint");
                    foreach (var edge in view.Ordered())
                    {
                        edge.style.opacity = 1f;
                        edge.AddToClassList("route-active");
                    }
                    foreach (var row in view.Rows) row.AddToClassList("route-traced");
                }
            }

            sealed class RelationFrame : VisualElement
            {
                readonly bool incoming;
                readonly Color accent;
                float zoom;

                internal RelationFrame(bool incoming)
                {
                    this.incoming=incoming;
                    accent=incoming ? new Color32(56,230,188,255) : new Color32(255,173,84,255);
                    pickingMode=PickingMode.Ignore;
                    style.position=Position.Absolute;
                    generateVisualContent+=Draw;
                }

                internal void SetZoom(float value)
                {
                    value=Mathf.Max(.05f,value);
                    if (Mathf.Approximately(zoom,value)) return;
                    zoom=value;
                    float pad=Mathf.Min(9f,7f/zoom);
                    style.left=style.right=style.top=style.bottom=-pad;
                    MarkDirtyRepaint();
                }

                void Draw(MeshGenerationContext context)
                {
                    float w=contentRect.width*zoom, h=contentRect.height*zoom;
                    if (!(w>6 && h>6)) return;
                    float inset=Mathf.Min(3,Mathf.Min(w,h)*.13f);
                    float corner=Mathf.Min(16,Mathf.Min(w,h)*.27f);
                    int Steps(float length) => incoming ? 1 :
                        Mathf.Clamp(Mathf.RoundToInt((length-2*(inset+corner))/13),1,128);
                    int lines=12+2*(Steps(w)+Steps(h));
                    var mesh=context.Allocate(lines*4,lines*6);
                    ushort index=0;
                    void Line(Vector2 a,Vector2 b,float width,Color color)
                    {
                        var delta=b-a;
                        var n=new Vector2(-delta.y,delta.x).normalized*(width*.5f);
                        void Point(Vector2 p) => mesh.SetNextVertex(new Vertex
                            { position=new Vector3(p.x/zoom,p.y/zoom,Vertex.nearZ), tint=color });
                        Point(a-n); Point(b-n); Point(b+n); Point(a+n);
                        mesh.SetNextIndex(index); mesh.SetNextIndex((ushort)(index+1)); mesh.SetNextIndex((ushort)(index+2));
                        mesh.SetNextIndex(index); mesh.SetNextIndex((ushort)(index+2)); mesh.SetNextIndex((ushort)(index+3));
                        index+=4;
                    }
                    void Side(Vector2 a,Vector2 b)
                    {
                        var axis=(b-a).normalized;
                        var start=a+axis*corner;
                        var end=b-axis*corner;
                        Line(a,b,6,new Color(accent.r,accent.g,accent.b,.16f));
                        Line(a-axis*1.5f,start,3,accent);
                        Line(end,b+axis*1.5f,3,accent);
                        if (incoming) Line(start,end,1.6f,accent);
                        else
                        {
                            int steps=Steps(a.y==b.y ? w : h);
                            for (int i=0;i<steps;i++)
                                Line(Vector2.Lerp(start,end,(i+.2f)/steps),Vector2.Lerp(start,end,(i+.8f)/steps),1.8f,accent);
                        }
                    }
                    var tl=new Vector2(inset,inset);
                    var tr=new Vector2(w-inset,inset);
                    var br=new Vector2(w-inset,h-inset);
                    var bl=new Vector2(inset,h-inset);
                    Side(tl,tr); Side(tr,br); Side(br,bl); Side(bl,tl);
                }
            }

            private Foldout Section(GameModuleManifest module, bool inspector, string key, string title, Action<VisualElement> populate)
            {
                var state = (module.ModulePath, inspector, key);
                var fold = new Foldout { text = title };
                fold.AddToClassList("resource-fold");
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
                if (assetErrors.TryGetValue(module.Name, out var errors))
                    foreach (var error in errors) parent.Add(new HelpBox(error, HelpBoxMessageType.Error));
                foreach (var folder in ModuleFolders.Packages)
                {
                    string bucket = folder.FolderName();
                    string package = folder.ToString();
                    var collected = files.Where(a => string.Equals(a.Package, package, StringComparison.OrdinalIgnoreCase)).ToArray();
                    var region = new VisualElement();
                    var menu = CreateSuffixMenu(module, region, bucket);
                    var extensions = module.Extensions(bucket);
                    if (!menu.enabledSelf && extensions.Length == 0 && collected.Length == 0 && module.SelectedFolders(bucket).Length == 0 &&
                        !module.ResourceFolders.Any(path => Path.GetFileName(path) == bucket)) continue;

                    AddResourceRegion(parent, region, package, collected, module, inspector, menu, extensions);
                }

                foreach (var folder in module.Folders.Where(f => f.label == ModuleFolder.Resources.RelativePath()))
                {
                    var builtIn = AssetDatabase.FindAssets("", new[] { folder.path })
                        .Select(AssetDatabase.GUIDToAssetPath)
                        .Where(path => !AssetDatabase.IsValidFolder(path) && path.StartsWith(folder.path + "/", StringComparison.Ordinal))
                        .Distinct().OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                        .Select(path => new ModuleAsset(module.Name, path, nameof(ModuleFolder.Resources),
                            Path.ChangeExtension(path.Substring(folder.path.Length + 1), null))).ToArray();
                    AddResourceRegion(parent, new VisualElement(), nameof(ModuleFolder.Resources), builtIn, module, inspector);
                }
            }

            private void AddResourceRegion(VisualElement parent, VisualElement region, string package,
                ModuleAsset[] files, GameModuleManifest module, bool inspector, ToolbarMenu menu = null, string[] extensions = null)
            {
                region.AddToClassList("resource-package");
                GraphViewStyle.ApplyRegionBorder(region, width: 2);
                parent.Add(region);
                var header = new VisualElement();
                header.AddToClassList("suffix-heading");
                header.Add(StyledLabel(package, "suffix-caption"));
                region.Add(header);
                if (menu != null)
                {
                    header.Add(menu);
                    AddFolderMenu(module, region, package.ToLowerInvariant());
                    var chips = new VisualElement();
                    chips.AddToClassList("module-chips");
                    foreach (string ext in extensions) Chip(chips, ext);
                    if (extensions.Length == 0 && menu.enabledSelf)
                        chips.Add(StyledLabel("尚未选择后缀", "muted"));
                    if (chips.childCount > 0) region.Add(chips);
                    if (assets == null && collectionWarnings.childCount > 0) return;
                    if (assets == null)
                    {
                        region.Add(StyledLabel("项目未配置资源收集器", "muted"));
                        return;
                    }
                }
                region.Add(Section(module, inspector, ModuleFolders.Assets + "/" + package, $"引用资源（{files.Length}）", content =>
                {
                    if (files.Length == 0) content.Add(StyledLabel("暂无资源", "muted"));
                    foreach (var group in files.GroupBy(a => Path.GetExtension(a.Path).ToLowerInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal))
                    {
                        var typeRegion = new VisualElement();
                        typeRegion.AddToClassList("asset-type-region");
                        GraphViewStyle.ApplyRegionBorder(typeRegion);
                        content.Add(typeRegion);
                        typeRegion.Add(StyledLabel($"{group.Key}   ·   {group.Count()}", "asset-group"));
                        foreach (var asset in group)
                        {
                            var entry = Section(module, inspector, asset.Package + "/" + asset.Path,
                                Path.GetFileName(asset.Path), body => ShowAsset(body, asset));
                            entry.tooltip = asset.Path + "\n" + asset.Package + " · " + asset.Address;
                            entry.AddToClassList("asset-entry");
                            typeRegion.Add(entry);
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

            private void SelectModule(GameModuleManifest entry)
            {
                if (entry == null)
                {
                    var current = modules.FirstOrDefault(m => m.ModulePath == selected);
                    if (current != null && children != null && pinned == null && ElementFor(current).selected) Show(current);
                    else if (children != null && current == null) details.Clear();
                    return;
                }
                inspect.value = true;
                var local = children == null ? null : modules.FirstOrDefault(m => m.IsGroup == entry.IsGroup &&
                    (entry.IsGroup ? m.ManifestPath == entry.ManifestPath || entry.ManifestPath?.EndsWith("/" + m.ManifestPath, StringComparison.Ordinal) == true : m.Name == entry.Name));
                graph.ClearSelection();
                if (local == null)
                {
                    Show(entry, false);
                    return;
                }
                var target = ElementFor(local);
                graph.AddToSelection(target);
                var scale = graph.contentViewContainer.resolvedStyle.scale.value;

                var bounds = target.GetPosition();
                var viewport = graph.layout.size;
                if (local.IsGroup && bounds.width > 0 && bounds.height > 0 && viewport.x > 48 && viewport.y > 48)
                {
                    float fit = Mathf.Min((viewport.x - 48) / bounds.width, (viewport.y - 48) / bounds.height);
                    scale.x = scale.y = Mathf.Clamp(fit, graph.minScale, scale.x);
                }
                graph.UpdateViewTransform(viewport / 2 - bounds.center * scale.x, scale);
            }

            private void Show(GameModuleManifest module, bool local = true)
            {
                if (glow?.parent != null) glow.RemoveFromHierarchy();
                glow = null;
                focusNode = local ? ElementFor(module) as ModuleNode : null;
                if (!local) Trace(null);
                if (local)
                {
                    pinned = null;
                    Trace(null);
                    var target = ElementFor(module);
                    glow = new SelectionGlow(target);
                    target.hierarchy.Add(glow);
                }
                var actions = sources.SelectRow(module);
                bool changed = selected != module.ModulePath;
                selected = local ? module.ModulePath : null;
                details.Clear();
                if (changed || !local) details.scrollOffset = Vector2.zero;
                details.Add(StyledLabel(module.DisplayName, "detail-title"));
                var identity=new VisualElement();
                identity.AddToClassList("module-identity");
                identity.Add(StyledLabel(module.Name + (module.IsGroup ? "   ·   模块组" :
                    "   ·   " + sources.DisplayVersion(module)), "detail-id"));
                sources.AppendInstallState(identity,module);
                details.Add(identity);
                if (local)
                {
                    var locate = new Button(() => Ping(module.DirectoryPath))
                        { text = "定位根目录", tooltip = module.DirectoryPath };
                    locate.AddToClassList("manifest-button");
                    details.Add(locate);
                }
                if (actions != null) details.Add(actions);
                if (local && !module.IsGroup && !module.IsReadOnly &&
                    (module.ManifestPath.StartsWith(ModuleInstall.Local,StringComparison.Ordinal) || ModulePaths.IsProject(module.ManifestPath)))
                    ModulePublisher.AddControls(details,module);
                if (local && module.IsReadOnly) details.Add(StyledLabel("只读包 · 可查看资源和依赖", "detail-id"));
                details.Add(StyledLabel(module.Description, "detail-text"));
                if (module.Features.Length > 0)
                {
                    details.Add(StyledLabel("功能", "detail-heading"));
                    foreach (string feature in module.Features) details.Add(StyledLabel("•  " + feature, "detail-text"));
                }
                if (local && !string.IsNullOrEmpty(module.GroupPath))
                    Relations("所属组", new[] { frames[module.GroupPath].Entry });
                if (module.IsGroup)
                {
                    var members = local ? children[module.ModulePath] : sources.Members(module);
                    if (members.Any(m => m.IsGroup)) Relations("子组", members.Where(m => m.IsGroup));
                    Relations("模块包", members.Where(m => !m.IsGroup));
                    return;
                }
                if (local)
                {
                    Relations("依赖", module.Dependencies.Select(name => packages[name]));
                    Relations("被依赖", dependents[module.Name]);
                    details.Add(StyledLabel("模块资源", "detail-heading"));
                    AddResources(details, module, true);
                }
                else
                {
                    ModuleSourcesPanel.Relations(details,"依赖",module.Dependencies);
                    ModuleSourcesPanel.Relations(details,"被依赖",sources.Users(module.Name));
                    if (module.Collect.Count>0) details.Add(StyledLabel("资源收集","detail-heading"));
                    foreach (var pair in module.Collect)
                        details.Add(StyledLabel(pair.Key+"   "+string.Join("  ",pair.Value),"detail-text"));
                }
            }

            private void AddFolderMenu(GameModuleManifest module, VisualElement region, string bucket)
            {
                var selected = module.SelectedFolders(bucket);
                var choices = new SortedSet<string>(selected, StringComparer.Ordinal);
                foreach (string root in module.ResourceFolders.Where(path => Path.GetFileName(path) == bucket))
                {
                    string physical = ModulePaths.Physical(root);
                    foreach (string dir in Directory.EnumerateDirectories(physical, "*", SearchOption.AllDirectories))
                    {
                        string relative = Path.GetRelativePath(physical, dir).Replace('\\', '/');
                        if (GameModuleCatalog.FindResourceOwner(root + "/" + relative + "/")?.ModulePath == module.ModulePath)
                            choices.Add(relative);
                    }
                }
                var row = new VisualElement();
                row.AddToClassList("suffix-heading");
                row.Add(StyledLabel("收集目录", "suffix-caption"));
                var menu = new ToolbarMenu { text = selected.Length == 0 ? "全部目录" : $"已选 {selected.Length} 个目录",
                    tooltip = "相对目录，包含所有子目录。清空选择后收集全部目录。" };
                menu.AddToClassList("suffix-menu");
                void Change(string folder, bool include)
                {
                    try { GameModuleCatalog.SetFolder(module.ManifestPath, bucket, folder, include); Refresh(); }
                    catch (Exception e) { region.Add(new HelpBox(e.Message, HelpBoxMessageType.Error)); }
                }
                menu.menu.AppendAction("全部目录", _ => Change(null, false),
                    selected.Length == 0 ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
                foreach (string folder in choices)
                {
                    bool chosen = selected.Contains(folder);
                    menu.menu.AppendAction(folder.Replace("/", " › "), _ => Change(folder, !chosen),
                        chosen ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
                }
                menu.SetEnabled(!module.IsReadOnly && choices.Count > 0);
                row.Add(menu);
                region.Add(row);
                foreach (string folder in selected) region.Add(StyledLabel(folder, "detail-text"));
            }

            private ToolbarMenu CreateSuffixMenu(GameModuleManifest module, VisualElement parent, string bucket)
            {
                var suffixes = new ToolbarMenu { text = "选择引用资源", tooltip = $"选择 {ModuleFolders.Assets}/{bucket} 的收集后缀" };
                var present = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string folder in module.ResourceFolders.Where(path => Path.GetFileName(path) == bucket))
                    foreach (var file in Directory.EnumerateFiles(ModulePaths.Physical(folder), "*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        if (ext.Length > 1 && ext != ".meta" && !present.Contains(ext) &&
                            module.IncludesFolder(bucket, ModulePaths.Virtual(file)) &&
                            GameModuleCatalog.FindResourceOwner(ModulePaths.Virtual(file))?.ModulePath == module.ModulePath)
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
                    suffixes.tooltip = $"{ModuleFolders.Assets}/{bucket} 中暂无可选后缀";
                    suffixes.SetEnabled(false);
                }
                if (module.IsReadOnly)
                {
                    suffixes.text = "只读包";
                    suffixes.tooltip = module.ManifestPath;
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
                    var button = new Button(() => SelectModule(entry))
                        { text = entry.Name, tooltip = entry.DisplayName+"  ·  "+entry.DirectoryPath };
                    button.AddToClassList("relation-button");
                    row.Add(button);
                }
                if (!any) row.Add(StyledLabel("无", "muted"));
                details.Add(row);
            }
        }
    }
}
