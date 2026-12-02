using Core;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Unity.Mathematics;
using Toolbar = UnityEditor.UIElements.Toolbar;
using ToolbarButton = UnityEditor.UIElements.ToolbarButton;
using UnityTrace;

namespace Shit.Editor
{
    /*
    详细计划（伪代码）:
    1. 目标：当字段值为 System.Collections.IEnumerable（且不是 string）时，不再只显示数量，而是展开展示每个元素。
    2. 修改点：
       - 将 `CreateValueElement(object value, Type valueType)` 方法扩展为 `CreateValueElement(object value, Type valueType, int depth = 0)`，增加深度限制参数以避免无限递归。
       - 在可枚举类型分支中：
         a. 将枚举转换为 List<object>（安全捕获异常），获得元素数量。
         b. 使用一个 `Foldout` 作为可展开容器，标题显示类型与数量。
         c. 使用 `ScrollView` 或竖直容器承载每个元素的展示行（索引标签 + 递归调用 `CreateValueElement` 用于元素本身）。
         d. 对递归深度设定最大值（如 4），超过则显示深度限制提示。
         e. 对元素数量设置上限（如 200）避免 UI 崩溃，超出显示省略提示。
       - 更新对 `CreateValueElement` 的所有调用处，传入初始深度 0。
    3. 兼容性与表现：
       - 保持原有其它类型的展示逻辑（ObjectField、Toggle、IntegerField 等）。
       - 对可能抛异常的枚举操作使用 try/catch，保证编辑器稳定。
       - 为元素展示行设置合适的样式，使其在节点中垂直排列，并可滚动查看较多元素。
    4. 实施：
       - 修改方法签名并替换方法体。
       - 更新 `MakeNode` 中对字段/属性创建值元素的调用，传入 depth 参数。
    */

    public class WorldGraphWindow : EditorWindow
    {
        private WorldGraphView _graphView;
        private List<object> _rootAsset;
        private Label _summary;
        private Button _frame;

        [MenuItem("Shit/World Graph")]
        public static void OpenWindow()
        {
            var wnd = GetWindow<WorldGraphWindow>();
            wnd.titleContent = new GUIContent("World Graph");
            wnd.minSize = new Vector2(760, 360);
            wnd.Show();
        }

        private void OnEnable()
        {
            WorldGraphAccessTrace.Subscribe();
            ConstructUI();
            LoadWorldRootAndBuild();
            SObject.objChange -= reload;
            SObject.objChange += reload;
            Game.onClose -= reload;
            Game.onClose += reload;
        }

        void reload()
        {
            Game.ThreadSync?.Post(s =>
            {
                if (_graphView == null) return;
                LoadWorldRootAndBuild();
            }, null);
        }

        private void OnDisable()
        {
            WorldGraphAccessTrace.Unsubscribe();
            SObject.objChange -= reload;
            Game.onClose -= reload;
            if (_graphView != null)
            {
                rootVisualElement.Clear();
                _graphView.Dispose();
                _graphView = null;
            }
        }

        private void ConstructUI()
        {
            rootVisualElement.Clear();
            var toolbar = new Toolbar();
            _summary = new Label("0 个节点");
            _summary.style.flexGrow = 1;
            _summary.style.marginLeft = 8;
            _summary.style.unityTextAlign = TextAnchor.MiddleLeft;
            toolbar.Add(_summary);
            toolbar.Add(new ToolbarButton(LoadWorldRootAndBuild) { text = "刷新" });
            _frame = new ToolbarButton(() => _graphView.FrameAll()) { text = "适配画布" };
            toolbar.Add(_frame);
            rootVisualElement.Add(toolbar);

            _graphView = new WorldGraphView()
            {
                name = "world-graph-view",
                style =
                {
                    flexGrow = 1,
                }
            };

            rootVisualElement.Add(_graphView);
        }

        private void LoadWorldRootAndBuild()
        {
            _rootAsset = new();
            _rootAsset.Add(Game.World);
            _rootAsset.Add(Game.Data);

            _graphView.BuildFromRoot(_rootAsset);
            _summary.text = $"{_graphView.NodeCount} 个节点";
            _frame.SetEnabled(_graphView.NodeCount > 0);
        }

        private void DrawObjectFieldsRecursive(object obj, int indentLevel, HashSet<int> visited, int maxDepth = 8)
        {
            if (obj == null)
            {
                GUILayout.Label(new string(' ', indentLevel * 2) + "<null>");
                return;
            }

            if (indentLevel > maxDepth)
            {
                GUILayout.Label(new string(' ', indentLevel * 2) + "... depth limit ...");
                return;
            }

            var hash = obj.GetHashCode();
            if (visited.Contains(hash))
            {
                GUILayout.Label(new string(' ', indentLevel * 2) + $"<循环引用 {obj.GetType().Name}>");
                return;
            }
            visited.Add(hash);

            var type = obj.GetType();
            GUILayout.Label(new string(' ', indentLevel * 2) + $"[{type.Name}]");

            // 如果是字符串或值类型或 UnityEngine.Object，直接显示 ToString()
            if (type == typeof(string) || type.IsPrimitive || type.IsEnum || typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                GUILayout.Label(new string(' ', (indentLevel + 1) * 2) + obj.ToString());
                return;
            }

            // 如果是 IEnumerable，列出元素
            if (obj is IEnumerable && !(obj is string))
            {
                var en = (obj as IEnumerable).GetEnumerator();
                int i = 0;
                while (en.MoveNext())
                {
                    var el = en.Current;
                    GUILayout.Label(new string(' ', (indentLevel + 1) * 2) + $"[{i}] {(el != null ? el.GetType().Name : "null")}");
                    DrawObjectFieldsRecursive(el, indentLevel + 2, visited, maxDepth);
                    i++;
                }
                return;
            }

            // 反射显示字段与属性（公共与非公共实例）
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var fields = type.GetFields(flags);
            foreach (var f in fields)
            {
                object value = null;
                try { value = f.GetValue(obj); } catch { value = "<get error>"; }
                GUILayout.Label(new string(' ', (indentLevel + 1) * 2) + $"{f.Name}: {(value != null ? value.ToString() : "null")}");
                if (value != null && !(value is string) && !f.FieldType.IsPrimitive)
                {
                    DrawObjectFieldsRecursive(value, indentLevel + 2, visited, maxDepth);
                }
            }

            var props = type.GetProperties(flags).Where(p => p.GetIndexParameters().Length == 0);
            foreach (var p in props)
            {
                object value = null;
                try { value = p.GetValue(obj, null); } catch { value = "<get error>"; }
                GUILayout.Label(new string(' ', (indentLevel + 1) * 2) + $"{p.Name}: {(value != null ? value.ToString() : "null")}");
                if (value != null && !(value is string) && !p.PropertyType.IsPrimitive)
                {
                    DrawObjectFieldsRecursive(value, indentLevel + 2, visited, maxDepth);
                }
            }
        }
    }

    internal class WorldGraphView : GraphView, IDisposable
    {
        private readonly List<Node> _createdNodes = new List<Node>();
        private IVisualElementScheduledItem _reflow;
        public int NodeCount => _createdNodes.Count;
        public WorldGraphView()
        {
            SetupZoom(ContentZoomer.DefaultMinScale, ContentZoomer.DefaultMaxScale);
            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());

            var grid = new GridBackground();
            Insert(0, grid);
            grid.StretchToParentSize();
        }

        public void ClearGraph()
        {
            _reflow?.Pause();
            _reflow = null;
            ClearSelection();
            foreach (var edge in edges.ToList())
            {
                edge.input?.Disconnect(edge);
                edge.output?.Disconnect(edge);
                RemoveElement(edge);
            }
            foreach (var n in _createdNodes)
            {
                RemoveElement(n);
            }
            _createdNodes.Clear();
        }

