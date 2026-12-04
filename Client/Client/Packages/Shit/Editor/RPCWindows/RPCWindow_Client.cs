using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Reflection;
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
        static readonly JsonSerializerSettings jsonSettings = new() { DateParseHandling = DateParseHandling.None, TypeNameHandling = TypeNameHandling.None };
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
                incoming = json == null ? new RPCConfig() : LoadConfig(json);
                if (incoming?.tabs == null ||
                    incoming.tabs.Any(tab => tab?.serverEntries == null ||
                        tab.serverEntries.Any(entry => entry?.overrides == null)))
                    throw new JsonSerializationException("配置结构无效");
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is FormatException || e is InvalidCastException)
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
                        old.overrides = entry.overrides;
                        old.tab = tab;
                        entry = tab.serverEntries[i] = old;
                    }
                    else entry.Init(this, tab);
                    entry.ParametersChanged();
                }
            }
            foreach (var entry in previous.tabs.SelectMany(tab => tab.serverEntries))
                if (!retained.Contains(entry)) entry.Dispose();
            if (window.client == this && window._currentMode == Mode.Client && window.workspace != null)
                window.BuildWorkspace();
        }

        RPCConfig LoadConfig(string json)
        {
            var document = JsonConvert.DeserializeObject<JObject>(json, jsonSettings) ?? throw new JsonSerializationException("RPC 配置为空");
            var config = document.ToObject<RPCConfig>();
            if (config?.tabs == null || !(document[nameof(config.tabs)] is JArray pages))
                throw new JsonSerializationException("RPC 配置缺少页列表");
            for (int i = 0; i < pages.Count; i++)
            {
                var tab = config.tabs[i];
                if (tab?.serverEntries == null || tab.profiles == null || tab.profiles.Any(p => p == null))
                    throw new JsonSerializationException("服务器页配置无效");
                bool legacy = pages[i][nameof(tab.argumentType)] == null;
                string oldName = (string)pages[i]["remote"];
                var groupType = RPCArgumentTypes.LegacyGroup(oldName, null);
                if (legacy) tab.argumentType = RPCArgumentTypes.Id(groupType);
                var args = tab.Arguments;
                var fields = RPCArgumentTypes.Fields(args.GetType()).ToArray();
                if (legacy && document["clientGlobalParams"] is JArray globals)
                    foreach (var item in globals)
                    {
                        var field = Array.Find(fields, f => f.Name == (string)item["key"]);
                        if (field != null && (bool?)item["enabled"] != false && TryLegacyValue(field, item["value"], out var value))
                            field.SetValue(args, value);
                    }
                for (int j = 0; j < tab.serverEntries.Count; j++)
                {
                    var entry = tab.serverEntries[j];
                    if (entry?.overrides == null) throw new JsonSerializationException("服务器连接配置无效");
                    if (legacy)
                    {
                        var source = pages[i][nameof(tab.serverEntries)][j];
                        if (source["paramItems"] is JArray items)
                            foreach (var item in items)
                            {
                                var field = Array.Find(fields, f => f.Name == (string)item["key"]);
                                if (field != null && TryLegacyValue(field, item["value"], out var value))
                                    entry.SetOverride(tab.argumentType, field.Name, RPCArgumentTypes.Token(value), (bool?)item["enabled"] != false);
                            }
                        string code = EditorPrefs.GetString($"{window.GetCombineKey("RPC_VerifyCode")}_{entry.id}", "");
                        if (code.Length > 0) entry.SetOverride(tab.argumentType, nameof(RPCArgs.code), code, true);
                    }
                    foreach (var item in entry.overrides)
                    {
                        if (item == null || item.field == null) throw new JsonSerializationException("重载字段配置无效");
                        if (item.field == RPCArgs.LegacyCode) item.field = nameof(RPCArgs.code);
                        item.value ??= JValue.CreateNull();
                        var field = Array.Find(fields, f => f.Name == item.field);
                        if (item.type == tab.argumentType && field != null)
                            item.value = RPCArgumentTypes.Token(RPCArgumentTypes.ConvertField(field, item.value));
                    }
                }
                if (!legacy && groupType != typeof(RPCArgs))
                {
                    var shared = tab.profiles.Find(profile => profile.GetType() == groupType.BaseType);
                    if (shared != null) tab.CopyProfile(shared, groupType);
                    if (args.GetType() == groupType.BaseType) tab.argumentType = RPCArgumentTypes.Id(groupType);
                }
            }
            return config;
        }

        static bool TryLegacyValue(FieldInfo field, JToken token, out object value)
        {
            value = null;
            if (token == null || (field.FieldType != typeof(string) && token.Type == JTokenType.String && (string)token == "")) return false;
            value = RPCArgumentTypes.ConvertField(field, token);
            return true;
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
                BuildPageParameters(pages, current, RefreshPages);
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
                var executeAll = ActionButton(buttons, "所有连接执行本组", () =>
                {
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

        void BuildPageParameters(VisualElement parent, RPCTab tab, Action refresh)
        {
            var args = tab.Arguments;
            var types = RPCArgumentTypes.All;
            var row = Row(parent);
            var picker = new PopupField<Type>("参数类型", types.ToList(), Array.IndexOf(types, args.GetType()),
                type => type.FullName, type => type.FullName);
            picker.style.flexGrow = 1;
            row.Add(picker);
            AddParameterClipboard(row, tab, null, refresh);
            picker.RegisterValueChangedCallback(e =>
            {
                tab.SelectArgumentType(e.newValue);
                if (!TrySaveConfigSettings()) return;
                foreach (var entry in tab.serverEntries) entry.ParametersChanged();
                refresh();
            });
            var fold = EntryFoldout(parent, "页参数");
            RememberFoldout(fold, (tab.id, null, fold.text));
            foreach (var field in RPCArgumentTypes.Fields(args.GetType()))
                FieldInput(fold, field, field.GetValue(args), value =>
                {
                    field.SetValue(args, value);
                    if (!TrySaveConfigSettings()) return;
                    foreach (var entry in tab.serverEntries) entry.ParametersChanged();
                    refresh();
                });
        }

        void BuildOverrides(Foldout parent, RPCTab tab, ServerEntry entry)
        {
            parent.Clear();
            AddParameterClipboard(Row(parent), tab, entry, () => BuildOverrides(parent, tab, entry));
            var args = tab.Arguments;
            foreach (var field in RPCArgumentTypes.Fields(args.GetType()))
            {
                var row = Row(parent);
                var item = entry.FindOverride(tab.argumentType, field.Name);
                var toggle = new Toggle { value = item?.enabled == true, tooltip = "覆盖此页的字段值" };
                row.Add(toggle);
                var pageValue = field.GetValue(args);
                var value = toggle.value ? RPCArgumentTypes.ConvertField(field, item.value) : pageValue;
                var editor = FieldInput(row, field, value, changed =>
                {
                    entry.SetOverride(tab.argumentType, field.Name, RPCArgumentTypes.Token(changed), true);
                    if (TrySaveConfigSettings()) entry.ParametersChanged();
                });
                editor.SetEnabled(toggle.value);
                toggle.RegisterValueChangedCallback(e =>
                {
                    entry.SetOverride(tab.argumentType, field.Name, item?.value ?? RPCArgumentTypes.Token(pageValue), e.newValue);
                    if (TrySaveConfigSettings()) entry.ParametersChanged();
                    BuildOverrides(parent, tab, entry);
                });
            }
        }

        void AddParameterClipboard(VisualElement row, RPCTab tab, ServerEntry entry, Action refresh)
        {
            ActionButton(row, "复制整组", () => GUIUtility.systemCopyBuffer = CopyParameters(tab, entry))
                .tooltip = entry == null ? "复制当前参数类型和全部页参数" : "复制当前连接的参数和覆盖勾选状态";
            ActionButton(row, "粘贴整组", () =>
            {
                try
                {
                    if (!PasteParameters(tab, entry, GUIUtility.systemCopyBuffer)) return;
                }
                catch (JsonException e)
                {
                    window.ShowNotification(new GUIContent("无法粘贴参数：" + e.Message));
                    return;
                }
                if (entry != null) entry.ParametersChanged();
                else foreach (var connection in tab.serverEntries) connection.ParametersChanged();
                refresh();
            }).tooltip = entry == null ? "应用剪贴板中的参数类型和整组值" : "替换当前连接在本参数类型下的覆盖设置";
        }

        static string CopyParameters(RPCTab tab, ServerEntry entry)
        {
            var fields = entry == null ? RPCArgumentTypes.Write(tab.Arguments) : entry.EffectiveFields();
            var data = new JObject { ["type"] = tab.argumentType, ["fields"] = fields };
            if (entry != null)
            {
                var overrides = new JObject();
                foreach (var item in entry.overrides)
                    if (item.type == tab.argumentType && fields.ContainsKey(item.field))
                        overrides[item.field] = new JObject { [nameof(item.enabled)] = item.enabled, [nameof(item.value)] = item.value.DeepClone() };
                data[nameof(entry.overrides)] = overrides;
            }
            return data.ToString(Formatting.Indented);
        }

        bool PasteParameters(RPCTab tab, ServerEntry entry, string json)
        {
            var data = JsonConvert.DeserializeObject<JObject>(json ?? "", jsonSettings);
            if (data?["type"]?.Type != JTokenType.String || !(data["fields"] is JObject fields))
                throw new JsonSerializationException("请先复制一组 RPC 参数");
            string id = (string)data["type"];
            var type = RPCArgumentTypes.Resolve(id);
            if (entry != null && id != tab.argumentType)
                throw new JsonSerializationException($"连接使用 {tab.Arguments.GetType().Name}，剪贴板为 {type.Name}。可先粘贴到页参数。");
            var members = RPCArgumentTypes.Fields(type).ToDictionary(field => field.Name, StringComparer.Ordinal);
            if (!fields.ContainsKey(nameof(RPCArgs.code)) && fields.TryGetValue(RPCArgs.LegacyCode, out var legacyCode))
            {
                fields.Remove(RPCArgs.LegacyCode);
                fields[nameof(RPCArgs.code)] = legacyCode;
            }
            if (fields.Count != members.Count || members.Keys.Any(name => !fields.ContainsKey(name)))
                throw new JsonSerializationException($"{type.Name} 的字段已变更，请重新复制整组参数");
            var args = RPCArgumentTypes.Read(type, fields);

            if (entry == null)
            {
                var previousProfiles = tab.profiles;
                string previousType = tab.argumentType;
                tab.profiles = previousProfiles.Where(profile => profile.GetType() != type).Append(args).ToList();
                tab.argumentType = id;
                if (TrySaveConfigSettings()) return true;
                tab.profiles = previousProfiles;
                tab.argumentType = previousType;
            }
            else
            {
                // Stage the entire replacement before touching the connection, including disabled overrides.
                var previous = entry.overrides;
                var next = previous.Where(item => item.type != id).ToList();
                if (data.TryGetValue(nameof(entry.overrides), out var saved))
                {
                    if (!(saved is JObject overrides)) throw new JsonSerializationException("覆盖设置格式无效");
                    foreach (var property in overrides.Properties())
                    {
                        string fieldName = property.Name == RPCArgs.LegacyCode ? nameof(RPCArgs.code) : property.Name;
                        if (!members.TryGetValue(fieldName, out var field) || !(property.Value is JObject item) ||
                            item[nameof(FieldOverride.enabled)]?.Type != JTokenType.Boolean || !item.TryGetValue(nameof(FieldOverride.value), out var value))
                            throw new JsonSerializationException($"覆盖字段 {property.Name} 无效");
                        next.Add(new FieldOverride { type = id, field = field.Name, enabled = (bool)item[nameof(FieldOverride.enabled)],
                            value = RPCArgumentTypes.Token(RPCArgumentTypes.ConvertField(field, value)) });
                    }
                }
                else
                {
                    foreach (var field in members.Values)
                        next.Add(new FieldOverride { type = id, field = field.Name, enabled = true, value = RPCArgumentTypes.Token(field.GetValue(args)) });
                }
                entry.overrides = next;
                if (TrySaveConfigSettings()) return true;
                entry.overrides = previous;
            }
            return false;
        }

        static VisualElement FieldInput(VisualElement parent, FieldInfo field, object value, Action<object> change)
        {
            string label = field.Name == nameof(RPCArgs.code) ? "校验码" : field.Name;
            if (field.FieldType == typeof(bool))
            {
                var input = new Toggle(label) { value = (bool)value };
                input.RegisterValueChangedCallback(e => change(e.newValue));
                parent.Add(input);
                return input;
            }
            if (field.FieldType.IsEnum)
            {
                var input = new EnumField(label, (Enum)value);
                input.RegisterValueChangedCallback(e => change(e.newValue));
                parent.Add(input);
                return input;
            }
            if (field.FieldType == typeof(int))
            {
                var input = new IntegerField(label) { value = (int)value, isDelayed = true };
                input.RegisterValueChangedCallback(e => change(e.newValue));
                parent.Add(input);
                return input;
            }
            if (field.FieldType == typeof(string))
                return TextInput(parent, label, (string)value, v => change(v));
            // Structured fields are edited as JSON, including nested classes, arrays and lists.
            string text = RPCArgumentTypes.Token(value).ToString(Formatting.None);
            var json = new TextField(label) { value = text, isDelayed = true, tooltip = field.FieldType.Name + " · JSON" };
            json.RegisterValueChangedCallback(e =>
            {
                object parsed;
                try { parsed = RPCArgumentTypes.ConvertField(field, JToken.Parse(e.newValue)); }
                catch (JsonException error)
                {
                    json.SetValueWithoutNotify(text);
                    Debug.LogWarning($"RPC 参数 {field.Name} 无法保存：{error.Message}");
                    return;
                }
                text = e.newValue;
                change(parsed);
            });
            parent.Add(json);
            return json;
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
            settings.Add(ordering);
            var overrides = EntryFoldout(settings, "重载参数");
            RememberFoldout(overrides, tab, entry);
            BuildOverrides(overrides, tab, entry);
            var queryFields = new Foldout { text = "查询结果", value = false };
            RememberFoldout(queryFields, tab, entry);
            settings.Add(queryFields);
            var methods = EntryFoldout(details, "远程函数");
            RememberFoldout(methods, tab, entry);
            ActionButton(actions, "Ping", () => Ping(entry));
            var execute = ActionButton(actions, "执行本组", () => entry.ExcuteRemote(null), true);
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
            JObject lastQueryResult = null;
            List<string> lastMethods = null;
            void Refresh()
            {
                bool connected = entry.tcp != null && entry.tcp.Connected;
                status.text = entry.statusRejected ? "● 请求被拒绝" : connected && entry.hasStatus ? "● 已连接" : entry.statusTimedOut
                    ? "状态查询超时" : connected ? "同步中" : "○ 未连接";
                status.EnableInClassList("rpc-online", connected && entry.hasStatus);
                status.EnableInClassList("rpc-offline", !connected || entry.statusRejected);
                bool running = entry.info.isExecuting;
                execute.SetEnabled(entry.CanExecute);
                methods.SetEnabled(entry.CanExecute);
                progress.style.display = running ? DisplayStyle.Flex : DisplayStyle.None;
                if (running)
                {
                    progress.value = (float)entry.info.currentMethodIndex / Math.Max(1, entry.info.totalMethodCount);
                    var state = entry.info;
                    string name = state.methods?.ElementAtOrDefault(state.currentMethodIndex);
                    progress.title = $"{state.currentMethodIndex + 1} / {state.totalMethodCount}   {state.GroupName} · {name}";
                }
                if (!ReferenceEquals(lastQueryResult, entry.queryResult))
                {
                    lastQueryResult = entry.queryResult;
                    queryFields.Clear();
                    if (lastQueryResult != null)
                        foreach (var field in lastQueryResult.Properties())
                        {
                            string text = field.Value.Type == JTokenType.String ? (string)field.Value : field.Value.ToString(Formatting.None);
                            queryFields.Add(new TextField(field.Name) { value = text, isReadOnly = true });
                        }
                }
                if (!ReferenceEquals(lastMethods, entry.remoteMethods))
                {
                    lastMethods = entry.remoteMethods;
                    methods.Clear();
                    if (lastMethods != null)
                        foreach (string method in lastMethods)
                            ActionButton(methods, method, () => entry.ExcuteRemote(method));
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


        class FieldOverride
        {
            public string type;
            public string field;
            public bool enabled;
            public JToken value;
        }

        class RPCConfig
        {
            public List<RPCTab> tabs = new();

        }
        private class RPCTab
        {
            public string id;
            public string tabName = "页签";
            public string argumentType = RPCArgumentTypes.Id(typeof(RPCArgs));
            [JsonProperty(ItemConverterType = typeof(RPCArgsConverter))]
            public List<RPCArgs> profiles = new();
            [JsonIgnore] public RPCArgs Arguments
            {
                get
                {
                    var type = RPCArgumentTypes.Resolve(argumentType);
                    var profile = profiles.Find(p => p.GetType() == type);
                    if (profile != null) return profile;
                    profile = RPCArgumentTypes.Create(type);
                    profiles.Add(profile);
                    return profile;
                }
            }
            public void SelectArgumentType(Type type)
            {
                CopyProfile(Arguments, type);
                argumentType = RPCArgumentTypes.Id(type);
            }
            public void CopyProfile(RPCArgs args, Type type)
            {
                if (profiles.Exists(profile => profile.GetType() == type)) return;
                var next = RPCArgumentTypes.Create(type);
                profiles.Add(next);
                string previous = RPCArgumentTypes.Id(args.GetType());
                string target = RPCArgumentTypes.Id(type);
                var oldFields = RPCArgumentTypes.Fields(args.GetType()).ToArray();
                foreach (var field in RPCArgumentTypes.Fields(type))
                {
                    var old = Array.Find(oldFields, f => f.Name == field.Name && f.FieldType == field.FieldType);
                    if (old == null) continue;
                    field.SetValue(next, RPCArgumentTypes.ConvertField(field, RPCArgumentTypes.Token(old.GetValue(args))));
                    foreach (var entry in serverEntries)
                    {
                        var item = entry.FindOverride(previous, old.Name);
                        if (item != null) entry.SetOverride(target, field.Name, item.value.DeepClone(), item.enabled);
                    }
                }
            }
            public List<ServerEntry> serverEntries = new List<ServerEntry>();

            [NonSerialized] public List<LogEntry> tabLog = new List<LogEntry>();
        }

        class ServerEntry
        {
            public string id = "";
            public string name = "服务器";
            public string ip = "127.0.0.1";
            public int port = 8888;
            public List<FieldOverride> overrides = new();
            public FieldOverride FindOverride(string type, string field) => overrides.Find(o => o.type == type && o.field == field);
            public void SetOverride(string type, string field, JToken value, bool enabled)
            {
                var item = FindOverride(type, field);
                if (item == null) overrides.Add(item = new FieldOverride { type = type, field = field });
                item.value = value;
                item.enabled = enabled;
            }

            [NonSerialized] public RPCWindow_Client client;
            [NonSerialized] public RPCTab tab;
            [NonSerialized] public bool isDisposed = false;
            [NonSerialized] public RemoteExcuteInfo info = new();
            [NonSerialized] public bool hasStatus;
            int parameterRevision;
            [NonSerialized] public bool statusRejected;
            [NonSerialized] public List<string> remoteMethods = new List<string>();
            [NonSerialized] public JObject queryResult;
            [NonSerialized] public TcpClient tcp;
            [NonSerialized] Dictionary<string, TaskCompletionSource<RPCResult>> waiter = new();
            readonly SemaphoreSlim connecting = new(1, 1);
            readonly SemaphoreSlim writing = new(1, 1);
            string connectedHost;
            int connectedPort;
            string latestStatusRequest;
            bool syncing;
            [NonSerialized] public bool statusTimedOut;
            [JsonIgnore] public bool CanExecute => hasStatus && remoteMethods.Count > 0 && !info.isExecuting && tcp?.Connected == true &&
                connectedHost == ip && connectedPort == port;

            public void Init(RPCWindow_Client client, RPCTab tab)
            {
                this.client = client;
                this.tab = tab;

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
                            var result = JsonConvert.DeserializeObject<RPCResult>(json, jsonSettings);
                            bool statusReply = result.cmd == (int)RPCCmdId.GetStatus && result.requestId != null &&
                                (result.requestId == latestStatusRequest || waiter.ContainsKey(result.requestId));
                            bool latest = statusReply && result.requestId == latestStatusRequest;
                            if (result.code == -1 && (latest || result.cmd == (int)RPCCmdId.ExcuteRemote) &&
                                result.currentExcuteInfo != null && result.currentExcuteInfo.revision >= info.revision)
                            {
                                info = result.currentExcuteInfo;
                                if (info.isExecuting && !statusRejected) hasStatus = true;
                                statusTimedOut = false;
                            }
                            if (latest && result.code == (int)LogType.Error)
                            {
                                hasStatus = false;
                                statusRejected = true;
                                remoteMethods = new();
                                queryResult = null;
                            }
                            if (latest && result.code == -1)
                            {
                                hasStatus = true;
                                statusRejected = false;
                                remoteMethods = result.methods ?? new List<string>();
                                queryResult = result.queryResult;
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
                queryResult = null;
            }
            public void Dispose()
            {
                isDisposed = true;
                Disconnect();
            }
            public void ParametersChanged()
            {
                parameterRevision++;
                remoteMethods = new();
                queryResult = null;
                hasStatus = false;
                statusRejected = false;
                latestStatusRequest = null;
                GetStatus();
            }

            public async void GetStatus()
            {
                if (isDisposed || syncing) return;
                syncing = true;
                statusRejected = false;
                try
                {
                    int retryDelay = 500;
                    while (!isDisposed)
                    {
                        string host = ip;
                        int targetPort = port;
                        int revision = parameterRevision;
                        await Send(Command(RPCCmdId.GetStatus));
                        if (revision != parameterRevision) continue;
                        if (host != ip || targetPort != port) continue;
                        if (statusRejected || (hasStatus && tcp?.Connected == true)) break;
                        await Task.Delay(retryDelay);
                        retryDelay = Math.Min(retryDelay * 2, 5000);
                    }
                }
                finally { syncing = false; }
            }

            public JObject EffectiveFields()
            {
                var fields = RPCArgumentTypes.Write(tab.Arguments);
                foreach (var item in overrides)
                    if (item.enabled && item.type == tab.argumentType && fields.ContainsKey(item.field))
                        fields[item.field] = item.value.DeepClone();
                return fields;
            }

            RPCCommand Command(RPCCmdId command, string method = null) => new RPCCommand
                { cmd = (int)command, methodName = method, argumentType = tab.argumentType, arguments = EffectiveFields() };

            public async void ExcuteRemote(string method)
            {
                if (!isDisposed && CanExecute) await Send(Command(RPCCmdId.ExcuteRemote, method));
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
