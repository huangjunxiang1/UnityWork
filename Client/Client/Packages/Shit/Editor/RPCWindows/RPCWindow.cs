using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER
using UnityEngine.TextCore.Text;
#endif
using UnityEngine.UIElements;
using UnityEditor.UIElements;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public class RPCAttribute : Attribute
{
    public int Order { get; set; }
    public string Remote { get; set; }
    public RPCAttribute(string remote, int order)
    {
        Remote = remote;
        Order = order;
    }
}
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public class RPCQueryAttribute : Attribute
{
    public string Remote { get; set; }
    public RPCQueryAttribute(string remote)
    {
        Remote = remote;
    }
}


[Serializable]
public class RPCParamItem
{
    public bool enabled = true;
    public string key = "";
    public string value = "";
}

public class RPCArgs
{
    public bool IsResuming { get; internal set; }
    public Dictionary<string, string> map = new Dictionary<string, string>();
    public RPCArgs(Dictionary<string, string> items)
    {
        map = items;
    }
    public string this[string key] => map.TryGetValue(key, out string v) ? v : null;
    public string GetValueOrDefault(string key, string def = "") => map.TryGetValue(key, out string v) ? v : def;
}

internal partial class RPCWindow : EditorWindow
{
    private string _projectId = null;
    string GetCombineKey(string key)
    {
        if (_projectId == null)
        {
            string projectName = PlayerSettings.productName;
            string dataPath = Application.dataPath;
            _projectId = $"{projectName}_{dataPath.GetHashCode()}";
        }
        return $"{_projectId}_{key}";
    }

    [MenuItem("Tools/RPC Window")]
    public static void ShowWindow() => GetWindow<RPCWindow>("RPC 窗口");

    Mode _currentMode = Mode.Client;
    RPCWindow_Client client;
    RPCWindow_Server server;
    [SerializeField] bool serverPageOpened;
    ConcurrentQueue<Action> actions = new();


    public void WaitRepaint() => actions.Enqueue(Repaint);
    public Task WaitMainThread(Action action)
    {
        var tcs = new TaskCompletionSource<bool>();
        actions.Enqueue(() =>
        {
            try
            {
                action?.Invoke();
            }
            catch (Exception e)
            { }
            tcs.TrySetResult(true);
        });
        return tcs.Task;
    }

    private void OnEnable()
    {
        _currentMode = (Mode)EditorPrefs.GetInt(GetCombineKey("RPCWindow_Mode"), 0);
        // Restore the background listener after Unity reloads a window on the client page.
        if (serverPageOpened || _currentMode == Mode.Server)
        {
            server = new(this);
            serverPageOpened = true;
        }
        if (_currentMode == Mode.Client) client = new(this);
    }
    private void OnDisable()
    {
        client?.Dispose();
        server?.Dispose();
        client = null;
        server = null;
#if UNITY_6000_0_OR_NEWER
        if (windowFont != null)
        {
            rootVisualElement.style.unityFontDefinition = StyleKeyword.Null;
            DestroyImmediate(windowFont);
            windowFont = null;
        }
#endif
    }
    private void Update()
    {
        client?.CheckConfig();
        while (actions.TryDequeue(out var act))
            act.Invoke();
    }
    ScrollView workspace;
    VisualElement navigation;
    VisualElement workArea;
    VisualElement logPane;
#if UNITY_6000_0_OR_NEWER
    FontAsset windowFont;
#endif

