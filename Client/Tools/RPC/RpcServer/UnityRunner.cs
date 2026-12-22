using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

sealed class UnityRunner(string projectBaseDirectory)
{
    delegate Task<JsonNode?> Call(string op, string? method = null);

    public async Task Run(Invocation request, Func<Update, Task> emit, CancellationToken token)
    {
        if (request.Operation is not ("types" or "describe" or "run" or "query") ||
            (request.Operation != "types" && string.IsNullOrWhiteSpace(request.ArgumentType)) ||
            string.IsNullOrWhiteSpace(request.ProjectPath)) throw new InvalidDataException("请选择有效的操作、参数类型和工程。");
        var root = Path.GetFullPath(request.ProjectPath, projectBaseDirectory);
        if (!UnityProjectCatalog.IsProject(root))
            throw new InvalidDataException($"找不到 Unity 工程：{root}");
        var dir = Directory.CreateDirectory(Path.Combine(root, "Library", "RpcHost")).FullName;
        using var projectLock = Lock(dir);
        bool keepWarm = request.Operation != "run";
        if (!keepWarm)
        {
            // Build steps can change code and switch platforms. Release the query editor first.
            using var background = RegisteredEditor(dir, "background", out var marker);
            if (background != null)
            {
                File.WriteAllText(marker + ".stop", "");
                await WaitForUnity(background.WaitForExitAsync(token), background, "等待后台编辑器退出");
            }
        }
        string[] selected = [];
        async Task Invoke(Call call, int index)
        {
            var method = selected[index];
            await emit(new("progress", method, Index: index, Total: selected.Length));
            var value = await call("invoke", method);
            if (value != null) await emit(new("log", value.ToString()));
        }
        async Task Query(Call call)
        {
            var result = await call("query");
            await emit(new("query", Value: result));
        }
        await Session(async call =>
        {
            if (request.Operation == "types")
            {
                var types = await call("types") as JsonArray ?? throw new InvalidDataException("工程没有返回参数类型列表。");
                await emit(new("types", Value: types));
                return;
            }
            var methods = (await call("describe"))?.Deserialize<string[]>() ?? [];
            await emit(new("catalog", Methods: methods));
            if (request.Operation == "query") { await Query(call); return; }
            if (request.Operation == "describe") return;
            selected = request.Methods.Length == 0 ? methods : request.Methods;
            if (selected.Length == 0 || selected.Distinct().Count() != selected.Length || selected.Except(methods).Any())
                throw new InvalidDataException("执行列表为空、重复或包含未注册的 RPC 函数。");
            await Invoke(call, 0);
        });
        if (request.Operation == "run")
        {
            for (int i = 1; i < selected.Length; i++) await Session(call => Invoke(call, i));
            try { await Session(Query); }
            catch (Exception e) when (!token.IsCancellationRequested) { await emit(new("log", "执行后查询失败：" + e.Message, Level: "error")); }
        }

        async Task WaitForUnity(Task pending, Process unity, string stage)
        {
            if (!pending.IsCompleted)
            {
                var elapsed = Stopwatch.StartNew();
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
                while (!pending.IsCompleted)
                {
                    var tick = timer.WaitForNextTickAsync(token).AsTask();
                    if (await Task.WhenAny(pending, tick) == pending) break;
                    await tick;
                    unity.Refresh();
                    if (pending.IsCompleted || unity.HasExited) break;
                    await emit(new("log", $"{stage}，Unity 进程 {unity.Id} 仍在运行，已等待 {(int)elapsed.Elapsed.TotalSeconds} 秒。"));
                }
            }
            await pending;
        }

        async Task Session(Func<Call, Task> operation)
        {
            var name = "unity-build-" + Guid.NewGuid().ToString("N");
            // Finder, Hub and a terminal may have different TMPDIRs. Keep the Unix socket path short.
            var pipeName = OperatingSystem.IsMacOS() ? "/tmp/" + name : name;
            using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var editor = RegisteredEditor(dir, "editor", out var marker) ??
                (keepWarm ? RegisteredEditor(dir, "background", out marker) : null);
            var invitation = marker == null ? null : marker + ".pipe";
            Process? process = null;
            string? log = null;
            bool retained = false;
            try
            {
                using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
                var connected = pipe.WaitForConnectionAsync(startup.Token);
                if (invitation != null)
                {
                    var temp = invitation + "." + name;
                    try { File.WriteAllText(temp, pipeName); File.Move(temp, invitation, true); }
                    finally { File.Delete(temp); }
                }
                else
                {
                    log = Path.Combine(dir, name + ".log");
                    var start = new ProcessStartInfo(Editor(root)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
                    foreach (var arg in new[] { "-batchmode", "-projectPath", root, "-logFile", log, "-executeMethod", "UnityRPCWorker.Start" })
                        start.ArgumentList.Add(arg);
                    start.Environment["POWERSHELL_BUILD_PIPE"] = pipeName;
                    if (keepWarm) start.Environment["UNITY_RPC_OWNER_PID"] = Environment.ProcessId.ToString();
                    process = Process.Start(start) ?? throw new IOException("无法启动 Unity。");
                }
                try
                {
                    var unity = process ?? editor!;
                    var exited = unity.WaitForExitAsync(startup.Token);
                    await WaitForUnity(Task.WhenAny(connected, exited), unity, "等待 Unity 连接");
                    token.ThrowIfCancellationRequested();
                    if (exited.IsCompleted && !connected.IsCompletedSuccessfully)
                    {
                        await exited;
                        throw new IOException(log == null ? "Unity 编辑器已退出，请重新查询。" : $"Unity 启动失败，日志 {log}");
                    }
                    await connected;
                }
                finally { startup.Cancel(); }
                using (var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true))
                using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true })
                {
                    await operation(async (op, method) =>
                    {
                        var id = Guid.NewGuid().ToString("N");
                        var command = new { id, op, type = request.ArgumentType, method, fields = request.Fields };
                        await writer.WriteLineAsync(JsonSerializer.Serialize(command).AsMemory(), token);
                        while (true)
                        {
                            var response = reader.ReadLineAsync(token).AsTask();
                            await WaitForUnity(response, process ?? editor!, $"等待 Unity 返回 {method ?? op}");
                            var line = await response ?? throw new IOException("Unity 已断开，本次调用已停止。");
                            var reply = JsonNode.Parse(line)?.AsObject() ?? throw new IOException("Unity 响应为空。");
                            if ((string?)reply["id"] != id) throw new IOException("Unity 调用 ID 不匹配。");
                            switch ((string?)reply["kind"])
                            {
                                case "log": await emit(new("log", (string?)reply["message"], Level: (string?)reply["level"])); break;
                                case "result": return reply["value"]?.DeepClone();
                                case "error": throw new InvalidOperationException((string?)reply["message"]);
                                default: throw new IOException("无法识别 Unity 响应。");
                            }
                        }
                    });
                }
                pipe.Dispose();
                if (process != null)
                {
                    retained = keepWarm && File.Exists(Path.Combine(dir, $"background-{process.Id}.ready")) && !process.HasExited;
                    if (!retained)
                    {
                        await WaitForUnity(process.WaitForExitAsync(token), process, "等待 Unity 退出");
                        if (process.ExitCode != 0) throw new IOException($"Unity 退出码 {process.ExitCode}，日志 {log}");
                    }
                }
            }
            finally
            {
                pipe.Dispose();
                if (invitation != null && File.Exists(invitation)) File.Delete(invitation);
                if (process != null)
                {
                    try { if (!retained && !process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
                    finally { process.Dispose(); }
                }
            }
        }
    }

