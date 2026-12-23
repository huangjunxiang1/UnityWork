using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

sealed record ParameterRange(double Min, double Max, bool Integer);
sealed record Parameter(string Name, JsonValueKind Kind, string Text, bool Enabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? EnumValues = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ParameterRange? Range = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BackendOnly = false)
{
    public Parameter Stored() => this with { EnumValues = null, Range = null };
    public static Parameter From(string name, JsonNode? value, Dictionary<string, string>? choices = null)
    {
        var kind = value?.GetValueKind() ?? JsonValueKind.Null;
        var text = kind == JsonValueKind.String ? (string)value! : value?.ToJsonString() ?? "null";
        if (choices is { Count: > 0 })
        {
            var member = choices.ContainsKey(text) ? text : choices.FirstOrDefault(pair => pair.Value == text).Key;
            if (member != null) return new(name, JsonValueKind.String, member, true, choices);
        }
        return new(name, kind, text, true);
    }
    public bool Matches(Parameter field) => Name == field.Name && (Kind == field.Kind ||
        (Kind is JsonValueKind.True or JsonValueKind.False) && (field.Kind is JsonValueKind.True or JsonValueKind.False));
    public JsonNode? Value() => Kind == JsonValueKind.String ? JsonValue.Create(Text) : JsonNode.Parse(Text);

    public void ValidateText(string value)
    {
        if (Range is {} range && (!double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) ||
            number < range.Min || number > range.Max || (range.Integer && number != Math.Truncate(number))))
            throw new ApiError(400, $"字段 {Name} 须在 {range.Min} 到 {range.Max} 之间。");
        if (EnumValues != null && !EnumValues.ContainsKey(value))
            throw new ApiError(400, $"字段 {Name} 的值必须是 {string.Join("、", EnumValues.Keys)}。");
        if (Kind is JsonValueKind.String or JsonValueKind.Null) return;
        try
        {
            using var json = JsonDocument.Parse(value);
            if (!Matches(this with { Kind = json.RootElement.ValueKind })) throw new JsonException();
        }
        catch (JsonException) { throw new ApiError(400, $"字段 {Name} 的值与参数类型不符。"); }
    }
}

abstract class Row
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "";
}
sealed class Group : Row { public List<BuildTask> Tasks { get; set; } = []; }
sealed class BuildTask : Row
{
    [JsonIgnore]
    public Guid? BackendRevision { get; set; }
    public string ArgumentType { get; set; } = "";
    public List<Parameter> Fields { get; set; } = [];
    public string Methods { get; set; } = "";
    public List<Project> Instances { get; set; } = [];

    // The workspace gives each job request its own deserialized task.
    public void ApplyRunFields(Parameter[] changes)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            if (change?.Text == null || !names.Add(change.Name))
                throw new ApiError(400, "临时参数缺少值或字段重复。");
            var index = Fields.FindIndex(f => f.Matches(change));
            if (index < 0) throw new ApiError(400, $"临时参数 {change.Name} 与当前任务类型不匹配。");
            var field = Fields[index];
            if (field.BackendOnly) throw new ApiError(403, "无权临时覆盖后台参数。");
            if (change.Enabled) field.ValidateText(change.Text);
            Fields[index] = field with { Text = change.Text, Enabled = change.Enabled };
        }
    }

    public JsonObject Arguments(Project project, ServiceParameter[] services)
    {
        if (string.IsNullOrWhiteSpace(ArgumentType)) throw new ApiError(400, $"任务 {Name} 需要选择参数类型。");
        var result = new JsonObject();
        foreach (var taskField in Fields)
        {
            var service = Array.Find(services, s => s.Name == taskField.Name && s.Enabled);
            var field = service == null ? taskField : taskField with { Text = RpcNetwork.Expand(service.Value!), Enabled = true };
            if (!field.Enabled) continue;
            if (field.EnumValues != null || field.Range != null) field.ValidateText(field.Text);
            try { result[field.Name] = field.Value(); }
            catch (JsonException) when (service != null && field.Kind == JsonValueKind.Null) { result[field.Name] = field.Text; }
            catch (JsonException) { throw new ApiError(400, $"{project.Name} 的参数 {field.Name} 的值不是有效的 JSON。"); }
        }
        return result;
    }
}
sealed class Project : Row
{
    public string DeviceId { get; set; } = "";
    public string? Methods { get; set; }
}
sealed class Settings
{
    public int Version { get; init; } = 3;
    public List<Group> Groups { get; set; } = [];
}
sealed record Edit(string Revision, List<Group> Groups);