    public void CreateGUI()
    {
        var root = rootVisualElement;
        root.Clear();
        root.AddToClassList("rpc-view");
        root.EnableInClassList("rpc-pro-skin", EditorGUIUtility.isProSkin);
#if UNITY_6000_0_OR_NEWER
        if (windowFont == null)
        {
            string[] installed = Font.GetOSInstalledFontNames();
            foreach (string family in new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC" })
            {
                if (Array.IndexOf(installed, family) < 0) continue;
                windowFont = FontAsset.CreateFontAsset(family, "Regular", 48);
                if (windowFont != null) break;
            }
        }
        if (windowFont != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(windowFont);
#endif
        var scriptPath = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
        var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(System.IO.Path.ChangeExtension(scriptPath, ".uss"));
        if (theme != null && !root.styleSheets.Contains(theme)) root.styleSheets.Add(theme);

        var header = Row(root);
        header.AddToClassList("rpc-header");
        var title = new Label("RPC 控制台");
        title.AddToClassList("rpc-title");
        header.Add(title);
        navigation = Row(header);
        navigation.AddToClassList("rpc-navigation");

        workArea = new VisualElement();
        workArea.style.flexGrow = 1;
        workArea.style.minHeight = 0;
        workspace = new ScrollView();
        workspace.style.flexGrow = 1;
        workspace.style.flexBasis = 0;
        workspace.style.minHeight = 0;
        workspace.style.minWidth = 0;
        logPane = new VisualElement();
        logPane.AddToClassList("rpc-log-pane");
        workArea.Add(workspace);
        workArea.Add(logPane);
        root.Add(workArea);
        root.UnregisterCallback<GeometryChangedEvent>(OnWorkspaceResize);
        root.RegisterCallback<GeometryChangedEvent>(OnWorkspaceResize);
        LayoutWorkspace(position.width);
        BuildWorkspace();
    }

    void OnWorkspaceResize(GeometryChangedEvent change) => LayoutWorkspace(change.newRect.width);

    void OnInspectorUpdate() => rootVisualElement.EnableInClassList("rpc-pro-skin", EditorGUIUtility.isProSkin);

    void LayoutWorkspace(float width)
    {
        bool split = width >= 850;
        workArea.style.flexDirection = split ? FlexDirection.Row : FlexDirection.Column;
        logPane.style.width = split ? Length.Percent(41) : Length.Percent(100);
        logPane.style.height = split ? Length.Percent(100) : Length.Percent(38);
        logPane.style.minHeight = split ? 0 : 142;
        logPane.style.flexShrink = 0;
        logPane.style.borderLeftWidth = split ? 1 : 0;
        logPane.style.borderTopWidth = split ? 0 : 1;

    }

    void BuildWorkspace()
    {
        navigation.Clear();
        workspace.Clear();
        logPane.Clear();
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
        {
            var button = ActionButton(navigation, mode == Mode.Client ? "客户端" : "服务端", () =>
            {
                if (mode == _currentMode) return;
                _currentMode = mode;
                EditorPrefs.SetInt(GetCombineKey("RPCWindow_Mode"), (int)mode);
                if (mode == Mode.Client) client ??= new(this);
                else
                {
                    server ??= new(this);
                    serverPageOpened = true;
                }
                workspace.scrollOffset = Vector2.zero;
                BuildWorkspace();
            });
            button.EnableInClassList("rpc-selected", mode == _currentMode);
        }
        if (_currentMode == Mode.Client) client.BuildUI(workspace, logPane);
        else server.BuildUI(workspace, logPane);
    }

    static VisualElement Card(VisualElement parent, string heading = null)
    {
        var card = new VisualElement();
        card.AddToClassList("rpc-section");
        parent.Add(card);
        if (heading != null)
        {
            var label = new Label(heading);
            label.AddToClassList("rpc-heading");
            card.Add(label);
        }
        return card;
    }

    static VisualElement Row(VisualElement parent)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.flexWrap = Wrap.Wrap;
        row.style.alignItems = Align.Center;
        parent.Add(row);
        return row;
    }

    static Button ActionButton(VisualElement parent, string text, Action action, bool primary = false)
    {
        var button = new Button(action) { text = text };
        if (primary) button.AddToClassList("rpc-primary");
        parent.Add(button);
        return button;
    }

    static TextField TextInput(VisualElement parent, string label, string value, Action<string> change)
    {
        var field = new TextField(label) { value = value ?? "", isDelayed = true };
        field.style.flexGrow = 1;
        field.style.minWidth = 110;
        if (!string.IsNullOrEmpty(label)) field.labelElement.style.minWidth = 70;
        field.RegisterValueChangedCallback(e => change(e.newValue));
        parent.Add(field);
        return field;
    }

    static void NumberInput(VisualElement parent, string label, int value, Action<int> change)
    {
        var field = new IntegerField(label) { value = value, isDelayed = true };
        field.labelElement.style.minWidth = 70;
        field.RegisterValueChangedCallback(e => change(e.newValue));
        parent.Add(field);
    }

    static Foldout ParamsUI(VisualElement parent, string name, List<RPCParamItem> items, Action save)
    {
        var fold = new Foldout { text = name, value = false };
        parent.Add(fold);
        void Refresh()
        {
            fold.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                int index = i;
                var item = items[i];
                var row = Row(fold);
                var enabled = new Toggle { value = item.enabled, tooltip = "启用参数" };
                enabled.RegisterValueChangedCallback(e => { item.enabled = e.newValue; save(); });
                row.Add(enabled);
                TextInput(row, null, item.key, value => { item.key = value; save(); }).tooltip = "参数名";
                TextInput(row, null, item.value, value => { item.value = value; save(); }).tooltip = "参数值";
                void Move(int to) { (items[index], items[to]) = (items[to], items[index]); save(); Refresh(); }
                ActionButton(row, "↑", () => Move(index - 1)).SetEnabled(index > 0);
                ActionButton(row, "↓", () => Move(index + 1)).SetEnabled(index + 1 < items.Count);
                ActionButton(row, "移除", () => { items.RemoveAt(index); save(); Refresh(); });
            }
            ActionButton(fold, "添加参数", () => { items.Add(new RPCParamItem()); save(); Refresh(); });
        }
        Refresh();
        return fold;
    }

