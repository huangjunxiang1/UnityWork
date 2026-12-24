using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

sealed class ReleaseConsoleFormatter() : ConsoleFormatter("release")
{
    public static void Configure(ILoggingBuilder logging)
    {
        logging.AddConsole(options =>
        {
            options.FormatterName = "release";
            options.LogToStandardErrorThreshold = LogLevel.Error;
        }).AddConsoleFormatter<ReleaseConsoleFormatter, ConsoleFormatterOptions>();
        logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
    }

    public override void Write<TState>(in LogEntry<TState> entry, IExternalScopeProvider? scopes, TextWriter writer)
    {
        if (entry.Exception is {} error && IsAddressInUse(error)) return; // The startup prompt reports this failure.
        var message = entry.Formatter(entry.State, entry.Exception);
        if (entry.Exception != null) message += Environment.NewLine + entry.Exception;
        if (string.IsNullOrEmpty(message)) return;
        var line = $"{DateTime.Now:HH:mm:ss} {entry.LogLevel} {entry.Category}: {message}";
        WriteLine(writer, line, entry.LogLevel >= LogLevel.Error);
    }

    static void WriteLine(TextWriter writer, string line, bool error)
    {
        bool red = error && (!Console.IsErrorRedirected ||
            Environment.GetEnvironmentVariable("DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION") is "1" or "true");
        if (red) writer.Write("\u001b[31m");
        writer.Write(line);
        if (red) writer.Write("\u001b[0m");
        writer.WriteLine();
    }

    static bool IsAddressInUse(Exception error) => error is AddressInUseException or SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } ||
        (error is AggregateException { InnerExceptions.Count: > 0 } aggregate ? aggregate.InnerExceptions.All(IsAddressInUse) :
            error.InnerException is {} inner && IsAddressInUse(inner));

    public static void WriteStartupAddress(string service, string listen)
    {
        var address = new UriBuilder(listen);
        string[] hosts = [address.Host];
        if (address.Host is "0.0.0.0" or "::" or "[::]" or "*" or "+")
        {
            try
            {
                hosts = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Select(a => a.Address)
                    .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    .Select(ip => ip.ToString()).Distinct().Order(StringComparer.Ordinal).ToArray();
            }
            catch (NetworkInformationException) { hosts = []; }
            if (hosts.Length == 0) hosts = [Dns.GetHostName()];
        }
        foreach (var host in hosts.OrderByDescending(ip => ip == ReleaseNetwork.Host))
        {
            address.Host = host;
            Console.Write($"{service}地址：");
            if (Console.IsOutputRedirected) Console.WriteLine(address.Uri.AbsoluteUri);
            else
            {
                var previous = Console.ForegroundColor;
                try { Console.ForegroundColor = ConsoleColor.Cyan; Console.WriteLine(address.Uri.AbsoluteUri); }
                finally { Console.ForegroundColor = previous; }
            }
        }
    }

    static bool PortIsListening(int port)
    {
        try { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port); }
        catch (NetworkInformationException) { return false; } // The actual bind still checks the port.
    }

    public static async Task<int> Run(string[] args, string portKey, Func<string, string, Task> start)
    {
        try
        {
            var switches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["-Port"] = "port",
                ["-Config"] = "config",
                ["-ListenAddress"] = "host"
            };
            var cli = new ConfigurationBuilder().AddCommandLine(args, switches).Build();
            var configPath = ReleaseProtocol.ResolveConfigPath(cli["config"]);
            ReleaseNetwork.Load(configPath);
            var listen = cli["listen"];
            if (listen == null)
            {
                var value = cli["port"];
                if (!int.TryParse(value ?? ReleaseNetwork.Port(portKey).ToString(), out var port) || port is < 1 or > 65535)
                    throw new ArgumentException("启动端口必须是 1 到 65535 之间的整数。");
                listen = new UriBuilder("https", cli["host"] ?? "0.0.0.0", port).Uri.GetLeftPart(UriPartial.Authority);
            }
            var address = new UriBuilder(listen);
            if (address.Scheme != "https") throw new ArgumentException("工作台仅支持 HTTPS");
            while (true)
            {
                // Windows can allow a wildcard listener to overlap an existing interface-specific listener.
                if (!PortIsListening(address.Port))
                {
                    try { await start(configPath, listen); return 0; }
                    catch (Exception ex) when (IsAddressInUse(ex) ||
                        ex.GetBaseException() is SocketException { SocketErrorCode: SocketError.AccessDenied } && PortIsListening(address.Port)) { }
                }
                WriteLine(Console.Error, $"端口 {address.Port} 已被占用。", true);
                ushort nextPort;
                while (true)
                {
                    Console.Write("请输入新端口（1–65535），直接回车退出：");
                    var input = Console.ReadLine();
                    if (string.IsNullOrWhiteSpace(input)) return 1;
                    if (ushort.TryParse(input, out nextPort) && nextPort > 0) break;
                    WriteLine(Console.Error, "端口无效。", true);
                }
                address.Port = nextPort;
                listen = address.Uri.GetLeftPart(UriPartial.Authority);
            }
        }
        catch (Exception ex) { WriteLine(Console.Error, ex.ToString(), true); return 1; }
    }
}
