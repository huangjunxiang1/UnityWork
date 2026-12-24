using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

sealed class UnityRunner(string root)
{
    delegate Task<JsonNode?> Call(string op);
    readonly SemaphoreSlim sessionGate = new(1, 1);

    public async Task Run(Invocation request, Func<Update, Task> emit, CancellationToken token)
    {
        if (request.Operation is not ("types" or "run" or "query") ||
            (request.Operation != "types" && string.IsNullOrWhiteSpace(request.ArgumentType)))
            throw new InvalidDataException("请选择有效的操作和参数类型。");
        if (!Directory.Exists(Path.Combine(root, "Assets")) || !File.Exists(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt")))
            throw new InvalidDataException($"找不到 Unity 工程：{root}");
        var dir = Directory.CreateDirectory(Path.Combine(root, "Library", "BuildHost")).FullName;
        // A browser may cancel a type query while the editor is still compiling.
        // Keep ownership of that launch until the worker connects or Unity exits.
        await sessionGate.WaitAsync(token);
        try { await RunLocked(dir, request, emit, token); }
        finally { sessionGate.Release(); }
    }

    async Task RunLocked(string dir, Invocation request, Func<Update,Task> emit, CancellationToken token)
    {
        using var projectLock = Lock(dir);
        var artifacts = new ArtifactStore(root, dir, request, emit, token);
        var steps = request.ServerSteps ?? [];
        if (request.Operation == "run" && steps.Contains("Upload") &&
            (request.Methods.Length == 0 || request.Methods.Contains("Upload")) &&
            string.IsNullOrWhiteSpace(request.Upload?["host"]?.ToString()))
            throw new InvalidOperationException("请先配置项目传输地址，或关闭构建后上传。");
        if (request.Operation == "types")
        {
            await Session(async call =>
            {
                var types = await call("types") as JsonArray ?? throw new InvalidDataException("工程没有返回参数类型列表。");
                await emit(new("types", Value: types));
            });
            return;
        }

        string[] pipeline = ["GitOrSvnPull", "Build", "Upload", "Cleanup"];
        var enabled = pipeline.Where(step => step == "Build" || steps.Contains(step)).ToArray();

        async Task Query(Call call)
        {
            var result = await call("query");
            if (result is JsonObject data && data["playerDirectory"] != null)
                result = await Task.Run(() => artifacts.QueryPlayer(data), token);
            await emit(new("query", Value: result));
        }
        if (request.Operation == "query") { await Session(Query); return; }

        var selected = request.Methods.Length == 0 ? enabled : request.Methods;
        if (request.Methods.Length > 1 || !enabled.Contains(selected[0]))
            throw new InvalidDataException("只能执行完整流程或一个已启用的步骤。");
        for (int i = 0; i < selected.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            await emit(new("progress", selected[i], Index:i, Total:selected.Length));
            switch (selected[i])
            {
                case "GitOrSvnPull": await BuildSource.GitOrSvnPull(root, artifacts.Progress); break;
                case "Build":
                    // Changing Player defines can reload the editor domain. Reconnect after preparation.
                    await Session(call => call("prepare"));
                    await Session(async call =>
                    {
                        if (await call("build") is not JsonObject result || result["artifact"]?.ToString() is not ("player" or "bundle"))
                            throw new InvalidDataException("Unity 没有返回构建产物。");
                        artifacts.Remember(result);
                    });
                    break;
                case "Upload": await artifacts.Upload(); break;
                case "Cleanup": artifacts.Cleanup(); break;
            }
            await emit(new("stepDone", "步骤完成", Fraction:1));
        }
        async Task WaitForUnity(Task pending, Process unity, CancellationToken cancellation)
        {
            if (!pending.IsCompleted)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
                while (!pending.IsCompleted)
                {
                    var tick = timer.WaitForNextTickAsync(cancellation).AsTask();
                    if (await Task.WhenAny(pending, tick) == pending) break;
                    await tick;
                    unity.Refresh();
                    if (pending.IsCompleted || unity.HasExited) break;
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
                RegisteredEditor(dir, "background", out marker);
            var invitation = marker == null ? null : marker + ".pipe";
            Process? process = null;
            string? log = null;
            bool retained = false;
            try
            {
                token.ThrowIfCancellationRequested();
                // The initial pipe is also the editor startup handshake. Disconnecting
                // the Web request must not abandon it and unlock the project early.
                using var startup = invitation == null ? new CancellationTokenSource()
                    : CancellationTokenSource.CreateLinkedTokenSource(token);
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
                    foreach (var arg in new[] { "-batchmode", "-projectPath", root, "-logFile", log, "-executeMethod", "UnityBuildWorker.Start" })
                        start.ArgumentList.Add(arg);
                    start.Environment["POWERSHELL_BUILD_PIPE"] = pipeName;
                    start.Environment["UNITY_RELEASE_OWNER_PID"] = Environment.ProcessId.ToString();
                    process = Process.Start(start) ?? throw new IOException("无法启动 Unity。");
                }
                try
                {
                    var unity = process ?? editor!;
                    var exited = unity.WaitForExitAsync(startup.Token);
                    await WaitForUnity(Task.WhenAny(connected, exited), unity, startup.Token);
                    token.ThrowIfCancellationRequested();
                    if (exited.IsCompleted && !connected.IsCompletedSuccessfully)
                    {
                        await exited;
                        throw new IOException(log == null ? "Unity 编辑器已退出，请重新查询。" : $"Unity 启动失败，日志 {log}");
                    }
                    await connected;
                    // A registered worker belongs to the Server, even if the task itself fails.
                    retained = process != null && File.Exists(Path.Combine(dir, $"background-{process.Id}.ready"));
                }
                finally { startup.Cancel(); }
                using (var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true))
                using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true })
                {
                    await operation(async op =>
                    {
                        var id = Guid.NewGuid().ToString("N");
                        var command = new { id, op, type = request.ArgumentType, fields = request.Fields,
                            batchTime = request.BatchTime };
                        await writer.WriteLineAsync(JsonSerializer.Serialize(command).AsMemory(), token);
                        while (true)
                        {
                            var response = reader.ReadLineAsync(token).AsTask();
                            await WaitForUnity(response, process ?? editor!, token);
                            var line = await response ?? throw new IOException("Unity 已断开，本次调用已停止。");
                            var reply = JsonNode.Parse(line)?.AsObject() ?? throw new IOException("Unity 响应为空。");
                            if ((string?)reply["id"] != id) throw new IOException("Unity 调用 ID 不匹配。");
                            switch ((string?)reply["kind"])
                            {
                                case "step": await emit(new("step", (string?)reply["message"], Fraction: (double?)reply["fraction"])); break;
                                case "log": await emit(new("log", (string?)reply["message"], Level: (string?)reply["level"])); break;
                                case "result": return reply["value"]?.DeepClone();
                                case "error": throw new InvalidOperationException((string?)reply["message"]);
                                default: throw new IOException("无法识别 Unity 响应。");
                            }
                        }
                    });
                }
                pipe.Dispose();
                if (process != null && !retained)
                {
                    await WaitForUnity(process.WaitForExitAsync(token), process, token);
                    if (process.ExitCode != 0) throw new IOException($"Unity 退出码 {process.ExitCode}，日志 {log}");
                }
            }
            finally
            {
                pipe.Dispose();
                if (invitation != null && File.Exists(invitation)) File.Delete(invitation);
                // The worker watches the Server PID across Web reconnects.
                process?.Dispose();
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
