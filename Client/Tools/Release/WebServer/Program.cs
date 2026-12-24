using Microsoft.AspNetCore.DataProtection;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
return await ReleaseConsoleFormatter.Run(args, "ReleasePort", StartService);

async Task StartService(string path, string listen)
{
    var store = new Workspace(path);
    var accounts = new LocalAccountStore(path, () => store.Read().Config.Groups);
    store.Read();
    accounts.Initialize();
    var builder = WebApplication.CreateBuilder(args);
    builder.Services.AddSingleton(store);
    builder.Services.AddSingleton(_ => new ReleaseDispatcher(path));
    var directory = ReleaseProtocol.IdentityDirectory(path);
    using var certificate = ReleaseIdentity.Certificate(directory, true);
    Console.WriteLine($"工作台公钥指纹 {ReleaseIdentity.Fingerprint(certificate)}");
    Console.WriteLine($"工作台证书 {Path.Combine(directory, "web.cer")}");
    builder.WebHost.ConfigureKestrel(k => k.ConfigureHttpsDefaults(tls => {
        tls.ServerCertificate = certificate;
        tls.ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.AllowCertificate;
        // TLS proves possession. Unregistered self-signed devices can only request pairing.
        tls.ClientCertificateValidation = (cert, _, _) => cert.NotBefore.ToUniversalTime() <= DateTime.UtcNow &&
            cert.NotAfter.ToUniversalTime() > DateTime.UtcNow;
    }));
    ReleaseConsoleFormatter.Configure(builder.Logging);
    builder.WebHost.UseUrls(listen);
    builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 4 * 1024 * 1024);
    builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    builder.Services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = 429;
        o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "", _ => new()
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    });
    var keys = Path.Combine(ReleaseProtocol.IdentityDirectory(path), "service-keys");
    var keysDirectory = OperatingSystem.IsWindows() ? Directory.CreateDirectory(keys) :
        Directory.CreateDirectory(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    var protection = builder.Services.AddDataProtection().SetApplicationName("Release-Web").PersistKeysToFileSystem(keysDirectory);
    if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
    var app = builder.Build();
    var services = new GroupServices(app.Services.GetRequiredService<IDataProtectionProvider>());
    app.UseForwardedHeaders(new ForwardedHeadersOptions {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    });
    var access = new Access(accounts);
    var dispatcher = app.Services.GetRequiredService<ReleaseDispatcher>();

    var jobs = new JobBoard(store, services, dispatcher, app.Logger, app.Lifetime.ApplicationStopping);
    app.Use(async (ctx, next) =>
    {
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        try
        {
            var p = ctx.Request.Path.Value;
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                if (ctx.Request.Method != "GET" && ctx.Request.Headers["X-Release-Web"] != "1")
                    throw new ApiError(403, "请求来源无效。");
                if (p is not ("/api/session" or "/api/login" or "/api/guest"))
                    ctx.Features.Set(access.Session(ctx) ?? throw new ApiError(401, "请先登录。"));
            }
            await next();
        }
        catch (Exception e) when (!ctx.Response.HasStarted)
        {
            var status = e switch { ApiError a => a.Status, BadHttpRequestException h => h.StatusCode, InvalidDataException or JsonException or ArgumentException => 400, _ => 500 };
            if (status == 500) app.Logger.LogError(e, "构建服务 网页请求失败");
            else app.Logger.LogError("{Method} {Path} HTTP {Status} · {Message}", ctx.Request.Method, ctx.Request.Path, status, e.Message);
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new { error = status == 500 ? "服务器处理请求失败，请查看服务日志。" : e.Message });
        }
    });
    app.UseRateLimiter();
    app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15), KeepAliveTimeout = TimeSpan.FromSeconds(15) });
    app.MapGet("/devices/connect", (HttpContext c) => dispatcher.Accept(c, app.Lifetime.ApplicationStopping));
    app.MapGet("/api/devices", (HttpContext c) => dispatcher.List(Actor(c).Info.IsAdmin));
    app.MapPost("/api/devices/{id}/{action}", (HttpContext c, string id, string action) => {
        if (action == "approve" && accounts.Authenticate(Actor(c).Username, "11111111") != null)
            throw new ApiError(403, "请先在账号管理中修改初始密码，再授权设备。");
        dispatcher.Decide(id, action);
        return Results.NoContent();
    }).AddEndpointFilter(Require(u => u.IsAdmin));
    foreach (var (route, file, mime) in new[] { ("/", "index.html", "text/html; charset=utf-8"), ("/app.js", "app.js", "text/javascript"), ("/style.css", "style.css", "text/css") })
    {
        app.MapGet(route, () => Results.Stream(Assembly.GetExecutingAssembly().GetManifestResourceStream("web/" + file)!, mime));
    }
    app.MapGet("/api/session", (HttpContext c) =>
    {
        var user = access.Session(c)?.Info;
        return new { service = "Release-Web", authenticated = user != null, username = user?.Username, user };
    });
    app.MapPost("/login", async (HttpContext c) =>
    {
        var request = c.Request;
        if (!request.IsHttps || !string.Equals(request.Headers.Origin.ToString(),
                "https://" + request.Host.Value, StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(403);
        if (!request.HasFormContentType) return Results.StatusCode(415);
        var fields = await request.ReadFormAsync(c.RequestAborted);
        try
        {
            c.Request.Headers["X-Release-Tab"] = fields["tab"].ToString();
            access.Login(c, new Login(fields["username"].ToString(), fields["password"].ToString()));
            return Results.Redirect("/");
        }
        catch (ApiError e) when (e.Status is 400 or 401)
        {
            return Results.Redirect("/?login=failed");
        }
    }).RequireRateLimiting("login");
    app.MapPost("/api/login", (HttpContext c, Login form) => { access.Login(c, form); return Results.NoContent(); }).RequireRateLimiting("login");
    app.MapPost("/api/guest", (HttpContext c) => { access.LoginGuest(c); return Results.NoContent(); }).RequireRateLimiting("login");
    app.MapPost("/api/logout", (HttpContext c) => { access.Logout(c); return Results.NoContent(); });
    var management = app.MapGroup("/api/accounts");
    management.AddEndpointFilter(Require(u => u.IsAdmin));
    management.MapPost("", (HttpContext c, Login form) =>
    {
        accounts.Create(Actor(c), form.Username, form.Password);
        return Results.NoContent();
    });
    management.MapDelete("/{id:guid}", (HttpContext c, Guid id) =>
    {
        accounts.Remove(Actor(c), id);
        return Results.NoContent();
    });
    management.MapGet("", () => accounts.Read().Select(a => new { a.Id, a.Username, a.IsAdmin, a.IsGuest, a.GroupIds, a.TaskIds, revision = a.SessionVersion }));
    management.MapGet("/groups", () => store.Read().Config.Groups.Select(g => new { g.Id, g.Name, tasks = g.Tasks.Select(t => new { t.Id, t.Name, release = t.ArgumentType == ReleaseConfig.Type }) }));
    management.MapPut("/{id:guid}/scope", (HttpContext c, Guid id, ChangeScope form) =>
    {
        accounts.SetScope(Actor(c), id, form.GroupIds, form.TaskIds, form.Revision);
        return Results.NoContent();
    });
    management.MapPut("/{id:guid}/password", (HttpContext c, Guid id, ChangePassword form) =>
    {
        accounts.SetPassword(Actor(c), id, form.Password);
        return Results.NoContent();
    });
    app.MapGet("/api/workspace", (HttpContext c) =>
    {
        var (cfg, revision) = store.Read();
        var user = Actor(c).Info;
        var groups = cfg.Groups.Where(user.SeesGroup).Select(g => new Group {
            Upload = user.IsAdmin ? services.ConnectionFields(g) : null,
            Id = g.Id, Name = g.Name, Tasks = g.Tasks.Where(t => t.ArgumentType == ReleaseConfig.Type || user.Sees(g.Id, t.Id)).ToList()
        }).ToArray();
        foreach (var g in groups)
            foreach (var t in g.Tasks)
            {
                services.LoadFields(g.Id, t, user.IsAdmin);

            }
        return new { groups, revision };
    });
    app.MapPost("/api/tasks/{id:guid}/release", (HttpContext c, Guid id, ReleaseRequest request) =>
    {
        var (group, task) = store.FindRelease(id, Actor(c).Info, request.Target != null);
        task.Fields = services.ConnectionFields(group);
        return ReleaseConfig.Execute(task, request);
    });
    app.MapPost("/api/tasks/{id:guid}/types", async (HttpContext c, Guid id, TypeRequest request, CancellationToken token) =>
    {
        var (cfg, revision) = store.Read();
        if (revision != request.Revision) throw new ApiError(409, "配置已修改，请重新加载工作台。");
        var user = Actor(c).Info;
        var group = cfg.Groups.FirstOrDefault(g => user.Sees(g.Id, id) && g.Tasks.Any(t => t.Id == id))
            ?? throw new ApiError(404, "任务不存在。");
        var task = group.Tasks.Single(t => t.Id == id);
        if (task.ArgumentType == ReleaseConfig.Type) throw new ApiError(400, "发布配置无需查询构建机。");
        services.Invalidate(task);
        RemoteArgumentType[]? types = null;
        foreach (var target in task.Instances)
        {
            var next = await jobs.QueryTypes(group, task, target, target.DeviceId, user, ClientIp(c), token);
            types = types == null ? next : types.Where(t => next.Any(n => n.Id == t.Id &&
                JsonSerializer.Serialize(n.Fields()) == JsonSerializer.Serialize(t.Fields()))).ToArray();
        }
        if (types == null || types.Length == 0) throw new ApiError(409, "没有可用的共同参数定义，请检查工程实例。");
        services.Publish(task, types);
        if (user.IsAdmin) return Results.Json(types.Select(t => new { t.Id, t.Name, fields = t.Fields() }));
        var selected = services.Definition(task) ?? throw new ApiError(409, "工程未提供一致的任务参数定义。");
        services.LoadFields(group.Id, task, true);
        services.Synchronize(task);
        task.Fields = task.Fields.Where(f => f.CanView).Select(f => f.ForGuest()).ToList();
        return Results.Json(new[] { new { selected.Id, selected.Name, fields = task.Fields } });
    });
    app.MapPut("/api/workspace", (HttpContext c, Edit edit) => new { revision = accounts.SaveWorkspace(Actor(c), store, edit, services) }).AddEndpointFilter(Require(u => u.IsAdmin));
    app.MapGet("/api/activity", (HttpContext c) =>
    {
        var user = Actor(c).Info;
        return Results.Bytes(jobs.Activity(user, dispatcher.Status(user, store.Read().Config)), "application/json");
    });
    app.MapPost("/api/jobs", (HttpContext c, ActionRequest request) => new { batch = jobs.Start(request, Actor(c).Info, ClientIp(c)) });
    app.Lifetime.ApplicationStarted.Register(() => ReleaseConsoleFormatter.WriteStartupAddress("Web 工作台", listen));
    await app.RunAsync();
}

static string ClientIp(HttpContext c) => c.Connection.RemoteIpAddress is { } ip
    ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString() : "未知";

static Account Actor(HttpContext c) => c.Features.Get<Account>() ?? throw new ApiError(401, "请先登录。");

static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Require(Func<AccountInfo, bool> allowed) =>
    (context, next) => allowed(Actor(context.HttpContext).Info) ? next(context) : throw new ApiError(403, $"当前账号 {Actor(context.HttpContext).Username} 没有此操作的权限。");

sealed record ChangeScope(Guid[]? GroupIds, Guid[]? TaskIds, Guid? Revision);
sealed record ChangePassword(string Password);
sealed record TypeRequest(string Revision);

sealed record RemoteArgumentType(string Id, string Name, System.Text.Json.Nodes.JsonObject Defaults,
    Dictionary<string, Dictionary<string, string>>? EnumValues = null,
    Dictionary<string, ParameterRange>? Ranges = null, string[]? Flags = null)
{
    public Parameter[] Fields() => Defaults.Select(f =>
    {
        var choices = EnumValues?.GetValueOrDefault(f.Key);
        var field = Flags?.Contains(f.Key) == true
            ? new Parameter(f.Key, JsonValueKind.String, (string)f.Value!, true, choices, IsFlags: true)
            : Parameter.From(f.Key, f.Value, choices);
        return field with { Range = Ranges?.GetValueOrDefault(f.Key), BackendOnly = true };
    }).ToArray();
}
