using System.Net.WebSockets;
using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
var cli = new ConfigurationBuilder().AddCommandLine(args).Build();
var path = RpcProtocol.ResolveConfigPath(cli["config"]);
RpcNetwork.Load(path);
var directory = RpcProtocol.IdentityDirectory(path);
var root = RpcNetwork.ProjectRoot;
var settings = Path.Combine(root, "ProjectSettings", "ProjectSettings.asset");
var project = File.Exists(settings) ? File.ReadLines(settings).Select(line => line.Trim())
    .FirstOrDefault(line => line.StartsWith("productName:", StringComparison.Ordinal))?["productName:".Length..].Trim().Trim('"') : null;
if (string.IsNullOrWhiteSpace(project)) project = Path.GetFileName(root);
using var identity = RpcIdentity.Certificate(RpcProtocol.IdentityDirectory(root), false);
var address = new UriBuilder("wss", RpcNetwork.Host, RpcNetwork.Port("RpcWebPort"), "/devices/connect").Uri;
Console.WriteLine($"构建机 {Environment.MachineName} / {project} ({root}) · {address}\n设备指纹 {RpcIdentity.Fingerprint(identity)}");
using var host = Host.CreateDefaultBuilder().ConfigureLogging(log => { log.ClearProviders(); RpcConsoleFormatter.Configure(log); }).Build();
await host.StartAsync();
var stop = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Worker");
var runner = new UnityRunner(root);
string? last = null;
void Status(string text) { if (last != text) Console.WriteLine(last = text); }
while (!stop.IsCancellationRequested)
{
    try
    {
        var pinFile = Path.Combine(directory, "web.pin");
        var pin = Environment.GetEnvironmentVariable("UNITY_RPC_WEB_PIN") ??
            (File.Exists(pinFile) ? File.ReadAllText(pinFile).Trim() : null);
        if (string.IsNullOrEmpty(pin)) throw new IOException("等待工作台指纹。异机构建请核对并设置 UNITY_RPC_WEB_PIN。");
        using var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        socket.Options.ClientCertificates.Add(identity);
        socket.Options.RemoteCertificateValidationCallback = (_, cert, _, _) =>
            cert is X509Certificate2 peer && peer.NotAfter.ToUniversalTime() > DateTime.UtcNow &&
            peer.NotBefore.ToUniversalTime() <= DateTime.UtcNow &&
            string.Equals(RpcIdentity.Fingerprint(peer), pin, StringComparison.OrdinalIgnoreCase);
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
        using var life = CancellationTokenSource.CreateLinkedTokenSource(stop);
        life.CancelAfter(TimeSpan.FromSeconds(15));
        await socket.ConnectAsync(address, life.Token);
        var channel = new DeviceChannel(socket);
        await channel.Send(new DeviceHello(Environment.MachineName, Environment.OSVersion.Platform == PlatformID.Win32NT
            ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux", project, root), life.Token);
        string state = await channel.Receive<string>(life.Token);
        Status(state switch { "approved" => "已连接工作台", "pending" => "等待管理员核对指纹并授权",
            "duplicate" => "该设备已连接", _ => "设备未获授权或已撤销" });
        if (state == "approved")
        {
            life.CancelAfter(Timeout.InfiniteTimeSpan);
            var active = new ConcurrentDictionary<Guid,CancellationTokenSource>();
            try
            {
                while (true)
                {
                    var msg = await channel.Receive<DeviceMessage>(life.Token);
                    if (msg.Cancel)
                    {
                        if (active.TryRemove(msg.Id, out var running)) running.Cancel();
                        continue;
                    }
                    if (msg.Command == null) throw new InvalidDataException("无效指令");
                    var job = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                    if (!active.TryAdd(msg.Id, job)) throw new InvalidDataException("重复指令");
                    _ = Task.Run(async () => {
                        try { await Execute(channel, msg.Id, msg.Command, job); }
                        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
                        catch (Exception e) { logger.LogWarning("响应中断 {Error}", e.Message); channel.Abort(); }
                        finally { active.TryRemove(msg.Id, out _); job.Dispose(); }
                    });
                }
            }
            finally { life.Cancel(); }
        }
    }
    catch (Exception e) when (!stop.IsCancellationRequested) { Status($"连接失败，将自动重试。{e.Message}"); }
    catch (Exception) when (stop.IsCancellationRequested) { break; }
    try { await Task.Delay(4000, stop); } catch (OperationCanceledException) { break; }
}
await host.StopAsync();

async Task Execute(DeviceChannel channel, Guid id, Invocation command, CancellationTokenSource stopping)
{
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
        logger.Log(level, "[{Project}] {Operation} {Message}", project, command.Operation, message);
        await channel.Send(new DeviceMessage(id, Event:update), stopping.Token);
    }
    try
    {
        await Emit(new("log", "RPC 服务已接收命令"));
        await runner.Run(command, Emit, stopping.Token);
        await Emit(new("done"));
    }
    catch (Exception e) when (!stopping.IsCancellationRequested) { await Emit(new("error", e.Message)); }
}
