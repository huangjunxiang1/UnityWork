using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

sealed record DeviceHello(string Name, string Platform, string Project, string? ProjectRoot);
sealed record DeviceMessage(Guid Id, Invocation? Command = null, Update? Event = null, bool Cancel = false);

static class ReleaseIdentity
{
    public static string Fingerprint(X509Certificate2 certificate) =>
        Convert.ToHexStringLower(SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo()));

    public static X509Certificate2 Certificate(string directory, bool web)
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, web ? "web.pk8" : "device.pk8");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (!File.Exists(file))
        {
            var temp = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var stream = new FileStream(temp, options)) stream.Write(key.ExportPkcs8PrivateKey());
                try { File.Move(temp, file); } catch (IOException) when (File.Exists(file)) { }
            }
            finally { File.Delete(temp); }
        }
        key.ImportPkcs8PrivateKey(File.ReadAllBytes(file), out _);
        var req = new CertificateRequest(web ? "CN=Release Web" : "CN=Build Device", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {
            new Oid(web ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2") }, true));
        if (web)
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            san.AddIpAddress(IPAddress.Loopback);
            if (IPAddress.TryParse(ReleaseNetwork.Host, out var ip)) san.AddIpAddress(ip);
            else san.AddDnsName(ReleaseNetwork.Host);
            var names = san.Build();
            req.CertificateExtensions.Add(names);
            var saved = Path.Combine(directory, "web.cer");
            if (File.Exists(saved))
            {
                using var previous = X509CertificateLoader.LoadCertificateFromFile(saved);
                if (previous.NotAfter > DateTime.Now.AddDays(7) &&
                    previous.PublicKey.ExportSubjectPublicKeyInfo().SequenceEqual(key.ExportSubjectPublicKeyInfo()) &&
                    previous.Extensions["2.5.29.17"]?.RawData.SequenceEqual(names.RawData) == true)
                {
                    using var restored = previous.CopyWithPrivateKey(key);
                    File.WriteAllText(Path.Combine(directory, "web.pin"), Fingerprint(previous));
                    return X509CertificateLoader.LoadPkcs12(restored.Export(X509ContentType.Pfx), null);
                }
            }
        }
        using var generated = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(365));
        // Import through the platform store for Windows Schannel and macOS TLS.
        var cert = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
        if (web)
        {
            File.WriteAllText(Path.Combine(directory, "web.pin"), Fingerprint(cert));
            File.WriteAllBytes(Path.Combine(directory, "web.cer"), cert.RawData);
        }
        return cert;
    }
}

sealed class DeviceChannel(WebSocket socket)
{
    readonly SemaphoreSlim writer = new(1);
    public void Abort() => socket.Abort();
    public async Task Send<T>(T message, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, JsonSerializerOptions.Web);
        await writer.WaitAsync(token);
        try { await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, token); }
        finally { writer.Release(); }
    }

    public async Task<T> Receive<T>(CancellationToken token, int limit = 8 * 1024 * 1024)
    {
        using var body = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), token);
            if (part.MessageType != WebSocketMessageType.Text || body.Length + part.Count > limit)
                throw new IOException("设备连接关闭或消息无效");
            body.Write(buffer, 0, part.Count);
            if (part.EndOfMessage) return JsonSerializer.Deserialize<T>(body.GetBuffer().AsSpan(0, (int)body.Length),
                JsonSerializerOptions.Web) ?? throw new InvalidDataException("空消息");
        }
    }
}