        // 伪代码（详细计划）:
        // 1. 目标：对任意树形结构递归布局，父节点在左，子节点在右，同级（兄弟）竖直堆叠。
        // 2. 思路：先递归计算每个节点的“子树高度”（subtreeHeight），规则为：
        //      subtreeHeight(node) = max(nodeHeight, sum(subtreeHeight(child_i)) + verticalSpacing*(n-1))
        //    这样可以保证父节点至少占据 nodeHeight，高度不足时由子树高度决定布局空间。
        // 3. 布局：从根开始，给定根的中心 y（rootCenterY），将根放在 (x, rootCenterY - nodeHeight/2)。
        //    对根的所有子节点计算总高度 totalChildrenHeight，并以根的中心垂直居中排列子块：
        //      startY = rootCenterY - totalChildrenHeight/2
        //    对每个子：childCenterY = startY + childSubtreeHeight/2；递归地在 (x + nodeWidth + horizontalSpacing, childCenterY) 布局子树。
        // 4. 节点/端口/连线：在创建节点时使用 MakeNode；为每个节点在右侧（titleContainer 末尾）创建一个 Output 端口（多重），
        //    为每个子节点在左侧（titleContainer 起始）创建一个 Input 端口（单一）。父的输出端口连接至子输入端口。
        // 5. 防环/重复：使用 visited HashSet 来避免因循环引用导致无限递归（若发现已访问则不展开该分支）。
        // 6. 存储：使用字典 mapObjectToNode 保存对象到 Node 的映射，维护 _createdNodes 列表以便后续清理。
        // 7. 交互：为每个节点注册点击回调，保留节点可拖拽/可选择能力。
        // 8. 宽度/高度常量：使用合理默认值（nodeWidth/nodeHeight），允许未来从内容测量替代。
        // 9. 兼容性：尽量复用已有 MakeNode、CreateValueElement、ExtractChildren 等方法；端口 style.alignSelf = Align.Center。
        // 10. 最后刷新所有节点 Ports/State，完成布局并将所有元素添加到 GraphView。
        public void BuildFromRoot(System.Object rootAsset)
        {
            ClearGraph();

            if (rootAsset == null) return;

            const float minimumWidth = 340f;
            const float columnSpacing = 48f;
            const float rowSpacing = 12f;
            var roots = new List<Node>();
            var visited = new HashSet<object>(NodeIdentity.Instance);
            var childrenByNode = new Dictionary<Node, List<Node>>();
            var columnWidths = new List<float>();
            var columnLeft = new List<float>();
            var columnBottom = new List<float>();

            Node AddNode(object obj)
            {
                if (obj == null || !visited.Add(obj)) return null;

                var node = MakeNode(GetDisplayName(obj), obj);
                node.SetPosition(new Rect(0, 0, minimumWidth, 0));
                node.style.minWidth = minimumWidth;
                node.style.maxWidth = 560f;
                AddElement(node);
                _createdNodes.Add(node);
                var children = new List<Node>();
                childrenByNode.Add(node, children);

                Port output = null;
                if (obj is STree tree && tree._children != null)
                {
                    foreach (var item in tree._children)
                    {
                        var child = AddNode(item);
                        if (child == null) continue;
                        children.Add(child);
                        output ??= AddPort(node, Direction.Output);
                        var input = AddPort(child, Direction.Input);
                        AddElement(output.ConnectTo(input));
                    }
                }
                node.RegisterCallback<GeometryChangedEvent>(evt =>
                {
                    if (!Mathf.Approximately(evt.oldRect.height, evt.newRect.height) ||
                        !Mathf.Approximately(evt.oldRect.width, evt.newRect.width))
                        _reflow?.ExecuteLater(0);
                });
                return node;
            }

            void Measure(Node node, int depth)
            {
                if (depth == columnWidths.Count) columnWidths.Add(minimumWidth);
                float width = node.layout.width;
                if (!float.IsNaN(width)) columnWidths[depth] = Mathf.Max(columnWidths[depth], width);
                foreach (var child in childrenByNode[node]) Measure(child, depth + 1);
            }

            void Place(Node node, int depth, float parentTop)
            {
                float y = Mathf.Max(parentTop, columnBottom[depth]);
                node.style.left = columnLeft[depth];
                node.style.top = y;
                float height = node.layout.height;
                if (float.IsNaN(height) || height <= 0) height = 82f;
                columnBottom[depth] = y + height + rowSpacing;
                foreach (var child in childrenByNode[node])
                    Place(child, depth + 1, y);
            }

            void Reflow()
            {
                columnWidths.Clear();
                columnLeft.Clear();
                columnBottom.Clear();
                foreach (var root in roots) Measure(root, 0);
                float x = 100f;
                foreach (float width in columnWidths)
                {
                    columnLeft.Add(x);
                    columnBottom.Add(80f);
                    x += width + columnSpacing;
                }
                foreach (var root in roots) Place(root, 0, 80f);
            }

            if (rootAsset is IEnumerable sequence && !(rootAsset is string))
            {
                foreach (var obj in sequence)
                {
                    var node = AddNode(obj);
                    if (node != null) roots.Add(node);
                }
            }
            else
            {
                var node = AddNode(rootAsset);
                if (node != null) roots.Add(node);
            }

            _reflow = schedule.Execute(Reflow);
            Reflow();
        }

        static Port AddPort(Node node, Direction direction)
        {
            var capacity = direction == Direction.Output ? Port.Capacity.Multi : Port.Capacity.Single;
            var port = node.InstantiatePort(Orientation.Horizontal, direction, capacity, typeof(bool));
            port.portName = "";
            port.style.alignSelf = Align.Center;
            if (direction == Direction.Output)
                node.titleContainer.Add(port);
            else
                node.titleContainer.Insert(0, port);
            node.RefreshExpandedState();
            node.RefreshPorts();
            return port;
        }

        sealed class NodeIdentity : IEqualityComparer<object>
        {
            public static readonly NodeIdentity Instance = new();
            bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }

        private string GetDisplayName(object obj)
        {
            if (obj == null) return "null";
            if (obj is UnityEngine.Object uo) return $"{uo.name} : {obj.GetType().Name}";
            return obj.GetType().Name;
        }

        /*
        详细计划（伪代码）:
        1. 目标：为每个节点在其主容器中增加一行文本，显示该节点的 ToString() 结果（只读）。
        2. 在现有的 `MakeNode(string title, object userData)` 方法内：
           a. 在构建组件 Foldout 并包装成 `compWrapper` 之后、将 `compWrapper` 添加到 `node.mainContainer` 之前，
              创建一个新的 `VisualElement` 行 `toStringRow`。
           b. 在 `toStringRow` 中创建 `Label toStringLabel`，文本为 `userData?.ToString()`（安全捕获异常并回退）。
           c. 设置样式：左内边距、顶部间距、文本左对齐、`flexGrow=1` 以便长文本占据可用宽度并换行（在不同 Unity 版本上可能行为不同）。
           d. 将 `toStringRow` 添加到 `node.mainContainer`（放在组件折叠面板之前，以便优先显示）。
        3. 兼容性与鲁棒性：
           - 对 `ToString()` 调用用 try/catch，出现异常时显示 "<ToString error>"。
           - 确保不会破坏现有 UI 布局与端口功能。
        4. 实施：直接替换 `MakeNode` 方法实现，保留原有逻辑，仅插入上面步骤的代码块。
        */