    static void LogsUI(VisualElement parent, string heading, Func<List<LogEntry>> source, Action clear, Action<VisualElement, Action> addFilters = null, Func<LogEntry, bool> match = null)
    {
        var card = Card(parent);
        card.style.flexGrow = 1;
        card.style.minHeight = 0;
        card.style.marginBottom = 8;
        card.AddToClassList("rpc-console");
        var headingRow = Row(card);
        var title = new Label(heading);
        title.AddToClassList("rpc-inline-heading");
        headingRow.Add(title);
        var summary = new Label { pickingMode = PickingMode.Ignore };
        summary.AddToClassList("rpc-caption");
        headingRow.Add(summary);
        var controls = Row(card);
        controls.style.flexShrink = 0;
        var search = new TextField("搜索") { tooltip = "按日志内容搜索" };
        search.labelElement.style.minWidth = 36;
        search.style.flexGrow = 1;
        search.style.minWidth = 145;
        controls.Add(search);
        ActionButton(controls, "清理日志", clear);
        var list = new ListView { virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight, selectionType = SelectionType.None };
        list.showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly;
        list.AddToClassList("rpc-log-list");
        list.style.flexGrow = 1;
        list.style.flexBasis = 0;
        list.style.minHeight = 0;
        card.Add(list);
        var rows = new List<LogEntry>();
        list.itemsSource = rows;
        list.makeItem = () =>
        {
            var row = new VisualElement();
            row.AddToClassList("rpc-log-row");
            row.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                if (row.userData is string text)
                    evt.menu.AppendAction("复制日志", _ => GUIUtility.systemCopyBuffer = text);
            }));
            var time = new Label { name = "time" };
            time.AddToClassList("rpc-log-time");
            row.Add(time);
            var message = new Label { name = "message", enableRichText = false };
#if UNITY_6000_0_OR_NEWER
            message.selection.isSelectable = true;
