#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Preserve the formatting of untouched bootstrap fields.
internal static class BootstrapDocument
{
    internal const string FileName = "bootstrap.json";

    internal static string Read(BuildTransfer.Remote remote, string directory)
    {
        if (!remote.ListEntries(directory).TryGetValue(FileName, out var regular)) return null;
        if (!regular) throw new InvalidDataException($"{directory}/{FileName} 不是普通文件。");
        return remote.ReadText(directory + "/" + FileName).TrimStart('\uFEFF');
    }

    internal static void Publish(BuildTransfer.Remote remote, string directory, string before, string next)
    {
        if (next == before) return;
        if (Read(remote, directory) != before) throw new InvalidDataException("目标配置已变化，请重新读取并合并。");
        var path = directory + "/" + FileName;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(next), false);
        remote.Publish(path, stream);
        if (Read(remote, directory) != next) throw new IOException("写入后配置校验失败，请核对目标内容。");
    }

    internal static void UpdateTest(BuildTransfer.Remote remote, string directory, Action<JObject> edit)
    {
        remote.EnsureDirectory(directory);
        var before = Read(remote, directory);
        var original = before ?? Create(true);
        var config = Parse(original);
        edit(config);
        Publish(remote, directory, before, Update(original, config));
    }

    internal static string Create(bool test) =>
        "{\n  \"open\": true,\n  \"text\": \"\"," + (test ? "\n  \"debug\": true," : "") +
        "\n\n\n  \"app\": \"0.0.0\"\n}";

    internal static JObject Parse(string text)
    {
        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        var doc = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        while (reader.Read())
            if (reader.TokenType != JsonToken.Comment) throw new InvalidDataException("启动配置存在额外内容。");
        return doc;
    }

    static string Difference(JToken expected, JToken actual)
    {
        if (expected is JObject obj && actual is JObject saved)
        {
            foreach (var p in obj.Properties())
                if (!JToken.DeepEquals(p.Value, saved[p.Name]))
                    return Difference(p.Value, saved[p.Name]);
            foreach (var p in saved.Properties())
                if (obj.Property(p.Name) == null) return p.Path;
        }
        return $"{expected.Path}（预期 {expected.Type}，实际 {actual?.Type.ToString() ?? "缺失"}）";
    }

    internal static string Update(string original, JObject updated)
    {
        var before = Parse(original);
        var lines = new List<int> { 0 };
        for (int i = 0; i < original.Length; i++)
            if (original[i] == '\n') lines.Add(i + 1);
        int Offset(IJsonLineInfo token) => lines[token.LineNumber - 1] + token.LinePosition;
        var ends = new Dictionary<string, int>();
        using (var reader = new JsonTextReader(new StringReader(original)))
            while (reader.Read())
                if (reader.TokenType is JsonToken.EndObject or JsonToken.EndArray)
                    ends[reader.Path] = Offset(reader) - 1;
        var edits = new List<(int start, int length, string value)>();
        var newline = original.Contains("\r\n") ? "\r\n" : "\n";

        void Visit(JObject old, JObject next)
        {
            var added = new JObject();
            foreach (var property in next.Properties())
            {
                var prior = old.Property(property.Name);
                if (prior == null) added.Add(property.Name, property.Value);
                else if (prior.Value is JObject child && property.Value is JObject replacement)
                    Visit(child, replacement);
                else if (!JToken.DeepEquals(prior.Value, property.Value))
                {
                    int start = Offset(prior);
                    while (char.IsWhiteSpace(original[start])) start++;
                    edits.Add((start, (prior.Value is JContainer ? ends[prior.Value.Path] + 1 : Offset(prior.Value)) - start, property.Value.ToString(Formatting.None)));
                }
            }
            if (!added.HasValues) return;
            int pos = ends[old.Path];
            while (char.IsWhiteSpace(original[pos - 1])) pos--;
            var indent = new string(' ', old.Ancestors().OfType<JObject>().Count() * 2);
            var block = added.ToString(Formatting.Indented).Replace("\r\n", "\n");
            block = block.Substring(1, block.Length - 3).Replace("\n", newline + indent);
            edits.Add((pos, 0, (old.HasValues ? "," : "") + block + (pos == ends[old.Path] ? newline + indent : "")));
        }

        Visit(before, updated);
        foreach (var edit in edits.OrderByDescending(e => e.start))
            original = original.Remove(edit.start, edit.length).Insert(edit.start, edit.value);
        var saved = Parse(original);
        if (!JToken.DeepEquals(saved, updated))
            throw new InvalidDataException("启动配置合并校验失败，字段 " + Difference(updated, saved));
        return original;
    }
}