        private Node MakeNode(string title, object userData)
        {
            /*
            详细伪代码（按步骤执行）:
            1. 保留原有节点创建与组件折叠逻辑，不改变现有布局与功能。
            2. 在创建完 components Foldout 后，创建一个 EcsSystemMethod 实例并调用 Get(userData) 填充其内部列表。
            3. 使用反射遍历 EcsSystemMethod 的公开实例字段（BindingFlags.Instance | BindingFlags.Public），
               对于每个字段：
               a. 如果字段值实现了 IList（例如 List<temp>），则创建一个 Foldout 显示字段名与数量。
               b. 对列表中的每个元素（期望类型为 EcsSystemMethod.temp），创建一行显示索引、Method 与 Parameter 字符串（按字段垂直排列）。
               c. 行使用与组件字段相同的样式（水平排列、左侧固定最小宽度索引标签、右侧内容竖直排列）。
               d. 对反射取值与类型强转使用 try/catch，保证编辑器稳定。
               e. 对列表元素数量设上限显示防止 UI 卡顿（例如 500）。
            4. 将 sys 的 Foldout 添加到 compFoldout（组件列表之后），风格与组件折叠统一。
            5. 保持其余原有逻辑不变，最后返回节点。
            */
            var node = new AutoHeightNode { title = title, userData = userData };
            ApplyRegionBorder(node.mainContainer, new Color32(155, 133, 83, 255), width: 3);
            node.mainContainer.style.paddingTop = 0;
            node.mainContainer.style.paddingLeft = 0;
            node.mainContainer.style.paddingRight = 0;
            var details = new Foldout { text = "节点详情", value = false };
            var collapsedTint = new VisualElement { pickingMode = PickingMode.Ignore };
            collapsedTint.style.position = Position.Absolute;
            collapsedTint.style.left = collapsedTint.style.right = 0;
            collapsedTint.style.top = collapsedTint.style.bottom = 0;
            details.Q<Toggle>().hierarchy.Add(collapsedTint);
            var highlightNode = CreateAccessHighlight(collapsedTint);
            Action<bool> highlightSection = null;
            WatchHighlight(node.titleContainer, () =>
            {
                var latest = GetLatestAccess(userData);
                IDictionary members = userData is SObject entity ? entity._components :
                    userData is DataManager manager ? manager._dataMap : null;
                if (members != null)
                    foreach (DictionaryEntry member in members)
                        if (member.Value != null) latest = latest.Merge(GetLatestAccess(member.Value));
                return latest;
            }, write =>
            {
                if (!details.value) highlightNode(write);
                highlightSection?.Invoke(write);
            }, checkVisibility: false);
            bool dark = EditorGUIUtility.isProSkin;
            Color titleColor = userData is DataManager
                ? dark ? new Color32(82, 65, 98, 255) : new Color32(221, 209, 235, 255)
                : dark ? new Color32(53, 75, 95, 255) : new Color32(193, 215, 234, 255);
            node.titleContainer.style.backgroundColor = titleColor;
            node.titleContainer.style.alignItems = Align.Center;
            string summaryText = (string)WorldGraphAccessTrace.ReadWithoutTracing(() => Summarize(userData));
            var summary = new Label(summaryText) { tooltip = summaryText };
            summary.style.marginLeft = 14;
            summary.style.marginRight = 4;
            summary.style.marginTop = 5;
            summary.style.whiteSpace = WhiteSpace.Normal;
            node.mainContainer.Add(summary);
            details.style.flexShrink = 0;
            details.style.marginLeft = 10;
            details.style.marginRight = 10;
            bool populated = false;
            details.RegisterValueChangedCallback(evt =>
            {
                if (evt.target != details) return;
                collapsedTint.style.display = evt.newValue ? DisplayStyle.None : DisplayStyle.Flex;
                if (!evt.newValue || populated) return;
                populated = true;
                WorldGraphAccessTrace.RunWithoutTracing(() => BuildDetails(details, userData, flash => highlightSection = flash));
            });
            node.mainContainer.Add(details);
            VisualElement titleLabel = node.titleContainer.Q<Label>();
            if (titleLabel != null) titleLabel.style.flexGrow = 1;
            return node;
        }

        sealed class AutoHeightNode : Node
        {
            public override void SetPosition(Rect position)
            {
                base.SetPosition(position);
                style.height = StyleKeyword.Auto;
                style.width = StyleKeyword.Auto;
            }
        }

        static string Summarize(object value)
        {
            if (value is SObject entity)
                return $"GID {entity.gid}  ·  Actor {entity.ActorId}\n{entity._components?.Count ?? 0} 个组件";
            if (value is DataManager data)
                return $"{data._dataMap?.Count ?? 0} 项数据";
            return value.GetType().Name;
        }

