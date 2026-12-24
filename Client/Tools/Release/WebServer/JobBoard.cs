using System.Text.Json;
using System.Text.Json.Nodes;

sealed record ActionRequest(string Revision, Guid Task, Guid? Project, string Operation, string? Method, Parameter[]? Fields = null);
sealed class JobRow(Guid batch, Guid group, Guid task, Guid project, string label, string operation, Invocation command, string? endpoint)
{
    public Guid Batch { get; } = batch;
    public Guid Group { get; } = group;
    public Guid Task { get; } = task;
    public Guid Project { get; } = project;
    public string Label { get; } = label;
    public string Operation { get; } = operation;
    public string ArgumentType { get; } = command.ArgumentType;
    public string Endpoint { get; } = endpoint ?? "";
    public string State { get; set; } = "等待连接";
    public bool Done { get; set; }
    public bool Failed { get; set; }
    public int Index { get; set; }
    public int Total { get; set; }
    public double? Fraction { get; set; }
    public string? StepText { get; set; }
    internal long StepStart { get; set; }
    public bool StepFinished { get; set; }
    public long ElapsedSeconds => StepStart == 0 || Done ? 0 : (Environment.TickCount64 - StepStart) / 1000;

    public DateTimeOffset? FinishedAt { get; set; }
    public bool HasResult { get; set; }
    public string? Result { get; set; }
}
sealed record LogLine(DateTimeOffset Time, Guid Group, Guid Task, string Label, string Text, string Level);

