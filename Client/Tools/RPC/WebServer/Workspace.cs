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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? BackendRevision { get; set; }
    public string ArgumentType { get; set; } = "";
    public List<Parameter> Fields { get; set; } = [];
    public string Methods { get; set; } = "";
    public List<Connection> Servers { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SingleProjectId { get; set; }

    public IEnumerable<(Connection Server, Project Project)> ActiveProjects() =>
        from server in Servers from project in server.Projects
        where server.Host != RpcNetwork.UnconfiguredHost && (SingleProjectId == null || project.Id == SingleProjectId)
        select (server, project);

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
            var field = service == null ? taskField : taskField with { Text = service.Value!, Enabled = true };
            if (!field.Enabled) continue;
            if (field.EnumValues != null || field.Range != null) field.ValidateText(field.Text);
            try { result[field.Name] = field.Value(); }
            catch (JsonException) when (service != null && field.Kind == JsonValueKind.Null) { result[field.Name] = field.Text; }
            catch (JsonException) { throw new ApiError(400, $"{project.Name} 的参数 {field.Name} 的值不是有效的 JSON。"); }
        }
        return result;
    }
}
sealed class Connection : Row
{
    public required string Host { get; set; }
    public required int Port { get; set; }
    public string Scheme { get; set; } = "http";
    public List<Project> Projects { get; set; } = [];
    public Uri Address() => new UriBuilder(Scheme, Host.Trim('[', ']'), Port).Uri;
}
sealed class Project : Row
{
    public string Path { get; set; } = "";
    public string? Methods { get; set; }
}
sealed class Settings
{
    public int Version { get; init; } = 3;
    public string? RpcTrustedKey { get; init; }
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
            foreach (var server in task!["servers"]?.AsArray() ?? [])
                foreach (var key in new[] { "host", "port" })
                    yield return ($"{server!["id"]}/{key}", server, key);
            foreach (var field in task["fields"]?.AsArray() ?? [])
                yield return ($"{task["id"]}/{field!["name"]}", field, "text");
        }
    }

    static JsonNode Resolve(string key, string value)
    {
        var resolved = RpcNetwork.Expand(value);
        if (key == "port")
        {
            if (int.TryParse(resolved, out var port) && port is > 0 and <= 65535) return JsonValue.Create(port);
            throw new InvalidDataException($"端口 {value} 无法解析，请检查 Repository.config");
        }
        if (key == "host" && resolved.Contains('{'))
            throw new InvalidDataException($"主机 {value} 无法解析，请检查 Repository.config");
        if (key == "host" && resolved.Length == 0) resolved = RpcNetwork.UnconfiguredHost;
        return JsonValue.Create(resolved);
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
            return (config, Convert.ToHexString(SHA256.HashData(bytes)));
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
            Write(bytes);
            saved?.Invoke();
            return (config, Convert.ToHexString(SHA256.HashData(bytes)));
        }
    }

    static byte[] Serialize(Settings config, Dictionary<string, string> references)
    {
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

    void Write(byte[] bytes)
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
            bool changed = false;
            foreach (var group in config.Groups)
            {
                services.Migrate(group);
                foreach (var task in group.Tasks)
                {
                    if (task.BackendRevision.HasValue)
                    {
                        changed |= services.MigrateSnapshot(group.Id, task);
                        continue;
                    }
                    var stored = services.Read(group.Id, task);
                    if (!task.Fields.Any(f => f.BackendOnly) && stored.Parameters.Length == 0) continue;
                    var approved = stored.Parameters.Length == 0 ? null : task.Servers.SelectMany(s => s.Projects
                        .Where(p => stored.Targets.Contains(ServiceSettings.Target(task, s, p, stored.Parameters, legacy: true)))
                        .Select(p => (Server: s, Project: p))).ToArray();
                    task.Fields = task.Fields.Select(f => {
                        var p = stored.Parameters.FirstOrDefault(x => x.Name == f.Name);
                        if (p == null) return f;
                        return f with { BackendOnly = true, Text = f.Enabled ? f.Text : p.Value!, Enabled = true };
                    }).ToList();
                    var enabled = task.Fields.Where(f => f.BackendOnly && f.Enabled)
                        .Select(f => new ServiceParameter(Guid.Empty, f.Name, f.Text, f.Kind)).ToArray();
                    var routeTask = new BuildTask { ArgumentType = task.ArgumentType,
                        Fields = task.Fields.Select(f => f.BackendOnly ? f with { Enabled = false } : f).ToList() };
                    var targets = approved?.Select(x => ServiceSettings.Target(routeTask, x.Server, x.Project, enabled)).ToArray();
                    services.StoreFields(group.Id, task, null, targets);
                    changed = true;
                }
            }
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
                var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in t.Servers)
                {
                    Check(s);
                    if (Uri.CheckHostName(s.Host.Trim('[', ']')) == UriHostNameType.Unknown || s.Port is < 1 or > 65535 ||
                        s.Scheme is not ("http" or "https") || !addresses.Add(s.Address().AbsoluteUri))
                        throw new ApiError(400, "同一任务的服务器地址必须有效且唯一。");
                    foreach (var p in s.Projects) Check(p);
                }
                if (t.SingleProjectId.HasValue && !t.ActiveProjects().Any())
                    throw new ApiError(400, $"任务 {t.Name} 选定的单任务工程不存在。");
            }
        }
    }
}
sealed class ApiError(int status, string message) : Exception(message) { public int Status => status; }