        private void BuildDetails(VisualElement inspector, object userData, Action<Action<bool>> bindSection)
        {
            try
            {
                // 新增：在添加组件折叠面板之前，插入一行显示 userData.ToString() 的文本
                try
                {
                    var toStringRow = new VisualElement();
                    toStringRow.style.flexDirection = FlexDirection.Row;
                    toStringRow.style.alignItems = Align.Center;
                    toStringRow.style.marginLeft = 6;
                    toStringRow.style.marginTop = 4;

                    if (userData is SObject ss)
                    {
                        var toStringLabel = new Label($"Actor={ss.ActorId}\nGid={ss.gid}");
                        toStringLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
                        toStringLabel.style.flexGrow = 1;
                        toStringRow.Add(toStringLabel);

                        inspector.Add(toStringRow);
                    }
                    else
                    {
                        var toStringLabel = new Label(userData == null ? "null" : userData.ToString());
                        toStringLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
                        toStringLabel.style.flexGrow = 1;
                        toStringRow.Add(toStringLabel);

                        inspector.Add(toStringRow);
                    }
                }
                catch
                {
                    // 忽略 UI 构建异常，避免影响节点创建
                }

                var compFoldout = new Foldout { text = "组件 / 数据", value = true };
                ApplyRegionBorder(compFoldout, width: 3);
                var componentHeader = compFoldout.Q<Toggle>() ?? (VisualElement)compFoldout;
                ClearHighlightMargins(componentHeader);
                componentHeader.style.alignSelf = Align.Stretch;
                var sectionRow = new VisualElement();
                var sectionParent = componentHeader.hierarchy.parent;
                sectionParent.hierarchy.Insert(sectionParent.hierarchy.IndexOf(componentHeader), sectionRow);
                sectionRow.Add(componentHeader);
                var highlightComponents = CreateAccessHighlight(sectionRow);
                bindSection(highlightComponents);
                inspector.Add(compFoldout);

                IDictionary entries = null;
                if (userData is SObject s)
                    entries = s._components;
                else if (userData is DataManager d)
                    entries = d._dataMap;

                if (entries == null || entries.Count == 0)
                {
                    compFoldout.Add(new Label("无组件"));
                }
                else
                {
                    var displayed = new HashSet<object>(NodeIdentity.Instance);
                    foreach (DictionaryEntry e in entries)
                    {
                        var compInstance = e.Value;
                        if (compInstance == null || !displayed.Add(compInstance)) continue;
                        var compType = compInstance.GetType();

                        var singleCompFold = new Foldout { text = compType.Name, value = false };
                        ApplyRegionBorder(singleCompFold, width: 2);
                        var classHeader = singleCompFold.Q<Toggle>();
                        Action<bool> highlightClass = null;
                        if (classHeader != null)
                        {
                            VisualElement highlightRegion = classHeader;
                            if (compInstance is SComponent component)
                            {
                                var headerParent = classHeader.hierarchy.parent;
                                int headerIndex = headerParent.hierarchy.IndexOf(classHeader);
                                var headerRow = new VisualElement
                                {
                                    style = { flexDirection = FlexDirection.Row, alignItems = Align.Center }
                                };
                                var enabled = new Toggle { tooltip = "启用组件" };
                                void RefreshEnabled() => WorldGraphAccessTrace.RunWithoutTracing(() =>
                                {
                                    bool available = !component.Disposed;
                                    enabled.SetEnabled(available);
                                    enabled.SetValueWithoutNotify(available && component.Enable);
                                });
                                enabled.RegisterValueChangedCallback(evt =>
                                {
                                    WorldGraphAccessTrace.RunWithoutTracing(() =>
                                    {
                                        if (!component.Disposed) component.Enable = evt.newValue;
                                    });
                                    RefreshEnabled();
                                });
                                RefreshEnabled();
                                enabled.schedule.Execute(RefreshEnabled).Every(250);
                                headerParent.hierarchy.Insert(headerIndex, headerRow);
                                headerRow.Add(enabled);
                                var nameRegion = new VisualElement
                                {
                                    style = { flexGrow = 1, flexBasis = 0, minWidth = 0, alignSelf = Align.Stretch }
                                };
                                headerRow.Add(nameRegion);
                                classHeader.style.flexGrow = 1;
                                nameRegion.Add(classHeader);
                                highlightRegion = nameRegion;
                            }
                            ClearHighlightMargins(classHeader);
                            var highlightName = CreateAccessHighlight(highlightRegion);
                            highlightClass = write =>
                            {
                                highlightName(write);
                                highlightComponents?.Invoke(write);
                            };
                            WatchHighlight(highlightRegion, () => GetLatestAccess(compInstance), highlightClass);
                        }
                        singleCompFold.style.marginLeft = 4;
                        singleCompFold.style.marginTop = 2;

                        for (var declaringType = compType; declaringType != null && declaringType != typeof(object);
                            declaringType = declaringType.BaseType)
                        {
                            if (declaringType == compType)
                            {
                                if (!AddTypeMembers(singleCompFold, compInstance, declaringType, highlightClass))
                                    singleCompFold.Add(new Label("当前类无可显示成员"));
                            }
                            else
                            {
                                var baseFold = new Foldout { text = declaringType.Name, value = true };
                                baseFold.style.marginLeft = 6;
                                ApplyRegionBorder(baseFold, width: 2);
                                if (AddTypeMembers(baseFold, compInstance, declaringType, highlightClass))
                                    singleCompFold.Add(baseFold);
                            }
                            if (declaringType == typeof(SObject)) break;
                        }

                        compFoldout.Add(singleCompFold);
                    }


                }

                // 预先声明 sysFoldout 但不要直接添加到 compFoldout —— 我们要把它作为与 Components 平级的元素
                Foldout sysFoldout = new Foldout { text = "系统回调", value = false };
                Color callbackBorder = EditorGUIUtility.isProSkin
                    ? new Color32(151, 115, 171, 255)
                    : new Color32(119, 79, 142, 255);
                ApplyRegionBorder(sysFoldout, callbackBorder, width: 3);
                sysFoldout.style.marginTop = 8;
                sysFoldout.style.overflow = Overflow.Hidden;
                var systemsHeader = sysFoldout.Q<Toggle>();
                if (systemsHeader != null)
                {
                    ClearHighlightMargins(systemsHeader);
                    systemsHeader.style.alignSelf = Align.Stretch;
                }
                inspector.Add(sysFoldout);

                EcsSystemMethod sys = new();
                var systemEntity = userData as SObject;
                sys.Get(systemEntity);
                var allCallbacks = new HashSet<RuntimeMethodHandle>();

                var sysType = typeof(EcsSystemMethod);
                var sysFields = sysType.GetFields(BindingFlags.Instance | BindingFlags.Public);

                foreach (var f in sysFields)
                {
                    object fieldVal = null;
                    try { fieldVal = f.GetValue(sys); } catch { fieldVal = null; }

                    if (fieldVal is System.Collections.IList list)
                    {
                        int count = list.Count;
                        var fieldFold = new Foldout { text = $"{f.Name} (count={count})", value = false };
                        ApplyRegionBorder(fieldFold, callbackBorder, width: 2);
                        fieldFold.style.marginLeft = 6;
                        fieldFold.style.marginTop = 2;
                        if (systemEntity != null && count > 0)
                        {
                            var callbacks = list.OfType<EcsSystemMethod.temp>()
                                .Where(item => item.Callback != null)
                                .Select(item => item.Callback.MethodHandle).Distinct().ToArray();
                            allCallbacks.UnionWith(callbacks);
                            WatchSystemGroup(fieldFold, systemEntity, callbacks);
                        }

                        if (count == 0)
                        {
                            var emptyLbl = new Label("空");
                            emptyLbl.style.marginLeft = 6;
                            fieldFold.Add(emptyLbl);
                        }
                        else
                        {
                            const int maxItemsToShow = 500;
                            int idx = 0;
                            foreach (var item in list)
                            {
                                if (idx >= maxItemsToShow)
                                {
                                    var more = new Label("... 更多 ...");
                                    more.style.marginLeft = 6;
                                    fieldFold.Add(more);
                                    break;
                                }

                                // 尽量使用已知类型 EcsSystemMethod.temp
                                EcsSystemMethod.temp t = null;
                                try { t = item as EcsSystemMethod.temp; } catch { t = null; }

                                var row = new VisualElement();
                                row.style.flexDirection = FlexDirection.Row;
                                row.style.alignItems = Align.FlexStart;
                                row.style.marginLeft = 6;
                                row.style.marginTop = 2;
                                ApplyRegionBorder(row, callbackBorder);
                                if (t?.Callback != null && userData is SObject entity)
                                {
                                    var handle = t.Callback.MethodHandle;
                                    WatchHighlight(row, () => WorldGraphAccessTrace.GetSystemCall(entity, handle));
                                }

                                var idxLabel = new Label($"[{idx}]") { style = { width = 40, flexShrink = 0 } };
                                idxLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
                                row.Add(idxLabel);

                                string methodStr = "<unknown>";
                                string paramStr = "";
                                if (t != null)
                                {
                                    try { methodStr = t.Method ?? "<null>"; } catch { methodStr = "<err>"; }
                                    try { paramStr = t.Parameter ?? ""; } catch { paramStr = ""; }
                                }
                                else
                                {
                                    // 退回到反射读取常见属性（Method / Parameter）
                                    try
                                    {
                                        var mi = item?.GetType().GetProperty("Method", BindingFlags.Instance | BindingFlags.Public);
                                        var pi = item?.GetType().GetProperty("Parameter", BindingFlags.Instance | BindingFlags.Public);
                                        methodStr = mi != null ? (mi.GetValue(item) as string ?? "<null>") : "<noMethod>";
                                        paramStr = pi != null ? (pi.GetValue(item) as string ?? "") : "";
                                    }
                                    catch
                                    {
                                        methodStr = "<toString>" + (item?.ToString() ?? "");
                                    }
                                }

                                // 右侧内容容器：竖直排列 Method 与 Parameter（分别为只读 TextField）
                                var contentContainer = new VisualElement();
                                contentContainer.style.flexDirection = FlexDirection.Column;
                                contentContainer.style.alignItems = Align.Stretch;
                                contentContainer.style.flexGrow = 1;
                                contentContainer.style.minWidth = 0;

                                var methodField = new TextField { isReadOnly = true };
                                try { methodField.SetValueWithoutNotify(methodStr); } catch { methodField.SetValueWithoutNotify("<toString error>"); }
                                methodField.SetEnabled(true);
                                methodField.style.flexGrow = 1;
                                methodField.style.marginBottom = 2;
                                contentContainer.Add(methodField);

                                var paramField = new TextField { isReadOnly = true };
                                try { paramField.SetValueWithoutNotify(paramStr); } catch { paramField.SetValueWithoutNotify(""); }
                                paramField.SetEnabled(true);
                                paramField.style.flexGrow = 1;
                                contentContainer.Add(paramField);

                                row.Add(contentContainer);
                                if (t != null && systemEntity != null)
                                {
                                    TextField payload = null;
                                    if (t.IsEvent)
                                    {
                                        payload = new TextField("事件 JSON") { value = "{}" };
                                        contentContainer.Add(payload);
                                    }
                                    row.Add(new Button(() =>
                                    {
                                        try { t.Invoke(systemEntity, payload?.value); }
                                        catch (Exception ex) { Debug.LogException(ex.InnerException ?? ex); }
                                    }) { text = "执行一次" });
                                }

                                fieldFold.Add(row);
                                idx++;
                            }
                        }

                        sysFoldout.Add(fieldFold);
                    }
                    else
                    {
                        // 如果字段不是列表但有值，简单显示其 ToString
                        if (fieldVal != null)
                        {
                            var simpleFold = new Foldout { text = $"{f.Name}", value = false };
                            ApplyRegionBorder(simpleFold, callbackBorder, width: 2);
                            simpleFold.style.marginLeft = 6;
                            simpleFold.style.marginTop = 2;

                            var lbl = new TextField();
                            try { lbl.SetValueWithoutNotify(fieldVal.ToString()); } catch { lbl.SetValueWithoutNotify("<toString error>"); }
                            lbl.SetEnabled(false);
                            lbl.style.flexGrow = 1;
                            simpleFold.Add(lbl);

                            sysFoldout.Add(simpleFold);
                        }
                    }
                }

                if (systemEntity != null && allCallbacks.Count > 0)
                    WatchSystemGroup(sysFoldout, systemEntity, allCallbacks);
            }
            catch (Exception e)
            {
                Debug.LogError(e);
            }

        }

