using System.Text;
using Microsoft.AspNetCore.Identity;

enum AccountRole { Runner = 1, Operator = 2 }
sealed record LegacyAccount(string Username, string PasswordHash);
sealed record AccountInfo(Guid Id, string Username, AccountRole Role, bool IsAdmin, Guid[] GroupIds, Guid[] TaskIds)
{
    public bool IsGuest => Id == Guid.Empty;
    public bool CanEdit => IsAdmin || Role == AccountRole.Operator;
    public bool CanRun => true;
    public bool Sees(Guid group, Guid task) => IsAdmin || GroupIds.Contains(group) && TaskIds.Contains(task);
    public bool SeesGroup(Group group) => IsAdmin || group.Tasks.Any(t => Sees(group.Id, t.Id));
}
sealed record Account(Guid Id, string Username, string PasswordHash, AccountRole Role, Guid SessionVersion, bool IsAdmin, Guid[] GroupIds, Guid[] TaskIds)
{
    public bool IsGuest => Id == Guid.Empty;
    public AccountInfo Info => new(Id, Username, Role, IsAdmin, GroupIds, TaskIds);
    public bool SameSession(Account other) => Id == other.Id && SessionVersion == other.SessionVersion && PasswordHash == other.PasswordHash;
}

sealed class LocalAccountStore(string configPath, Func<List<Group>> workspaceGroups)
{
    const string AdminName = "admin";
    readonly string directory = RpcProtocol.IdentityDirectory(configPath);
    readonly PasswordHasher<string> hasher = new();
    string AccountPath => Path.Combine(directory, "account.dat");