    static FileStream Lock(string dir)
    {
        try { return new FileStream(Path.Combine(dir, "worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) { throw new IOException("该工程正在执行另一个任务。", e); }
    }
    static Process? RegisteredEditor(string dir, string prefix, out string? marker)
    {
        marker = null;
        foreach (var file in Directory.EnumerateFiles(dir, prefix + "-*.ready"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file).AsSpan(prefix.Length + 1), out var pid)) continue;
            Process? editor = null;
            try
            {
                editor = Process.GetProcessById(pid);
                if (editor.ProcessName.Equals("Unity", StringComparison.OrdinalIgnoreCase) &&
                    editor.StartTime.ToUniversalTime() <= File.GetLastWriteTimeUtc(file))
                {
                    marker = file;
                    return editor;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            editor?.Dispose();
        }
        return null;
    }

    static string Editor(string root)
    {
        var version = Regex.Match(File.ReadAllText(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt")),
            @"(?m)^m_EditorVersion:\s*(\d+\.\d+\.\d+[abfp]\d+[a-zA-Z0-9.-]*)\s*$").Groups[1].Value;
        if (version.Length == 0) throw new InvalidDataException("工程 Unity 版本无效。");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var hub = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) :
            OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Application Support") : Path.Combine(home, ".config");
        var settings = Path.Combine(hub, "UnityHub", "secondaryInstallPath.json");
        var custom = File.Exists(settings) ? JsonNode.Parse(File.ReadAllText(settings))?.GetValue<string>() : null;
        var standard = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor") :
            OperatingSystem.IsMacOS() ? "/Applications/Unity/Hub/Editor" : Path.Combine(home, "Unity", "Hub", "Editor");
        var binary = OperatingSystem.IsWindows() ? "Editor/Unity.exe" : OperatingSystem.IsMacOS() ? "Unity.app/Contents/MacOS/Unity" : "Editor/Unity";
        return new[] { custom, standard }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p!, version, binary))
            .FirstOrDefault(File.Exists) ?? throw new FileNotFoundException($"找不到工程需要的 Unity {version}。");
    }
}