        void WatchSystemGroup(Foldout group, SObject entity, IEnumerable<RuntimeMethodHandle> callbacks)
        {
            var header = group.Q<Toggle>();
            if (header == null) return;
            WatchHighlight(header, () =>
            {
                var latest = default(WorldGraphAccessTrace.Access);
                foreach (var callback in callbacks)
                    latest = latest.Merge(WorldGraphAccessTrace.GetSystemCall(entity, callback));
                return latest;
            });
        }

        bool AddTypeMembers(Foldout group, object instance, Type declaringType, Action<bool> highlightClass)
        {
            bool hasMembers = AddDeclaredMembers(group, instance, declaringType, highlightClass);
            if (declaringType != typeof(SObject)) return hasMembers;

            group.text = "SObject / SComponent";
            return AddDeclaredMembers(group, instance, typeof(SComponent), highlightClass) || hasMembers;
        }

        bool AddDeclaredMembers(VisualElement parent, object instance, Type declaringType, Action<bool> highlightClass)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            bool hasMembers = false;

            void AddValue(string name, Type type, Func<object> read, Action<object> write, bool trackAccess = false)
            {
                var readMember = read;
                read = () => WorldGraphAccessTrace.ReadWithoutTracing(readMember);
                object value;
                try { value = read(); }
                catch { value = "<读取失败>"; }

                if (value is IEnumerable && !(value is string))
                {
                    var collection = CreateValueElement(value, type, memberName: name);
                    collection.style.marginLeft = 6;
                    collection.style.marginTop = 2;
                    parent.Add(collection);
                    ApplyRegionBorder(collection);
                    if (trackAccess) WatchAccess(collection, instance, declaringType, name,
                        CreateAccessHighlight(collection), highlightClass);
                    hasMembers = true;
                    return;
                }

                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginLeft = 6;
                row.style.marginTop = 2;
                ApplyRegionBorder(row);
                var nameLabel = new Label(name) { style = { minWidth = 80 } };
                row.Add(nameLabel);
                var editor = CreateMemberEditor(row, type, value, read, write, out var highlight,
                    nameRegion: nameLabel);
                row.Add(editor ?? CreateValueElement(value, type));
                if (trackAccess) WatchAccess(row, instance, declaringType, name, highlight, highlightClass);
                parent.Add(row);
                hasMembers = true;
            }

            foreach (var field in declaringType.GetFields(flags))
            {
                if (field.IsDefined(typeof(HideInInspector), false) ||
                    (!field.IsPublic && !field.IsDefined(typeof(ShowInInspector), false))) continue;
                Action<object> write = field.IsInitOnly || instance.GetType().IsValueType
                    ? null : value => field.SetValue(instance, value);
                AddValue(field.Name, field.FieldType, () => field.GetValue(instance), write);
            }

            foreach (var property in declaringType.GetProperties(flags))
            {
                if (declaringType == typeof(SComponent) && property.Name == nameof(SComponent.Enable)) continue;
                var getter = property.GetGetMethod(true);
                if (getter == null || getter.GetBaseDefinition().DeclaringType != getter.DeclaringType ||
                    property.GetIndexParameters().Length != 0 ||
                    Attribute.IsDefined(property, typeof(HideInInspector), true) ||
                    (!getter.IsPublic && !property.IsDefined(typeof(ShowInInspector), false))) continue;
                var setter = property.GetSetMethod(true);
                bool writable = setter != null && (setter.IsPublic || property.IsDefined(typeof(ShowInInspector), false))
                    && !instance.GetType().IsValueType
                    && !setter.ReturnParameter.GetRequiredCustomModifiers().Any(type =>
                        type.FullName == "System.Runtime.CompilerServices.IsExternalInit");
                Action<object> write = writable ? value => property.SetValue(instance, value) : null;
                AddValue(property.Name, property.PropertyType, () => property.GetValue(instance), write, true);
            }

