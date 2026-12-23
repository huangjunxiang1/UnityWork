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
using UnityEngine;

[AttributeUsage(AttributeTargets.Method)]
public class RPCAttribute : Attribute
{
    public int Order { get; set; }
    public RPCAttribute(int order) => Order = order;
}

[AttributeUsage(AttributeTargets.Method)]
public class RPCQueryAttribute : Attribute { }

public static class UnityRPCWorker
{
    static string invitation;
    static string registration;
    static System.Diagnostics.Process owner;
    static bool busy;
    static string refreshedPipe;
    static double nextPoll;

    [InitializeOnLoadMethod]
    static void RegisterOpenProject()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        if (Application.isBatchMode)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess() ||
                !int.TryParse(Environment.GetEnvironmentVariable("UNITY_RPC_OWNER_PID"), out int pid)) return;
            try { owner = System.Diagnostics.Process.GetProcessById(pid); }
            catch (ArgumentException) { EditorApplication.Exit(0); return; }
            if (owner.HasExited || owner.StartTime > process.StartTime) { EditorApplication.Exit(0); return; }
        }
        var directory = Path.Combine(Application.dataPath, "../Library/RpcHost");
        Directory.CreateDirectory(directory);
        string prefix = Application.isBatchMode ? "background" : "editor";
        registration = Path.Combine(directory, $"{prefix}-{process.Id}.ready");
        File.WriteAllText(registration, "");
        invitation = registration + ".pipe";
        EditorApplication.quitting += () =>
        {
            File.Delete(registration);
            if (owner != null) File.Delete(registration + ".stop");
        };
        EditorApplication.update += Poll;
    }

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 0.25;
        if (owner != null && (owner.HasExited || (!busy && File.Exists(registration + ".stop"))))
        {
            EditorApplication.Exit(0);
            return;
        }
        if (busy || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (!File.Exists(invitation)) return;
        try
        {
            string pipeName = File.ReadAllText(invitation);
            // Batch editors have no window-focus refresh. Let imports and any script reload finish before querying.
            if (owner != null && refreshedPipe != pipeName)
            {
                refreshedPipe = pipeName;
                AssetDatabase.Refresh();
                return;
            }
            File.Delete(invitation);
            Serve(pipeName);
        }
        catch (IOException) { /* The host may withdraw an invitation. */ }
    }

    public static void Start()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("请通过外部 RPC 服务启动。");
        Serve(Environment.GetEnvironmentVariable("POWERSHELL_BUILD_PIPE"));
    }

    static async void Serve(string pipeName)
    {
        busy = true;
        int exitCode = 0;
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(30000);
            using var reader = new StreamReader(pipe, new UTF8Encoding(false));
            // Every reply is flushed immediately. Disposing the writer after peer EOF
            // would flush the disconnected pipe again on Windows.
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
            {
                using var json = new JsonTextReader(new StringReader(line)) { DateParseHandling = DateParseHandling.None };
                var command = JObject.Load(json);
                string id = (string)command["id"];
                try
                {
                    var value = await CallWithErrorLog(command, writer);
                    Send(writer, new { kind = "result", id, value });
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Send(writer, new { kind = "error", id, message = e.GetBaseException().Message });
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            exitCode = 1;
        }
        finally
        {
            busy = false;
            // A broken request pipe ends this session only. Update monitors the owning Server.
            if (Application.isBatchMode && owner == null) EditorApplication.Exit(exitCode);
        }
    }

    static string TypeId(Type type) => type.FullName + ", " + type.Assembly.GetName().Name;

    static Type ResolveType(string id)
    {
        if (id == TypeId(typeof(RPCArgs)) || id == "RPCArgs, Shit.Editor") return typeof(RPCArgs);
        var types = ArgumentTypes();
        var match = types.FirstOrDefault(type => TypeId(type) == id);
        if (match != null) return match;
        // Older configurations used just the full type name.
        var legacy = types.Where(type => type.FullName == id).ToArray();
        if (legacy.Length == 1) return legacy[0];
        throw new JsonSerializationException($"找不到唯一的具体 RPC 参数类型 {id}");
    }

    static IEnumerable<Type> ArgumentTypes() => TypeCache.GetTypesDerivedFrom<RPCArgs>()
        .Where(t => t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters &&
            t.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null) != null)
        .OrderBy(TypeId, StringComparer.Ordinal);

    static IEnumerable<FieldInfo> ArgumentFields(Type type)
    {
        if (type.BaseType != null && type != typeof(RPCArgs))
            foreach (var field in ArgumentFields(type.BaseType)) yield return field;
        foreach (var field in type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.IsInitOnly || field.IsNotSerialized || field.IsDefined(typeof(JsonIgnoreAttribute)) ||
                field.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Text.Json.Serialization.JsonIgnoreAttribute")) continue;
            if (field.IsPublic || field.IsDefined(typeof(SerializeField))) yield return field;
        }
    }

    static object DescribeArgumentType(Type type)
    {
        var instance = Activator.CreateInstance(type, true);
        var defaults = new JObject();
        var enumValues = new JObject();
        var ranges = new JObject();
        var backendOnly = new List<string>();
        var publicInLinks = new List<string>();
        foreach (var field in ArgumentFields(type))
        {
            var value = field.GetValue(instance);
            defaults[field.Name] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            var fieldType = field.FieldType;
            if (field.GetCustomAttribute<RPCBackendOnlyAttribute>() is { } backend)
            {
                backendOnly.Add(field.Name);
                if (backend.PublicInLinks) publicInLinks.Add(field.Name);
            }
            if (field.GetCustomAttribute<RangeAttribute>() is { } range)
                ranges[field.Name] = JObject.FromObject(new { min = range.min, max = range.max,
                    integer = fieldType != typeof(float) && fieldType != typeof(double) && fieldType != typeof(decimal) });
            if (fieldType.IsEnum && !fieldType.IsDefined(typeof(FlagsAttribute), false))
            {
                var choices = new JObject();
                foreach (var name in Enum.GetNames(fieldType))
                    choices[name] = Enum.Format(fieldType, Enum.Parse(fieldType, name), "D");
                enumValues[field.Name] = choices;
            }
        }
        return new { id = TypeId(type), name = type.Name, defaults, enumValues, ranges, backendOnly, publicInLinks };
    }

    static RPCArgs ReadArguments(Type type, JObject command)
    {
        var fields = (JObject)command["fields"];
        if (!DateTimeOffset.TryParseExact((string)command["batchTime"], "yyyy-MM-dd'T'HH:mm:sszzz",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var batchTime))
            throw new InvalidDataException("RPC 批次时间缺失或格式错误，请同步更新 Web 和 Server。");
        var args = (RPCArgs)Activator.CreateInstance(type, true);
        args.BatchTime = batchTime;
        args.MethodResults = command["methodResults"]?.ToObject<Dictionary<string, string>>() ?? new Dictionary<string, string>();
        var serializer = JsonSerializer.Create(new JsonSerializerSettings { MetadataPropertyHandling = MetadataPropertyHandling.Ignore });
        foreach (var field in ArgumentFields(type))
            if (fields.TryGetValue(field.Name, out var value))
                field.SetValue(args, value.ToObject(field.FieldType, serializer));
        return args;
    }

    static void Send(StreamWriter output, object message)
    {
        lock (output) output.WriteLine(JsonConvert.SerializeObject(message, Formatting.None));
    }

    static async Task<object> CallWithErrorLog(JObject command, StreamWriter output)
    {
        if ((string)command["op"] is not ("invoke" or "query")) return await Call(command, output);
        string id = (string)command["id"];
        bool listening = true;
        void Forward(string message, string stackTrace, LogType type)
        {
            if (type is not (LogType.Error or LogType.Assert or LogType.Exception)) return;
            lock (output)
            {
                if (!listening) return;
                try { Send(output, new { id, kind = "log", level = "error", message }); }
                catch (IOException) { listening = false; }
            }
        }
        Application.logMessageReceivedThreaded += Forward;
        try { return await Call(command, output); }
        finally
        {
            lock (output) listening = false;
            Application.logMessageReceivedThreaded -= Forward;
        }
    }

    static MethodInfo[] Methods<T>(Type type) where T : Attribute =>
        TypeCache.GetMethodsWithAttribute<T>().Where(m => m.IsStatic && !m.ContainsGenericParameters &&
            m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == type).ToArray();

    static async Task<object> Call(JObject command, StreamWriter output)
    {
        string op = (string)command["op"];
        if (op == "types")
            return ArgumentTypes().Select(DescribeArgumentType).ToArray();
        var type = ResolveType((string)command["type"]);
        if (op == "query")
        {
            var queries = Methods<RPCQueryAttribute>(type);
            if (queries.Length == 0) return null;
            if (queries.Length > 1) throw new InvalidOperationException(type.Name + " 有多个 RPCQuery");
            var query = queries[0];
            var resultType = query.ReturnType;
            if (resultType.IsGenericType && resultType.GetGenericTypeDefinition() == typeof(Task<>))
                resultType = resultType.GetGenericArguments()[0];
            if (!resultType.IsClass || resultType == typeof(object) || typeof(Task).IsAssignableFrom(resultType) ||
                !(JsonSerializer.Create().ContractResolver.ResolveContract(resultType) is JsonObjectContract))
                throw new InvalidOperationException(query.Name + " 的返回类型必须是查询结果类");
            var args = ReadArguments(type, command);
            var value = query.Invoke(null, new object[] { args });
            if (value is Task pending)
            {
                await pending;
                value = query.ReturnType.GetProperty("Result").GetValue(pending);
            }
            return value == null ? null : JObject.FromObject(value);
        }

        var methods = Methods<RPCAttribute>(type).OrderBy(m => m.GetCustomAttribute<RPCAttribute>().Order)
            .ThenBy(m => TypeId(m.DeclaringType), StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal).ToArray();
        var names = methods.ToLookup(m => m.Name);
        string Name(MethodInfo m) => names[m.Name].Count() == 1 ? m.Name :
            $"{m.DeclaringType.FullName}.{m.Name} ({m.DeclaringType.Assembly.GetName().Name})";
        if (op == "describe") return methods.Select(Name).ToArray();
        if (op != "invoke") throw new InvalidDataException("未知的执行命令 " + op);

        string methodName = (string)command["method"];
        var method = methods.FirstOrDefault(m => Name(m) == methodName) ?? throw new MissingMethodException(methodName);
        var arguments = ReadArguments(type, command);
        string id = (string)command["id"];
        // Keep the pipe responsive even when the invoked method blocks Unity's main thread.
        object pendingProgress = null;
        bool active = true;
        arguments.ProgressSink = (fraction, message) =>
            System.Threading.Interlocked.Exchange(ref pendingProgress, new { kind = "step", id, fraction, message });
        void Flush(object _)
        {
            lock (output)
            {
                if (!active) return;
                var update = System.Threading.Interlocked.Exchange(ref pendingProgress, null);
                if (update == null) return;
                try { Send(output, update); }
                catch (IOException) { active = false; }
                catch (ObjectDisposedException) { active = false; }
            }
        }
        using var timer = new System.Threading.Timer(Flush, null, 200, 200);
        try { return await Invoke(method, arguments, output, id); }
        finally
        {
            arguments.ProgressSink = null;
            lock (output)
            {
                Flush(null);
                active = false;
            }
        }
    }

    static async Task<object> Invoke(MethodInfo method, RPCArgs arguments, StreamWriter output, string id)
    {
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
