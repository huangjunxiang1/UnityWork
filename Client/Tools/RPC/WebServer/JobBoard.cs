using System.Text.Json;
using System.Text.Json.Nodes;

sealed record ActionRequest(string Revision, Guid Task, Guid? Project, string Operation, string? Method, Parameter[]? Fields = null);
sealed class JobRow(Guid batch, Guid group, Guid task, Guid connection, Guid project, string label, string operation, Invocation command, Uri? endpoint)
{
    public Guid Batch { get; } = batch;
    public Guid Group { get; } = group;
    public Guid Task { get; } = task;
    public Guid Connection { get; } = connection;
    public Guid Project { get; } = project;
    public string Label { get; } = label;
    public string Operation { get; } = operation;
    public string ArgumentType { get; } = command.ArgumentType;
    public string Path { get; } = command.ProjectPath;
    public string Endpoint { get; } = endpoint?.Authority ?? "";
    public string SourceUrl { get; } = endpoint?.AbsoluteUri ?? "";
    public string State { get; set; } = "等待连接";
    public bool Done { get; set; }
    public bool Failed { get; set; }
    public int Index { get; set; }
    public int Total { get; set; }
    public string[]? Methods { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public bool HasResult { get; set; }
    public string? Result { get; set; }
}
sealed record LogLine(DateTimeOffset Time, Guid Group, Guid Task, string Label, string Text, string Level);

sealed class JobBoard(Workspace store, GroupServices services, RpcDispatcher dispatcher, ILogger logger, CancellationToken stopping)
{
    readonly object gate = new();
    readonly List<JobRow> jobs = [];
    readonly HashSet<Guid> typeQueries = [];
    readonly Queue<LogLine> logs = new();
    static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    public byte[] Activity(AccountInfo user, Dictionary<string, bool> machines)
    {
        lock (gate) return JsonSerializer.SerializeToUtf8Bytes(new {
            jobs = jobs.Where(j => user.Sees(j.Group, j.Task)), logs = logs.Where(l => user.Sees(l.Group, l.Task)), machines
        }, Wire);
    }

    // The caller holds gate while checking and reserving a project.
    bool IsBusy(Guid project) => typeQueries.Contains(project) || jobs.Any(j => j.Project == project && !j.Done);

    public async Task<JsonArray> DiscoverProjects(Group group, BuildTask task, Connection server, DiscoveryRequest request, AccountInfo user, string ip, CancellationToken token)
    {
        var endpoint = server.Address();
        var command = new Invocation("projects", "", "", new() { ["refresh"] = request.Refresh, ["includeFullPaths"] = request.IncludeFullPaths }, []);
        Audit(group.Id, task.Id, $"{group.Name} / {task.Name} / {server.Name}", endpoint, user, ip, "扫描 Unity 工程", command);
        JsonArray? paths = null;
        try
        {
            await dispatcher.Run(endpoint, command, update => {
                if (update.Kind == "error") throw new IOException(update.Text);
                if (request.IncludeFullPaths && update.Kind == "projects")
                    throw new IOException("请更新这台物理机的 RPC 服务，以获取完整工程路径。");
                if (update.Kind == (request.IncludeFullPaths ? "projectChoices" : "projects")) paths = update.Value as JsonArray;
                return Task.CompletedTask;
            }, token);
        }
        catch (IOException e) { throw new ApiError(502, e.Message); }
        return paths ?? throw new ApiError(502, "构建机未返回工程列表。");
    }

    public async Task<RemoteArgumentType[]> QueryTypes(Group group, BuildTask task, Project project, Uri endpoint, AccountInfo user, string ip, CancellationToken token)
    {
        lock (gate)
        {
            if (IsBusy(project.Id)) throw new ApiError(409, "工程正在执行。");
            typeQueries.Add(project.Id);
        }
        try
        {
            RemoteArgumentType[]? types = null;
            var command = new Invocation("types", project.Path, "", new(), []);
            Audit(group.Id, task.Id, $"{group.Name} / {task.Name} / {project.Name}", endpoint, user, ip, "types", command);
            await dispatcher.Run(endpoint, command, update =>
            {
                if (update.Kind == "error") throw new IOException(update.Text);
                if (update.Kind == "types") types = update.Value?.Deserialize<RemoteArgumentType[]>(Wire);
                return Task.CompletedTask;
            }, token);
            return types ?? throw new ApiError(502, "RPC 服务没有返回类型列表，请检查构建机和工程中的 UnityRPCWorker 版本。");
        }
        catch (IOException e) { throw new ApiError(502, e.Message); }
        finally { lock (gate) typeQueries.Remove(project.Id); }
    }

