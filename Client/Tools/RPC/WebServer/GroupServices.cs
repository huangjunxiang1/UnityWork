using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

sealed record ServiceParameter(Guid Id, string Name, string? Value, JsonValueKind? Kind = null, bool Enabled = true);
sealed record BackendField(int Position, Parameter Definition);
sealed record ServiceSettings(Guid Revision, ServiceParameter[] Parameters, string[] Targets, string ArgumentType = "",
    BackendField[]? Schema = null)
{
    public void RestoreSchema(BuildTask task)
    {
        if (Schema == null || Schema.Length == 0) return;
        var names = Schema.Select(f => f.Definition.Name).ToHashSet(StringComparer.Ordinal);
        task.Fields.RemoveAll(f => names.Contains(f.Name));
        foreach (var field in Schema.OrderBy(f => f.Position))
            task.Fields.Insert(Math.Clamp(field.Position, 0, task.Fields.Count), field.Definition);
    }

    public static string Target(BuildTask task, Connection connection, Project project, ServiceParameter[] parameters, bool legacy = false)
    {
        string? Route(string name)
        {
            var field = task.Fields.Find(f => f.Name == name);
            if (field?.Enabled == true) return "field:" + field.Text;
            var stored = Array.Find(parameters, p => p.Name == name);
            return stored == null ? null : "service:" + (stored.Kind ?? field?.Kind);
        }
        var route = new List<string?> { connection.Address().AbsoluteUri, project.Path, task.ArgumentType, Route("url"), Route("upmethod") };
        if (!legacy) route.Add(Route("path"));
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(route)));
    }
}

sealed class GroupServices(string configPath, IDataProtectionProvider protection)
{
    readonly string directory = RpcProtocol.IdentityDirectory(configPath);
    static readonly ServiceSettings Empty = new(Guid.Empty, [], []);
    string FileName(Guid group, Guid task) => Path.Combine(directory, $"task-{group:N}-{task:N}.dat");
    IDataProtector Protector(Guid group, Guid task) => protection.CreateProtector("UnityRPC.TaskParameters.v1", group.ToString("N"), task.ToString("N"));

