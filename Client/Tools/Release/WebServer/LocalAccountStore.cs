using System.Text;
using Microsoft.AspNetCore.Identity;

sealed record AccountInfo(Guid Id, string Username, bool IsAdmin, Guid[] GroupIds, Guid[] TaskIds)
{
    public bool Sees(Guid group, Guid task) => IsAdmin || GroupIds.Contains(group) && TaskIds.Contains(task);
    public bool SeesGroup(Group group) => IsAdmin || GroupIds.Contains(group.Id);
}
sealed record Account(Guid Id, string Username, string PasswordHash, Guid SessionVersion, bool IsAdmin, Guid[] GroupIds, Guid[] TaskIds)
{
    public bool IsGuest => Id == Guid.Empty;
    public AccountInfo Info => new(Id, Username, IsAdmin, GroupIds, TaskIds);
    public bool SameSession(Account other) => Id == other.Id && SessionVersion == other.SessionVersion && PasswordHash == other.PasswordHash;
}

sealed class LocalAccountStore(string configPath, Func<List<Group>> workspaceGroups)
{
    const string AdminName = "admin";
    readonly string directory = ReleaseProtocol.IdentityDirectory(configPath);
    readonly PasswordHasher<string> hasher = new();
    string AccountPath => Path.Combine(directory, "account.dat");

    public void Initialize()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        WithWriter(() =>
        {
            var list = Read();
            if (list.Count > 0) return;
            var initial = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            list.Add(NewAccount(AdminName, initial, true, [], []));
            list.Add(new(Guid.Empty, "游客", "", Guid.NewGuid(), false, [], []));
            Write(list);
            Console.WriteLine($"首次登录 admin，初始密码 {initial}，请立即修改。");
        });
    }

    static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public List<Account> Read()
    {
        FileStream file;
        try { file = new FileStream(AccountPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return []; }
        using var reader = new BinaryReader(file, Encoding.UTF8);
        if (reader.ReadByte() != 0 || reader.ReadByte() != 3) throw new InvalidDataException("未知账号数据版本。");
        var list = new List<Account>();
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
            if (role is not (1 or 2)) throw new InvalidDataException("未知账号权限。");
            var admin = reader.ReadBoolean();
            var groups = ReadIds();
            var tasks = ReadIds();
            list.Add(new(id, name, hash, stamp, admin, groups, tasks));
        }
        if (!list.Any(a => a.Username == AdminName && a.IsAdmin))
            throw new InvalidDataException("本机账号数据缺少默认管理员。");
        return list;
    }

    public string SaveWorkspace(Account actor, Workspace store, Edit edit, GroupServices services)
    {
        string revision = "";
        WithWriter(() =>
        {
            var list = Read();
            var current = list.Find(actor.SameSession);
            if (current == null || !current.IsAdmin) throw new ApiError(403, "当前账号无法配置工作台。");
            revision = store.SaveGroups(current.Info, edit, services, groups =>
            {
                var changed = false;
                var parents = groups.ToDictionary(g => g.Id, g => g.Tasks.Select(t => t.Id));
                for (int i = 0; i < list.Count; i++)
                {
                    var account = list[i];
                    if (account.IsAdmin) continue;
                    var groupIds = account.GroupIds.Where(parents.ContainsKey).ToArray();
                    var allowed = groupIds.SelectMany(id => parents[id]).ToHashSet();
                    var taskIds = account.TaskIds.Where(allowed.Contains).Distinct().Order().ToArray();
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

    Account NewAccount(string name, string password, bool admin, Guid[] groups, Guid[] tasks) =>
        new(Guid.NewGuid(), name, Hash(name, password), Guid.NewGuid(), admin, groups, tasks);
    string Hash(string name, string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length is < 8 or > 1024) throw new ApiError(400, "密码长度须为 8 至 1024 个字符。");
        return hasher.HashPassword(name, password);
    }
    (Guid[] Groups, Guid[] Tasks) Scope(Guid[]? groups, Guid[]? tasks)
    {
        var ids = (groups ?? []).Distinct().Order().ToArray();
        var taskIds = (tasks ?? []).Distinct().Order().ToArray();
        var available = workspaceGroups();
        if (ids.Except(available.Select(g => g.Id)).Any() ||
            taskIds.Except(available.Where(g => ids.Contains(g.Id)).SelectMany(g => g.Tasks).Select(t => t.Id)).Any())
            throw new ApiError(409, "请先勾选任务所属项目。");
        return (ids, taskIds);
    }

    public void Create(Account actor, string username, string password) => Change(actor, list =>
    {
        var name = username?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 128 || name.Any(char.IsControl))
            throw new ApiError(400, "请输入有效账号，最多 128 个字符。");
        if (list.Any(a => SameName(a.Username, name))) throw new ApiError(409, "该账号已存在。");
        list.Add(NewAccount(name, password, false, [], []));
    });

    public void Remove(Account actor, Guid id) => Change(actor, list =>
    {
        var i = Index(list, id);
        if (list[i].IsAdmin || list[i].IsGuest) throw new ApiError(403,"不能删除管理员或内置游客。");
        list.RemoveAt(i);
    });

    public void SetScope(Account actor, Guid id, Guid[]? groups, Guid[]? tasks, Guid? expectedRevision) => Change(actor, list =>
    {
        var i = Index(list, id);
        if (list[i].IsAdmin) throw new ApiError(409, "管理员可配置和执行所有项目。");
        if (expectedRevision != list[i].SessionVersion)
            throw new ApiError(409, "账号权限已更改，请重新打开账号管理。");
        var scope = Scope(groups, tasks);
        if (!list[i].GroupIds.SequenceEqual(scope.Groups) || !list[i].TaskIds.SequenceEqual(scope.Tasks))
            list[i] = list[i] with { GroupIds = scope.Groups, TaskIds = scope.Tasks, SessionVersion = Guid.NewGuid() };
    });
    public void SetPassword(Account actor, Guid id, string password) => Change(actor, list =>
    {
        var i = Index(list, id);
        if (list[i].IsGuest) throw new ApiError(400, "游客免密码登录。");
        list[i] = list[i] with { PasswordHash = Hash(list[i].Username, password), SessionVersion = Guid.NewGuid() };
    });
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
        using var mutex = new Mutex(false, "UnityReleaseAccounts-" + Path.GetFileName(directory));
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
                writer.Write((byte)0);
                writer.Write((byte)3);
                foreach (var a in list)
                {
                    writer.Write(a.Id.ToByteArray());
                    writer.Write(a.Username);
                    writer.Write(a.PasswordHash);
                    writer.Write((byte)(a.IsAdmin ? 2 : 1)); // v3 reserved role byte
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