    public Guid Start(ActionRequest input, AccountInfo user, string ip)
    {
        var (config, rev) = store.Read();
        if (rev != input.Revision) throw new ApiError(409, "配置已修改，请刷新后再执行。");
        var pair = config.Groups.Where(g => user.Sees(g.Id, input.Task)).SelectMany(g => g.Tasks.Select(t => (Group: g, Task: t))).FirstOrDefault(x => x.Task.Id == input.Task);
        var task = pair.Task ?? throw new ApiError(404, "任务不存在。");
        var refresh = input.Operation == "refresh";
        var valid = input.Operation switch
        {
            "refresh" => (input.Project == null || input.Project == task.SingleProjectId) && input.Method == null,
            "run" => input.Project != null || input.Method == null,
            "query" or "describe" => input.Project != null,
            _ => false
        };
        if (!valid)
            throw new ApiError(400, "请选择任务全部工程或一个工程。");
        var settings = services.Read(pair.Group.Id, task);
        settings.RestoreSchema(task);
        if (input.Fields is { Length: > 0 }) task.ApplyRunFields(input.Fields);
        var parameters = input.Operation == "describe" ? [] : settings.Parameters.Where(p => p.Enabled).ToArray();
        var secrets = parameters.Select(p => p.Name).ToArray();
        var plan = task.ActiveProjects()
            .Where(x => (input.Project == null || input.Project == x.Project.Id) && (!refresh || !string.IsNullOrWhiteSpace(x.Project.Path))).Select(x =>
        {
            var (s, p) = x;
            var cmd = new Invocation(refresh ? "query" : input.Operation, p.Path, task.ArgumentType, new(), [], secrets);
            string? error = null;
            Uri? endpoint = null;
            try
            {
                endpoint = s.Address();
                if (string.IsNullOrWhiteSpace(p.Path)) throw new ApiError(400, $"{p.Name} 缺少工程路径。");
                if (parameters.Length > 0 && !settings.Targets.Contains(ServiceSettings.Target(task, s, p, parameters)))
                    throw new ApiError(409, "物理机、工程、参数类型或上传地址已变更，请有配置权限的账号核对后重新保存此任务的隐式参数。");
                var fields = task.Arguments(p, parameters);
                var selection = string.IsNullOrWhiteSpace(p.Methods) ? task.Methods : p.Methods;
                string[] methods = refresh ? [] : input.Method != null ? [input.Method] : selection.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                cmd = cmd with { Fields = fields, Methods = methods };
            }
            catch (ApiError ex) when (refresh) { error = ex.Message; }
            catch (Exception ex) when (refresh && ex is UriFormatException or ArgumentException) { error = $"{s.Name} 的物理机地址无效。"; }
            return (Connection: s.Id, Project: p, Command: cmd, Endpoint: endpoint, Error: error);
        }).ToArray();
        if (plan.Length == 0) throw new ApiError(400, refresh ? "没有已填写路径的工程可刷新。" : "没有可执行工程。");
        var batch = Guid.NewGuid();
        lock (gate)
        {
            if (refresh)
            {
                plan = plan.Where(t => !IsBusy(t.Project.Id)).ToArray();
                if (plan.Length == 0) throw new ApiError(409, "可刷新的工程都在忙，请稍后再试。");
            }
            else if (plan.Any(t => IsBusy(t.Project.Id))) throw new ApiError(409, "工程正在执行。");
            if (jobs.Count > 300)
            {
                var oldest = jobs.Where(j => j.Done).Take(jobs.Count - 250).ToHashSet();
                jobs.RemoveAll(oldest.Contains);
            }
            foreach (var unit in plan)
            {
                var job = new JobRow(batch, pair.Group.Id, task.Id, unit.Connection, unit.Project.Id, $"{pair.Group.Name} / {task.Name} / {unit.Project.Name}", input.Operation, unit.Command, unit.Endpoint);
                jobs.Add(job);
                if (unit.Error == null) Audit(job.Group, job.Task, job.Label, unit.Endpoint, user, ip, job.Operation, unit.Command);
                _ = Task.Run(() => Run(job, unit.Command, unit.Endpoint, unit.Error, user, ip));
            }
        }
        return batch;
    }

