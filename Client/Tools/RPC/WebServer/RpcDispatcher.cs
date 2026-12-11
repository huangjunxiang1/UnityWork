using System.Security.Cryptography;
using System.Text.Json;

sealed class RpcDispatcher : IDisposable
{
    readonly ECDsa key;
    readonly HttpClient client = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(8)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public RpcDispatcher(string configPath)
    {
        var directory = RpcProtocol.IdentityDirectory(configPath);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "private.pk8");
        if (!File.Exists(path))
        {
            using var created = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var file = new FileStream(temp, options)) file.Write(created.ExportPkcs8PrivateKey());
                try { File.Move(temp, path); } catch (IOException) when (File.Exists(path)) { }
            }
            finally { File.Delete(temp); }
        }
        key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(File.ReadAllBytes(path), out _);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var publicFile = Path.Combine(directory, "public.key");
        if (!File.Exists(publicFile) || File.ReadAllText(publicFile) != publicKey)
        {
            var temp = publicFile + "." + Guid.NewGuid().ToString("N");
            try { File.WriteAllText(temp, publicKey); File.Move(temp, publicFile, true); }
            finally { File.Delete(temp); }
        }
    }

    async Task<RpcChallenge> GetChallenge(Uri endpoint, CancellationToken token)
    {
        var challenge = await client.GetFromJsonAsync<RpcChallenge>(new Uri(endpoint, "rpc/challenge"), token);
        if (challenge?.Nonce is not { Length: 64 } nonce || !nonce.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("目标不是 Unity RPC 服务器。");
        return challenge;
    }

    public async Task<bool> IsOnline(Uri endpoint, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try { await GetChallenge(endpoint, timeout.Token); return true; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidDataException
            or InvalidOperationException or NotSupportedException) { return false; }
    }

    public async Task Run(Uri endpoint, Invocation command, Func<Update, Task> apply, CancellationToken token)
    {
        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
            handshake.CancelAfter(TimeSpan.FromSeconds(12));
            var challenge = await GetChallenge(endpoint, handshake.Token);
            var nonce = challenge.Nonce;
            if (command.SecretFields?.Length > 0 && !challenge.MasksServiceParameters)
                throw new IOException("请先更新目标物理机的 RPC 服务以使用隐式参数。");
            if (command.Operation == "projects" && !challenge.DiscoversProjects)
                throw new IOException("请先更新目标物理机的 RPC 服务以扫描 Unity 工程。");
            var redaction = new RpcRedaction(command);
            var payload = JsonSerializer.Serialize(command, JsonSerializerOptions.Web);
            byte[] signature;
            lock (key) signature = key.SignData(RpcProtocol.SignedBytes(nonce, payload), HashAlgorithmName.SHA256);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "rpc/execute")) {
                Content = JsonContent.Create(new SignedCall(nonce, payload, Convert.ToBase64String(signature)))
            };
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, handshake.Token);
            if (!response.IsSuccessStatusCode)
                throw new IOException(response.StatusCode == System.Net.HttpStatusCode.Forbidden
                    ? "构建机未信任当前网页服务，请更新构建机的 config.json。"
                    : $"RPC 服务器返回 HTTP {(int)response.StatusCode}。");
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
            while (true)
            {
                var line = await reader.ReadLineAsync(token) ?? throw new IOException("RPC 连接提前关闭。");
                var update = JsonSerializer.Deserialize<Update>(line, JsonSerializerOptions.Web) ?? throw new InvalidDataException("RPC 响应无效。");
                if (update.Kind == "done") return;
                await apply(redaction.Apply(update));
            }
        }
        catch (HttpRequestException ex) { throw new IOException($"无法连接 RPC 服务 {endpoint.Authority}：{ex.Message}", ex); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException($"连接 RPC 服务 {endpoint.Authority} 超时。"); }
    }

    public void Dispose() { key.Dispose(); client.Dispose(); }
}