#endif
            message.AddToClassList("rpc-log-message");
            row.Add(message);
            return row;
        };
        list.bindItem = (row, i) =>
        {
            var entry = rows[i];
            string text = entry.message ?? string.Empty;
            row.userData = text;
            bool stamped = text.Length >= 10 && text[0] == '[' && text[3] == ':' && text[6] == ':' && text[9] == ']';
            var time = row.Q<Label>("time");
            time.text = stamped ? text.Substring(1, 8) : string.Empty;
            time.style.display = stamped ? DisplayStyle.Flex : DisplayStyle.None;
            row.Q<Label>("message").text = stamped ? text.Substring(10) : text;
            row.EnableInClassList("rpc-warning", entry.type == LogType.Warning);
            row.EnableInClassList("rpc-error", entry.type == LogType.Error || entry.type == LogType.Exception || entry.type == LogType.Assert);
        };
        list.unbindItem = (row, _) => row.userData = null;
        List<LogEntry> previous = null;
        int count = -1;
        LogEntry last = null;
        void Refresh()
        {
            var entries = source();
            var tail = entries.Count > 0 ? entries[entries.Count - 1] : null;
            if (ReferenceEquals(entries, previous) && count == entries.Count && ReferenceEquals(last, tail)) return;
            previous = entries;
            count = entries.Count;
            last = tail;
            rows.Clear();
            foreach (var entry in entries)
                if ((match == null || match(entry)) && (string.IsNullOrEmpty(search.value) || (entry.message ?? "").IndexOf(search.value, StringComparison.OrdinalIgnoreCase) >= 0))
                    rows.Add(entry);
            summary.text = rows.Count == 0 ? (count == 0 ? "暂无日志" : "没有匹配的日志") : $"{rows.Count} 条";
            list.style.display = rows.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            list.RefreshItems();
        }
        void Invalidate() { count = -1; Refresh(); }
        addFilters?.Invoke(controls, Invalidate);
        search.RegisterValueChangedCallback(_ => Invalidate());
        card.schedule.Execute(Refresh).Every(250);
        Refresh();
    }

    private enum Mode { Client, Server }
    private enum LogFilter { All, Normal, Error }
    private class LogEntry
    {
        public string message;
        public LogType type;
    }
    private enum RPCCmdId
    {
        GetStatus,
        ExcuteRemote,
    }
    private class RPCCommand
    {
        public int cmd;
        public string requestId;
        public string remote;
        public Dictionary<string, string> paramItems = new();
        public string methodName;
        public string verifyCode;
    }
    private class RPCResult
    {
        public int cmd;
        public string requestId;
        public int code = -1;
        public string message;
        public List<string> methods = new();
        public Dictionary<string, string> envVar = new();
        public RemoteExcuteInfo currentExcuteInfo = new();
    }
    class RemoteExcuteInfo
    {
        public long revision;
        public bool isExecuting;
        public string remote;
        public List<string> methods = new();
        public int currentMethodIndex;
        public int totalMethodCount;

        public RemoteExcuteInfo WithProgress(int index, bool executing)
        {
            var next = (RemoteExcuteInfo)MemberwiseClone();
            next.revision++;
            next.currentMethodIndex = index;
            next.isExecuting = executing;
            return next;
        }
    }

    const int MaxFrameBytes = 4 * 1024 * 1024;

    static byte[] EncodeFrame(string json)
    {
        int length = Encoding.UTF8.GetByteCount(json);
        if (length > MaxFrameBytes) return null;
        var frame = new byte[length + 4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame, length);
        Encoding.UTF8.GetBytes(json, 0, json.Length, frame, 4);
        return frame;
    }

    static async Task<string> ReadFrame(System.Net.Sockets.NetworkStream stream, byte[] header)
    {
        if (!await ReadFrameBytes(stream, header, header.Length).ConfigureAwait(false)) return null;
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxFrameBytes) return null;
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
        try
        {
            return await ReadFrameBytes(stream, buffer, length).ConfigureAwait(false)
                ? Encoding.UTF8.GetString(buffer, 0, length) : null;
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    static async Task<bool> ReadFrameBytes(System.Net.Sockets.NetworkStream stream, byte[] buffer, int count)
    {
        if (count <= 0 || count > buffer.Length) return false;
        for (int offset = 0; offset < count;)
        {
            int read = await stream.ReadAsync(buffer, offset, count - offset).ConfigureAwait(false);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }
}