    static readonly JsonSerializerOptions AuditJson = new() {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    static readonly string[] CredentialSuffixes = ["password", "passwd", "pwd", "secret", "token", "privatekey", "apikey"];

    void Audit(Guid group, Guid task, string label, Uri? endpoint, AccountInfo user, string ip, string operation, Invocation command)
    {
        var fields = command.Fields.DeepClone().AsObject();
        var hidden = (command.SecretFields ?? []).ToHashSet(StringComparer.Ordinal);
        void Mask(JsonNode? node)
        {
            if (node is JsonArray array) { foreach (var item in array) Mask(item); }
            if (node is not JsonObject obj) return;
            foreach (var (key, value) in obj.ToArray())
            {
                var normalized = key.Replace("_", "").Replace("-", "");
                if (ReferenceEquals(obj, fields) && hidden.Contains(key)) obj.Remove(key);
                else if (CredentialSuffixes.Any(suffix => normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
                    obj[key] = "••••";
                else Mask(value);
            }
        }
        Mask(fields);
        var functions = command.Operation == "run" && command.Methods.Length == 0 ? new[] { "全部远程函数" } : command.Methods;
        var text = JsonSerializer.Serialize(new { 账号 = user.Username, IP = ip, 操作 = operation, 命令 = command.Operation,
            工程 = command.ProjectPath, 函数 = functions, 参数类型 = command.ArgumentType, 参数 = fields }, AuditJson);
        WriteLog(group, task, label, endpoint?.Authority ?? "", text, "info");
    }

    void WriteLog(Guid group, Guid task, string label, string endpoint, string text, string level, string? consoleText = null)
    {
        lock (gate)
        {
            logs.Enqueue(new(DateTimeOffset.Now, group, task, label, text, level));
            while (logs.Count > 500) logs.Dequeue();
        }
        logger.Log(level == "error" ? LogLevel.Error : LogLevel.Information,
            "[{Project} @ {Endpoint}] {Message}", label, endpoint, consoleText ?? text);
    }

    async Task Run(JobRow job, Invocation command, Uri? endpoint, string? configurationError, AccountInfo user, string ip)
    {
        void Log(string text, string level, string? consoleText = null) =>
            WriteLog(job.Group, job.Task, job.Label, job.Endpoint, text, level, consoleText);
        Task Apply(Update update)
        {
            lock (gate)
            {
                switch (update.Kind)
                {
                    case "catalog":
                        job.Methods = update.Methods;
                        if (command.Operation == "run" && command.Methods.Length == 0 && update.Methods is { Length: > 0 } resolved)
                            Audit(job.Group, job.Task, job.Label, endpoint, user, ip, "执行全部远程函数", command with { Methods = resolved });
                        break;
                    case "query": job.HasResult = true; job.Result = update.Value?.ToJsonString(); if (job.Result != null) Log(job.Result, "info", "已收到查询结果"); break;
                    case "progress": job.Index = update.Index; job.Total = update.Total; job.State = update.Text ?? "执行中"; Log(job.State, "info"); break;
                    case "error": throw new IOException(update.Text);
                    case "warning": case "log": Log(update.Text ?? "", update.Kind == "warning" || update.Level == "error" ? "error" : "info"); break;
                }
            }
            return Task.CompletedTask;
        }
        try
        {
            if (configurationError != null || endpoint == null) throw new InvalidDataException(configurationError ?? "物理机地址无效。");
            lock (gate) { job.State = "连接中"; Log(job.Operation switch { "refresh" => "刷新函数和环境变量", "describe" => "获取函数", "query" => "查询工程", _ => "开始执行" }, "info"); }
            await dispatcher.Run(endpoint, command, Apply, stopping);
            lock (gate) { job.Index = job.Total; job.State = "完成"; Log("完成", "success"); }
        }
        catch (Exception ex) { lock (gate) { job.Failed = true; job.State = ex.Message; Log(ex.Message, "error"); } }
        finally { lock (gate) { job.FinishedAt = DateTimeOffset.UtcNow; job.Done = true; } }
    }
}
