using Newtonsoft.Json;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;

partial class RPCWindow
{
    internal class RPCWindow_Client
    {
        string path = $"{Application.dataPath}/../ProjectSettings/RPCConfig.json";

        RPCWindow window;
        bool isDisposed = false;
        RPCConfig cfg = new();
        readonly List<LogEntry> logs = new();
        int _selectedTabIndex = 0;
        LogFilter _logFilter = LogFilter.All;
        string _selectedLogTabId = null;
        string configOnDisk;
        string rejectedConfig;
        bool reloadRequired;
        double nextConfigCheck;
        readonly Dictionary<(string tab, string entry, string section), bool> expanded = new();

        public RPCWindow_Client(RPCWindow window)
        {
            this.window = window;

            CheckConfig();
        }

        string ReadConfig()
        {
            try { return File.ReadAllText(path); }
            catch (FileNotFoundException) { return null; }
        }

        public void CheckConfig()
        {
            if (isDisposed || EditorApplication.timeSinceStartup < nextConfigCheck) return;
            nextConfigCheck = EditorApplication.timeSinceStartup + 0.5;
            string json;
            try { json = ReadConfig(); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            if (!reloadRequired && json == configOnDisk) return;
            RPCConfig incoming;
            try
            {
                incoming = json == null ? new RPCConfig() : JsonConvert.DeserializeObject<RPCConfig>(json);
                if (incoming?.tabs == null || incoming.clientGlobalParams == null ||
                    incoming.tabs.Any(tab => tab?.serverEntries == null ||
                        tab.serverEntries.Any(entry => entry?.paramItems == null)))
                    throw new JsonSerializationException("配置结构无效");
            }
            catch (JsonException e)
            {
                if (rejectedConfig != json) Debug.LogWarning($"读取 RPCConfig.json 失败，保留当前配置: {e.Message}");
                rejectedConfig = json;
                return;
            }

            string selected = cfg.tabs.ElementAtOrDefault(_selectedTabIndex)?.id;
            var previous = cfg;
            cfg = incoming;
            configOnDisk = json;
            rejectedConfig = null;
            reloadRequired = false;
            _selectedTabIndex = Mathf.Max(0, cfg.tabs.FindIndex(tab => tab.id == selected));
            if (!cfg.tabs.Exists(tab => tab.id == _selectedLogTabId)) _selectedLogTabId = null;
            var retained = new HashSet<ServerEntry>();
            foreach (var tab in cfg.tabs)
            {
                var oldTab = previous.tabs.Find(old => old.id == tab.id);
                if (oldTab != null) tab.tabLog = oldTab.tabLog;
                for (int i = 0; i < tab.serverEntries.Count; i++)
                {
                    var entry = tab.serverEntries[i];
                    var old = oldTab?.serverEntries.Find(item => item.id == entry.id && item.ip == entry.ip && item.port == entry.port);
                    if (old != null && retained.Add(old))
                    {
                        old.name = entry.name;
                        old.paramItems = entry.paramItems;
                        old.tab = tab;
                        entry = tab.serverEntries[i] = old;
                    }
                    else entry.Init(this, tab);
                    entry.GetStatus();
                }
            }
            foreach (var entry in previous.tabs.SelectMany(tab => tab.serverEntries))
                if (!retained.Contains(entry)) entry.Dispose();
            if (window.client == this && window._currentMode == Mode.Client && window.workspace != null)
                window.BuildWorkspace();
        }

        void SaveConfigSettings() => TrySaveConfigSettings();

        bool TrySaveConfigSettings()
        {
            string temporaryPath = null;
            try
            {
                var json = JsonConvert.SerializeObject(cfg, Formatting.Indented);
                temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temporaryPath, json);
                if (reloadRequired || ReadConfig() != configOnDisk)
                {
                    reloadRequired = true;
                    nextConfigCheck = 0;
                    Debug.LogWarning("RPCConfig.json 已在外部修改，本次界面编辑未保存，将重新读取磁盘配置。");
                    return false;
                }
                if (configOnDisk == null) File.Move(temporaryPath, path);
                else File.Replace(temporaryPath, path, null);
                configOnDisk = json;
                return true;
            }
            catch (Exception e)
            {
                reloadRequired = true;
                nextConfigCheck = 0;
                Debug.LogError($"保存 RPCConfig.json 失败: {e.Message}");
                return false;
            }
            finally
            {
                if (temporaryPath != null && File.Exists(temporaryPath))
                {
                    try { File.Delete(temporaryPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
        private void AppendLog(string msg, LogType type = LogType.Log, RPCTab tab = null)
        {
            if (string.IsNullOrEmpty(msg)) return;
            msg = $"[{DateTime.Now:HH:mm:ss}]{msg.Trim('\0').Trim()}";
            var entry = new LogEntry() { message = msg, type = type };
            window.actions.Enqueue(() =>
            {
                logs.Add(entry);
                tab?.tabLog.Add(entry);
            });
        }
        public void Dispose()
        {
            isDisposed = true;
            for (int i = 0; i < cfg.tabs.Count; i++)
            {
                for (int j = 0; j < cfg.tabs[i].serverEntries.Count; j++)
                    cfg.tabs[i].serverEntries[j].Dispose();
            }
        }

        public void BuildUI(VisualElement parent, VisualElement logPane)
        {
            var pageSection = Card(parent);
            var globalParameters = ParamsUI(pageSection, "客户端全局参数", cfg.clientGlobalParams, SaveConfigSettings);
            RememberFoldout(globalParameters, (null, null, globalParameters.text));
            var pages = new VisualElement();
            pageSection.Add(pages);
            var servers = new VisualElement();
            var connections = Card(parent);
            var serverList = new Foldout();
            serverList.AddToClassList("rpc-server-list");
            serverList.RegisterValueChangedCallback(e =>
            {
                if (e.target == serverList && cfg.tabs.Count > 0)
                    expanded[(cfg.tabs[_selectedTabIndex].id, null, "servers")] = e.newValue;
            });
            connections.Add(serverList);
            serverList.Add(servers);
            void RefreshPages()
            {
                pages.Clear();
                servers.Clear();
                var current = cfg.tabs.Count == 0 ? null : cfg.tabs[_selectedTabIndex];
                bool defaultOpen = EditorPrefs.GetBool(window.GetCombineKey("RPC_ServerListExpanded"), true);
                serverList.SetValueWithoutNotify(current != null &&
                    expanded.TryGetValue((current.id, null, "servers"), out bool open) ? open : defaultOpen);
                serverList.text = $"服务器连接（{current?.serverEntries.Count ?? 0}）";
                BuildPageTabs(pages, RefreshPages);
                if (current == null)
                {
                    servers.Add(new Label("点击服务器页旁的 + 新建第一页。"));
                    return;
                }
                var remote = TextInput(pages, "Remote", current.remote, value =>
                {
                    current.remote = value;
                    SaveConfigSettings();
                    foreach (var entry in current.serverEntries) entry.GetStatus();
                });
                remote.tooltip = "当前服务器页要执行的 Remote 名称";
                var buttons = Row(servers);
                ActionButton(buttons, "添加服务器", () =>
                {
                    var entry = new ServerEntry { id = Guid.NewGuid().ToString("N") };
                    entry.Init(this, current);
                    current.serverEntries.Add(entry);
                    SaveConfigSettings();
                    RefreshPages();
                    entry.GetStatus();
                });
                ActionButton(buttons, "Ping 服务器", () =>
                {
                    foreach (var entry in current.serverEntries) Ping(entry);
                }).SetEnabled(current.serverEntries.Count > 0);
                var executeAll = ActionButton(buttons, "执行全部 Remote", () =>
                {
                    if (!HasRemote(current)) return;
                    foreach (var entry in current.serverEntries) entry.ExcuteRemote(null);
                });
                void RefreshExecuteAll() => executeAll.SetEnabled(current.serverEntries.Any(entry => entry.CanExecute));
                RefreshExecuteAll();
                executeAll.schedule.Execute(RefreshExecuteAll).Every(250);
                for (int i = 0; i < current.serverEntries.Count; i++)
                    BuildEntry(servers, current, i, RefreshPages);
            }
            RefreshPages();
            LogsUI(logPane, "客户端响应日志", () =>
                cfg.tabs.Find(tab => tab.id == _selectedLogTabId)?.tabLog ?? logs, () =>
                {
                    logs.Clear();
                    foreach (var tab in cfg.tabs) tab.tabLog.Clear();
                }, (controls, refresh) =>
                {
                    var filter = new PopupField<string>(new List<string> { "全部级别", "普通", "错误" }, (int)_logFilter);
                    filter.tooltip = "按日志级别筛选";
                    filter.RegisterValueChangedCallback(_ => { _logFilter = (LogFilter)filter.index; refresh(); });
                    controls.Add(filter);
                    var source = new PopupField<string>(new List<string> { "全部来源" }, 0) { tooltip = "按服务器页筛选" };
                    controls.Add(source);
                    var sources = new List<RPCTab>();
                    void UpdateSources()
                    {
                        if (sources.SequenceEqual(cfg.tabs)) return;
                        sources = cfg.tabs.ToList();
                        source.choices = new[] { "全部来源" }.Concat(sources.Select((tab, i) => $"{i + 1} · {tab.tabName}")).ToList();
                        source.index = sources.FindIndex(tab => tab.id == _selectedLogTabId) + 1;
                    }
                    source.RegisterValueChangedCallback(_ =>
                    {
                        _selectedLogTabId = source.index > 0 ? sources[source.index - 1].id : null;
                        refresh();
                    });
                    controls.schedule.Execute(UpdateSources).Every(250);
                    UpdateSources();
                }, entry => _logFilter switch
                {
                    LogFilter.Error => entry.type == LogType.Error || entry.type == LogType.Exception || entry.type == LogType.Assert,
                    LogFilter.Normal => entry.type != LogType.Error && entry.type != LogType.Exception && entry.type != LogType.Assert,
                    _ => true
                });
        }

        void BuildPageTabs(VisualElement pages, Action refresh)
        {
            var tabs = Row(pages);
            tabs.AddToClassList("rpc-tabs");
            var heading = new Label("服务器页");
            heading.AddToClassList("rpc-tabs-label");
            tabs.Add(heading);

            foreach (var tab in cfg.tabs)
            {
                var item = new VisualElement();
                item.AddToClassList("rpc-tab-item");
                item.EnableInClassList("rpc-selected", tab == cfg.tabs[_selectedTabIndex]);
                tabs.Add(item);
                var button = ActionButton(item, tab.tabName, () =>
                {
                    int index = cfg.tabs.IndexOf(tab);
                    if (index == _selectedTabIndex) return;
                    _selectedTabIndex = index;
                    refresh();
                });
                button.AddToClassList("rpc-page-tab");
                button.tooltip = tab.tabName;
                button.enableRichText = false;
                var close = ActionButton(item, "×", () => DeletePage(tab, refresh));
                close.AddToClassList("rpc-tab-close");
                close.tooltip = $"删除服务器页「{tab.tabName}」";
                item.AddManipulator(new ContextualMenuManipulator(evt =>
                    evt.menu.AppendAction("删除此页…", _ => DeletePage(tab, refresh))));
                button.schedule.Execute(() =>
                {
                    var running = tab.serverEntries.Where(entry => entry.info.isExecuting)
                        .Select(entry => $"{entry.info.currentMethodIndex + 1}/{entry.info.totalMethodCount}");
                    string progress = string.Join(" · ", running);
                    button.text = string.IsNullOrEmpty(progress) ? tab.tabName : $"{tab.tabName}  {progress}";
                }).Every(250);
            }

            var add = new Button { text = "+", tooltip = "新建服务器页" };
            add.AddToClassList("rpc-add-page");
            tabs.Add(add);
            var editor = Row(pages);
            editor.AddToClassList("rpc-page-editor");
            editor.style.display = DisplayStyle.None;
            var name = new TextField("页名");
            editor.Add(name);
            void Create()
            {
                if (string.IsNullOrWhiteSpace(name.value)) return;
                cfg.tabs.Add(new RPCTab { id = Guid.NewGuid().ToString("N"), tabName = name.value.Trim() });
                _selectedTabIndex = cfg.tabs.Count - 1;
                SaveConfigSettings();
                refresh();
            }
            void Cancel()
            {
                editor.style.display = DisplayStyle.None;
                add.Focus();
            }
            var confirm = ActionButton(editor, "创建", Create, true);
            ActionButton(editor, "取消", Cancel);
            name.RegisterValueChangedCallback(evt => confirm.SetEnabled(!string.IsNullOrWhiteSpace(evt.newValue)));
            name.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Escape) Cancel();
                else if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) Create();
                else return;
                evt.StopPropagation();
            });
            add.clicked += () =>
            {
                if (editor.style.display.value == DisplayStyle.None)
                {
                    int number = cfg.tabs.Count + 1;
                    while (cfg.tabs.Exists(tab => tab.tabName == $"页{number}")) number++;
                    name.value = $"页{number}";
                    editor.style.display = DisplayStyle.Flex;
                }
                name.schedule.Execute(() => { name.Focus(); name.SelectAll(); });
            };
        }

        void DeletePage(RPCTab tab, Action refresh)
        {
            string message = $"确定删除服务器页「{tab.tabName}」吗？";
            if (tab.serverEntries.Count > 0)
                message += $"\n此页的 {tab.serverEntries.Count} 条连接配置也会删除。";
            if (tab.serverEntries.Exists(entry => entry.info.isExecuting))
                message += "\n服务器上正在运行的任务会继续执行。";
            if (!EditorUtility.DisplayDialog("删除服务器页", message, "删除", "取消")) return;

            int index = cfg.tabs.IndexOf(tab);
            cfg.tabs.RemoveAt(index);
            if (!TrySaveConfigSettings())
            {
                cfg.tabs.Insert(index, tab);
                return;
            }
            foreach (var entry in tab.serverEntries) RemoveEntry(entry);
            if (index <= _selectedTabIndex) _selectedTabIndex = Mathf.Max(0, _selectedTabIndex - 1);
            if (_selectedLogTabId == tab.id) _selectedLogTabId = null;
            refresh();
        }

        void RemoveEntry(ServerEntry entry)
        {
            EditorPrefs.DeleteKey($"{window.GetCombineKey("RPC_VerifyCode")}_{entry.id}");
            entry.Dispose();
        }

        static bool HasRemote(RPCTab tab)
        {
            if (!string.IsNullOrWhiteSpace(tab.remote)) return true;
            EditorUtility.DisplayDialog("无法执行", "请填写当前页的 Remote 名称。", "确定");
            return false;
        }

        static void Ping(ServerEntry entry) => entry.GetStatus();

        void BuildEntry(VisualElement parent, RPCTab tab, int index, Action refresh)
        {
            var entry = tab.serverEntries[index];
            var card = new VisualElement();
            parent.Add(card);
            card.AddToClassList("rpc-connection");
            var header = Row(card);
            var title = new Label(entry.name) { tooltip = entry.name, enableRichText = false };
            title.AddToClassList("rpc-connection-name");
            header.Add(title);
            var status = new Label();
            status.AddToClassList("rpc-status");
            var endpoint = new Label($"{entry.ip}:{entry.port}");
            endpoint.AddToClassList("rpc-caption");
            header.Add(endpoint);
            header.Add(status);
            var actions = Row(header);
            actions.AddToClassList("rpc-entry-actions");
            var details = Row(card);
            var settings = EntryFoldout(details, "连接设置");
            RememberFoldout(settings, tab, entry);
            TextInput(settings, "名称", entry.name, value => { title.tooltip = title.text = entry.name = value; SaveConfigSettings(); });
            void Move(int other)
            {
                (tab.serverEntries[index], tab.serverEntries[other]) = (tab.serverEntries[other], tab.serverEntries[index]);
                SaveConfigSettings();
                refresh();
            }
            var ordering = new VisualElement();
            ordering.style.flexDirection = FlexDirection.Row;
            ActionButton(ordering, "上移", () => Move(index - 1)).SetEnabled(index > 0);
            ActionButton(ordering, "下移", () => Move(index + 1)).SetEnabled(index + 1 < tab.serverEntries.Count);
            void EndpointChanged()
            {
                endpoint.text = $"{entry.ip}:{entry.port}";
                SaveConfigSettings();
                entry.GetStatus();
            }
            TextInput(settings, "地址", entry.ip, value => { entry.ip = value; EndpointChanged(); });
            NumberInput(settings, "端口", entry.port, value => { entry.port = value; EndpointChanged(); });
            TextInput(settings, "校验码", entry.verifyCode, value =>
            {
                entry.verifyCode = value;
                EditorPrefs.SetString($"{window.GetCombineKey("RPC_VerifyCode")}_{entry.id}", value);
            });
            settings.Add(ordering);
            RememberFoldout(ParamsUI(settings, "重载参数", entry.paramItems, SaveConfigSettings), tab, entry);
            var environment = new Foldout { text = "环境变量", value = false };
            RememberFoldout(environment, tab, entry);
            settings.Add(environment);
            var methods = EntryFoldout(details, "远程函数");
            RememberFoldout(methods, tab, entry);
            ActionButton(actions, "Ping", () => Ping(entry));
            var execute = ActionButton(actions, "执行 Remote", () =>
            {
                if (HasRemote(tab)) entry.ExcuteRemote(null);
            }, true);
            var remove = ActionButton(actions, "删除", () =>
            {
                string message = $"确定从「{tab.tabName}」删除连接「{entry.name}」吗？\n地址：{entry.ip}:{entry.port}";
                if (entry.info.isExecuting) message += "\n服务器上正在运行的任务会继续执行。";
                if (!EditorUtility.DisplayDialog("删除服务器连接", message, "删除", "取消")) return;
                tab.serverEntries.Remove(entry);
                if (!TrySaveConfigSettings())
                {
                    tab.serverEntries.Insert(index, entry);
                    return;
                }
                RemoveEntry(entry);
                refresh();
            });
            remove.tooltip = "删除此连接配置";
            remove.AddToClassList("rpc-entry-delete");
            var progress = new ProgressBar { lowValue = 0, highValue = 1 };
            card.Add(progress);
            Dictionary<string, string> lastEnvironment = null;
            List<string> lastMethods = null;
            void Refresh()
            {
                bool connected = entry.tcp != null && entry.tcp.Connected;
                status.text = connected && entry.hasStatus ? "● 已连接" : entry.statusTimedOut
                    ? "状态查询超时" : connected ? "同步中" : "○ 未连接";
                status.EnableInClassList("rpc-online", connected && entry.hasStatus);
                status.EnableInClassList("rpc-offline", !connected);
                bool running = entry.info.isExecuting;
                execute.SetEnabled(entry.CanExecute);
                methods.SetEnabled(entry.CanExecute);
                progress.style.display = running ? DisplayStyle.Flex : DisplayStyle.None;
                if (running)
                {
                    progress.value = (float)entry.info.currentMethodIndex / Math.Max(1, entry.info.totalMethodCount);
                    var state = entry.info;
                    string name = state.methods?.ElementAtOrDefault(state.currentMethodIndex);
                    progress.title = $"{state.currentMethodIndex + 1} / {state.totalMethodCount}   {state.remote} · {name}";
                }
                if (!ReferenceEquals(lastEnvironment, entry.remoteEnvVar))
                {
                    lastEnvironment = entry.remoteEnvVar;
                    environment.Clear();
                    if (lastEnvironment != null)
                        foreach (var item in lastEnvironment)
                            TextInput(environment, item.Key, item.Value, _ => { }).isReadOnly = true;
                }
                if (!ReferenceEquals(lastMethods, entry.remoteMethods))
                {
                    lastMethods = entry.remoteMethods;
                    methods.Clear();
                    if (lastMethods != null)
                        foreach (string method in lastMethods)
                            ActionButton(methods, method, () => { if (HasRemote(tab)) entry.ExcuteRemote(method); });
                }
            }
            card.schedule.Execute(Refresh).Every(250);
            Refresh();
        }

        void RememberFoldout(Foldout fold, RPCTab tab, ServerEntry entry) =>
            RememberFoldout(fold, (tab.id, entry.id, fold.text));

        void RememberFoldout(Foldout fold, (string tab, string entry, string section) key)
        {
            if (expanded.TryGetValue(key, out bool open)) fold.value = open;
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target == fold) expanded[key] = e.newValue;
            });
        }

        static Foldout EntryFoldout(VisualElement row, string title)
        {
            var fold = new Foldout { text = title, value = false };
            fold.AddToClassList("rpc-entry-fold");
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target == fold) fold.EnableInClassList("rpc-expanded", e.newValue);
            });
            row.Add(fold);
            return fold;
        }


        class RPCConfig
        {
            public List<RPCParamItem> clientGlobalParams = new();
            public List<RPCTab> tabs = new();

        }
        [Serializable]
        private class RPCTab
        {
            public string id;
            public string tabName = "页签";
            public string remote = "remote";
            public List<ServerEntry> serverEntries = new List<ServerEntry>();

            [NonSerialized] public List<LogEntry> tabLog = new List<LogEntry>();
        }

        [Serializable]
        class ServerEntry
        {
            public string id = "";
            public string name = "服务器";
            public string ip = "127.0.0.1";
            public int port = 8888;
            public List<RPCParamItem> paramItems = new();

            [NonSerialized] public RPCWindow_Client client;
            [NonSerialized] public RPCTab tab;
            [NonSerialized] public bool isDisposed = false;
            [NonSerialized] public RemoteExcuteInfo info = new();
            [NonSerialized] public bool hasStatus;
            [NonSerialized] public string verifyCode = "";
            [NonSerialized] public List<string> remoteMethods = new List<string>();
            [NonSerialized] public Dictionary<string, string> remoteEnvVar = new();
            [NonSerialized] public TcpClient tcp;
            [NonSerialized] Dictionary<string, TaskCompletionSource<RPCResult>> waiter = new();
            readonly SemaphoreSlim connecting = new(1, 1);
            readonly SemaphoreSlim writing = new(1, 1);
            string connectedHost;
            int connectedPort;
            string latestStatusRequest;
            bool syncing;
            [NonSerialized] public bool statusTimedOut;
            [JsonIgnore] public bool CanExecute => hasStatus && !info.isExecuting && tcp?.Connected == true &&
                connectedHost == ip && connectedPort == port;

            public void Init(RPCWindow_Client client, RPCTab tab)
            {
                this.client = client;
                this.tab = tab;
                verifyCode = EditorPrefs.GetString($"{client.window.GetCombineKey("RPC_VerifyCode")}_{id}");
            }
            async Task Connect()
            {
                await connecting.WaitAsync();
                try
                {
                    string host = ip;
                    int targetPort = port;
                    if (isDisposed || (tcp?.Connected == true && connectedPort == targetPort &&
                        string.Equals(connectedHost, host, StringComparison.OrdinalIgnoreCase))) return;
                    Disconnect();
                    var socket = new TcpClient();
                    try
                    {
                        using var timeout = new CancellationTokenSource();
                        Task attempt = socket.ConnectAsync(host, targetPort);
                        if (await Task.WhenAny(attempt, Task.Delay(5000, timeout.Token)) != attempt)
                        {
                            _ = attempt.ContinueWith(task => { _ = task.Exception; },
                                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                            return;
                        }
                        timeout.Cancel();
                        await attempt;
                        if (isDisposed || ip != host || port != targetPort) return;
                        tcp = socket;
                        connectedHost = host;
                        connectedPort = targetPort;
                        ReceiveLoop(socket);
                    }
                    catch (SocketException) { }
                    catch (ArgumentException) { }
                    finally { if (!ReferenceEquals(socket, tcp)) socket.Dispose(); }
                }
                finally { connecting.Release(); }
            }
            async void ReceiveLoop(TcpClient tcp)
            {
                var header = new byte[4];
                while (tcp.Connected)
                {
                    try
                    {
                        // Keep socket ownership, pending requests and UI state on the editor thread.
                        var stream = tcp.GetStream();
                        string json = await ReadFrame(stream, header);
                        if (json == null) break;
                        if (!ReferenceEquals(this.tcp, tcp)) return;
                        try
                        {
                            var result = JsonConvert.DeserializeObject<RPCResult>(json);
                            bool statusReply = result.cmd == (int)RPCCmdId.GetStatus && result.requestId != null &&
                                (result.requestId == latestStatusRequest || waiter.ContainsKey(result.requestId));
                            if (result.code == -1 && (statusReply || result.cmd == (int)RPCCmdId.ExcuteRemote) &&
                                result.currentExcuteInfo != null && result.currentExcuteInfo.revision >= info.revision)
                            {
                                info = result.currentExcuteInfo;
                                hasStatus = true;
                                statusTimedOut = false;
                            }
                            if (statusReply && result.requestId == latestStatusRequest && result.code == -1)
                            {
                                remoteMethods = result.methods ?? new List<string>();
                                remoteEnvVar = result.envVar;
                            }
                            if (!string.IsNullOrEmpty(result.requestId) && waiter.TryGetValue(result.requestId, out var tcs))
                            {
                                waiter.Remove(result.requestId);
                                tcs.SetResult(result);
                            }
                            if (result.code != -1)
                                client.AppendLog(result.message, (LogType)result.code, tab);
                        }
                        catch (Exception e)
                        {
                            client.AppendLog($"[{name}] 解析数据异常: {json}", LogType.Error, tab);
                        }
                    }
                    catch (Exception)
                    {
                        break;
                    }
                }
                if (!ReferenceEquals(this.tcp, tcp)) return;
                Disconnect();
                client.AppendLog($"[{name}] 服务器断开连接", LogType.Log, tab);
                GetStatus();
            }
            void Disconnect()
            {
                var socket = tcp;
                tcp = null;
                socket?.Dispose();
                foreach (var pending in waiter.Values) pending.TrySetResult(null);
                waiter.Clear();
                info = new();
                hasStatus = false;
                latestStatusRequest = null;
                remoteMethods = new();
                remoteEnvVar = new();
            }
            public void Dispose()
            {
                isDisposed = true;
                Disconnect();
            }
            public async void GetStatus()
            {
                if (isDisposed || syncing) return;
                syncing = true;
                try
                {
                    int retryDelay = 500;
                    while (!isDisposed)
                    {
                        string host = ip;
                        int targetPort = port;
                        string remote = tab.remote;
                        await RequestStatus(remote);
                        if (host != ip || targetPort != port || remote != tab.remote) continue;
                        if (hasStatus && tcp?.Connected == true) break;
                        await Task.Delay(retryDelay);
                        retryDelay = Math.Min(retryDelay * 2, 5000);
                    }
                }
                finally { syncing = false; }
            }

            async Task RequestStatus(string remote)
            {
                RPCCommand cmd = new RPCCommand() { cmd = (int)RPCCmdId.GetStatus, remote = remote };
                for (int i = 0; i < client.cfg.clientGlobalParams.Count; i++)
                {
                    if (client.cfg.clientGlobalParams[i].enabled)
                        cmd.paramItems[client.cfg.clientGlobalParams[i].key] = client.cfg.clientGlobalParams[i].value;
                }
                for (int i = 0; i < paramItems.Count; i++)
                {
                    if (paramItems[i].enabled)
                        cmd.paramItems[paramItems[i].key] = paramItems[i].value;
                }
                await Send(cmd);
            }
            public async void ExcuteRemote(string method)
            {
                if (isDisposed || !CanExecute)
                    return;
                RPCCommand cmd = new RPCCommand() { cmd = (int)RPCCmdId.ExcuteRemote, remote = tab.remote, methodName = method, verifyCode = this.verifyCode };
                for (int i = 0; i < client.cfg.clientGlobalParams.Count; i++)
                {
                    if (client.cfg.clientGlobalParams[i].enabled)
                        cmd.paramItems[client.cfg.clientGlobalParams[i].key] = client.cfg.clientGlobalParams[i].value;
                }
                for (int i = 0; i < paramItems.Count; i++)
                {
                    if (paramItems[i].enabled)
                        cmd.paramItems[paramItems[i].key] = paramItems[i].value;
                }
                await Send(cmd);
            }

            async Task<RPCResult> Send(RPCCommand cmd)
            {
                if (cmd.cmd == (int)RPCCmdId.GetStatus) await Connect();
                else if (!CanExecute) return null;
                var socket = tcp;
                if (socket?.Connected != true)
                {
                    if (cmd.cmd != (int)RPCCmdId.GetStatus)
                        client.AppendLog($"[{name}] 设备不在线", LogType.Error, tab);
                    return null;
                }
                else
                {
                    cmd.requestId = Guid.NewGuid().ToString("N");
                    if (cmd.cmd == (int)RPCCmdId.GetStatus) latestStatusRequest = cmd.requestId;
                    var tmp = EncodeFrame(JsonConvert.SerializeObject(cmd));
                    if (tmp == null)
                    {
                        client.AppendLog($"[{name}] 请求超过 4 MiB", LogType.Error, tab);
                        return null;
                    }

                    var reply = new TaskCompletionSource<RPCResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    waiter.Add(cmd.requestId, reply);
                    try
                    {
                        using var writeTimeout = new CancellationTokenSource(5000);
                        await writing.WaitAsync(writeTimeout.Token);
                        try { await socket.GetStream().WriteAsync(tmp, 0, tmp.Length, writeTimeout.Token); }
                        finally { writing.Release(); }
                        using var timeout = new CancellationTokenSource();
                        if (await Task.WhenAny(reply.Task, Task.Delay(5000, timeout.Token)) == reply.Task)
                        {
                            timeout.Cancel();
                            return await reply.Task;
                        }
                        if (cmd.cmd == (int)RPCCmdId.GetStatus && !hasStatus && ReferenceEquals(tcp, socket))
                        {
                            statusTimedOut = true;
                            Disconnect();
                        }
                        return null;
                    }
                    catch (Exception e) when (e is IOException || e is InvalidOperationException || e is OperationCanceledException)
                    {
                        if (ReferenceEquals(tcp, socket))
                        {
                            Disconnect();
                            GetStatus();
                        }
                        return null;
                    }
                    finally { waiter.Remove(cmd.requestId); }
                }
            }
        }
    }
}
