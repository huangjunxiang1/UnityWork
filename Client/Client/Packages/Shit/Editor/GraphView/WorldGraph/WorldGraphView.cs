using Core;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;
#if !UNITY_2023_1_OR_NEWER
using UnityEditor.UIElements;
#endif
using UnityTrace;
using static Shit.Editor.GraphViewStyle;

namespace Shit.Editor
{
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


        private Node MakeNode(string title, object userData)
        {
            var node = new AutoHeightNode { title = title, userData = userData };
            StyleNode(node, userData is IWorldGraphData);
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
                    userData is IWorldGraphData manager ? manager.Entries : null;
                if (members != null)
                    foreach (DictionaryEntry member in members)
                        if (member.Value != null) latest = latest.Merge(GetLatestAccess(member.Value));
                return latest;
            }, write =>
            {
                if (!details.value) highlightNode(write);
                highlightSection?.Invoke(write);
            }, checkVisibility: false);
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
            if (value is IWorldGraphData data)
                return $"{data.Entries?.Count ?? 0} 项数据";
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
                else if (userData is IWorldGraphData d)
                    entries = d.Entries;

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

        public void Dispose() => ClearGraph();
    }
}
