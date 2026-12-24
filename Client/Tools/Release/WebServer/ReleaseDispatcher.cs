using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

sealed record Device(string Id, string Name, string Platform, string State, string Project, string? Address = null, string? ProjectRoot = null);
sealed class ReleaseDispatcher(string configPath)
{
    readonly object gate = new();
    readonly string file = Path.Combine(ReleaseProtocol.IdentityDirectory(configPath), "instances.json");
    readonly Dictionary<string, Device> pending = [];
    readonly Dictionary<string, Session> online = [];
    Dictionary<string, Device>? saved;
    Dictionary<string, Device> Saved => saved ??= File.Exists(file)
        ? JsonSerializer.Deserialize<Dictionary<string, Device>>(File.ReadAllBytes(file)) ?? throw new InvalidDataException(file)
        : [];

    public object[] List(bool admin)
    {
        lock (gate)
            return Saved.Values.Concat(pending.Values).Where(d => admin || d.State == "approved")
                .Select(d => new { d.Id, d.Name, d.Project, d.Platform, d.State, d.ProjectRoot, address = admin ? d.Address : null, online = online.ContainsKey(d.Id) }).ToArray();
    }

    public Dictionary<string,bool> Status(AccountInfo user, Settings config)
    {
        lock (gate)
            return config.Groups.Where(user.SeesGroup).SelectMany(g => g.Tasks.Where(t => user.Sees(g.Id,t.Id)))
                .SelectMany(t => t.Instances).Select(s => s.DeviceId).Where(id => id.Length != 0)
                .Distinct().ToDictionary(id => id, online.ContainsKey);
    }

    void Save(Dictionary<string, Device> next)
    {
        File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(next));
        File.Move(file + ".tmp", file, true);
        saved = next;
    }

    public void Decide(string id, string action)
    {
        lock (gate)
        {
            var device = Saved.GetValueOrDefault(id) ?? pending.GetValueOrDefault(id)
                ?? throw new ApiError(404, "设备不存在，请刷新");
            var state = action switch {
                "approve" when device.State != "approved" => "approved",
                "reject" when device.State == "pending" => "blocked",
                "revoke" when device.State == "approved" => "blocked",
                _ => throw new ApiError(409, "设备状态已变化，请刷新")
            };
            var next = new Dictionary<string, Device>(Saved) { [id] = device with { State = state } };
            Save(next);
            pending.Remove(id);
            if (online.Remove(id, out var session)) session.Close();
        }
    }

    public async Task Accept(HttpContext ctx, CancellationToken shutdown)
    {
        if (!ctx.WebSockets.IsWebSocketRequest || ctx.Request.Headers.ContainsKey("Origin") ||
            ctx.Connection.ClientCertificate is not {} cert) { ctx.Response.StatusCode = 403; return; }
        // TLS has verified possession of the client key. Only an approved fingerprint may join.
        string id = ReleaseIdentity.Fingerprint(cert);
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
        var channel = new DeviceChannel(socket);
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, shutdown);
        life.CancelAfter(TimeSpan.FromSeconds(10));
        var session = new Session(channel);
        try
        {
            var hello = await channel.Receive<DeviceHello>(life.Token, 256 * 1024);
            if (hello.ProjectRoot is { Length: > 32768 } || string.IsNullOrWhiteSpace(hello.Project) || hello.Project.Length > 256 || string.IsNullOrWhiteSpace(hello.Name) || hello.Name.Length > 128 || hello.Platform is not {Length: >0 and <=64}) return;
            var ip = ctx.Connection.RemoteIpAddress;
            var address = ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4().ToString() : ip?.ToString();
            string state;
            lock (gate)
            {
                if (Saved.TryGetValue(id, out var known))
                {
                    state = known.State;
                    var updated = known with { Name = hello.Name, Platform = hello.Platform, Project = hello.Project, Address = address, ProjectRoot = hello.ProjectRoot };
                    if (updated != known && !online.ContainsKey(id))
                        Save(new Dictionary<string, Device>(Saved) { [id] = updated });
                }
                else
                {
                    if (!pending.ContainsKey(id) && pending.Count >= 128) pending.Remove(pending.Keys.First());
                    pending[id] = new(id, hello.Name, hello.Platform, "pending", hello.Project, address, hello.ProjectRoot);
                    state = "pending";
                }
                if (online.ContainsKey(id)) state = "duplicate";
            }
            await channel.Send(state, life.Token);
            if (state != "approved") return;
            lock (gate)
            {
                if (Saved.GetValueOrDefault(id)?.State != "approved" || !online.TryAdd(id, session)) return;
            }
            life.CancelAfter(Timeout.InfiniteTimeSpan);
            await session.Pump(life.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or System.Net.WebSockets.WebSocketException or JsonException or InvalidDataException) { }
        finally
        {
            lock (gate) if (online.GetValueOrDefault(id) == session) online.Remove(id);
            session.Close();
        }
    }

    public Task Run(string id, Invocation command, Func<Update,Task> apply, CancellationToken token)
    {
        lock (gate)
        {
            if (id.Length == 0) throw new IOException("请先选择已授权的构建机并保存配置。");
            if (!online.TryGetValue(id, out var session)) throw new IOException("构建机离线或授权已撤销。");
            return session.Run(command, apply, token);
        }
    }

    sealed class Session(DeviceChannel channel)
    {
        readonly ConcurrentDictionary<Guid,Channel<Update>> calls = new();
        public void Close()
        {
            channel.Abort();
            foreach (var call in calls.Values) call.Writer.TryComplete(new IOException("构建机连接断开"));
        }

        public async Task Pump(CancellationToken token)
        {
            while (true)
            {
                var msg = await channel.Receive<DeviceMessage>(token);
                if (msg.Event is {} update && calls.TryGetValue(msg.Id, out var call))
                    await call.Writer.WriteAsync(update, token);
            }
        }

        public async Task Run(Invocation command, Func<Update,Task> apply, CancellationToken token)
        {
            var id = Guid.NewGuid();
            var call = Channel.CreateBounded<Update>(128);
            calls[id] = call;
            var redact = new ReleaseRedaction(command);
            try
            {
                await channel.Send(new DeviceMessage(id, Command:command), token);
                await foreach (var update in call.Reader.ReadAllAsync(token))
                {
                    if (update.Kind == "done") return;
                    await apply(redact.Apply(update));
                }
            }
            finally
            {
                calls.TryRemove(id, out _);
                call.Writer.TryComplete();
                if (token.IsCancellationRequested)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try { await channel.Send(new DeviceMessage(id, Cancel:true), timeout.Token); }
                    catch { channel.Abort(); }
                }
            }
        }
    }
}
