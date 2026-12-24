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
using UnityEditor;
using UnityEngine;

public static class UnityBuildWorker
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
                !int.TryParse(Environment.GetEnvironmentVariable("UNITY_RELEASE_OWNER_PID"), out int pid)) return;
            try { owner = System.Diagnostics.Process.GetProcessById(pid); }
            catch (ArgumentException) { EditorApplication.Exit(0); return; }
            if (owner.HasExited || owner.StartTime > process.StartTime) { EditorApplication.Exit(0); return; }
        }
        var directory = Path.Combine(Application.dataPath, "../Library/BuildHost");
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
        if (!Application.isBatchMode) throw new InvalidOperationException("请通过外部 构建服务启动。");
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

    static readonly Type[] ArgumentTypes = { typeof(Builder), typeof(PlayerBuilder) };

    static Type ResolveType(string id) => ArgumentTypes.FirstOrDefault(t => TypeId(t) == id)
        ?? throw new JsonSerializationException($"未知的构建类型 {id}");
    static IEnumerable<FieldInfo> ArgumentFields(Type type)
    {
        if (type.BaseType != null && type != typeof(BuildArgs))
            foreach (var field in ArgumentFields(type.BaseType)) yield return field;
        foreach (var field in type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.IsInitOnly || field.IsNotSerialized || field.IsDefined(typeof(JsonIgnoreAttribute)) ||
                field.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Text.Json.Serialization.JsonIgnoreAttribute")) continue;
            if (field.IsPublic || field.IsDefined(typeof(SerializeField))) yield return field;
        }
    }

    static void VisitArguments(object args, Func<string, FieldInfo, object, bool> visit)
    {
        var ancestors = new HashSet<Type>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Walk(Type type, object instance, string prefix)
        {
            if (!ancestors.Add(type) || ancestors.Count > 16)
                throw new InvalidDataException($"构建参数循环引用或嵌套过深：{prefix}");
            bool changed = false;
            foreach (var field in ArgumentFields(type))
            {
                var key = prefix + field.Name;
                var child = field.FieldType;
                if (child.IsDefined(typeof(SerializableAttribute), false) &&
                    !child.IsPrimitive && !child.IsEnum && !child.IsArray && !child.IsGenericType &&
                    child.Namespace != "System" && !typeof(UnityEngine.Object).IsAssignableFrom(child) &&
                    ArgumentFields(child).Any())
                {
                    var nested = field.GetValue(instance) ?? Activator.CreateInstance(child, true);
                    if (Walk(child, nested, key + "."))
                    {
                        field.SetValue(instance, nested);
                        changed = true;
                    }
                    continue;
                }
                if (!keys.Add(key)) throw new InvalidDataException($"构建参数重名：{key}");
                changed |= visit(key, field, instance);
            }
            ancestors.Remove(type);
            return changed;
        }
        Walk(args.GetType(), args, "");
    }

    static object DescribeArgumentType(Type type)
    {
        var instance = Activator.CreateInstance(type, true);
        var defaults = new JObject();
        var enumValues = new JObject();
        var flags = new JArray();
        var ranges = new JObject();
        VisitArguments(instance, (key, field, owner) =>
        {
            var value = field.GetValue(owner);
            defaults[key] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            var fieldType = field.FieldType;
            if (field.GetCustomAttribute<RangeAttribute>() is { } range)
                ranges[key] = JObject.FromObject(new { min = range.min, max = range.max,
                    integer = fieldType != typeof(float) && fieldType != typeof(double) && fieldType != typeof(decimal) });
            if (fieldType.IsEnum)
            {
                bool multi = field.IsDefined(typeof(BuildFlagsAttribute)) || fieldType.IsDefined(typeof(FlagsAttribute), false);
                var choices = new JObject();
                foreach (var name in Enum.GetNames(fieldType))
                {
                    var item = Enum.Parse(fieldType, name);
                    if (multi)
                    {
                        var bits = ulong.Parse(Enum.Format(fieldType, item, "X"), System.Globalization.NumberStyles.HexNumber);
                        if (bits == 0 || (bits & (bits - 1)) != 0) continue;
                    }
                    choices[name] = Enum.Format(fieldType, item, "D");
                }
                enumValues[key] = choices;
                if (multi)
                {
                    flags.Add(key);
                    defaults[key] = string.Join(", ", choices.Properties().Where(p =>
                        ((Enum)value).HasFlag((Enum)Enum.Parse(fieldType, p.Name))).Select(p => p.Name));
                }
            }
            return false;
        });
        return new { id = TypeId(type), name = type.Name, defaults, enumValues, ranges, flags };
    }

    static BuildArgs ReadArguments(Type type, JObject command)
    {
        var fields = (JObject)command["fields"];
        if (!DateTimeOffset.TryParseExact((string)command["batchTime"], "yyyy-MM-dd'T'HH:mm:sszzz",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var batchTime))
            throw new InvalidDataException("构建批次时间缺失或格式错误，请同步更新 Web 和 Server。");
        var args = (BuildArgs)Activator.CreateInstance(type, true);
        args.BatchTime = batchTime;
        var serializer = JsonSerializer.Create(new JsonSerializerSettings { MetadataPropertyHandling = MetadataPropertyHandling.Ignore });
        VisitArguments(args, (key, field, owner) =>
        {
            if (!fields.TryGetValue(key, out var value)) return false;
            var parsed = field.FieldType.IsEnum && value.Type == JTokenType.String
                ? Enum.Parse(field.FieldType, (string)value)
                : value.ToObject(field.FieldType, serializer);
            field.SetValue(owner, parsed);
            return true;
        });
        return args;
    }

    static void Send(StreamWriter output, object message)
    {
        lock (output) output.WriteLine(JsonConvert.SerializeObject(message, Formatting.None));
    }

    static async Task<object> CallWithErrorLog(JObject command, StreamWriter output)
    {
        if ((string)command["op"] is not ("prepare" or "build" or "query")) return await Call(command, output);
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

    static async Task<object> Call(JObject command, StreamWriter output)
    {
        string op = (string)command["op"];
        if (op == "types") return ArgumentTypes.Select(DescribeArgumentType).ToArray();
        var arguments = ReadArguments(ResolveType((string)command["type"]), command);
        if (op == "query") return await arguments.Query();
        if (op is not ("prepare" or "build")) throw new InvalidDataException("未知构建命令 " + op);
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
        try
        {
            if (op == "build") return await arguments.Build();
            arguments.Prepare();
            return null;
        }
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

}
