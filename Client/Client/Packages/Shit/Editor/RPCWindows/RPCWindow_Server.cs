using Newtonsoft;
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
        List<RPCParamItem> _serverParams = new List<RPCParamItem>();
        readonly ConcurrentDictionary<TcpClient, (string endpoint, SemaphoreSlim writes)> clients = new();
        readonly List<LogEntry> logs = new();
        // Published on the editor thread before invoking each method; readers never mutate a snapshot.
        volatile RemoteExcuteInfo currentExcuteInfo = new();
        Dictionary<string, string> executionArgs;
        int nextMethodIndex;
        bool suppressRecovery;
        const string ExecutionCheckpointKey = "RPC_currentExcuteInfo";

        Dictionary<string, List<(MethodInfo method, RPCAttribute attr)>> _rpcMethodsByRemote = null;
        Dictionary<string, MethodInfo> _rpcMethodsByQuery = new();

        static IEnumerable<Type> GetLoadableTypes(System.Reflection.Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException error)
            {
                var reasons = error.LoaderExceptions
                    .Where(exception => exception != null)
                    .Select(exception => exception.Message)
                    .Distinct();
                Debug.LogWarning($"[RPC] {assembly.GetName().Name} 部分类型加载失败：\n{string.Join("\n", reasons)}");
                return error.Types.OfType<Type>();
            }
        }

        public RPCWindow_Server(RPCWindow window)
        {
            this.window = window;

            _rpcMethodsByRemote = new Dictionary<string, List<(MethodInfo, RPCAttribute)>>();
#if UNITY_6000_0_OR_NEWER
            foreach (var asm in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
#else
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
#endif
            {
                if (asm != typeof(RPCAttribute).Assembly &&
                    !asm.GetReferencedAssemblies().Any(reference => reference.Name == typeof(RPCAttribute).Assembly.GetName().Name))
                    continue;

                foreach (var type in GetLoadableTypes(asm))
                {
                    {
                        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                        .Where(m => m.GetCustomAttributes<RPCAttribute>().Any())
                        .ToList();

                        foreach (var method in methods)
                            foreach (var attr in method.GetCustomAttributes<RPCAttribute>())
                            {
                                if (string.IsNullOrEmpty(attr.Remote)) continue;
                                if (!_rpcMethodsByRemote.ContainsKey(attr.Remote))
                                    _rpcMethodsByRemote[attr.Remote] = new List<(MethodInfo, RPCAttribute)>();
                                if (!_rpcMethodsByRemote[attr.Remote].Any(t => t.Item1 == method && t.Item2.Remote == attr.Remote))
                                    _rpcMethodsByRemote[attr.Remote].Add((method, attr));
                            }
                    }
                    {
                        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                        .Where(m => m.GetCustomAttributes<RPCQueryAttribute>().Any())
                        .ToList();

                        foreach (var method in methods)
                            foreach (var attr in method.GetCustomAttributes<RPCQueryAttribute>())
                            {
                                if (string.IsNullOrEmpty(attr.Remote)) continue;
                                _rpcMethodsByQuery[attr.Remote] = method;
                            }
                    }
                }
            }
            foreach (var kv in _rpcMethodsByRemote)
                kv.Value.Sort((a, b) => a.attr.Order.CompareTo(b.attr.Order));
            AppendLog($"[RPC] 已注册 {_rpcMethodsByRemote.Count} 个 Remote 分组");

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

            string json = EditorPrefs.GetString(window.GetCombineKey("RPC_ServerParams"), "");
            if (!string.IsNullOrEmpty(json))
                try { _serverParams = JsonConvert.DeserializeObject<List<RPCParamItem>>(json); }
                catch { _serverParams = new List<RPCParamItem>(); }
            else _serverParams = new List<RPCParamItem>();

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
                    if (!_rpcMethodsByRemote.TryGetValue(info.remote, out var list))
                        return;
                    var methodNames = new HashSet<string>(info.methods);
                    list = list.FindAll(item => methodNames.Contains(item.method.Name));
                    int nextMethod = info.nextMethodIndex ?? info.currentMethodIndex;
                    if (!list.Select(item => item.method.Name).SequenceEqual(info.methods) ||
                        nextMethod < 0 || nextMethod >= list.Count) return;
                    var result = new RPCResult { cmd = (int)RPCCmdId.ExcuteRemote };
                    var args = new RPCArgs(info.args ?? new Dictionary<string, string>()) { IsResuming = true };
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
                    if ((RPCCmdId)cmd.cmd == RPCCmdId.GetStatus)
                    {
                        var remote = cmd.remote ?? "";
                        if (_rpcMethodsByRemote.TryGetValue(remote, out var methods))
                            result.methods.AddRange(methods.Select(item => item.method.Name));
                        if (_rpcMethodsByQuery.TryGetValue(remote, out var query))
                        {
                            // The correlated reply still carries the query result for existing clients.
                            // Publish execution state immediately while the Unity query waits for its thread.
                            send(tcp, new RPCResult { cmd = (int)RPCCmdId.ExcuteRemote, currentExcuteInfo = currentExcuteInfo });
                            window.actions.Enqueue(() =>
                            {
                                if (clients.ContainsKey(tcp)) QueryStatus(tcp, cmd, query, result);
                            });
                        }
                        else SendStatus(tcp, result);
                    }
                    else if ((RPCCmdId)cmd.cmd == RPCCmdId.ExcuteRemote)
                    {
                        if (currentExcuteInfo.isExecuting)
                        {
                            if (VerifyRequest(tcp, cmd, result)) SendBusy(tcp, result);
                        }
                        else window.actions.Enqueue(() =>
                        {
                            if (_listener == listener) ExecuteRequest(tcp, cmd, result);
                        });
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException) { }
            finally
            {
                clients.TryRemove(tcp, out _);
                tcp.Dispose();
                AppendLog($"断开连接: {endpoint}");
            }
        }

        RPCArgs GetArguments(RPCCommand cmd)
        {
            cmd.paramItems ??= new Dictionary<string, string>();
            foreach (var item in _serverParams)
                if (item.enabled && !cmd.paramItems.ContainsKey(item.key))
                    cmd.paramItems[item.key] = item.value;
            return new RPCArgs(cmd.paramItems);
        }

        void QueryStatus(TcpClient tcp, RPCCommand cmd, MethodInfo query, RPCResult result)
        {
            try
            {
                var parameters = query.GetParameters();
                if (parameters.Length == 0)
                    result.envVar = query.Invoke(null, null) as Dictionary<string, string>;
                else if (parameters.Length == 1 && parameters[0].ParameterType == typeof(RPCArgs))
                    result.envVar = query.Invoke(null, new object[] { GetArguments(cmd) }) as Dictionary<string, string>;
                else
                    throw new ArgumentException("远程函数参数定义不正确");
            }
            catch (Exception e)
            {
                result.code = (int)LogType.Error;
                var cause = e is TargetInvocationException invocation && invocation.InnerException != null
                    ? invocation.InnerException : e;
                result.message = $"远程查询执行出错 [{cmd.remote} · {query.DeclaringType?.FullName}.{query.Name}]: {cause.GetType().Name}: {cause.Message}";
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
            if (!_enableVerifyCode || (!string.IsNullOrEmpty(cmd.verifyCode) && cmd.verifyCode == _VerifyCode)) return true;
            result.code = (int)LogType.Error;
            result.message = "校验码错误";
            send(tcp, result);
            return false;
        }

        void ExecuteRequest(TcpClient tcp, RPCCommand cmd, RPCResult result)
        {
            if (!VerifyRequest(tcp, cmd, result)) return;
            if (string.IsNullOrEmpty(cmd.remote))
                result.message = "远程函数为空";
            else if (!_rpcMethodsByRemote.TryGetValue(cmd.remote, out var methods))
                result.message = "远程函数不存在";
            else if (currentExcuteInfo.isExecuting)
            {
                SendBusy(tcp, result);
                return;
            }
            else
            {
                var list = string.IsNullOrEmpty(cmd.methodName) ? methods : methods.FindAll(t => t.method.Name == cmd.methodName);
                if (list.Count > 0)
                {
                    ExcuteRemote(list, GetArguments(cmd), result);
                    return;
                }
                result.message = "可执行远程列表为空";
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
                send(item, result);
        }
        async void ExcuteRemote(List<(MethodInfo method, RPCAttribute attr)> methods, RPCArgs args, RPCResult result, int firstMethod = 0)
        {
            executionArgs = args.map;
            suppressRecovery = false;
            nextMethodIndex = firstMethod;
            currentExcuteInfo = new RemoteExcuteInfo
            {
                revision = currentExcuteInfo.revision + 1,
                isExecuting = true,
                remote = methods[0].attr.Remote,
                methods = methods.Select(item => item.method.Name).ToList(),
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
                var ps = method.method.GetParameters();
                if (ps.Length == 0)
                {
                    await window.WaitMainThread(() =>
                    {
                        try
                        {
                            invokeResult = method.method.Invoke(null, null);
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
                }
                else if (ps.Length == 1 && ps[0].ParameterType == typeof(RPCArgs))
                {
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
                }
                else
                {
                    result.code = (int)LogType.Error;
                    result.message = $"不支持的参数类型";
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
                    checkpoint["args"] = Newtonsoft.Json.Linq.JObject.FromObject(executionArgs);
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
            public Dictionary<string, string> args { get; set; }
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
            var ip = TextInput(card, "本机地址", localIP, _ => { });
            ip.isReadOnly = true;
            var path = TextInput(card, "项目路径", Application.dataPath, _ => { });
            path.isReadOnly = true;
            var copy = Row(card);
            ActionButton(copy, "复制地址", () => GUIUtility.systemCopyBuffer = localIP);
            ActionButton(copy, "复制路径", () => GUIUtility.systemCopyBuffer = Application.dataPath);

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
            ParamsUI(card, "服务器全局参数", _serverParams, () =>
                EditorPrefs.SetString(window.GetCombineKey("RPC_ServerParams"), JsonConvert.SerializeObject(_serverParams)));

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
                address.text = $"{localIP}:{port}";
                var task = currentExcuteInfo;
                taskStatus.text = task.isExecuting
                    ? $"执行中：{task.remote} · {task.methods.ElementAtOrDefault(task.currentMethodIndex)}（{task.currentMethodIndex + 1}/{task.totalMethodCount}）"
                    : "任务空闲";
            }
            card.schedule.Execute(Refresh).Every(250);
            Refresh();
            LogsUI(logPane, "服务端日志", () => logs, logs.Clear);
        }

    }
}
