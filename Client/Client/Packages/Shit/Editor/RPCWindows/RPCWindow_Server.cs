using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;

partial class RPCWindow
{
    internal class RPCWindow_Server
    {
        RPCWindow window;
        bool isDisposed = false;

        string localIP = "127.0.0.1";
        volatile TcpListener _listener;
        bool _isRunning = false;
        int _serverPort = 8888;
        volatile bool _enableVerifyCode = true;
        volatile string _VerifyCode = "";
        readonly ConcurrentDictionary<TcpClient, string> verified = new();
        readonly ConcurrentDictionary<TcpClient, (string endpoint, SemaphoreSlim writes)> clients = new();
        readonly List<LogEntry> logs = new();
        // Published on the editor thread before invoking each method; readers never mutate a snapshot.
        volatile RemoteExcuteInfo currentExcuteInfo = new();
        RPCArgs executionArgs;
        int nextMethodIndex;
        bool suppressRecovery;
        const string ExecutionCheckpointKey = "RPC_currentExcuteInfo";

        sealed class MethodGroup
        {
            public readonly List<(MethodInfo method, string name)> steps = new();
            public MethodInfo query;
            public string queryError;
        }

        readonly Dictionary<Type, MethodGroup> groups = RPCArgumentTypes.All.ToDictionary(type => type, _ => new MethodGroup());

        bool ValidSignature(MethodInfo method)
        {
            var parameters = method.GetParameters();
            if (method.IsStatic && !method.ContainsGenericParameters && parameters.Length == 1 &&
                groups.ContainsKey(parameters[0].ParameterType)) return true;
            Debug.LogError($"[RPC] {method.DeclaringType?.FullName}.{method.Name} 必须是静态方法，并接收一个可选取的 RPCArgs 类型参数");
            return false;
        }

        public RPCWindow_Server(RPCWindow window)
        {
            this.window = window;
            foreach (var registration in TypeCache.GetMethodsWithAttribute<RPCAttribute>().Where(ValidSignature)
                .GroupBy(method => method.GetParameters()[0].ParameterType))
            {
                var steps = groups[registration.Key].steps;
                var names = registration.ToLookup(method => method.Name);
                foreach (var method in registration.OrderBy(m => m.GetCustomAttribute<RPCAttribute>().Order)
                    .ThenBy(m => RPCArgumentTypes.Id(m.DeclaringType), StringComparer.Ordinal)
                    .ThenBy(m => m.Name, StringComparer.Ordinal))
                {
                    string name = names[method.Name].Count() == 1 ? method.Name :
                        $"{method.DeclaringType.FullName}.{method.Name} ({method.DeclaringType.Assembly.GetName().Name})";
                    steps.Add((method, name));
                }
            }
            var contracts = JsonSerializer.Create().ContractResolver;
            foreach (var registration in TypeCache.GetMethodsWithAttribute<RPCQueryAttribute>().Where(ValidSignature)
                .GroupBy(method => method.GetParameters()[0].ParameterType))
            {
                var group = groups[registration.Key];
                if (registration.Count() == 1)
                {
                    var query = registration.First();
                    var resultType = query.ReturnType;
                    if (resultType.IsClass && resultType != typeof(object) && !typeof(Task).IsAssignableFrom(resultType) &&
                        contracts.ResolveContract(resultType) is Newtonsoft.Json.Serialization.JsonObjectContract)
                        group.query = query;
                    else
                        group.queryError = $"{query.DeclaringType?.FullName}.{query.Name} 的 RPCQuery 返回类型必须是结果类，当前为 {resultType.Name}";
                }
                else
                {
                    group.queryError = $"参数类型 {registration.Key.FullName} 有多个 RPCQuery：" +
                        string.Join("、", registration.Select(m => $"{m.DeclaringType?.FullName}.{m.Name}"));
                }
                if (group.queryError != null) Debug.LogError(group.queryError);
            }
            AppendLog($"[RPC] 已按参数类型注册 {groups.Values.Count(g => g.steps.Count > 0 || g.query != null)} 个任务组");

            getHostIP();

            _enableVerifyCode = EditorPrefs.GetBool(window.GetCombineKey("RPC_EnableVerifyCode"), true);

            string code = EditorPrefs.GetString(window.GetCombineKey("RPC_VerifyCode"), "");
            if (string.IsNullOrEmpty(code))
            {
                code = Guid.NewGuid().ToString("N");
                EditorPrefs.SetString(window.GetCombineKey("RPC_VerifyCode"), code);
            }
            _VerifyCode = code;

            if (EditorPrefs.HasKey(window.GetCombineKey("RPC_ServerPort")))
                _serverPort = EditorPrefs.GetInt(window.GetCombineKey("RPC_ServerPort"));
            else
            {
                _serverPort = UnityEngine.Random.Range(1024, 65535);
                EditorPrefs.SetInt(window.GetCombineKey("RPC_ServerPort"), _serverPort);
            }

            if (EditorPrefs.GetBool(window.GetCombineKey("RPC_ServerShouldRun"), false))
                StartServer();

            AssemblyReloadEvents.beforeAssemblyReload += reload;

            try
            {
                var currentExcuteInfo_json = SessionState.GetString(ExecutionCheckpointKey, "");
                SessionState.EraseString(ExecutionCheckpointKey);
                if (!string.IsNullOrEmpty(currentExcuteInfo_json))
                {
                    var info = JsonConvert.DeserializeObject<ExecutionCheckpoint>(currentExcuteInfo_json);

                    if (!info.isExecuting)
                        return;
                    var savedType = info.argumentType == null ? null : RPCArgumentTypes.Resolve(info.argumentType);
                    var type = RPCArgumentTypes.LegacyGroup(info.legacyRemote, savedType);
                    var list = groups[type].steps;
                    var methodNames = new HashSet<string>(info.methods);
                    list = list.FindAll(item => methodNames.Contains(item.name));
                    int nextMethod = info.nextMethodIndex ?? info.currentMethodIndex;
                    if (!list.Select(item => item.name).SequenceEqual(info.methods) ||
                        nextMethod < 0 || nextMethod >= list.Count) return;
                    var result = new RPCResult { cmd = (int)RPCCmdId.ExcuteRemote };
                    var data = info.args ?? new JObject();
                    var args = RPCArgumentTypes.Read(type, data, checkpoint: true);
                    ExcuteRemote(list, args, result, nextMethod);
                }
            }
            catch (Exception e)
            { AppendLog("重启状态失败 e=" + e); }
        }
        async void getHostIP()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    var props = ni.GetIPProperties();
                    // 有默认网关，通常说明是真实联网网卡
                    bool hasGateway = false;
                    foreach (var gw in props.GatewayAddresses)
                        if (gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !gw.Address.Equals(IPAddress.Any))
                        { hasGateway = true; break; }

