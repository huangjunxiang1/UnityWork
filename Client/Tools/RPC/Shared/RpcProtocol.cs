using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed record Invocation(string Operation, string ProjectPath, string ArgumentType, JsonObject Fields, string[] Methods, string[]? SecretFields = null);
sealed record Update(string Kind, string? Text = null, string[]? Methods = null, JsonNode? Value = null, int Index = 0, int Total = 0, string? Level = null);
sealed record SignedCall(string Challenge, string Payload, string Signature);
sealed record RpcChallenge(string Nonce, bool MasksServiceParameters = false, bool DiscoversProjects = false);

sealed class RpcRedaction(Invocation command)
{
    readonly HashSet<string> names = (command.SecretFields ?? []).ToHashSet(StringComparer.Ordinal);
    readonly string[] values = (command.SecretFields ?? []).Select(k => command.Fields[k]?.ToString())
        .Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).Distinct().OrderByDescending(v => v.Length).ToArray();

    string Mask(string text)
    {
        foreach (var value in values) text = text.Replace(value, "••••", StringComparison.Ordinal);
        return text;
    }

    JsonNode? Clean(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            var result = new JsonObject();
            foreach (var pair in obj)
                if (!names.Contains(pair.Key)) result[Mask(pair.Key)] = Clean(pair.Value);
            return result;
        }
        if (node is JsonArray array) return new JsonArray(array.Select(Clean).ToArray());
        if (node == null) return null;
        var text = node.ToString();
        var masked = Mask(text);
        return text == masked ? node.DeepClone() : JsonValue.Create(masked);
    }

    public Update Apply(Update update) => names.Count == 0 ? update : update with {
        Text = update.Text == null ? null : Mask(update.Text),
        Value = Clean(update.Value), Methods = update.Methods?.Select(Mask).ToArray()
    };
}

static class RpcProtocol
{
    public static byte[] SignedBytes(string challenge, string payload) => Encoding.UTF8.GetBytes(challenge + "\n" + payload);

    public static string ResolveConfigPath(string? requested)
    {
        var path = Path.GetFullPath(requested ?? "config.json");
        if (Path.GetFileName(path) == "config.json" && !File.Exists(path))
        {
            var old = Path.Combine(Path.GetDirectoryName(path)!, "server.json");
            if (File.Exists(old))
            {
                try { File.Move(old, path); }
                catch (IOException) when (File.Exists(path)) { } // The other service migrated it first.
            }
        }
        return path;
    }

    // Co-located processes can use the public key of this workspace's web service.
    public static string IdentityDirectory(string configPath)
    {
        var canonical = Path.GetFullPath(configPath);
        var directory = IdentityFor(canonical);
        if (Path.GetFileName(canonical) == "config.json" && !Directory.Exists(directory))
        {
            var old = Path.Combine(Path.GetDirectoryName(canonical)!, "server.json");
            var previous = IdentityFor(old);
            if (!File.Exists(old) && Directory.Exists(previous)) return previous;
        }
        return directory;
    }

    static string IdentityFor(string canonical)
    {
        if (OperatingSystem.IsWindows()) canonical = canonical.ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UnityRpcHost", "web-identities", id);
    }
}

static class RpcNetwork
{
    static readonly Dictionary<string, string> settings = new();
    public static void Load(string configPath)
    {
        settings.Clear();
        for (var dir = new FileInfo(configPath).Directory; dir != null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "Repository.config");
            if (!File.Exists(file)) continue;
            foreach (var line in File.ReadLines(file))
            {
                var pair = line.Split('=', 2);
                if (pair.Length == 2) settings[pair[0].Trim()] = pair[1].Trim();
            }
            return;
        }
        throw new FileNotFoundException($"从 {configPath} 向上未找到 Repository.config");
    }

    static string Required(string key) => settings.GetValueOrDefault(key) is { Length: > 0 } value
        ? value : throw new InvalidDataException($"Repository.config 缺少 {key} 或值为空");

    public static string Host => Required("LanIP");
    public const string UnconfiguredHost = "mac.invalid";
    public static string Expand(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\{([\w.-]+)\}",
            match => settings.GetValueOrDefault(match.Groups[1].Value, match.Value));

    public static int Port(string key)
    {
        var text = Required(key);
        if (int.TryParse(text, out var port) && port is > 0 and <= 65535) return port;
        throw new InvalidDataException($"Repository.config 中的 {key} 无效");
    }
}
