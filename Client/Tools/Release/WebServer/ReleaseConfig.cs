using System.Text.Json;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

static class ReleaseConfig
{
    public const string Type = "web:publish";
    static readonly SemaphoreSlim Gate = new(1);
    static readonly string[] Keys = ["method", "host", "username", "password", "sshKey", "path"];

    public static void Prepare(BuildTask task)
    {
        task.Instances.Clear();
        task.Fields = Keys.Select(name => {

            var f = task.Fields.Find(p => p.Name == name);
            return new Parameter(name, JsonValueKind.String, f?.Text ?? (name == "method" ? "ftp" : ""),
                f?.Enabled ?? name == "method", BackendOnly: true);
        }).ToList();
    }

    public static async Task<object> Execute(BuildTask task, ReleaseRequest request)
    {
        if (!await Gate.WaitAsync(0)) throw new ApiError(409, "发布工作台正在读取或更新配置，请稍后重试。");
        try
        {

            string Get(string key) => ReleaseNetwork.Expand(task.Fields.Find(f => f.Name == key && f.Enabled)?.Text ?? "");
            if (Get("host") == "") throw new ApiError(400, "请先填写并保存发布连接。");
            return await Task.Run(() =>
            {
                using var remote = BuildTransfer.ConnectionFactory(Get, 1)();
                return Process(remote, request, JsonSerializer.Serialize(new {task.Id, host=Get("host"), path=Get("path"), user=Get("username"), method=Get("method")}));
            });
        }
        catch (ApiError) { throw; }
        catch (InvalidDataException ex) { throw new ApiError(400, ex.Message); }
        catch (Newtonsoft.Json.JsonException) { throw new ApiError(400, "启动配置 JSON 格式错误。"); }

        catch (Exception ex) { throw new ApiError(502, $"远端操作失败（{ex.GetType().Name}），请检查连接、目录和权限并重新预览。"); }
        finally { Gate.Release(); }
    }