    public void Initialize(LegacyAccount? legacy = null)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        WithWriter(() =>
        {
            var list = ReadFile(out var currentFormat);
            if (legacy != null)
            {
                var existing = list.Find(a => SameName(a.Username, legacy.Username));
                if (list.Count == 0)
                    list.Add(FromLegacy(legacy));
                else if (existing == null || existing.PasswordHash != legacy.PasswordHash)
                    throw new InvalidDataException("本机网页账号与旧配置不同，请核对后重新启动。");
            }
            if (currentFormat) return;
            if (!list.Any(a => SameName(a.Username, AdminName)))
            {
                var initial = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                list.Insert(0, NewAccount(AdminName, initial, AccountRole.Operator, true, [], []));
                Console.WriteLine($"首次登录 admin，初始密码 {initial}，请立即修改。");
            }
            if (!list.Any(a => a.IsGuest))
                list.Add(new(Guid.Empty, "游客", "", AccountRole.Runner, Guid.NewGuid(), false, [], []));
            Write(list);
        });
    }

    static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    Account FromLegacy(LegacyAccount legacy)
    {
        if (string.IsNullOrWhiteSpace(legacy.Username) || string.IsNullOrWhiteSpace(legacy.PasswordHash))
            throw new InvalidDataException("旧网页账号数据不完整。");
        var admin = SameName(legacy.Username, AdminName);
        var groups = admin ? [] : workspaceGroups();
        return new(Guid.NewGuid(), admin ? AdminName : legacy.Username, legacy.PasswordHash, AccountRole.Operator, Guid.NewGuid(), admin,
            groups.Select(g => g.Id).ToArray(), groups.SelectMany(g => g.Tasks).Select(t => t.Id).ToArray());
    }

    public List<Account> Read() => ReadFile(out _);

    List<Account> ReadFile(out bool currentFormat)
    {
        currentFormat = false;
        FileStream file;
        try { file = new FileStream(AccountPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return []; }
        using var reader = new BinaryReader(file, Encoding.UTF8);
        if (reader.ReadByte() != 0)
        {
            file.Position = 0;
            return [FromLegacy(new(reader.ReadString(), reader.ReadString()))];
        }
        var version = reader.ReadByte();
        if (version is not (1 or 2 or 3)) throw new InvalidDataException("未知账号数据版本。");
        var list = new List<Account>();
        var legacyGroups = version < 3 ? workspaceGroups() : [];
        Guid[] ReadIds()
        {
            var count = reader.ReadInt32();
            if (count < 0 || count > (file.Length - file.Position) / 16) throw new InvalidDataException("账号可见范围无效。");
            var ids = new Guid[count];
            for (int i = 0; i < count; i++) ids[i] = new Guid(reader.ReadBytes(16));
            return ids;
        }
        while (file.Position < file.Length)
        {
            var id = new Guid(reader.ReadBytes(16));
            var name = reader.ReadString();
            var hash = reader.ReadString();
            var role = reader.ReadByte();
            var stamp = new Guid(reader.ReadBytes(16));
            if (version == 1)
            {
                if (role > 3) throw new InvalidDataException("未知旧账号权限。");
                list.Add(new(id, name, hash, role < 2 ? AccountRole.Runner : AccountRole.Operator, stamp,
                    role == 3, role is 1 or 2 ? legacyGroups.Select(g => g.Id).ToArray() : [],
                    role is 1 or 2 ? legacyGroups.SelectMany(g => g.Tasks).Select(t => t.Id).ToArray() : []));
                continue;
            }
            if (!Enum.IsDefined((AccountRole)role)) throw new InvalidDataException("未知账号权限。");
            var admin = reader.ReadBoolean();
            var groups = ReadIds();
            var tasks = version == 3 ? ReadIds() : legacyGroups.Where(g => groups.Contains(g.Id)).SelectMany(g => g.Tasks).Select(t => t.Id).ToArray();
            list.Add(new(id, name, hash, (AccountRole)role, stamp, admin, groups, tasks));
        }
        if (!list.Any(a => a.Username == AdminName && a.IsAdmin))
            throw new InvalidDataException("本机账号数据缺少默认管理员。");
        currentFormat = version == 3;
        return list;
    }

    public string SaveWorkspace(Account actor, Workspace store, Edit edit, GroupServices services)
    {
        string revision = "";
        WithWriter(() =>
        {
            var list = Read();
            var current = list.Find(actor.SameSession);
            if (current == null || !current.Info.CanEdit) throw new ApiError(403, "当前账号无法配置工作台。");
            revision = store.SaveGroups(current.Info, edit, services, (groups, created) =>
            {
                var changed = false;
                var parents = groups.ToDictionary(g => g.Id, g => g.Tasks.Select(t => t.Id));
                for (int i = 0; i < list.Count; i++)
                {
                    var account = list[i];
                    if (account.IsAdmin) continue;
                    var groupIds = account.GroupIds.Where(parents.ContainsKey).ToArray();
                    var allowed = groupIds.SelectMany(id => parents[id]).ToHashSet();
                    var taskIds = account.TaskIds.Concat(account.Id == actor.Id ? created : []).Where(allowed.Contains).Distinct().Order().ToArray();
                    if (account.GroupIds.Length == groupIds.Length && account.TaskIds.ToHashSet().SetEquals(taskIds)) continue;
                    list[i] = account with { GroupIds = groupIds, TaskIds = taskIds,
                        SessionVersion = account.Id == actor.Id ? account.SessionVersion : Guid.NewGuid() };
                    changed = true;
                }
                if (changed) Write(list);
            });
        });
        return revision;
    }

    public Account? Authenticate(string name, string password)
    {
        var account = Read().Find(a => !a.IsGuest && SameName(a.Username, name.Trim()));
        return account != null && hasher.VerifyHashedPassword(account.Username, account.PasswordHash, password) != PasswordVerificationResult.Failed ? account : null;
    }

    Account NewAccount(string name, string password, AccountRole role, bool admin, Guid[] groups, Guid[] tasks) =>
        new(Guid.NewGuid(), name, Hash(name, password), role, Guid.NewGuid(), admin, groups, tasks);
    string Hash(string name, string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length is < 8 or > 1024) throw new ApiError(400, "密码长度须为 8 至 1024 个字符。");
        return hasher.HashPassword(name, password);
    }
    static AccountRole ValidRole(AccountRole? role) =>
        role is { } r && Enum.IsDefined(r) ? r : throw new ApiError(400, "请选择有效的权限。");

    (Guid[] Groups, Guid[] Tasks) Scope(Guid[]? groups, Guid[]? tasks)
    {
        var ids = (groups ?? []).Distinct().Order().ToArray();
        var taskIds = (tasks ?? []).Distinct().Order().ToArray();
        var available = workspaceGroups();
        if (ids.Except(available.Select(g => g.Id)).Any() ||
            taskIds.Except(available.Where(g => ids.Contains(g.Id)).SelectMany(g => g.Tasks).Select(t => t.Id)).Any())
            throw new ApiError(409, "请同时选择任务组及其所属工程组。");
        return (ids, taskIds);
    }

    public void Create(Account actor, string name, string password, AccountRole? role, Guid[]? groups, Guid[]? tasks) => Change(actor, list =>
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl)) throw new ApiError(400, "请填写有效账号，最多 128 个字符。");
        name = name.Trim();
        if (list.Any(a => SameName(a.Username, name))) throw new ApiError(409, "账号已存在。");
        var scope = Scope(groups, tasks);
        list.Add(NewAccount(name, password, ValidRole(role), false, scope.Groups, scope.Tasks));
    });

    public void SetRole(Account actor, Guid id, AccountRole? role, Guid[]? groups, Guid[]? tasks, Guid? expectedRevision) => Change(actor, list =>
    {
        var i = Index(list, id);
        ProtectAdmin(actor, list[i]);
        if (list[i].IsAdmin) throw new ApiError(409, "管理员可配置和执行所有工程组。");
        if (expectedRevision.HasValue && expectedRevision != list[i].SessionVersion)
            throw new ApiError(409, "账号权限已更改，请重新打开账号管理。");
        var next = ValidRole(role);
        if (list[i].IsGuest && next != AccountRole.Runner) throw new ApiError(400, "游客只拥有执行权限。");
        var scope = Scope(groups, tasks);
        if (list[i].Role != next || !list[i].GroupIds.SequenceEqual(scope.Groups) || !list[i].TaskIds.SequenceEqual(scope.Tasks))
            list[i] = list[i] with { Role = next, GroupIds = scope.Groups, TaskIds = scope.Tasks, SessionVersion = Guid.NewGuid() };
    });
    public void SetGroupMembers(Account actor, Guid group, Guid[] previous, Guid[] selected) => Change(actor, list =>
    {
        var parent = workspaceGroups().Find(g => g.Id == group) ?? throw new ApiError(404, "工程组不存在。");
        var members = list.Where(a => !a.IsAdmin).ToArray();
        if (!members.Where(a => a.GroupIds.Contains(group)).Select(a => a.Id).ToHashSet().SetEquals(previous))
            throw new ApiError(409, "可见账号已更改，请重新打开工程组可见权限。");
        var ids = selected.ToHashSet();
        if (ids.Except(members.Select(a => a.Id)).Any()) throw new ApiError(409, "账号列表已更改，请重新打开。");
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (a.IsAdmin || a.GroupIds.Contains(group) == ids.Contains(a.Id)) continue;
            var groups = ids.Contains(a.Id) ? a.GroupIds.Append(group).Order() : a.GroupIds.Where(id => id != group);
            var tasks = ids.Contains(a.Id) ? a.TaskIds : a.TaskIds.Except(parent.Tasks.Select(t => t.Id)).ToArray();
            list[i] = a with { GroupIds = groups.ToArray(), TaskIds = tasks, SessionVersion = Guid.NewGuid() };
        }
    });

    public void Delete(Account actor, Guid id) => Change(actor, list =>
    {
        var i = Index(list, id);
        ProtectAdmin(actor, list[i]);
        if (list[i].IsGuest) throw new ApiError(400, "内置游客账号必须保留。");
        list.RemoveAt(i);
    });
    public void SetPassword(Account actor, Guid id, string password) => Change(actor, list =>
    {
        var i = Index(list, id);
        if (list[i].IsGuest) throw new ApiError(400, "游客免密码登录。");
        list[i] = list[i] with { PasswordHash = Hash(list[i].Username, password) };
    });
    static void ProtectAdmin(Account actor, Account target)
    {
        if (target.Id == actor.Id || target.Username == AdminName)
            throw new ApiError(409, "当前账号和默认管理员须保留管理员权限。");
    }
    static int Index(List<Account> list, Guid id)
    {
        var i = list.FindIndex(a => a.Id == id);
        return i >= 0 ? i : throw new ApiError(404, "账号不存在。");
    }
    void Change(Account actor, Action<List<Account>> edit) => WithWriter(() =>
    {
        var list = Read();
        if (!actor.Info.IsAdmin || !list.Any(actor.SameSession)) throw new ApiError(403, "需要管理员权限，请重新登录。");
        edit(list);
        Write(list);
    });

    void WithWriter(Action action)
    {
        using var mutex = new Mutex(false, "UnityRpcAccounts-" + Path.GetFileName(directory));
        try { if (!mutex.WaitOne(TimeSpan.FromSeconds(5))) throw new ApiError(503, "账号数据正忙，请重试。"); }
        catch (AbandonedMutexException) { }
        try { action(); }
        finally { mutex.ReleaseMutex(); }
    }

    void Write(List<Account> list)
    {
        var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                // A zero-length username cannot start a valid legacy record.
                writer.Write((byte)0);
                writer.Write((byte)3);
                foreach (var a in list)
                {
                    writer.Write(a.Id.ToByteArray());
                    writer.Write(a.Username);
                    writer.Write(a.PasswordHash);
                    writer.Write((byte)a.Role);
                    writer.Write(a.SessionVersion.ToByteArray());
                    writer.Write(a.IsAdmin);
                    writer.Write(a.GroupIds.Length);
                    foreach (var id in a.GroupIds) writer.Write(id.ToByteArray());
                    writer.Write(a.TaskIds.Length);
                    foreach (var id in a.TaskIds) writer.Write(id.ToByteArray());
                }
                writer.Flush();
                stream.Flush(true);
            }
            File.Move(temp, AccountPath, true);
        }
        finally { File.Delete(temp); }
    }
}