sealed class JobBoard(Workspace store, GroupServices services, ReleaseDispatcher dispatcher, ILogger logger, CancellationToken stopping)
{
    static string LocalBatchTime() =>
        DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);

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

    public async Task<RemoteArgumentType[]> QueryTypes(Group group, BuildTask task, Project project, string endpoint, AccountInfo user, string ip, CancellationToken token)
    {
        lock (gate)
        {
            if (IsBusy(project.Id)) throw new ApiError(409, "工程正在执行。");
            typeQueries.Add(project.Id);
        }
        try
        {
            RemoteArgumentType[]? types = null;
            var command = new Invocation("types", "", new(), [], LocalBatchTime());
            Audit(group.Id, task.Id, $"{group.Name} / {task.Name} / {project.Name}", endpoint, user, ip, "types", command);
            await dispatcher.Run(endpoint, command, update =>
            {
                if (update.Kind == "error") throw new IOException(update.Text);
                if (update.Kind == "types") types = update.Value?.Deserialize<RemoteArgumentType[]>(Wire);
                return Task.CompletedTask;
            }, token);
            return types ?? throw new ApiError(502, "构建服务 服务没有返回类型列表，请检查构建机和工程中的 UnityBuildWorker 版本。");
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
        if (task.ArgumentType == ReleaseConfig.Type) throw new ApiError(400, "配置发布不通过构建机执行。");
        if (input.Method != null && (input.Operation != "run" || input.Method != "Build" && !task.ServerSteps.Contains(input.Method)))
            throw new ApiError(403, "该任务没有启用此构建机步骤。");
        var refresh = input.Operation == "refresh";
        var valid = input.Operation switch
        {
            "refresh" => (input.Project == null || (task.Instances.Count == 1 && input.Project == task.Instances[0].Id)) && input.Method == null,
            "run" => input.Project != null || input.Method == null,
            "query" => input.Project != null,
            _ => false
        };
        if (!valid)
            throw new ApiError(400, "请选择任务全部工程或一个工程。");
        var settings = services.Read(pair.Group.Id, task);
        settings.RestoreSchema(task);
        var backend = settings.Fields.Select(f => f.Definition).ToArray();
        services.Synchronize(task);
        JsonObject? upload = null;
        if (task.ServerSteps.Contains("Upload") && (refresh || input.Operation == "query" ||
            input.Operation == "run" && input.Method is null or "Upload"))
        {
            upload = new JsonObject();
            foreach (var f in services.ConnectionFields(pair.Group).Where(f => f.Enabled))
                upload[f.Name] = ReleaseNetwork.Expand(f.Text);
        }
        if (task.Fields.Any(f => f.BackendOnly &&
            !backend.Any(p => p.Name == f.Name && p.Kind == f.Kind)))
            throw new ApiError(409, "本机后台参数尚未配置，请管理员刷新任务、填写并保存。");
        if (input.Fields is { Length: > 0 }) task.ApplyRunFields(input.Fields);
        var overrides = (input.Fields ?? []).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var parameters = backend.Where(p => p.Enabled && !overrides.Contains(p.Name) && task.Fields.Any(f => f.BackendOnly && f.Name == p.Name)).ToArray();
        var secrets = task.Fields.Where(f => f.BackendOnly).Select(f => f.Name).ToArray();
        var batchTime = LocalBatchTime();
        var plan = task.Instances.Where(p => input.Project == null || input.Project == p.Id).Select(p =>
        {
            var cmd = new Invocation(refresh ? "query" : input.Operation, task.ArgumentType, new(), [], batchTime, secrets, config.PublicInLinks, upload, task.ServerSteps, task.Id);
            string? error = null;
            string? endpoint = null;
            try
            {
                endpoint = p.DeviceId;
                if (string.IsNullOrEmpty(endpoint)) throw new ApiError(400, "请先选择已授权的构建机。");
                var fields = task.Arguments(p, parameters);
                cmd = cmd with { Fields = fields, Methods = input.Method == null ? [] : [input.Method] };
            }
            catch (ApiError ex) when (refresh) { error = ex.Message; }
            return (Project: p, Command: cmd, Endpoint: endpoint, Error: error);
        }).ToArray();
        if (plan.Length == 0) throw new ApiError(400, refresh ? "请先选择工程实例。" : "没有可执行工程。");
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
                var job = new JobRow(batch, pair.Group.Id, task.Id, unit.Project.Id, $"{pair.Group.Name} / {task.Name} / {unit.Project.Name}", input.Operation, unit.Command, unit.Endpoint);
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

    void Audit(Guid group, Guid task, string label, string? endpoint, AccountInfo user, string ip, string operation, Invocation command)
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
        var functions = command.Operation == "run" && command.Methods.Length == 0 ? new[] { "完整构建流程" } : command.Methods;
        var text = JsonSerializer.Serialize(new { 账号 = user.Username, IP = ip, 操作 = operation, 命令 = command.Operation,
            实例 = endpoint, 步骤 = functions, 参数类型 = command.ArgumentType, 参数 = fields }, AuditJson);
        logger.LogInformation("[{Project}] {Audit}", label, text);
    }

    void WriteLog(Guid group, Guid task, string label, string endpoint, string text, string level)
    {
        lock (gate)
        {
            logs.Enqueue(new(DateTimeOffset.Now, group, task, label, text, level));
            while (logs.Count > 500) logs.Dequeue();
        }
        logger.Log(level == "error" ? LogLevel.Error : LogLevel.Information,
            "[{Project} @ {Endpoint}] {Message}", label, endpoint, text);
    }

    async Task Run(JobRow job, Invocation command, string? endpoint, string? configurationError, AccountInfo user, string ip)
    {
        void Log(string text, string level) =>
            WriteLog(job.Group, job.Task, job.Label, job.Endpoint, text, level);
        Task Apply(Update update)
        {
            lock (gate)
            {
                switch (update.Kind)
                {
                    case "query": job.HasResult = true; job.Result = update.Value?.ToJsonString(); break;
                    case "progress":
                        job.Index = update.Index;
                        job.Total = update.Total;
                        job.State = update.Text ?? "执行中";
                        job.StepStart = Environment.TickCount64;
                        job.StepFinished = false;
                        job.StepText = null;
                        job.Fraction = null;
                        Log(job.State, "info");
                        break;
                    case "stepDone":
                    case "step":
                        job.StepFinished = update.Kind == "stepDone";
                        job.StepText = update.Text;
                        job.Fraction = update.Fraction is double value ? Math.Clamp(value, 0, 1) : null;
                        break;
                    case "error": throw new IOException(update.Text);
                    case "warning": case "log": Log(update.Text ?? "", update.Kind == "warning" || update.Level == "error" ? "error" : "info"); break;
                }
            }
            return Task.CompletedTask;
        }
        try
        {
            if (configurationError != null || endpoint == null) throw new InvalidDataException(configurationError ?? "未选择物理机。");
            lock (gate) job.State = "连接中";
            await dispatcher.Run(endpoint, command, Apply, stopping);
            lock (gate) { job.Index = job.Total; job.State = "完成"; if (job.Operation == "run") Log("完成", "success"); }
        }
        catch (Exception ex) { lock (gate) { job.Failed = true; job.State = ex.Message; Log(ex.Message, "error"); } }
        finally { lock (gate) { job.FinishedAt = DateTimeOffset.UtcNow; job.Done = true; } }
    }
}