    static bool Valid(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, @"^[\p{L}\p{N}_+-][\p{L}\p{N}_.+-]{0,79}\z") && !name.EndsWith('.');
    static string Hash(object data) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));

    sealed record Cell(string[] Path, JToken Value, bool Signed);
    static Dictionary<string, Cell> Fields(JObject root)
    {
        var cells = new Dictionary<string, Cell>();
        void Visit(JObject obj, string[] path)
        {
            foreach (var property in obj.Properties())
            {
                var next = path.Append(property.Name).ToArray();
                var id = JsonSerializer.Serialize(next);
                if (next.Length == 2 && next[0] == "players" && property.Value is JObject player)
                {
                    var pair = new JObject { ["Data"] = player["Data"], ["Signature"] = player["Signature"] };
                    cells[id] = new(next, pair, true);
                    foreach (var extra in player.Properties().Where(p => p.Name is not ("Data" or "Signature")))
                        Visit(new JObject(new JProperty(extra.Name,extra.Value)), next);
                }
                else if (property.Value is JObject child) Visit(child, next);
                else cells[id] = new(next, property.Value, false);
            }
        }
        Visit(root, []);
        return cells;
    }

    static Cell Edited(Cell field, JsonElement edit)
    {
        if (field.Signed || field.Path[0] == "players" && field.Path.Length > 2 &&
            field.Path[2] is "Data" or "Signature")
            throw new ApiError(400,"平台签名清单只能整组复制。");
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(edit.GetRawText()))
            { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
        var value = JToken.ReadFrom(reader);
        if (value.Type != field.Value.Type || value is JObject)
            throw new ApiError(400,$"{string.Join(".",field.Path)} 的数据类型不匹配。");
        return field with { Value = value };
    }

    internal static object Process(BuildTransfer.Remote remote, ReleaseRequest request, string identity)
    {
        var dirs = remote.Directories("origin").Where(Valid).Distinct().Order(StringComparer.Ordinal).ToArray();
        var docs = new Dictionary<string,string?>();
        var fields = new Dictionary<string,Dictionary<string,Cell>>();
        foreach (string dir in dirs)
        {
            var text = BootstrapDocument.Read(remote, "origin/" + dir);
            docs[dir] = text;
            fields[dir] = Fields(BootstrapDocument.Parse(text ?? "{}"));
        }
        var snapshot = Hash(new {identity, docs});
        if (request.Target == null)
            return new { snapshot, dirs, rows = fields.Values.SelectMany(map => map.Keys).Distinct().Select(id => {
                var cells = fields.Where(pair=>pair.Value.ContainsKey(id)).ToDictionary(pair=>pair.Key,pair=>pair.Value[id]);
                var first = cells.Values.First();
                return new { id, path = first.Path, signed = first.Signed,
                    values = cells.ToDictionary(pair => pair.Key, pair => pair.Value.Value.ToString(Newtonsoft.Json.Formatting.None)) };
            }).ToArray() };
        if (request.Snapshot != snapshot) throw new ApiError(409,"配置已变化，请刷新并重新选择。");
        var target = request.Target;
        var picks = request.Picks ?? [];
        var edits = request.Edits ?? [];
        if (!Valid(target) || picks.Count + edits.Count == 0) throw new ApiError(400,"请选择目标环境和合并字段。");
        if (!docs.ContainsKey(target) && remote.ListEntries("origin").Keys.Any(n=>n.Equals(target,StringComparison.OrdinalIgnoreCase)))
            throw new ApiError(400,"目标目录名称冲突。");
        var original = docs.GetValueOrDefault(target);
        var result = BootstrapDocument.Parse(original ?? "{}");
        var changes = new Dictionary<string,Cell>();
        foreach (var (id, source) in picks)
        {
            if (source == null || source.Equals(target,StringComparison.OrdinalIgnoreCase) ||
                !fields.TryGetValue(source,out var map) || !map.TryGetValue(id,out var cell))
                throw new ApiError(400,"来源目录或字段无效。");
            changes.Add(id,cell);
        }
        foreach (var (id, edit) in edits)
        {
            var field = fields.GetValueOrDefault(target)?.GetValueOrDefault(id)
                ?? fields.Values.Select(map => map.GetValueOrDefault(id)).FirstOrDefault(c => c != null);
            if (field == null || changes.ContainsKey(id)) throw new ApiError(400,"编辑字段无效或重复。");
            changes.Add(id,Edited(field,edit));
        }
        foreach (var cell in changes.Values)
        {
            var obj = result;
            foreach (var segment in cell.Path.SkipLast(1))
                obj = (obj[segment] ??= new JObject()) as JObject ?? throw new ApiError(400,"目标字段结构冲突。");
            var key = cell.Path.Last();
            if (cell.Signed)
            {
                var player = (obj[key] ??= new JObject()) as JObject ?? throw new ApiError(400,"目标平台格式错误。");
                foreach (var part in new[]{"Data","Signature"})
                {
                    if (cell.Value[part]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)cell.Value[part]))
                        throw new ApiError(400,$"{key} 的签名清单不完整。");
                    player[part] = cell.Value[part];
                }
            }
            else
            {
                if (obj[key] is JObject || cell.Path[0] == "players" && cell.Path.Length <= 2)
                    throw new ApiError(400,"不能覆盖整个对象或不完整的平台清单。");
                if (cell.Path[0] == "versions" && (cell.Path.Length != 2 || cell.Value.Type != JTokenType.String ||
                    !Version.TryParse((string?)cell.Value,out _))) throw new ApiError(400,$"{key} 版本号无效。");
                obj[key] = cell.Value;
            }
        }
        var next = BootstrapDocument.Update(original ?? "{}",result);
        var token = Hash(new {snapshot,target,picks,edits,next});
        if (request.Token == null) return new {token,next};
        if (request.Token != token) throw new ApiError(409,"预览已失效，请重新预览。");
        var path = "origin/" + target;
        if (!docs.ContainsKey(target)) remote.EnsureDirectory(path);
        BootstrapDocument.Publish(remote,path,original,next);
        return new {count=changes.Count};
    }
}

sealed record ReleaseRequest(string? Snapshot = null, string? Target = null,
    Dictionary<string,string>? Picks = null, string? Token = null, Dictionary<string,JsonElement>? Edits = null);