                    if (!hasGateway) continue;

                    foreach (var addr in props.UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !IPAddress.IsLoopback(addr.Address))
                        {
                            localIP = addr.Address.ToString();
                            return;
                        }
                    }
                }
            }
            catch (Exception)
            {

            }
        }
        private void AppendLog(string msg, LogType type = LogType.Log)
        {
            if (string.IsNullOrEmpty(msg)) return;
            msg = $"[{DateTime.Now:HH:mm:ss}]{msg.Trim('\0').Trim()}";
            var entry = new LogEntry() { message = msg, type = type };
            window.actions.Enqueue(() => logs.Add(entry));
        }
        void StartServer()
        {
            if (_isRunning || isDisposed) return;
            TcpListener listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Any, _serverPort);
                listener.Start();
                _listener = listener;
                _isRunning = true;
                EditorPrefs.SetBool(window.GetCombineKey("RPC_ServerShouldRun"), true);
                AppendLog($"服务器启动，监听端口 {_serverPort}");
            }
            catch (Exception e)
            {
                listener?.Stop();
                AppendLog($"启动失败: {e.Message}", LogType.Error);
                return;
            }
            window.WaitRepaint();
            _ = Task.Run(() => AcceptClients(listener));
        }

        async Task AcceptClients(TcpListener listener)
        {
            while (_listener == listener)
            {
                try
                {
                    var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    string endpoint = client.Client.RemoteEndPoint.ToString();
                    clients.TryAdd(client, (endpoint, new SemaphoreSlim(1, 1)));
                    if (_listener != listener)
                    {
                        clients.TryRemove(client, out _);
                        client.Dispose();
                        return;
                    }
                    _ = HandleClient(client, endpoint, listener);
                }
                catch (Exception)
                { return; }
            }
        }
        void StopServer()
        {
            if (!_isRunning) return;
            _isRunning = false;
            var listener = _listener;
            _listener = null;
            listener?.Stop();
            foreach (var client in clients.Keys)
                if (clients.TryRemove(client, out _)) client.Dispose();
            AppendLog("停止服务");
        }
        async Task HandleClient(TcpClient tcp, string endpoint, TcpListener listener)
        {
            AppendLog($"[{endpoint}]连接到服务");
            var header = new byte[4];
            try
            {
                var stream = tcp.GetStream();
                while (_listener == listener)
                {
                    string json = await ReadFrame(stream, header).ConfigureAwait(false);
                    if (json == null) break;
                    RPCCommand cmd;
                    try
                    {
                        cmd = JsonConvert.DeserializeObject<RPCCommand>(json);
                    }
                    catch (JsonException)
                    {
                        send(tcp, new RPCResult { code = (int)LogType.Error, message = "异常命令" });
                        continue;
                    }
                    if (cmd == null) continue;
                    AppendLog($"收到命令: {(RPCCmdId)cmd.cmd}");
                    var result = new RPCResult { cmd = cmd.cmd, requestId = cmd.requestId };
                    if (!VerifyRequest(tcp, cmd, result)) continue;
                    var type = RPCArgumentTypes.Find(cmd.argumentType);
                    if (type == null)
                    {
                        result.code = (int)LogType.Error;
                        result.message = $"服务端找不到参数类型 {cmd.argumentType}";
                        send(tcp, result);
                        continue;
                    }
                    var group = groups[type];
                    if ((RPCCmdId)cmd.cmd == RPCCmdId.GetStatus)
                    {
                        result.methods.AddRange(group.steps.Select(step => step.name));
                        if (group.queryError != null)
                        {
                            result.code = (int)LogType.Error;
                            result.message = group.queryError;
                            SendStatus(tcp, result);
                        }
                        else if (group.query != null)
                        {
                            // The correlated reply still carries the query result for existing clients.
                            // Publish execution state immediately while the Unity query waits for its thread.
                            send(tcp, new RPCResult { cmd = (int)RPCCmdId.ExcuteRemote, currentExcuteInfo = currentExcuteInfo });
                            window.actions.Enqueue(() =>
                            {
                                if (clients.ContainsKey(tcp) && VerifyRequest(tcp, cmd, result)) QueryStatus(tcp, cmd, type, group.query, result);
                            });
                        }
                        else SendStatus(tcp, result);
                    }
                    else if ((RPCCmdId)cmd.cmd == RPCCmdId.ExcuteRemote)
                    {
                        if (currentExcuteInfo.isExecuting)
                        {
                            SendBusy(tcp, result);
                        }
                        else window.actions.Enqueue(() =>
                        {
                            if (_listener == listener) ExecuteRequest(tcp, cmd, type, group, result);
                        });
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException) { }
            finally
            {
                verified.TryRemove(tcp, out _);
                clients.TryRemove(tcp, out _);
                tcp.Dispose();
                AppendLog($"断开连接: {endpoint}");
            }
        }

        static RPCArgs GetArguments(Type type, RPCCommand cmd) =>
            RPCArgumentTypes.Read(type, cmd.arguments ?? throw new ArgumentException("请求缺少参数，请更新客户端"));

        void QueryStatus(TcpClient tcp, RPCCommand cmd, Type type, MethodInfo query, RPCResult result)
        {
            try
            {
                var args = GetArguments(type, cmd);
                var value = query.Invoke(null, new object[] { args });
                result.queryResult = value == null ? null : JObject.FromObject(value, JsonSerializer.Create());
            }
            catch (Exception e)
            {
                result.code = (int)LogType.Error;
                var cause = e is TargetInvocationException invocation && invocation.InnerException != null
                    ? invocation.InnerException : e;
                result.message = $"远程查询执行出错 [{type.Name} · {query.DeclaringType?.FullName}.{query.Name}]: {cause.GetType().Name}: {cause.Message}";
                Debug.LogError($"{result.message}\n{cause}");
            }
            SendStatus(tcp, result);
        }

        void SendStatus(TcpClient tcp, RPCResult result)
        {
            var state = currentExcuteInfo;
            result.currentExcuteInfo = state;
            send(tcp, result);
            if (state.isExecuting && result.code == -1)
            {
                result.code = (int)LogType.Log;
                result.message = $"正在执行({state.currentMethodIndex + 1}/{state.totalMethodCount})... {state.methods[state.currentMethodIndex]}";
                send(tcp, result);
            }
        }

        void SendBusy(TcpClient tcp, RPCResult result)
        {
            result.code = (int)LogType.Log;
            result.message = "任务进行中 请稍后";
            send(tcp, result);
        }

        bool VerifyRequest(TcpClient tcp, RPCCommand cmd, RPCResult result)
        {
            var token = cmd.arguments?[nameof(RPCArgs.code)] ?? cmd.arguments?[RPCArgs.LegacyCode];
            string code = token?.Type == JTokenType.String ? (string)token : "";
            if (!_enableVerifyCode || (!string.IsNullOrEmpty(code) && code == _VerifyCode))
            {
                verified[tcp] = code;
                return true;
            }
            verified.TryRemove(tcp, out _);
            result.code = (int)LogType.Error;
            result.message = "校验码错误";
            send(tcp, result);
            return false;
        }

        void ExecuteRequest(TcpClient tcp, RPCCommand cmd, Type type, MethodGroup group, RPCResult result)
        {
            if (!VerifyRequest(tcp, cmd, result)) return;
            if (currentExcuteInfo.isExecuting)
            {
                SendBusy(tcp, result);
                return;
            }
            var steps = string.IsNullOrEmpty(cmd.methodName) ? group.steps : group.steps.FindAll(step => step.name == cmd.methodName);
            if (steps.Count == 0)
                result.message = $"参数类型 {type.FullName} 没有匹配的执行方法 {cmd.methodName}";
            else
            {
                try
                {
                    ExcuteRemote(steps, GetArguments(type, cmd), result);
                    return;
                }
                catch (Exception e) { result.message = e.Message; }
            }
            result.code = (int)LogType.Error;
            send(tcp, result);
        }
        async void send(TcpClient client, RPCResult result)
        {
            if (!clients.TryGetValue(client, out var connection)) return;
            if (result.code != -1)
                AppendLog($"发送消息到[{connection.endpoint}]  [{result.message}]", (LogType)result.code);
            var tmp = EncodeFrame(JsonConvert.SerializeObject(result));
            if (tmp == null)
            {
                tmp = EncodeFrame(JsonConvert.SerializeObject(new RPCResult
                {
                    cmd = result.cmd,
                    requestId = result.requestId,
                    code = (int)LogType.Error,
                    message = "服务器响应超过 4 MiB"
                }));
            }
            await connection.writes.WaitAsync().ConfigureAwait(false);
            try
            {
                await client.GetStream().WriteAsync(tmp, 0, tmp.Length).ConfigureAwait(false);
            }
            catch (Exception)
            {
                AppendLog($"断开连接: {connection.endpoint}", LogType.Log);
                client.Close();
                clients.TryRemove(client, out _);
            }
            finally { connection.writes.Release(); }
        }
        void sendToAll(RPCResult result)
        {
            if (result.code != -1)
                AppendLog($"发送消息到所有端  [{result.message}]", (LogType)result.code);
            foreach (var item in clients.Keys)
                if (!_enableVerifyCode || (verified.TryGetValue(item, out var code) && code.Length > 0 && code == _VerifyCode))
                    send(item, result);
        }
        async void ExcuteRemote(List<(MethodInfo method, string name)> methods, RPCArgs args, RPCResult result, int firstMethod = 0)
        {
            executionArgs = args;
            suppressRecovery = false;
            nextMethodIndex = firstMethod;
            currentExcuteInfo = new RemoteExcuteInfo
            {
                revision = currentExcuteInfo.revision + 1,
                isExecuting = true,
                argumentType = RPCArgumentTypes.Id(args.GetType()),
                methods = methods.Select(item => item.name).ToList(),
                currentMethodIndex = firstMethod,
                totalMethodCount = methods.Count
            };
            result.currentExcuteInfo = currentExcuteInfo;
            result.code = -1;
            sendToAll(result);
            bool hasError = false;

            for (int i = firstMethod; i < methods.Count; i++)
            {
                var method = methods[i];
                if (i != firstMethod)
                    currentExcuteInfo = currentExcuteInfo.WithProgress(i, true);
                result.currentExcuteInfo = currentExcuteInfo;

                result.code = (int)LogType.Log;
                result.message = $"正在执行({currentExcuteInfo.currentMethodIndex + 1}/{currentExcuteInfo.totalMethodCount})... {method.method.Name}";
                sendToAll(result);
                window.WaitRepaint();
                await Task.Delay(100);

                result.code = -1;
                result.currentExcuteInfo = currentExcuteInfo;
                sendToAll(result);

                object invokeResult = null;
                await window.WaitMainThread(() =>
                {
                    try
                    {
                        invokeResult = method.method.Invoke(null, new object[] { args });
                        result.code = (int)LogType.Log;
                    }
                    catch (Exception e)
                    {
                        result.code = (int)LogType.Error;
                        result.message = $"远程函数 {method.method.Name} 执行出错 error={(e.InnerException != null ? e.InnerException : e.Message)}";
                    }
                });
                if (result.code == (int)LogType.Error)
                {
                    hasError = true;
                    sendToAll(result);
                    break;
                }
                if (invokeResult != null)
                {
                    if (invokeResult is IAsyncEnumerable<string> asyncEnum)
                    {
                        var ie = asyncEnum.GetAsyncEnumerator();
                        while (true)
                        {
                            bool moveNext = false;
                            TaskCompletionSource<bool> task = new();
                            await window.WaitMainThread(async () =>
                            {
                                try
                                {
                                    if (moveNext = await ie.MoveNextAsync())
                                    {
                                        result.code = (int)LogType.Log;
                                        result.message = ie.Current;
                                        sendToAll(result);
                                        task.TrySetResult(true);
                                    }
                                    else
                                        task.TrySetResult(false);
                                }
                                catch (Exception e)
                                {
                                    result.code = (int)LogType.Error;
                                    result.message = $"远程函数 {method.method.Name} 执行出错 error={(e.InnerException != null ? e.InnerException : e.Message)}";
                                    sendToAll(result);
                                    task.TrySetResult(true);
                                }
                            });
                            await task.Task;
                            if (result.code == (int)LogType.Error)
                            {
                                hasError = true;
                                sendToAll(result);
                                break;
                            }
                            else if (!moveNext)
                                break;
                        }
                    }
                    else if (invokeResult is Task<string> taskResult)
                    {
                        try
                        {
                            result.message = await taskResult;
                            result.code = (int)LogType.Log;
                            sendToAll(result);
                        }
                        catch (Exception e)
                        {
                            result.code = (int)LogType.Error;
                            result.message = e.Message;
                            sendToAll(result);
                            hasError = true;
                            break;
                        }
                    }
                    else if (invokeResult is Task task)
                    {
                        try
                        {
                            await task;
                        }
                        catch (Exception e)
                        {
                            result.code = (int)LogType.Error;
                            result.message = e.Message;
                            sendToAll(result);
                            hasError = true;
                            break;
                        }
                    }
                    else
                    {
                        result.code = (int)LogType.Log;
                        result.message = $"远程函数 {method.method.Name} 执行结果={invokeResult}";
                        sendToAll(result);
                    }
                }
                if (hasError) break;
                nextMethodIndex = i + 1;
            }

            currentExcuteInfo = currentExcuteInfo.WithProgress(currentExcuteInfo.currentMethodIndex, false);
            result.currentExcuteInfo = currentExcuteInfo;
            result.code = -1;
            sendToAll(result);
            if (!hasError)
            {
                result.code = (int)LogType.Log;
                result.message = $"远程函数执行完成";
                sendToAll(result);
            }
        }
        async void reload()
        {
            if (!suppressRecovery && currentExcuteInfo.isExecuting && nextMethodIndex < currentExcuteInfo.totalMethodCount)
            {
                try
                {
                    var checkpoint = Newtonsoft.Json.Linq.JObject.FromObject(currentExcuteInfo);
                    checkpoint[nameof(ExecutionCheckpoint.args)] = RPCArgumentTypes.Write(executionArgs, checkpoint: true);
                    checkpoint["nextMethodIndex"] = nextMethodIndex;
                    SessionState.SetString(ExecutionCheckpointKey, checkpoint.ToString(Formatting.None));
                }
                catch (Exception e)
                { Debug.LogError("保存服务状态失败 " + e); }
            }
            else
                SessionState.EraseString(ExecutionCheckpointKey);
            sendToAll(new RPCResult { message = "程序集重载", code = (int)LogType.Log });
            await Task.Delay(1);//延迟一帧  能发送到就发送   不能就不管了
            this.StopServer();
        }
        sealed class ExecutionCheckpoint : RemoteExcuteInfo
        {
            [JsonProperty("remote")] public string legacyRemote;
            public JObject args { get; set; }
            public int? nextMethodIndex { get; set; }
        }

        void ClearExecutionState()
        {
            bool running = currentExcuteInfo.isExecuting;
            string message = running
                ? "当前任务仍在运行。清理后，程序集重载时将跳过该任务的恢复。如果任务一直卡住，请重启服务端 Unity 编辑器。"
                : "清除任务恢复记录，并向已连接的客户端同步空闲状态？";
            if (!EditorUtility.DisplayDialog("清理任务状态", message, "清理", "取消")) return;

            SessionState.EraseString(ExecutionCheckpointKey);
            suppressRecovery = true;
            if (currentExcuteInfo.isExecuting)
            {
                AppendLog("已清理恢复记录。当前任务结束前，执行按钮仍会禁用。");
                return;
            }

            currentExcuteInfo = new RemoteExcuteInfo { revision = currentExcuteInfo.revision + 1 };
            executionArgs = null;
            nextMethodIndex = 0;
            sendToAll(new RPCResult { cmd = (int)RPCCmdId.ExcuteRemote, currentExcuteInfo = currentExcuteInfo });
            AppendLog("已清理任务状态，并同步空闲状态。");
        }
        public void Dispose()
        {
            isDisposed = true;
            AssemblyReloadEvents.beforeAssemblyReload -= reload;
            StopServer();
        }
        public void BuildUI(VisualElement parent, VisualElement logPane)
        {
            var service = Card(parent, "监听服务");
            var summary = Row(service);
            var address = new Label();
            address.AddToClassList("rpc-connection-name");
            var status = new Label();
            status.AddToClassList("rpc-status");
            summary.Add(address);
            summary.Add(status);
            var actions = Row(service);
            var card = Card(parent, "连接设置");
            TextField CopyableField(string label, string value, string buttonText)
            {
                var row = Row(card);
                row.style.flexWrap = Wrap.NoWrap;
                var field = TextInput(row, label, value, _ => { });
                field.isReadOnly = true;
                field.style.minWidth = 0;
                field.style.flexBasis = 0;
                ActionButton(row, buttonText, () => GUIUtility.systemCopyBuffer = field.value).style.flexShrink = 0;
                return field;
            }
            var ip = CopyableField("本机地址", localIP, "复制地址");
            CopyableField("项目路径", Application.dataPath, "复制路径");

            NumberInput(card, "监听端口", _serverPort, value =>
            {
                _serverPort = value;
                EditorPrefs.SetInt(window.GetCombineKey("RPC_ServerPort"), value);
            });
            var verify = new Toggle("启用校验码") { value = _enableVerifyCode };
            verify.RegisterValueChangedCallback(e =>
            {
                _enableVerifyCode = e.newValue;
                EditorPrefs.SetBool(window.GetCombineKey("RPC_EnableVerifyCode"), e.newValue);
            });
            card.Add(verify);
            TextInput(card, "校验码", _VerifyCode, value =>
            {
                _VerifyCode = value;
                EditorPrefs.SetString(window.GetCombineKey("RPC_VerifyCode"), value);
            });
            var start = ActionButton(actions, "启动服务器", () =>
            {
                StartServer();
            }, true);
            var stop = ActionButton(actions, "停止服务器", () =>
            {
                EditorPrefs.SetBool(window.GetCombineKey("RPC_ServerShouldRun"), false);
                StopServer();
            });
            ActionButton(actions, "清理任务状态", ClearExecutionState).tooltip = "清除任务恢复记录";
            var taskStatus = new Label();
            taskStatus.AddToClassList("rpc-caption");
            service.Add(taskStatus);
            void Refresh()
            {
                start.SetEnabled(!_isRunning);
                stop.SetEnabled(_isRunning);
                status.text = _isRunning ? "● 监听中" : "● 已停止";
                status.EnableInClassList("rpc-online", _isRunning);
                int port = _isRunning && _listener?.LocalEndpoint is IPEndPoint bound ? bound.Port : _serverPort;
                if (ip.value != localIP) ip.SetValueWithoutNotify(localIP);
                address.text = $"{localIP}:{port}";
                var task = currentExcuteInfo;
                taskStatus.text = task.isExecuting
                    ? $"执行中：{task.GroupName} · {task.methods.ElementAtOrDefault(task.currentMethodIndex)}（{task.currentMethodIndex + 1}/{task.totalMethodCount}）"
                    : "任务空闲";
            }
            card.schedule.Execute(Refresh).Every(250);
            Refresh();
            LogsUI(logPane, "服务端日志", () => logs, logs.Clear);
        }

    }
}
