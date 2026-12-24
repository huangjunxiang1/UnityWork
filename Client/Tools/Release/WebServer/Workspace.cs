using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

sealed record ParameterRange(double Min, double Max, bool Integer);
sealed record Parameter(string Name, JsonValueKind Kind, string Text, bool Enabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? EnumValues = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ParameterRange? Range = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BackendOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? GuestView = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? GuestEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsFlags = false)
{
    [JsonIgnore] public bool CanView => GuestView ?? !BackendOnly;
    [JsonIgnore] public bool CanChange => CanView && (GuestEdit ?? !BackendOnly);
    public Parameter ForGuest() => this with {
        GuestView = true, GuestEdit = CanChange, BackendOnly = false
    };

    public Parameter Stored() => this with { EnumValues = null, Range = null, IsFlags = false };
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
        if (IsFlags)
        {
            var selected = value.Split(',', StringSplitOptions.TrimEntries);
            if (EnumValues == null || selected.Any(v => !EnumValues.ContainsKey(v)) ||
                selected.Distinct().Count() != selected.Length)
                throw new ApiError(400, $"请为 {Name} 勾选至少一个有效选项。");
        }
        else if (EnumValues != null && !EnumValues.ContainsKey(value))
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
sealed class Group : Row
{
    public List<BuildTask> Tasks { get; set; } = [];
    [JsonIgnore] public BuildTask Connection { get; } = new() { Id = Guid.Empty, ArgumentType = "project:upload" };
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Parameter>? Upload { get; set; }
}
sealed class BuildTask : Row
{
    [JsonIgnore]
    public byte[]? EncryptedFields { get; set; }
    public string ArgumentType { get; set; } = "";
    public string[] ServerSteps { get; set; } = [];
    public List<Parameter> Fields { get; set; } = [];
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
            if (!field.CanChange) throw new ApiError(403, "无权修改此参数。");
            if (change.Enabled) field.ValidateText(change.Text);
            Fields[index] = field with { Text = change.Text, Enabled = change.Enabled };
        }
    }

    public JsonObject Arguments(Project project, Parameter[] services)
    {
        if (string.IsNullOrWhiteSpace(ArgumentType)) throw new ApiError(400, $"任务 {Name} 需要选择参数类型。");
        var result = new JsonObject();
        foreach (var taskField in Fields)
        {
            var service = Array.Find(services, s => s.Name == taskField.Name && s.Enabled);
            var field = service == null ? taskField : taskField with { Text = ReleaseNetwork.Expand(service.Text), Enabled = true };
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
}
sealed class Settings
{
    public int Version { get; init; } = 3;
    public string[] PublicInLinks { get; init; } = [];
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
        return JsonValue.Create(ReleaseNetwork.Expand(value));
    }

    readonly string directory = ReleaseProtocol.IdentityDirectory(path);
    string InstancesPath => Path.Combine(directory, "task-instances.json");
    static string Key(Group g, BuildTask t) => $"{g.Id:N}/{t.Id:N}";

    IEnumerable<(string File, BuildTask Task)> LocalFiles(Settings config)
    {
        foreach (var group in config.Groups)
        {
            yield return (Path.Combine(directory, "projects", $"{group.Id:N}.dat"), group.Connection);
            foreach (var task in group.Tasks)
                yield return (Path.Combine(directory, "tasks", $"{task.Id:N}.dat"), task);
        }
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
            var local = File.Exists(InstancesPath) ? File.ReadAllBytes(InstancesPath) : "{}"u8.ToArray();
            var instances = JsonSerializer.Deserialize<Dictionary<string, List<Project>>>(local, Json)
                ?? throw new InvalidDataException("本机任务实例配置无效");
            foreach (var group in config.Groups)
                foreach (var task in group.Tasks)
                    task.Instances = instances.GetValueOrDefault(Key(group, task)) ?? [];
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Include(byte[] data)
            {
                hash.AppendData(BitConverter.GetBytes(data.Length));
                hash.AppendData(data);
            }
            Include(bytes);
            Include(local);
            foreach (var (file, task) in LocalFiles(config))
            {
                if (File.Exists(file)) task.EncryptedFields = File.ReadAllBytes(file);
                Include(task.EncryptedFields ?? []);
            }
            return (config, Convert.ToHexString(hash.GetHashAndReset()));
        }
    }

    void Commit(Settings config, string[] previous, byte[] shared, Action saved)
    {
        var instances = config.Groups.SelectMany(g => g.Tasks.Where(t => t.Instances.Count > 0)
            .Select(t => KeyValuePair.Create(Key(g,t), t.Instances))).ToDictionary();
        var files = LocalFiles(config).ToDictionary(x => x.File, x => x.Task.EncryptedFields);
        foreach (var file in previous) files.TryAdd(file, null);
        files[InstancesPath] = JsonSerializer.SerializeToUtf8Bytes(instances, Json);
        files[path] = shared;
        var undo = new Stack<(string File, byte[]? Bytes)>();
        static void Replace(string file, byte[]? data)
        {
            if (data == null) File.Delete(file);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                WriteAtomic(file, data);
            }
        }
        try
        {
            foreach (var (file, data) in files)
            {
                var old = File.Exists(file) ? File.ReadAllBytes(file) : null;
                if (old == null ? data == null : data != null && old.SequenceEqual(data)) continue;
                if (file == path && old != null && data != null &&
                    JsonNode.DeepEquals(JsonNode.Parse(Encoding.UTF8.GetString(old).TrimStart('\uFEFF')), JsonNode.Parse(data))) continue;
                Replace(file, data);
                undo.Push((file, old));
            }
            saved();
        }
        catch
        {
            foreach (var (file, data) in undo) Replace(file, data);
            throw;
        }
    }
    static byte[] Serialize(Settings config, Dictionary<string, string> references)
    {
        foreach (var group in config.Groups) group.Upload = null;
        foreach (var task in config.Groups.SelectMany(g => g.Tasks))
            task.Fields = task.Fields.Select(f => f.Stored()).ToList();
        var root = JsonSerializer.SerializeToNode(config, Json)!;
        foreach (var group in root["groups"]!.AsArray())
        foreach (var task in group!["tasks"]!.AsArray())
            task!.AsObject().Remove("instances");
        foreach (var (id, node, key) in Endpoints(root))
            if (references.TryGetValue(id, out var value) && JsonNode.DeepEquals(node[key], Resolve(key, value)))
                node[key] = value;
        return JsonSerializer.SerializeToUtf8Bytes(root, Json);
    }

    FileStream LockFile() => new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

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

    public string SaveGroups(AccountInfo user, Edit edit, GroupServices services, Action<List<Group>> updateGrants)
    {
        if (!user.IsAdmin) throw new ApiError(403, "仅管理员可保存配置。");
        lock (gate)
        {
            using var writer = LockFile();
            var references = new Dictionary<string, string>();
            var (config, revision) = Read(references);
            if (edit.Revision != revision) throw new ApiError(409, "配置已在其他窗口更改，请刷新后再编辑。");
            var previous = LocalFiles(config).Select(x => x.File).ToArray();
            Validate(edit.Groups);
            foreach (var group in edit.Groups)
            {
                var before = config.Groups.Find(g => g.Id == group.Id);
                if (before != null && !before.Tasks.Select(t => t.Id).SequenceEqual(group.Tasks.Select(t => t.Id)))
                    throw new ApiError(400, "不能替换任务或调整任务顺序。");
                group.Connection.Fields = group.Upload ?? throw new ApiError(400, "请重新加载项目传输设置。");
                group.Upload = null;
                ReleaseConfig.Prepare(group.Connection);
                services.StoreFields(group.Id, group.Connection, before?.Connection);
                foreach (var task in group.Tasks)
                    services.StoreFields(group.Id, task, before?.Tasks.Find(t => t.Id == task.Id));
            }
            config.Groups = edit.Groups;
            Commit(config, previous, Serialize(config, references), () => updateGrants(config.Groups));
            return Read().Revision;
        }
    }
    public (Group Group, BuildTask Task) FindRelease(Guid id, AccountInfo user, bool write)
    {
        foreach (var group in Read().Config.Groups.Where(user.SeesGroup))
        {
            var task = group.Tasks.Find(t => t.Id == id && t.ArgumentType == ReleaseConfig.Type);
            if (task == null) continue;
            if (write && !user.Sees(group.Id, id)) throw new ApiError(403, "没有此任务的发布保存权限。");
            return (group, task);
        }
        throw new ApiError(404, "发布任务不存在。");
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
            if (!g.Tasks.Select(t => (t.Name, t.ArgumentType)).SequenceEqual(new[]
                {
                    ("测试配置", "Builder, Game.Editor"),
                    ("测试资源", "Builder, Game.Editor"),
                    ("测试运行包", "PlayerBuilder, Game.Editor"),
                    ("正式发布配置", ReleaseConfig.Type)
                }))
                throw new ApiError(400, "项目任务的名称、类型和顺序固定，请重新加载工作台。");
            foreach (var t in g.Tasks)
            {
                Check(t);
                if (t.ArgumentType is not ("Builder, Game.Editor" or "PlayerBuilder, Game.Editor" or ReleaseConfig.Type))
                    throw new ApiError(400, "仅支持资源打包、运行包打包和配置发布。");
                if (t.ArgumentType == ReleaseConfig.Type && t.ServerSteps.Length > 0 ||
                    t.ArgumentType == "PlayerBuilder, Game.Editor" && t.ServerSteps.Contains("Cleanup"))
                    throw new ApiError(400, "此任务不支持所选构建步骤。");
                if (t.ServerSteps.Any(s => s is not ("GitOrSvnPull" or "Upload" or "Cleanup")) ||
                    (t.ServerSteps.Contains("Cleanup") && !t.ServerSteps.Contains("Upload")))
                    throw new ApiError(400, "清理步骤需要先启用上传。");
                if (t.Fields.Any(f => !f.CanView && f.GuestEdit == true))
                    throw new ApiError(400, "游客可改的字段必须可看。");
                if (t.Fields.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != t.Fields.Count)
                    throw new ApiError(400, "任务参数名称重复。");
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