            return hasMembers;
        }

        void WatchAccess(VisualElement row, object instance, Type declaringType, string name,
            Action<bool> highlight, Action<bool> highlightClass)
        {
            WatchHighlight(row, () =>
                WorldGraphAccessTrace.TryGet(instance, declaringType, name, out var access) ? access : default, write =>
                {
                    highlight(write);
                    highlightClass?.Invoke(write);
                });
        }

        static WorldGraphAccessTrace.Access GetLatestAccess(object instance) =>
            WorldGraphAccessTrace.TryGetLatest(instance, out var access) ? access : default;

        void WatchHighlight(VisualElement element, Func<WorldGraphAccessTrace.Access> read, Action<bool> highlight = null, bool checkVisibility = true)
        {
            var lastSeen = read();
            highlight ??= CreateAccessHighlight(element);
            element.schedule.Execute(() =>
            {
                var access = read();
                bool readChanged = access.ReadSequence > lastSeen.ReadSequence;
                bool writeChanged = access.WriteSequence > lastSeen.WriteSequence;
                if (!readChanged && !writeChanged) return;
                lastSeen = lastSeen.Merge(access);
                if (checkVisibility && !element.worldBound.Overlaps(worldBound)) return;
                if (readChanged) highlight(false);
                if (writeChanged) highlight(true);
            }).Every(50);
        }

        static void ApplyRegionBorder(VisualElement region, Color? color = null, float width = 1)
        {
            Color blue = color ?? (EditorGUIUtility.isProSkin ? new Color32(79, 124, 178, 255) : new Color32(56, 105, 157, 255));
            region.style.borderTopColor = blue;
            region.style.borderRightColor = blue;
            region.style.borderBottomColor = blue;
            region.style.borderLeftColor = blue;
            region.style.borderTopWidth = width;
            region.style.borderRightWidth = width;
            region.style.borderBottomWidth = width;
            region.style.borderLeftWidth = width;
            var content = region is Foldout foldout ? foldout.contentContainer : region;
            float spacing = width + 1;
            content.style.paddingLeft = spacing;
            content.style.paddingRight = spacing;
            content.style.paddingTop = spacing;
            content.style.paddingBottom = spacing;
            region.style.borderTopLeftRadius = 3;
            region.style.borderTopRightRadius = 3;
            region.style.borderBottomLeftRadius = 3;
            region.style.borderBottomRightRadius = 3;
        }

        static void ClearHighlightMargins(VisualElement element)
        {
            element.style.marginLeft = 0;
            element.style.marginRight = 0;
            element.style.marginTop = 0;
            element.style.marginBottom = 0;
        }

        static Action<bool> CreateAccessHighlight(VisualElement row)
        {
            double lastRead = double.NegativeInfinity;
            double lastWrite = double.NegativeInfinity;
            float readOpacity = 0;
            float writeOpacity = 0;
            VisualElement tint = null;
            IVisualElementScheduledItem fade = null;
            void DrawTint(MeshGenerationContext context)
            {
                var rect = tint.contentRect;
                if (rect.width <= 0 || rect.height <= 0 || (readOpacity <= 0 && writeOpacity <= 0)) return;
                Color32 read = new Color(0, 1, 0, readOpacity);
                Color32 write = new Color(1, 0, 0, writeOpacity);
                var upper = readOpacity > 0 ? read : write;
                var lower = writeOpacity > 0 ? write : read;

                // Build both faces directly: path tessellation can discard long, thin triangles on wide headers.
                var mesh = context.Allocate(6, 6);
                void AddVertex(float x, float y, Color32 color) => mesh.SetNextVertex(new UnityEngine.UIElements.Vertex
                {
                    position = new Vector3(x, y, UnityEngine.UIElements.Vertex.nearZ),
                    tint = color
                });
                AddVertex(rect.xMin, rect.yMin, upper);
                AddVertex(rect.xMax, rect.yMin, upper);
                AddVertex(rect.xMin, rect.yMax, upper);
                AddVertex(rect.xMax, rect.yMin, lower);
                AddVertex(rect.xMax, rect.yMax, lower);
                AddVertex(rect.xMin, rect.yMax, lower);
                for (ushort i = 0; i < 6; i++) mesh.SetNextIndex(i);
            }

            void UpdateHighlight()
            {
                double now = EditorApplication.timeSinceStartup;
                readOpacity = 0.32f * Mathf.Clamp01(1f - (float)(now - lastRead) / 0.9f);
                writeOpacity = 0.32f * Mathf.Clamp01(1f - (float)(now - lastWrite) / 0.9f);
                bool active = readOpacity > 0 || writeOpacity > 0;
                tint.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
                if (active) tint.MarkDirtyRepaint();
                else fade?.Pause();
            }
            return write =>
            {
                if (tint == null)
                {
                    tint = new VisualElement { pickingMode = PickingMode.Ignore };
                    tint.style.position = Position.Absolute;
                    tint.style.top = 0;
                    tint.style.right = 0;
                    tint.style.bottom = 0;
                    tint.style.left = 0;
                    tint.generateVisualContent += DrawTint;
                    row.hierarchy.Add(tint);
                }
                if (write)
                {
                    lastWrite = EditorApplication.timeSinceStartup;
                }
                else
                {
                    lastRead = EditorApplication.timeSinceStartup;
                }
                if (fade == null) fade = row.schedule.Execute(UpdateHighlight).Every(50);
                else fade.Resume();
                UpdateHighlight();
            };
        }

        VisualElement CreateMemberEditor(VisualElement row, Type type, object initialValue, Func<object> read, Action<object> write,
            out Action<bool> highlight, string numericLabel = null, Label nameRegion = null)
        {
            var flash = CreateAccessHighlight(row);
            highlight = flash;
            VisualElement Bind<T>(BaseField<T> field, Func<object, T> display, Func<T, object> convert)
            {
                object previous = initialValue;
                try { field.SetValueWithoutNotify(display(previous)); }
                catch { return null; }
                field.style.flexGrow = 1;
                field.style.minWidth = 0;
                field.SetEnabled(write != null);
                if (write != null)
                {
                    string editHint = field.tooltip;
                    field.RegisterValueChangedCallback(evt =>
                    {
                        try
                        {
                            WorldGraphAccessTrace.RunWithoutTracing(() => write(convert(evt.newValue)));
                            previous = read();
                            field.SetValueWithoutNotify(display(previous));
                            field.tooltip = editHint;
                        }
                        catch (Exception e)
                        {
                            field.SetValueWithoutNotify(display(previous));
                            field.tooltip = (e.InnerException ?? e).Message;
                            Debug.LogWarning($"节点字段写入失败: {field.tooltip}");
                        }
                    });
                }

                row.schedule.Execute(() =>
                {
                    if (!row.worldBound.Overlaps(worldBound)) return;
                    for (var parent = row.parent; parent != null; parent = parent.parent)
                        if (parent is Foldout foldout && !foldout.value) return;
                    var focused = row.panel?.focusController.focusedElement as VisualElement;
                    if (focused != null && (focused == field || field.Contains(focused))) return;
                    try
                    {
                        object current = read();
                        if (Equals(previous, current)) return;
                        field.SetValueWithoutNotify(display(current));
                        previous = current;
                    }
                    catch { }
                }).Every(250);
                return field;
            }

            if (type == typeof(string)) return Bind(new TextField { isDelayed = true }, v => (string)v ?? "", v => v);
            if (type == typeof(bool)) return Bind(new Toggle(), v => (bool)v, v => v);
            if (type == typeof(Vector2)) return Bind(new Vector2Field(), v => (Vector2)v, v => v);
            if (type == typeof(Vector3)) return Bind(new Vector3Field(), v => (Vector3)v, v => v);
            if (type == typeof(Vector4)) return Bind(new Vector4Field(), v => (Vector4)v, v => v);
            if (type == typeof(Vector2Int)) return Bind(new Vector2IntField(), v => (Vector2Int)v, v => v);
            if (type == typeof(Vector3Int)) return Bind(new Vector3IntField(), v => (Vector3Int)v, v => v);
            if (type == typeof(float2)) return Bind(new Vector2Field(), v => (Vector2)(float2)v, v => (float2)v);
            if (type == typeof(float3)) return Bind(new Vector3Field(), v => (Vector3)(float3)v, v => (float3)v);
            if (type == typeof(float4)) return Bind(new Vector4Field(), v => (Vector4)(float4)v, v => (float4)v);
            if (type == typeof(quaternion))
                return Bind(new Vector4Field(), v => (Vector4)((quaternion)v).value, v => new quaternion((float4)v));
            if (type == typeof(Quaternion))
                return Bind(new Vector4Field(), v =>
                {
                    var q = (Quaternion)v;
                    return new Vector4(q.x, q.y, q.z, q.w);
                }, v => new Quaternion(v.x, v.y, v.z, v.w));
            if (type == typeof(half)) return Bind(new FloatField(numericLabel), v => (float)(half)v, v => (half)v);
            if (type == typeof(Rect)) return Bind(new RectField(), v => (Rect)v, v => v);
            if (type == typeof(RectInt)) return Bind(new RectIntField(), v => (RectInt)v, v => v);
            if (type == typeof(Bounds)) return Bind(new BoundsField(), v => (Bounds)v, v => v);
            if (type == typeof(BoundsInt)) return Bind(new BoundsIntField(), v => (BoundsInt)v, v => v);
            if (type == typeof(Color)) return Bind(new UnityEditor.UIElements.ColorField(), v => (Color)v, v => v);
            if (type == typeof(Color32)) return Bind(new UnityEditor.UIElements.ColorField(), v => (Color)(Color32)v, v => (Color32)v);
            if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) ||
                type == typeof(ushort) || type == typeof(int))
                return Bind(new IntegerField(numericLabel), Convert.ToInt32,
                    v => Convert.ChangeType(v, type));
            if (type == typeof(uint) || type == typeof(long))
                return Bind(new LongField(numericLabel), Convert.ToInt64,
                    v => Convert.ChangeType(v, type));
            if (type == typeof(float)) return Bind(new FloatField(numericLabel), v => (float)v, v => v);
            if (type == typeof(double)) return Bind(new DoubleField(numericLabel), v => (double)v, v => v);
            if (type.IsEnum && initialValue is Enum selected) return Bind(new EnumField(selected), v => (Enum)v, v => v);
            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
                return Bind(new UnityEditor.UIElements.ObjectField { objectType = type }, v => (UnityEngine.Object)v, v => v);
            if (type.IsPrimitive || type == typeof(decimal))
                return Bind(new TextField { isDelayed = true },
                    v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
                    v => Convert.ChangeType(v, type, System.Globalization.CultureInfo.InvariantCulture));
            if (type.IsValueType && initialValue != null && !type.IsEnum)
            {
                var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public)
                    .Where(member => !member.IsDefined(typeof(HideInInspector), false)).ToArray();
                if (fields.Length == 0) return null;
                float labelWidth = Mathf.Clamp(fields.Max(member => member.Name.Length) * 7 + 12, 32, 120);
                var container = new VisualElement { style = { flexGrow = 1, minWidth = 0 } };
                bool vector = type.Namespace == typeof(int2).Namespace && fields.Length >= 2 && fields.Length <= 4 &&
                    fields.All(f => f.Name.Length == 1 && "xyzw".Contains(f.Name));
                if (vector)
                {
                    container.style.flexDirection = FlexDirection.Row;
                    labelWidth = 14;
                }
                row.style.alignItems = Align.FlexStart;
                if (nameRegion != null)
                {
                    ClearHighlightMargins(nameRegion);
                    nameRegion.style.alignSelf = Align.Stretch;
                    nameRegion.style.unityTextAlign = TextAnchor.UpperLeft;
                    highlight = CreateAccessHighlight(nameRegion);
                }
                foreach (var member in fields)
                {
                    var childRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.FlexStart } };
                    if (vector)
                    {
                        childRow.style.flexGrow = 1;
                        childRow.style.flexBasis = 0;
                        childRow.style.minWidth = 0;
                    }
                    else ApplyRegionBorder(childRow);
                    var code = Type.GetTypeCode(member.FieldType);
                    bool numeric = member.FieldType == typeof(half) || (!member.FieldType.IsEnum && code >= TypeCode.SByte &&
                        code <= TypeCode.Double && code != TypeCode.UInt64);
                    Action<object> writeMember = null;
                    if (write != null && !member.IsInitOnly)
                    {
                        writeMember = value =>
                        {
                            object updated = System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(read());
                            member.SetValue(updated, value);
                            write(updated);
                        };
                    }
                    object memberValue = member.GetValue(initialValue);
                    var label = new Label(member.Name) { tooltip = member.Name };
                    var editor = CreateMemberEditor(childRow, member.FieldType, memberValue,
                        () => member.GetValue(read()), writeMember, out _, numeric ? member.Name : null, label);
                    if (numeric && editor != null && editor.Q<Label>() is Label nativeLabel)
                    {
                        nativeLabel.style.width = labelWidth;
                        nativeLabel.style.minWidth = labelWidth;
                        nativeLabel.style.flexShrink = 0;
                    }
                    else
                    {
                        label.style.width = labelWidth;
                        label.style.flexShrink = 0;
                        label.style.overflow = Overflow.Hidden;
                        label.style.textOverflow = TextOverflow.Ellipsis;
                        childRow.Add(label);
                    }
                    childRow.Add(editor ?? CreateValueElement(memberValue, member.FieldType));
                    container.Add(childRow);
                }
                return container;
            }
            return null;
        }

        private VisualElement CreateValueElement(object value, Type valueType, int depth = 0, string memberName = null)
        {
            // 返回一个非纯文本的 VisualElement，用合适的 UI 控件来展示常见类型（只读）
            try
            {
                // 深度限制，防止无限递归
                const int maxDepth = 4;
                if (depth > maxDepth)
                {
                    var depthLbl = new Label("...depth limit...");
                    depthLbl.style.unityTextAlign = TextAnchor.MiddleLeft;
                    return depthLbl;
                }

                // 容器用于限制宽度和间距
                var container = new VisualElement();
                container.style.flexGrow = 1;
                container.style.flexDirection = FlexDirection.Row;
                container.style.alignItems = Align.Center;
                container.style.marginLeft = 6;

                if (value == null)
                {
                    var lbl = new Label("null");
                    lbl.style.unityTextAlign = TextAnchor.MiddleLeft;
                    container.Add(lbl);
                    return container;
                }

                // UnityEngine.Object -> 可显示为 ObjectField（只读）
                if (value is UnityEngine.Object uo)
                {
                    try
                    {
                        var of = new UnityEditor.UIElements.ObjectField();
                        of.objectType = typeof(UnityEngine.Object);
                        of.SetValueWithoutNotify(uo);
                        of.SetEnabled(false);
                        of.style.flexGrow = 1;
                        container.Add(of);
                        return container;
                    }
                    catch
                    {
                        // 兼容性降级到 Label
                        var lbl = new Label(uo != null ? uo.name : "null");
                        lbl.style.unityTextAlign = TextAnchor.MiddleLeft;
                        container.Add(lbl);
                        return container;
                    }
                }

                // 布尔 -> Toggle（只读）
                if (valueType == typeof(bool) || value is bool)
                {
                    var t = new Toggle();
                    try { t.SetValueWithoutNotify(Convert.ToBoolean(value)); } catch { t.SetValueWithoutNotify(false); }
                    t.SetEnabled(false);
                    container.Add(t);
                    return container;
                }

                // 整数类型 -> IntegerField（只读）
                if (valueType == typeof(int) || valueType == typeof(long) || valueType == typeof(short) || valueType == typeof(byte)
                    || value is int || value is long || value is short || value is byte)
                {
                    var intField = new LongField();
                    try { intField.SetValueWithoutNotify(Convert.ToInt64(value)); } catch { intField.SetValueWithoutNotify(0); }
                    intField.SetEnabled(false);
                    intField.style.flexGrow = 1;
                    container.Add(intField);
                    return container;
                }

                // 浮点类型 -> FloatField（只读）
                if (valueType == typeof(float) || valueType == typeof(double) || valueType == typeof(decimal)
                    || value is float || value is double || value is decimal)
                {
                    var floatField = new DoubleField();
                    try { floatField.SetValueWithoutNotify(Convert.ToDouble(value)); } catch { floatField.SetValueWithoutNotify(0f); }
                    floatField.SetEnabled(false);
                    floatField.style.flexGrow = 1;
                    container.Add(floatField);
                    return container;
                }

                // 字符串 -> TextField（只读）
                if (valueType == typeof(string) || value is string)
                {
                    var tf = new TextField();
                    try { tf.SetValueWithoutNotify(value as string); } catch { tf.SetValueWithoutNotify(value?.ToString() ?? ""); }
                    tf.SetEnabled(false);
                    tf.style.flexGrow = 1;
                    container.Add(tf);
                    return container;
                }

                // 枚举 -> TextField（显示枚举名，避免复杂依赖）
                if (valueType.IsEnum || value is Enum)
                {
                    var tf = new TextField();
                    try { tf.SetValueWithoutNotify(value.ToString()); } catch { tf.SetValueWithoutNotify(""); }
                    tf.SetEnabled(false);
                    tf.style.flexGrow = 1;
                    container.Add(tf);
                    return container;
                }

                // IEnumerable（非字符串） -> 展示每个元素（折叠 + 列表）
                if (value is System.Collections.IEnumerable && !(value is string))
                {
                    // 将枚举转换成列表（安全捕获异常）
                    var list = new List<object>();
                    try
                    {
                        foreach (var el in (System.Collections.IEnumerable)value)
                        {
                            list.Add(el);
                        }
                    }
                    catch
                    {
                        // 如果遍历失败，则退化为显示类型名
                        var tfErr = new TextField();
                        tfErr.SetValueWithoutNotify("IEnumerable (enumeration error)");
                        tfErr.SetEnabled(false);
                        tfErr.style.flexGrow = 1;
                        container.Add(tfErr);
                        return container;
                    }

                    var fold = new Foldout();
                    string collectionLabel = $"{value.GetType().Name} ({list.Count})";
                    fold.text = memberName == null ? collectionLabel : $"{memberName}   ·   {collectionLabel}";
                    fold.value = false;

                    // 使用 ScrollView 承载元素列表，避免占用过多空间
                    var sv = new ScrollView();
                    sv.style.flexDirection = FlexDirection.Column;
                    sv.style.alignContent = Align.FlexStart;
                    sv.style.alignItems = Align.FlexStart;
                    sv.style.minHeight = 20;
                    sv.style.maxHeight = 220;
                    sv.verticalScrollerVisibility =  ScrollerVisibility.AlwaysVisible;
                    sv.horizontalScrollerVisibility =  ScrollerVisibility.AlwaysVisible;

                    int idx = 0;
                    const int maxItemsToShow = 200;
                    foreach (var el in list)
                    {
                        var row = new VisualElement();
                        row.style.flexDirection = FlexDirection.Row;
                        row.style.alignItems = Align.Center;
                        row.style.marginLeft = 6;
                        row.style.marginTop = 2;

                        var nameLabel = new Label($"[{idx}]") { style = { minWidth = 40 } };
                        nameLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
                        row.Add(nameLabel);

                        var elElem = CreateValueElement(el, el?.GetType() ?? typeof(object), depth + 1);
                        // 保证元素显示区域可以扩展
                        elElem.style.flexGrow = 1;
                        row.Add(elElem);

                        sv.Add(row);

                        idx++;
                        if (idx >= maxItemsToShow)
                        {
                            var more = new Label("... more ...");
                            more.style.marginLeft = 6;
                            sv.Add(more);
                            break;
                        }
                    }

                    fold.Add(sv);

                    // 折叠默认关闭，但将折叠放入容器时需要将其作为单列元素
                    var wrapper = new VisualElement();
                    wrapper.style.flexDirection = FlexDirection.Column;
                    wrapper.Add(fold);

                    return wrapper;
                }

                // 默认降级为只读 TextField（避免纯 Label）
                var defaultField = new TextField();
                try { defaultField.SetValueWithoutNotify(value.ToString()); } catch { defaultField.SetValueWithoutNotify("<toString error>"); }
                defaultField.SetEnabled(false);
                defaultField.style.flexGrow = 1;
                container.Add(defaultField);
                return container;
            }
            catch
            {
                // 最后兜底：一个简单的 Label（尽量不发生）
                var lbl = new Label(value != null ? value.ToString() : "null");
                lbl.style.unityTextAlign = TextAnchor.MiddleLeft;
                return lbl;
            }
        }

        public void Dispose()
        {
            _reflow?.Pause();
            _reflow = null;
        }
    }
    internal class EcsSystemMethod
    {
        public List<temp> In = new();
        public List<temp> Out = new();
        public List<temp> Change = new();
        public List<temp> AnyChange = new();
        public List<temp> Update = new();
        public List<temp> KVWatcher = new();
        public List<temp> EventWatcher = new();
        public class temp
        {
            public MethodInfo Callback;
            public string Method;
            public string Parameter;
            public Delegate Action;
            public bool IsEvent;

            public void Invoke(SObject entity, string payload)
            {
                var types = Action.GetType().GetGenericArguments();
                var args = new object[types.Length];
                WorldGraphAccessTrace.RunWithoutTracing(() =>
                {
                    if (entity.Disposed) throw new InvalidOperationException("节点已销毁");
                    for (int i = 0; i < types.Length; i++)
                    {
                        if (IsEvent && i == 0)
                            args[i] = Newtonsoft.Json.JsonConvert.DeserializeObject(payload, types[i]);
                        else if (entity.TryGetComponent(types[i], out var component) && !component.Disposed)
                            args[i] = component;
                        else throw new InvalidOperationException($"缺少组件 {types[i].Name}");
                    }
                });
                Action.DynamicInvoke(args);
            }
        }

        public void Get(SObject obj)
        {
            if (obj == null) return;
            addView(obj._In, In);
            addView(obj._Out, Out);
            addView(obj._Other.FindAll(t => t.type == SystemType.Change), Change);
            addView(obj._Other.FindAll(t => t.type == SystemType.AnyChange), AnyChange);
            addView(obj._Other.FindAll(t => t.type == SystemType.Update), Update);
            addView(obj._Other.FindAll(t => t.type == SystemType.KvWatcher), KVWatcher);
            foreach (var handler in obj._EventWatcher)
                if (handler.GetActions() is IList callbacks)
                    foreach (Delegate callback in callbacks)
                        addToList(EventWatcher, callback, true);
        }
        void addView(List<ComponentFilter> ds, List<temp> ret)
        {
            var seen = new HashSet<Delegate>();
            foreach (var d in ds)
                if (!d.Disposed && d.system.GetActions() is IList callbacks)
                    foreach (Delegate callback in callbacks)
                        if (seen.Add(callback)) addToList(ret, callback);
        }

        void addToList(List<temp> ret, Delegate callback, bool isEvent = false)
        {
            temp s = new();
            s.Action = callback;
            s.IsEvent = isEvent;
            var method = s.Callback = callback.Method;

            var owner = method.DeclaringType;
            s.Method = $"{owner.Assembly.GetName().Name} · {GetTypeName(owner)}.{method.Name}";
            s.Parameter = GetTypeName(method.GetParameters());

            ret.Add(s);
        }
        static StringBuilder str = new(100);
        static string GetTypeName(ParameterInfo[] ps)
        {
            str.Clear();
            for (int i = 0; i < ps.Length; i++)
            {
                str.Append(GetTypeName(ps[i].ParameterType));
                if (i < ps.Length - 1)
                    str.Append("+");
            }
            return str.ToString();
        }
        static string GetTypeName(Type type)
        {
            string name;
            if (type.IsGenericType)
            {
                string fullName = type.GetGenericTypeDefinition().FullName ?? type.Name;
                name = string.Join(".", fullName.Split('+').Select(part => part.Split('`')[0]));
                name += "<";
                foreach (var item2 in type.GetGenericArguments())
                    name += $"{GetTypeName(item2)},";
                name = name[..^1];
                name += ">";
            }
            else
                name = (type.FullName ?? type.Name).Replace('+', '.');
            return name;
        }
    }
}