    static ServiceSettings ReadFile(string path, IDataProtector protector)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var buffer = new MemoryStream();
            file.CopyTo(buffer);
            return JsonSerializer.Deserialize<ServiceSettings>(protector.Unprotect(buffer.ToArray())) ?? throw new InvalidDataException("隐式参数文件为空。");
        }
        catch (FileNotFoundException) { return Empty; }
    }

    public ServiceSettings Read(Guid group, BuildTask task)
    {
        var path = task.BackendRevision is {} revision ? Snapshot(group, task.Id, revision) : FileName(group, task.Id);
        var data = ReadFile(path, Protector(group, task.Id));
        if (task.BackendRevision.HasValue && task.BackendRevision != data.Revision)
            throw new InvalidDataException("任务后台参数文件缺失或版本不符。");
        if (data.ArgumentType != task.ArgumentType || (!task.BackendRevision.HasValue && string.IsNullOrEmpty(task.ArgumentType)))
            return new(data.Revision, [], [], task.ArgumentType);
        if (task.BackendRevision.HasValue) return data;
        return data with { Parameters = data.Parameters.Where(p => p.Kind is {} kind &&
            task.Fields.Any(f => f.Matches(new Parameter(p.Name, kind, "", false)))).ToArray() };
    }

    static string[] Targets(BuildTask task, ServiceParameter[] parameters) =>
        task.ActiveProjects().Select(x => ServiceSettings.Target(task, x.Server, x.Project, parameters)).Distinct().Order().ToArray();

    public void Migrate(Group group)
    {
        var legacy = Path.Combine(directory, $"services-{group.Id:N}.dat");
        if (!File.Exists(legacy)) return;
        var old = ReadFile(legacy, protection.CreateProtector("UnityRPC.GroupServices.v1", group.Id.ToString("N")));
        foreach (var task in group.Tasks)
        {
            if (string.IsNullOrWhiteSpace(task.ArgumentType) || File.Exists(FileName(group.Id, task.Id))) continue;
            var parameters = old.Parameters.Where(p => task.Fields.Exists(f => f.Name == p.Name))
                .Select(p => p with { Kind = task.Fields.First(f => f.Name == p.Name).Kind }).ToArray();
            if (parameters.Length == 0) continue;
            var approved = task.Servers.SelectMany(s => s.Projects.Select(p =>
                ServiceSettings.Target(task, s, p, parameters, legacy: true))).Intersect(old.Targets).ToArray();
            Write(group.Id, task.Id, new(Guid.NewGuid(), parameters, approved, task.ArgumentType));
        }
        File.Move(legacy, legacy + ".legacy", true);
    }

    string Snapshot(Guid group, Guid task, Guid revision) =>
        Path.Combine(directory, $"task-{group:N}-{task:N}-{revision:N}.dat");

    public bool MigrateSnapshot(Guid group, BuildTask task)
    {
        var data = Read(group, task);
        if (data.Schema != null) return false;
        // Older snapshots contain the values. Their field definitions were in config.json.
        foreach (var p in data.Parameters)
        {
            if (task.Fields.All(f => f.Name != p.Name))
                task.Fields.Add(new(p.Name, p.Kind ?? JsonValueKind.String, "", false, BackendOnly: true));
        }
        var names = data.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var schema = task.Fields.Select((f, i) => new BackendField(i, f))
            .Where(f => f.Definition.BackendOnly || names.Contains(f.Definition.Name))
            .Select(f => f with { Definition = f.Definition with { Text = "", Enabled = false, BackendOnly = true } }).ToArray();
        var revision = Guid.NewGuid();
        Write(group, task.Id, data with { Revision = revision, Schema = schema }, Snapshot(group, task.Id, revision));
        task.BackendRevision = revision;
        task.Fields.RemoveAll(f => f.BackendOnly || names.Contains(f.Name));
        return true;
    }

    public void LoadFields(Guid group, BuildTask task, bool canEdit)
    {
        if (!canEdit) task.Fields.RemoveAll(f => f.BackendOnly);
        else if (task.BackendRevision.HasValue)
        {
            var stored = Read(group, task);
            stored.RestoreSchema(task);
            var values = stored.Parameters.ToDictionary(p => p.Name);
            task.Fields = task.Fields.Select(f => f.BackendOnly && values.TryGetValue(f.Name, out var p)
                ? f with { Text = p.Value!, Enabled = p.Enabled } : f).ToList();
        }
        task.BackendRevision = null;
    }

    // Publish the encrypted snapshot before the atomic workspace write references it.
    public void StoreFields(Guid group, BuildTask task, BuildTask? previous, string[]? migratedTargets = null)
    {
        var old = previous == null ? Empty : Read(group, previous);
        task.BackendRevision = null;
        var values = new List<ServiceParameter>();
        var schema = new List<BackendField>();
        for (int i = 0; i < task.Fields.Count; i++)
        {
            var field = task.Fields[i];
            if (previous?.ArgumentType == task.ArgumentType && old.Parameters.Any(p => p.Name == field.Name))
                field = field with { BackendOnly = true };
            if (field.Enabled) field.ValidateText(field.Text);
            if (!field.BackendOnly) continue;
            var entry = Array.Find(old.Parameters, p => p.Name == field.Name);
            values.Add(new(entry?.Id ?? Guid.NewGuid(), field.Name, field.Text, field.Kind, field.Enabled));
            var definition = field with { Text = "", Enabled = false };
            task.Fields[i] = definition;
            schema.Add(new(i, definition));
        }
        task.Fields.RemoveAll(f => f.BackendOnly);
        if (values.Count == 0 && previous?.BackendRevision == null) return;
        var parameters = values.ToArray();
        var targets = Targets(task, parameters.Where(p => p.Enabled).ToArray());
        if (migratedTargets != null) targets = targets.Intersect(migratedTargets).ToArray();
        if (previous?.BackendRevision != null && old.ArgumentType == task.ArgumentType &&
            old.Parameters.SequenceEqual(parameters) && JsonSerializer.Serialize(old.Schema) == JsonSerializer.Serialize(schema) &&
            Targets(previous, parameters.Where(p => p.Enabled).ToArray()).SequenceEqual(targets))
        {
            task.BackendRevision = previous.BackendRevision;
            return;
        }
        var revision = Guid.NewGuid();
        Write(group, task.Id, new(revision, parameters, targets, task.ArgumentType, schema.ToArray()), Snapshot(group, task.Id, revision));
        task.BackendRevision = revision;
    }

    void Write(Guid group, Guid task, ServiceSettings data, string? destination = null)
    {
        var path = destination ?? FileName(group, task);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var opt = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) opt.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            var bytes = Protector(group, task).Protect(JsonSerializer.SerializeToUtf8Bytes(data));
            using (var file = new FileStream(tmp, opt)) { file.Write(bytes); file.Flush(true); }
            File.Move(tmp, path, true);
        }
        finally { File.Delete(tmp); }
    }

    public void Remove(Guid group, Guid task) => File.Delete(FileName(group, task));

    public void CleanUnusedSnapshots(IEnumerable<Group> groups)
    {
        var active = groups.SelectMany(g => g.Tasks.Where(t => t.BackendRevision.HasValue)
            .Select(t => Snapshot(g.Id, t.Id, t.BackendRevision!.Value))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(directory, "task-*-*-*.dat"))
        {
            var ids = Path.GetFileNameWithoutExtension(file).Split('-');
            if (ids.Length == 4 && ids.Skip(1).All(id => Guid.TryParseExact(id, "N", out _)) &&
                !active.Contains(file) && File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1))
                File.Delete(file);
        }
    }
}
