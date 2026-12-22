using Microsoft.AspNetCore.DataProtection;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
return await RpcConsoleFormatter.Run(args, "RpcWebPort", StartService);

async Task StartService(string path, string listen)
{
    var store = new Workspace(path);
    var accounts = new LocalAccountStore(path, () => store.Read().Config.Groups);
    using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
    {
        var root = doc.RootElement;
        if (!root.TryGetProperty("groups", out var groups)) throw new InvalidDataException("网页服务需要包含工程组的 config.json。");
        if (root.EnumerateObject().Any(p => p.Name.Equals("account", StringComparison.OrdinalIgnoreCase))) store.MigrateAccount(accounts);
        bool Missing(JsonElement row) => !row.TryGetProperty("id", out _) ||
            new[] { "tasks", "servers", "projects" }.Any(k => row.TryGetProperty(k, out var children) && children.EnumerateArray().Any(Missing));
        if (groups.EnumerateArray().Any(Missing)) store.Change(_ => { });
    }
    accounts.Initialize();
    var builder = WebApplication.CreateBuilder(args);
    builder.Services.AddSingleton(store);
    builder.Services.AddSingleton(_ => new RpcDispatcher(path));
    builder.Services.AddSingleton<MachineHeartbeat>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<MachineHeartbeat>());
    RpcConsoleFormatter.Configure(builder.Logging);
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
    var keys = Path.Combine(RpcProtocol.IdentityDirectory(path), "service-keys");
    var keysDirectory = OperatingSystem.IsWindows() ? Directory.CreateDirectory(keys) :
        Directory.CreateDirectory(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    var protection = builder.Services.AddDataProtection().SetApplicationName("UnityRPC-Web").PersistKeysToFileSystem(keysDirectory);
    if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
    var app = builder.Build();
    var services = new GroupServices(path, app.Services.GetRequiredService<IDataProtectionProvider>());
    store.MigrateServices(services);
    app.UseForwardedHeaders(new ForwardedHeadersOptions {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    });
    var access = new Access(accounts);
    var dispatcher = app.Services.GetRequiredService<RpcDispatcher>();
    var heartbeat = app.Services.GetRequiredService<MachineHeartbeat>();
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
                if (ctx.Request.Method != "GET" && ctx.Request.Headers["X-RPC-Web"] != "1")
                    throw new ApiError(403, "请求来源无效。");
                if (p is not ("/api/session" or "/api/login" or "/api/guest"))
                    ctx.Features.Set(access.Session(ctx) ?? throw new ApiError(401, "请先登录。"));
            }
            await next();
        }
        catch (Exception e) when (!ctx.Response.HasStarted)
        {
            var status = e switch { ApiError a => a.Status, BadHttpRequestException h => h.StatusCode, InvalidDataException or JsonException or ArgumentException => 400, _ => 500 };
            if (status == 500) app.Logger.LogError(e, "RPC 网页请求失败");
            else app.Logger.LogError("{Method} {Path} HTTP {Status} · {Message}", ctx.Request.Method, ctx.Request.Path, status, e.Message);
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new { error = status == 500 ? "服务器处理请求失败，请查看服务日志。" : e.Message });
        }
    });
    app.UseRateLimiter();
    foreach (var (route, file, mime) in new[] { ("/", "index.html", "text/html; charset=utf-8"), ("/app.js", "app.js", "text/javascript"), ("/style.css", "style.css", "text/css") })
    {
        app.MapGet(route, () => Results.Stream(Assembly.GetExecutingAssembly().GetManifestResourceStream("web/" + file)!, mime));
    }
    app.MapGet("/api/session", (HttpContext c) =>
    {
        var user = access.Session(c)?.Info;
        return new { service = "UnityRPC-Web", authenticated = user != null, username = user?.Username, user };
    });
    app.MapPost("/api/login", (HttpContext c, Login form) => { access.Login(c, form); return Results.NoContent(); }).RequireRateLimiting("login");
    app.MapPost("/api/guest", (HttpContext c) => { access.LoginGuest(c); return Results.NoContent(); }).RequireRateLimiting("login");
    app.MapPost("/api/logout", (HttpContext c) => { access.Logout(c); return Results.NoContent(); });
    var management = app.MapGroup("/api/accounts");
    management.AddEndpointFilter(Require(u => u.IsAdmin));
    management.MapGet("", () => accounts.Read().Select(a => new { a.Id, a.Username, a.Role, a.IsAdmin, a.IsGuest, a.GroupIds, a.TaskIds, revision = a.SessionVersion }));
    management.MapGet("/groups", () => store.Read().Config.Groups.Select(g => new { g.Id, g.Name, tasks = g.Tasks.Select(t => new { t.Id, t.Name }) }));
    management.MapPost("", (HttpContext c, CreateAccount form) =>
    {
        accounts.Create(Actor(c), form.Username, form.Password, form.Role, form.GroupIds, form.TaskIds);
        return Results.NoContent();
    });
    management.MapPut("/{id:guid}/role", (HttpContext c, Guid id, ChangeRole form) =>
    {
        accounts.SetRole(Actor(c), id, form.Role, form.GroupIds, form.TaskIds, form.Revision);
        return Results.NoContent();
    });
    management.MapPut("/{id:guid}/password", (HttpContext c, Guid id, ChangePassword form) =>
    {
        accounts.SetPassword(Actor(c), id, form.Password);
        return Results.NoContent();
    });
    management.MapDelete("/{id:guid}", (HttpContext c, Guid id) =>
    {
        accounts.Delete(Actor(c), id);
        return Results.NoContent();
    });
    var visibility = app.MapGroup("/api/groups/{id:guid}/visibility");
    visibility.AddEndpointFilter(Require(u => u.IsAdmin));
    visibility.MapGet("", (Guid id) =>
    {
        if (!store.Read().Config.Groups.Any(g => g.Id == id)) throw new ApiError(404, "工程组不存在。");
        return accounts.Read().Where(a => !a.IsAdmin).Select(a => new { a.Id, a.Username, visible = a.GroupIds.Contains(id) });
    });
    visibility.MapPut("", (HttpContext c, Guid id, GroupMembers form) =>
    {
        accounts.SetGroupMembers(Actor(c), id, form.Previous, form.Selected);
        return Results.NoContent();
    });
    app.MapGet("/api/workspace", (HttpContext c) =>
    {
        var (cfg, revision) = store.Read();
        var user = Actor(c).Info;
        var groups = cfg.Groups.Where(user.SeesGroup).Select(g => new Group {
            Id = g.Id, Name = g.Name, Tasks = g.Tasks.Where(t => user.Sees(g.Id, t.Id)).ToList()
        }).ToArray();
        foreach (var g in groups)
            foreach (var t in g.Tasks)
                services.LoadFields(g.Id, t, user.CanEdit);
        return new { groups, revision, defaultHost = RpcNetwork.Host, defaultPort = RpcNetwork.Port("RpcPort") };
    });
    app.MapPost("/api/servers/{id:guid}/projects", async (HttpContext c, Guid id, DiscoveryRequest request, CancellationToken token) =>
    {
        var (cfg, revision) = store.Read();
        if (revision != request.Revision) throw new ApiError(409, "配置已修改，请刷新页面后再选择工程。");
        var user = Actor(c).Info;
        var source = (from g in cfg.Groups from t in g.Tasks where user.Sees(g.Id, t.Id)
                      from s in t.Servers where s.Id == id select (Group: g, Task: t, Server: s)).FirstOrDefault();
        if (source.Server == null) throw new ApiError(404, "物理机不存在。");
        return await jobs.DiscoverProjects(source.Group, source.Task, source.Server, request, user, ClientIp(c), token);
    }).AddEndpointFilter(Require(u => u.CanEdit));
    app.MapPost("/api/projects/{id:guid}/types", async (HttpContext c, Guid id, TypeRequest request, CancellationToken token) =>
    {
        var (cfg, revision) = store.Read();
        if (revision != request.Revision) throw new ApiError(409, "配置已修改，请刷新后再查询。");
        var user = Actor(c).Info;
        var source = (from g in cfg.Groups from t in g.Tasks where user.Sees(g.Id, t.Id)
                      from target in t.ActiveProjects() where target.Project.Id == id
                      select (Group: g, Task: t, target.Server, target.Project)).FirstOrDefault();
        if (source.Project == null) throw new ApiError(404, "工程不存在。");
        if (string.IsNullOrWhiteSpace(source.Project.Path)) throw new ApiError(400, "请先填写构建机上的工程路径。");

        var types = await jobs.QueryTypes(source.Group, source.Task, source.Project, source.Server.Address(), user, ClientIp(c), token);
        return types.Select(t => new { t.Id, t.Name, fields = t.Defaults.Select(f =>
            Parameter.From(f.Key, f.Value, t.EnumValues?.GetValueOrDefault(f.Key)) with {
                Range = t.Ranges?.GetValueOrDefault(f.Key), BackendOnly = t.BackendOnly?.Contains(f.Key) == true }) });
    }).AddEndpointFilter(Require(u => u.CanEdit));
    app.MapPut("/api/workspace", (HttpContext c, Edit edit) => new { revision = accounts.SaveWorkspace(Actor(c), store, edit, services) }).AddEndpointFilter(Require(u => u.CanEdit));
    app.MapGet("/api/activity", (HttpContext c) =>
    {
        var user = Actor(c).Info;
        return Results.Bytes(jobs.Activity(user, heartbeat.VisibleTo(user)), "application/json");
    });
    app.MapPost("/api/jobs", (HttpContext c, ActionRequest request) => new { batch = jobs.Start(request, Actor(c).Info, ClientIp(c)) }).AddEndpointFilter(Require(u => u.CanRun));
    app.Lifetime.ApplicationStarted.Register(() => RpcConsoleFormatter.WriteStartupAddress("Web 工作台", listen));
    await app.RunAsync();
}

static string ClientIp(HttpContext c) => c.Connection.RemoteIpAddress is { } ip
    ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString() : "未知";

static Account Actor(HttpContext c) => c.Features.Get<Account>() ?? throw new ApiError(401, "请先登录。");

static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Require(Func<AccountInfo, bool> allowed) =>
    (context, next) => allowed(Actor(context.HttpContext).Info) ? next(context) : throw new ApiError(403, "当前账号没有此操作的权限。");

sealed record CreateAccount(string Username, string Password, AccountRole? Role, Guid[]? GroupIds, Guid[]? TaskIds);
sealed record ChangeRole(AccountRole? Role, Guid[]? GroupIds, Guid[]? TaskIds, Guid? Revision);
sealed record GroupMembers(Guid[] Previous, Guid[] Selected);
sealed record ChangePassword(string Password);
sealed record TypeRequest(string Revision);
sealed record DiscoveryRequest(string Revision, bool Refresh, bool IncludeFullPaths = false);
sealed record RemoteArgumentType(string Id, string Name, System.Text.Json.Nodes.JsonObject Defaults,
    Dictionary<string, Dictionary<string, string>>? EnumValues = null,
    Dictionary<string, ParameterRange>? Ranges = null, string[]? BackendOnly = null);
