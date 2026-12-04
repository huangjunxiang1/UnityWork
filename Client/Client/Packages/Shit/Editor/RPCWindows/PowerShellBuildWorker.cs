using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

// Each connection carries one call. The next domain can accept the next call without recovering any state.
public static class PowerShellBuildWorker
{
    public static bool IsRunning { get; private set; }
    static string invitation;
    static bool serving;
    static double nextCheck;

    [InitializeOnLoadMethod]
    static void AttachAfterReload()
    {
        if (!Application.isBatchMode)
        {
            var directory = Path.Combine(Application.dataPath, "../Library/RpcHost");
            Directory.CreateDirectory(directory);
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            string registration = Path.Combine(directory, $"editor-{process.Id}.ready");
            File.WriteAllText(registration, "");
            invitation = registration + ".pipe";
            EditorApplication.quitting += () => File.Delete(registration);
            EditorApplication.update += CheckInvitation;
            return;
        }
        if (Application.isBatchMode && Environment.GetCommandLineArgs().Contains(nameof(PowerShellBuildWorker) + "." + nameof(Start)) &&
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("POWERSHELL_BUILD_PIPE")))
            EditorApplication.delayCall += Start;
    }

    static void CheckInvitation()
    {
        if (serving || EditorApplication.isCompiling || EditorApplication.isUpdating ||
            EditorApplication.timeSinceStartup < nextCheck) return;
        nextCheck = EditorApplication.timeSinceStartup + 0.25;
        if (!File.Exists(invitation)) return;
        try
        {
            string pipeName = File.ReadAllText(invitation);
            File.Delete(invitation);
            Serve(pipeName);
        }
        catch (IOException) { /* The server can withdraw its invitation during shutdown. */ }
    }

    public static void Start()
    {
        if (IsRunning) return;
        if (!Application.isBatchMode) throw new InvalidOperationException("请通过 PowerShell 构建服务启动");
        IsRunning = true;
        EditorApplication.delayCall += ServeBatch;
    }

    static void ServeBatch() => Serve(Environment.GetEnvironmentVariable("POWERSHELL_BUILD_PIPE"));

    static bool refreshScripts;
    public static void RefreshScriptsAfterReturn() => refreshScripts = true;

    static async void Serve(string pipeName)
    {
        serving = true;
        var pipe = new NamedPipeClientStream(".", pipeName,
            PipeDirection.InOut, PipeOptions.Asynchronous);
        bool compiling = false;
        bool reloading = false;
        void Close() { reloading = true; pipe.Dispose(); }
        AssemblyReloadEvents.beforeAssemblyReload += Close;
        try
        {
            await pipe.ConnectAsync(30000);
            var reader = new StreamReader(pipe, new UTF8Encoding(false));
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            string line = await reader.ReadLineAsync();
            if (line == null && !Application.isBatchMode) return;
            if (line == null) throw new EndOfStreamException("构建服务连接已关闭");
            using var json = new JsonTextReader(new StringReader(line)) { DateParseHandling = DateParseHandling.None };
            var command = JObject.Load(json);
            if ((string)command["op"] == "exit")
            {
                if (Application.isBatchMode) EditorApplication.Exit((int)command["code"]);
                return;
            }

            string id = (string)command["id"];
            refreshScripts = false;
            IsRunning = true;
            var control = reader.ReadLineAsync();
            var call = Call(command, writer);
            if (Application.isBatchMode && await Task.WhenAny(call, control) == control && !call.IsCompleted)
            {
                ExitFromControl(await control);
                return;
            }
            try
            {
                var value = await call;
                if (refreshScripts)
                {
                    // The compiler callback delivers the return on the main thread before Unity unloads this domain.
                    CompleteAfterCompilation(pipe, writer, control, id, value);
                    compiling = true;
                    return;
                }
                Send(writer, new { kind = "result", id, value });
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Send(writer, new { kind = "error", id, message = e.GetBaseException().Message });
            }
        }
        catch (Exception e)
        {
            if (!reloading)
            {
                Debug.LogException(e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
            return;
        }
        finally
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Close;
            if (!compiling)
            {
                pipe.Dispose();
                serving = false;
                IsRunning = Application.isBatchMode;
            }
        }
        if (!reloading && Application.isBatchMode) EditorApplication.delayCall += ServeBatch;
    }

    static void ExitFromControl(string line)
    {
        if (line == null) throw new EndOfStreamException("构建服务连接已关闭");
        var command = JObject.Parse(line);
        if ((string)command["op"] != "exit") throw new InvalidDataException("当前函数尚未返回");
        if (Application.isBatchMode) EditorApplication.Exit((int)command["code"]);
    }

    static void CompleteAfterCompilation(NamedPipeClientStream pipe, StreamWriter writer, Task<string> control, string id, object value)
    {
        var errors = new List<string>();
        bool finished = false;
        double deadline = EditorApplication.timeSinceStartup + 600;
        void OnAssembly(string _, CompilerMessage[] messages) =>
            errors.AddRange(messages.Where(m => m.type == CompilerMessageType.Error).Select(m => m.message));

        void Close()
        {
            finished = true;
            CompilationPipeline.assemblyCompilationFinished -= OnAssembly;
            CompilationPipeline.compilationFinished -= OnFinished;
            AssemblyReloadEvents.beforeAssemblyReload -= Close;
            EditorApplication.update -= CheckControl;
            pipe.Dispose();
            serving = false;
            IsRunning = Application.isBatchMode;
        }

        void Finish(string error)
        {
            if (finished) return;
            try
            {
                if (error == null) Send(writer, new { kind = "result", id, value });
                else Send(writer, new { kind = "error", id, message = error });
            }
            finally { Close(); }
            if (error == null) EditorUtility.RequestScriptReload();
            else if (Application.isBatchMode) EditorApplication.delayCall += ServeBatch;
        }
        void OnFinished(object _) => Finish(errors.Count == 0 ? null : "脚本编译失败\n" + string.Join("\n", errors));
        void CheckControl()
        {
            if (control.IsCompleted)
            {
                try { ExitFromControl(control.GetAwaiter().GetResult()); }
                catch (Exception e) { Debug.LogException(e); if (Application.isBatchMode) EditorApplication.Exit(1); }
                finally { Close(); }
            }
            else if (EditorApplication.timeSinceStartup >= deadline) Finish("等待脚本编译超时");
        }

        CompilationPipeline.assemblyCompilationFinished += OnAssembly;
        CompilationPipeline.compilationFinished += OnFinished;
        AssemblyReloadEvents.beforeAssemblyReload += Close;
        EditorApplication.update += CheckControl;
        try
        {
            AssetDatabase.Refresh();
            if (!finished && !EditorApplication.isCompiling) CompilationPipeline.RequestScriptCompilation();
        }
        catch (Exception e) { Finish(e.GetBaseException().Message); }
    }

    static void Send(StreamWriter output, object message) =>
        output.WriteLine(JsonConvert.SerializeObject(message, Formatting.None));

    static MethodInfo[] Methods<T>(Type type) where T : Attribute =>
        TypeCache.GetMethodsWithAttribute<T>().Where(m => m.IsStatic && !m.ContainsGenericParameters &&
            m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == type).ToArray();

    static async Task<object> Call(JObject command, StreamWriter output)
    {
        var type = RPCArgumentTypes.Resolve((string)command["type"]);
        string op = (string)command["op"];
        if (op == "query")
        {
            var queries = Methods<RPCQueryAttribute>(type);
            if (queries.Length == 0) return null;
            if (queries.Length > 1) throw new InvalidOperationException(type.Name + " 有多个 RPCQuery");
            var query = queries[0];
            var resultType = query.ReturnType;
            if (!resultType.IsClass || resultType == typeof(object) || typeof(Task).IsAssignableFrom(resultType) ||
                !(JsonSerializer.Create().ContractResolver.ResolveContract(resultType) is JsonObjectContract))
                throw new InvalidOperationException(query.Name + " 的返回类型必须是查询结果类");
            var args = RPCArgumentTypes.Read(type, (JObject)command["fields"]);
            var value = query.Invoke(null, new object[] { args });
            return value == null ? null : JObject.FromObject(value);
        }

        var methods = Methods<RPCAttribute>(type).OrderBy(m => m.GetCustomAttribute<RPCAttribute>().Order)
            .ThenBy(m => RPCArgumentTypes.Id(m.DeclaringType), StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal).ToArray();
        var names = methods.ToLookup(m => m.Name);
        string Name(MethodInfo m) => names[m.Name].Count() == 1 ? m.Name :
            $"{m.DeclaringType.FullName}.{m.Name} ({m.DeclaringType.Assembly.GetName().Name})";
        if (op == "describe") return methods.Select(Name).ToArray();
        if (op != "invoke") throw new InvalidDataException("未知的执行命令 " + op);

        string methodName = (string)command["method"];
        var method = methods.FirstOrDefault(m => Name(m) == methodName) ?? throw new MissingMethodException(methodName);
        var arguments = RPCArgumentTypes.Read(type, (JObject)command["fields"]);
        string id = (string)command["id"];
        object result = method.Invoke(null, new object[] { arguments });
        if (result is IAsyncEnumerable<string> events)
        {
            await foreach (var message in events) Send(output, new { kind = "log", id, message });
            result = null;
        }
        else if (result is Task<string> text) result = await text;
        else if (result is Task task)
        {
            await task;
            result = typeof(Task).IsAssignableFrom(method.ReturnType) && method.ReturnType.IsGenericType
                ? method.ReturnType.GetProperty("Result")?.GetValue(task) : null;
        }
        return result;
    }
}
