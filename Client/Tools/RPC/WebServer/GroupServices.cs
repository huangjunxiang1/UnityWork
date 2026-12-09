using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

sealed record ServiceParameter(Guid Id, string Name, string? Value, JsonValueKind? Kind = null);
sealed record ServiceEdit(Guid Revision, ServiceParameter[] Parameters, string ArgumentType);
sealed record ServiceSettings(Guid Revision, ServiceParameter[] Parameters, string[] Targets, string ArgumentType = "")
{
    public ServiceEdit ForEditor() => new(Revision, Parameters, ArgumentType);

    public static string Target(BuildTask task, Connection connection, Project project, ServiceParameter[] parameters)
    {
        string? Route(string name)
        {
            var field = task.Fields.Find(f => f.Name == name);
            if (field?.Enabled == true) return "field:" + field.Text;
            return field != null && parameters.Any(p => p.Name == name) ? "service:" + field.Kind : null;
        }
        var route = new[] { connection.Address().AbsoluteUri, project.Path, task.ArgumentType, Route("url"), Route("upmethod") };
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
        var data = ReadFile(FileName(group, task.Id), Protector(group, task.Id));
        if (data.ArgumentType != task.ArgumentType || string.IsNullOrEmpty(task.ArgumentType))
            return new(data.Revision, [], [], task.ArgumentType);
        return data with { Parameters = data.Parameters.Where(p => p.Kind is {} kind &&
            task.Fields.Any(f => f.Matches(new Parameter(p.Name, kind, "", false)))).ToArray() };
    }

    static string[] Targets(BuildTask task, ServiceParameter[] parameters) =>
        task.Servers.SelectMany(c => c.Projects.Select(p => ServiceSettings.Target(task, c, p, parameters))).Distinct().Order().ToArray();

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
            var approved = Targets(task, parameters).Intersect(old.Targets).ToArray();
            Write(group.Id, task.Id, new(Guid.NewGuid(), parameters, approved, task.ArgumentType));
        }
        File.Move(legacy, legacy + ".legacy", true);
    }

    public void AcceptTargetChanges(Guid group, BuildTask previous, BuildTask current)
    {
        var data = Read(group, current);
        if (data.Parameters.Length == 0) return;
        if (previous.ArgumentType != current.ArgumentType) return;
        var before = Targets(previous, data.Parameters);
        var after = Targets(current, data.Parameters);
        if (before.SequenceEqual(after)) return;
        var accepted = data.Targets.Intersect(after).Union(after.Except(before)).Order().ToArray();
        Write(group, current.Id, data with { Revision = Guid.NewGuid(), Targets = accepted });
    }

    // Called while holding the workspace write lock, including across web processes.
    public ServiceEdit Save(Guid group, BuildTask task, ServiceEdit edit)
    {
        var old = Read(group, task);
        if (string.IsNullOrWhiteSpace(task.ArgumentType) || edit.ArgumentType != task.ArgumentType)
            throw new ApiError(409, "任务的参数类型已更改，请重新打开隐式参数。");
        if (old.Revision != edit.Revision) throw new ApiError(409, "隐式参数已更改，请重新读取。");
        if (edit.Parameters == null) throw new ApiError(400, "缺少参数列表。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<Guid>();
        var parameters = edit.Parameters.Select(p =>
        {
            var name = p.Name?.Trim();
            if (string.IsNullOrEmpty(name) || !names.Add(name) || name.Any(char.IsControl) || p.Id == Guid.Empty || !ids.Add(p.Id))
                throw new ApiError(400, "参数名和标识必须非空且唯一。");
            var field = task.Fields.Find(f => f.Name == name) ?? throw new ApiError(400, $"当前任务的参数类型没有字段 {name}。");
            var value = p.Value;
            if (value == null) throw new ApiError(400, "请填写参数值。");
            field.ValidateText(value);
            return p with { Name = name, Value = value, Kind = field.Kind };
        }).ToArray();
        var data = new ServiceSettings(Guid.NewGuid(), parameters, Targets(task, parameters), task.ArgumentType);
        Write(group, task.Id, data);
        return data.ForEditor();
    }

    void Write(Guid group, Guid task, ServiceSettings data)
    {
        var path = FileName(group, task);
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
}
