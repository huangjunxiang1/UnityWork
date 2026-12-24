using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

sealed record Invocation(string Operation, string ArgumentType, JsonObject Fields, string[] Methods, [property: System.Text.Json.Serialization.JsonRequired] string BatchTime, string[]? SecretFields = null, string[]? PublicInLinks = null, JsonObject? Upload = null, string[]? ServerSteps = null, Guid TaskId = default);
sealed record Update(string Kind, string? Text = null, JsonNode? Value = null, int Index = 0, int Total = 0, string? Level = null, double? Fraction = null);

sealed class ReleaseRedaction(Invocation command)
{
    readonly HashSet<string> names = (command.SecretFields ?? []).ToHashSet(StringComparer.Ordinal);
    readonly (string Key, string Value, Regex? Number)[] values = (command.SecretFields ?? [])
        .Where(k => command.Fields[k] is { } node && node.ToString().Length > 0)
        .Select(k => {
            var node = command.Fields[k]!;
            var value = node.ToString();
            // Numeric settings must not erase digits inside versions, timestamps or URLs.
            var number = node.GetValueKind() == JsonValueKind.Number
                ? new Regex(@"(?<![\w.])" + Regex.Escape(value) + @"(?![\w.])", RegexOptions.CultureInvariant)
                : null;
            return (k, value, number);
        }).Concat((command.Upload ?? new JsonObject())
            .Where(p => p.Key != "method" && !string.IsNullOrEmpty(p.Value?.ToString()))
            .Select(p => (k: "upload." + p.Key, value: p.Value!.ToString(), number: (Regex?)null)))
        .OrderByDescending(item => item.value.Length).ToArray();

    string MaskLog(string text)
    {
        // Only the final, standalone URL of a normal log entry may expose declared link components.
        if (command.PublicInLinks is not { Length: > 0 } allowed) return Mask(text);
        int start = text.LastIndexOf(' ') + 1;
        var link = text[start..];
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            link.Any(char.IsWhiteSpace)) return Mask(text);
        foreach (var (key, secret, number) in values)
            if (!allowed.Contains(key) && (number?.IsMatch(link) ?? link.Contains(secret, StringComparison.Ordinal)))
                return Mask(text[..start]) + "••••";
        return Mask(text[..start]) + link;
    }

    string Mask(string text)
    {
        foreach (var (_, value, number) in values)
            text = number?.Replace(text, "••••") ?? text.Replace(value, "••••", StringComparison.Ordinal);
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

    public Update Apply(Update update) => names.Count == 0 && values.Length == 0 ? update : update with {
        Text = update.Text == null ? null :
            update.Kind == "log" && update.Level == null ? MaskLog(update.Text) : Mask(update.Text),
        Value = Clean(update.Value)
    };
}

static class ReleaseProtocol
{

    public static string ResolveConfigPath(string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested)) return Path.GetFullPath(requested);
        var data = Path.GetFullPath("Data");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(data);
        else Directory.CreateDirectory(data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Path.Combine(data, "config.json");
        if (!File.Exists(path))
        {
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, """{"version":3,"groups":[]}""");
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path)) { }
            finally { File.Delete(temp); }
        }
        return path;
    }

    public static string IdentityDirectory(string configPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, Path.GetFileName(configPath) == "config.json"
            ? "Web" : Path.GetFileName(configPath) + ".Web");

    public static string ServerDirectory(string configPath, string project)
    {
        var canonical = Path.GetFullPath(project);
        if (OperatingSystem.IsWindows()) canonical = canonical.ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return Path.Combine(Path.GetDirectoryName(configPath)!, "Server", id);
    }
}
static class ReleaseNetwork
{
    static readonly Dictionary<string, string> settings = new();
    public static string Root { get; private set; } = "";
    public static string ProjectRoot => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Required("Client"), Root));
    public static void Load(string configPath)
    {
        settings.Clear();
        for (var dir = new FileInfo(configPath).Directory; dir != null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "Repository.config");
            if (!File.Exists(file)) continue;
            Root = dir.FullName;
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
