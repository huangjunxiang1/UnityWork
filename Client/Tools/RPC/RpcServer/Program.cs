using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
return await RpcConsoleFormatter.Run(args, OperatingSystem.IsMacOS() ? "MacRpcPort" : "RpcPort", StartService);

async Task StartService(string configPath, string listen)
{
    var settings = File.Exists(configPath)
        ? JsonSerializer.Deserialize<WorkerSettings>(File.ReadAllText(configPath), JsonSerializerOptions.Web) ?? new()
        : new WorkerSettings();
    var builder = WebApplication.CreateBuilder(args);
    RpcConsoleFormatter.Configure(builder.Logging);
    builder.WebHost.UseUrls(listen);
    builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 4 * 1024 * 1024);
    var app = builder.Build();
    app.Use(async (context, next) =>
    {
        await next();
        if (context.Response.StatusCode >= 400)
            app.Logger.LogError("{Method} {Path} HTTP {Status}", context.Request.Method, context.Request.Path, context.Response.StatusCode);
    });
    var projectBaseDirectory = Path.GetDirectoryName(configPath)!;
    var runner = new UnityRunner(projectBaseDirectory);
    var projects = new UnityProjectCatalog(projectBaseDirectory, app.Lifetime.ApplicationStopping);
    using var challenges = new MemoryCache(new MemoryCacheOptions { SizeLimit = 4096 });
    var publicFile = Path.Combine(RpcProtocol.IdentityDirectory(configPath), "public.key");
    app.MapGet("/rpc/challenge", (HttpContext c) =>
    {
        c.Response.Headers.CacheControl = "no-store";
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        challenges.Set(nonce, true, new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(1)));
        return new RpcChallenge(nonce, MasksServiceParameters: true, DiscoversProjects: true);
    });
    app.MapPost("/rpc/execute", async (HttpContext c, SignedCall call) =>
    {
        if (call.Challenge is not { Length: 64 } || call.Signature is not { Length: 88 } || string.IsNullOrEmpty(call.Payload) ||
            !challenges.TryGetValue(call.Challenge, out _)) return Results.StatusCode(403);
        var trustedKey = settings.RpcTrustedKey ?? (File.Exists(publicFile) ? File.ReadAllText(publicFile) : null);
        if (string.IsNullOrEmpty(trustedKey)) return Results.StatusCode(403);
        try
        {
            using var verifier = ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(trustedKey), out _);
            if (!verifier.VerifyData(RpcProtocol.SignedBytes(call.Challenge, call.Payload),
                Convert.FromBase64String(call.Signature), HashAlgorithmName.SHA256)) return Results.StatusCode(403);
        }
        catch (FormatException) { return Results.StatusCode(403); }
        catch (CryptographicException) { return Results.StatusCode(403); }
        lock (challenges)
        {
            if (!challenges.TryGetValue(call.Challenge, out _)) return Results.StatusCode(403);
            challenges.Remove(call.Challenge);
        }
        Invocation? command;
        try { command = JsonSerializer.Deserialize<Invocation>(call.Payload, JsonSerializerOptions.Web); }
        catch (JsonException) { return Results.BadRequest(); }
        if (command?.Fields == null || command.Methods == null) return Results.BadRequest();

        c.Response.ContentType = "application/x-ndjson";
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted, app.Lifetime.ApplicationStopping);
        var redaction = new RpcRedaction(command);
        async Task Emit(Update update)
        {
            update = redaction.Apply(update);
            var message = update.Kind switch
            {
                "types" => "已返回工程参数类型",
                "catalog" => $"已获取 {update.Methods?.Length ?? 0} 个函数",
                "progress" => $"执行 {update.Index + 1}/{update.Total} {update.Text}",
                "query" => "已返回查询结果",
                "done" => "完成",
                _ => update.Text
            };
            var level = update.Kind == "error" || update.Level == "error" ? LogLevel.Error :
                update.Kind == "warning" ? LogLevel.Warning : LogLevel.Information;
            app.Logger.Log(level, "[{Project}] {Operation} {Message}", command.ProjectPath, command.Operation, message);
            await c.Response.WriteAsync(JsonSerializer.Serialize(update, JsonSerializerOptions.Web) + "\n", stopping.Token);
            await c.Response.Body.FlushAsync(stopping.Token);
        }
        try
        {
            await Emit(new("log", "RPC 服务已接收命令"));
            if (command.Operation == "projects")
            {
                var paths = await projects.Get(command.Fields["refresh"]?.GetValue<bool>() == true).WaitAsync(stopping.Token);
                var choices = command.Fields["includeFullPaths"]?.GetValue<bool>() == true;
                var value = choices ? JsonSerializer.SerializeToNode(paths, JsonSerializerOptions.Web)
                    : JsonSerializer.SerializeToNode(paths.Select(p => p.ConfigPath));
                await Emit(new(choices ? "projectChoices" : "projects", $"发现 {paths.Length} 个 Unity 工程", Value: value));
            }
            else await runner.Run(command, Emit, stopping.Token);
            await Emit(new("done"));
        }
        catch (Exception e) when (!stopping.IsCancellationRequested) { await Emit(new("error", e.Message)); }
        return Results.Empty;
    });
    app.Lifetime.ApplicationStarted.Register(() => RpcConsoleFormatter.WriteStartupAddress("RPC 服务", listen));
    await app.RunAsync();
}

sealed record WorkerSettings(string? RpcTrustedKey = null);
