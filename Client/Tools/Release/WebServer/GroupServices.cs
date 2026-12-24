using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

sealed record BackendField(int Position, Parameter Definition);
sealed record ServiceSettings(string ArgumentType, BackendField[] Fields)
{
    public void RestoreSchema(BuildTask task, bool includeValues = false)
    {
        foreach (var field in Fields.OrderBy(f => f.Position))
        {
            var definition = field.Definition;
            if (!definition.BackendOnly || task.Fields.Any(f => f.Name == definition.Name))
                throw new InvalidDataException("后台字段重复或权限无效。");
            task.Fields.Insert(Math.Min(field.Position, task.Fields.Count),
                includeValues ? definition : definition with { Text = "", Enabled = false });
        }
    }
}
sealed class GroupServices(IDataProtectionProvider protection)
{
    // Unity supplies types and constraints. The workspace owns guest permissions.
    readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (string Key, RemoteArgumentType[] Types)> live = new();
    static string Targets(BuildTask task) => string.Join(",", task.Instances.Select(i => i.DeviceId).Order());
    public void Invalidate(BuildTask task) => live.TryRemove(task.Id, out _);
    public void Publish(BuildTask task, RemoteArgumentType[] types) => live[task.Id] = (Targets(task), types);
    public RemoteArgumentType? Definition(BuildTask task) =>
        live.TryGetValue(task.Id, out var entry) && entry.Key == Targets(task)
            ? entry.Types.FirstOrDefault(x => x.Id == task.ArgumentType) : null;

    public List<Parameter> ConnectionFields(Group group)
    {
        LoadFields(group.Id, group.Connection, true);
        ReleaseConfig.Prepare(group.Connection);
        return group.Connection.Fields;
    }

    public void Synchronize(BuildTask task)
    {
        var type = Definition(task) ?? throw new ApiError(409, "参数未同步，请先刷新任务。");
        task.Fields = type.Fields().Select(field => {
            var old = task.Fields.FirstOrDefault(f => f.Matches(field));
            if (old == null) return field with { Enabled = false, BackendOnly = true };
            return field with { Text = old.Text, Enabled = old.Enabled, BackendOnly = old.BackendOnly,
                GuestView = old.GuestView, GuestEdit = old.GuestEdit };
        }).ToList();
    }

    IDataProtector Protector(Guid group, Guid task) =>
        protection.CreateProtector("Release.TaskParameters.v1", group.ToString("N"), task.ToString("N"));

    public ServiceSettings Read(Guid group, BuildTask task)
    {
        if (task.EncryptedFields == null) return new(task.ArgumentType, []);
        var data = JsonSerializer.Deserialize<ServiceSettings>(Protector(group, task.Id).Unprotect(task.EncryptedFields));
        if (data?.Fields == null || data.ArgumentType != task.ArgumentType)
            throw new InvalidDataException($"任务 {task.Name} 的后台配置无效。");
        return data;
    }

    public void LoadFields(Guid group, BuildTask task, bool canEdit)
    {
        if (canEdit) Read(group, task).RestoreSchema(task, true);
        else task.Fields.Clear();
    }

    public void StoreFields(Guid group, BuildTask task, BuildTask? previous)
    {
        if (task.ArgumentType == ReleaseConfig.Type)
        {
            task.Fields.Clear();
            task.Instances.Clear();
            return;
        }
        var constraints = Definition(task)?.Fields().ToDictionary(f => f.Name);
        var fields = new List<BackendField>();
        for (int i = 0; i < task.Fields.Count; i++)
        {
            var field = task.Fields[i];
            if (!field.CanView && !field.BackendOnly)
                task.Fields[i] = field = field with { BackendOnly = true, GuestEdit = field.CanChange };
            if (field.Enabled) constraints?.GetValueOrDefault(field.Name)?.ValidateText(field.Text);
            if (field.BackendOnly) fields.Add(new(i, field.Stored()));
        }
        task.Fields.RemoveAll(f => f.BackendOnly);
        if (fields.Count == 0) return;
        var data = JsonSerializer.SerializeToUtf8Bytes(new ServiceSettings(task.ArgumentType, fields.ToArray()));
        var protector = Protector(group, task.Id);
        task.EncryptedFields = previous?.EncryptedFields is {} old && protector.Unprotect(old).SequenceEqual(data)
            ? old : protector.Protect(data);
    }
}