sealed class Workspace(string path)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    readonly object gate = new();
    // Keep references on disk if an edit leaves the resolved endpoint unchanged.
    static IEnumerable<(string Id, JsonNode Node, string Key)> Endpoints(JsonNode root)
    {
        foreach (var group in root["groups"]?.AsArray() ?? [])
        foreach (var task in group!["tasks"]?.AsArray() ?? [])
        {
            foreach (var field in task!["fields"]?.AsArray() ?? [])
                yield return ($"{task["id"]}/{field!["name"]}", field, "text");
        }
    }

    static JsonNode Resolve(string key, string value)
    {
        return JsonValue.Create(RpcNetwork.Expand(value));
    }

    readonly string indexPath = Path.Combine(RpcProtocol.IdentityDirectory(path), "task-index.json");
    static string Key(Group g, BuildTask t) => $"{g.Id:N}/{t.Id:N}";

    void SaveIndex(Settings config)
    {
        var entries = config.Groups.SelectMany(g => g.Tasks.Where(t => t.BackendRevision.HasValue)
            .Select(t => KeyValuePair.Create(Key(g,t), t.BackendRevision!.Value))).ToDictionary();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entries, Json);
        if (File.Exists(indexPath) && File.ReadAllBytes(indexPath).SequenceEqual(bytes)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        WriteAtomic(indexPath, bytes);
    }

    public (Settings Config, string Revision) Read() => Read(null);

    (Settings Config, string Revision) Read(Dictionary<string, string>? references)
    {
        lock (gate)
        {
            var bytes = File.ReadAllBytes(path);
            var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            var root = JsonNode.Parse(text)!;
            foreach (var (id, node, key) in Endpoints(root))
            {
                if (node[key] is not JsonValue item || !item.TryGetValue<string>(out var value) || !value.Contains('{')) continue;
                node[key] = Resolve(key, value);
                if (references != null) references[id] = value;
            }
            var config = root.Deserialize<Settings>(Json) ?? throw new InvalidDataException("config.json 为空");
            if (config.Version != 3) throw new InvalidDataException("不支持的 config.json 版本");
            byte[] index = File.Exists(indexPath) ? File.ReadAllBytes(indexPath) : "{}"u8.ToArray();
            var entries = JsonSerializer.Deserialize<Dictionary<string, Guid>>(index)
                ?? throw new InvalidDataException("本机任务索引无效");
            foreach (var group in config.Groups)
            foreach (var task in group.Tasks)
                if (entries.TryGetValue(Key(group, task), out var id)) task.BackendRevision = id;
            return (config, Convert.ToHexString(SHA256.HashData(bytes.Concat(index).ToArray())));
        }
    }

    public (Settings Config, string Revision) Change(Action<Settings> edit, string? expected = null, Action? saved = null)
    {
        lock (gate)
        {
            using var writer = LockFile();
            var references = new Dictionary<string, string>();
            var (config, revision) = Read(references);
            if (expected != null && expected != revision) throw new ApiError(409, "配置已在其他窗口更改，请刷新后再编辑。");
            edit(config);
            Validate(config.Groups);
            var bytes = Serialize(config, references);
            if (!File.ReadAllBytes(path).SequenceEqual(bytes)) Write(bytes);
            SaveIndex(config);
            saved?.Invoke();
            return Read();
        }
    }

    static byte[] Serialize(Settings config, Dictionary<string, string> references)
    {
        foreach (var task in config.Groups.SelectMany(g => g.Tasks))
            task.Fields = task.Fields.Select(f => f.Stored()).ToList();
        var root = JsonSerializer.SerializeToNode(config, Json)!;
        foreach (var (id, node, key) in Endpoints(root))
            if (references.TryGetValue(id, out var value) && JsonNode.DeepEquals(node[key], Resolve(key, value)))
                node[key] = value;
        return JsonSerializer.SerializeToUtf8Bytes(root, Json);
    }

    FileStream LockFile() => new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    public void MigrateAccount(LocalAccountStore accounts)
    {
        lock (gate)
        {
            using var writer = LockFile();
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var key = root.Select(p => p.Key).FirstOrDefault(k => k.Equals("account", StringComparison.OrdinalIgnoreCase));
            if (key == null) return;
            if (root[key] is JsonNode node)
            {
                var legacy = node.Deserialize<LegacyAccount>(Json) ?? throw new InvalidDataException("旧网页账号无法读取。");
                // Scope migration must use the IDs that will be written to the workspace.
                var missingIds = root["groups"]!.AsArray().Select(n => n!.AsObject())
                    .SelectMany(g => (g["tasks"]?.AsArray() ?? []).Select(t => t!.AsObject()).Prepend(g))
                    .Where(row => !row.ContainsKey("id")).ToArray();
                if (missingIds.Length > 0)
                {
                    foreach (var g in missingIds) g["id"] = Guid.NewGuid();
                    Write(JsonSerializer.SerializeToUtf8Bytes(root, Json));
                }
                accounts.Initialize(legacy);
            }
            root.Remove(key);
            Write(JsonSerializer.SerializeToUtf8Bytes(root, Json));
        }
    }

    void Write(byte[] bytes) => WriteAtomic(path, bytes);

    static void WriteAtomic(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options)) { stream.Write(bytes); stream.Flush(true); }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    static List<T> MergeVisible<T>(List<T> original, List<T> changes, Func<T, bool> visible)
    {
        var pending = new Queue<T>(changes);
        var merged = new List<T>();
        foreach (var item in original)
        {
            if (!visible(item)) merged.Add(item);
            else if (pending.TryDequeue(out var next)) merged.Add(next);
        }
        merged.AddRange(pending);
        return merged;
    }

    public string SaveGroups(AccountInfo user, Edit edit, GroupServices services, Action<List<Group>, Guid[]> updateGrants)
    {
        List<Group> previous = [], merged = [];
        List<Guid> created = [];
        var (_, revision) = Change(config =>
        {
            previous = config.Groups;
            merged = edit.Groups;
            if (!user.IsAdmin)
            {
                var editable = previous.Where(user.SeesGroup).ToDictionary(g => g.Id);
                var parents = previous.SelectMany(g => g.Tasks.Select(t => (t.Id, Group: g.Id))).ToDictionary(p => p.Id, p => p.Group);
                foreach (var group in edit.Groups)
                {
                    if (!editable.TryGetValue(group.Id, out var old)) throw new ApiError(403, "只能配置已授权的工程组。");
                    foreach (var task in group.Tasks)
                    {
                        if (!parents.TryGetValue(task.Id, out var parent)) created.Add(task.Id);
                        else if (parent != group.Id || !user.Sees(parent, task.Id)) throw new ApiError(403, "只能配置已授权的任务组。");
                    }
                    group.Tasks = MergeVisible(old.Tasks, group.Tasks, t => user.Sees(group.Id, t.Id));
                }
                var retained = edit.Groups.Select(g => g.Id).ToHashSet();
                if (editable.Values.Any(g => !retained.Contains(g.Id) && g.Tasks.Any(t => !user.Sees(g.Id, t.Id))))
                    throw new ApiError(403, "删除工程组需要拥有其全部任务组的可见权限。");
                merged = MergeVisible(previous, edit.Groups, user.SeesGroup);
            }
            Validate(merged);
            foreach (var group in merged)
            {
                var before = previous.Find(g => g.Id == group.Id);
                foreach (var task in group.Tasks)
                {
                    var old = before?.Tasks.Find(t => t.Id == task.Id);
                    if (!ReferenceEquals(task, old)) services.StoreFields(group.Id, task, old);
                }
            }
            config.Groups = merged;
        }, edit.Revision ?? "", () =>
        {
            updateGrants(merged, created.ToArray());
            foreach (var group in previous)
            {
                var nextGroup = merged.Find(g => g.Id == group.Id);
                foreach (var task in group.Tasks)
                {
                    var nextTask = nextGroup?.Tasks.Find(t => t.Id == task.Id);
                    if (nextTask == null) services.Remove(group.Id, task.Id);
                }
            }
        });
        return revision;
    }

    public void MigrateServices(GroupServices services)
    {
        lock (gate)
        {
            using var writer = LockFile();
            var references = new Dictionary<string, string>();
            var config = Read(references).Config;
            var legacy = JsonNode.Parse(File.ReadAllText(path))!["groups"]!.AsArray()
                .SelectMany(g => g!["tasks"]?.AsArray() ?? [])
                .Where(t => t!["backendRevision"] != null)
                .ToDictionary(t => t!["id"]!.GetValue<Guid>(), t => t!["backendRevision"]!.GetValue<Guid>());
            bool firstRun = !File.Exists(indexPath);
            bool changed = legacy.Count > 0 || config.Groups.SelectMany(g => g.Tasks).SelectMany(t => t.Fields)
                .Any(f => f.EnumValues != null || f.Range != null);
            foreach (var group in config.Groups)
            {
                services.Migrate(group);
                foreach (var task in group.Tasks)
                {
                    if (firstRun)
                        task.BackendRevision = services.FindSnapshot(group.Id, task.Id, legacy.GetValueOrDefault(task.Id));
                    if (task.BackendRevision.HasValue)
                    {
                        if (services.MissingSnapshot(group.Id, task))
                        {
                            Console.Error.WriteLine($"[{group.Name} / {task.Name}] 本机缺少后台参数，请管理员刷新任务、填写并保存后再执行。");
                            continue;
                        }
                        changed |= services.MigrateSnapshot(group.Id, task);
                        if (task.Fields.Any(f => f.BackendOnly))
                        {
                            services.LoadFields(group.Id, task, true);
                            services.StoreFields(group.Id, task, null);
                            changed = true;
                        }
                        continue;
                    }
                    var stored = services.Read(group.Id, task);
                    if (!task.Fields.Any(f => f.BackendOnly) && stored.Parameters.Length == 0) continue;
                    task.Fields = task.Fields.Select(f => {
                        var p = stored.Parameters.FirstOrDefault(x => x.Name == f.Name);
                        if (p == null) return f;
                        return f with { BackendOnly = true, Text = f.Enabled ? f.Text : p.Value!, Enabled = true };
                    }).ToList();
                    services.StoreFields(group.Id, task, null);
                    changed = true;
                }
            }
            SaveIndex(config);
            if (changed) Write(Serialize(config, references));
            services.CleanUnusedSnapshots(config.Groups);
        }
    }

    public (Guid Group, BuildTask Task) FindTask(Guid id, AccountInfo user)
    {
        foreach (var group in Read().Config.Groups.Where(g => user.Sees(g.Id, id)))
            if (group.Tasks.Find(t => t.Id == id) is {} task) return (group.Id, task);
        throw new ApiError(404, "任务不存在。");
    }

    public static void Validate(List<Group> groups)
    {
        var ids = new HashSet<Guid>();
        void Check(Row row)
        {
            if (row.Id == Guid.Empty || !ids.Add(row.Id) || string.IsNullOrWhiteSpace(row.Name))
                throw new ApiError(400, "列表项名称不能为空，标识必须唯一。");
        }
        foreach (var g in groups)
        {
            Check(g);
            foreach (var t in g.Tasks)
            {
                Check(t);
                var devices = new HashSet<string>();
                foreach (var s in t.Instances)
                {
                    Check(s);
                    if (string.IsNullOrEmpty(s.DeviceId) || (
                        (!System.Text.RegularExpressions.Regex.IsMatch(s.DeviceId, @"\A[a-f0-9]{64}\z") || !devices.Add(s.DeviceId))))
                        throw new ApiError(400, "构建机标识无效或同一任务重复选择了同一设备。");
                }
            }
        }
    }
}
sealed class ApiError(int status, string message) : Exception(message) { public int Status => status; }
