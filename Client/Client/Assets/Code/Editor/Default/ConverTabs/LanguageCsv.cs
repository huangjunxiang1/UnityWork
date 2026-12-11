using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static class LanguageCsv
{
    internal const string CodeLocation = "代码位置";
    private static readonly char[] SpecialCharacters = { ',', '"', '\r', '\n' };

    internal static List<string[]> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
        var rows = new List<string[]>();
        while (reader.Peek() >= 0)
        {
            var row = new List<string>();
            int delimiter;
            do
            {
                row.Add(ReadField(reader, path, rows.Count + 1));
                delimiter = reader.Read();
            } while (delimiter == ',');

            if (delimiter == '\r' && reader.Peek() == '\n')
                reader.Read();
            rows.Add(row.ToArray());
        }
        return rows;
    }

    private static string ReadField(TextReader reader, string path, int row)
    {
        var field = new StringBuilder();
        if (reader.Peek() == '"')
        {
            reader.Read();
            while (true)
            {
                int c = reader.Read();
                if (c < 0)
                    throw new InvalidDataException($"{path} 第 {row} 条记录缺少闭合引号");
                if (c == '"')
                {
                    if (reader.Peek() != '"') break;
                    reader.Read();
                }
                field.Append((char)c);
            }
        }
        else
        {
            while (reader.Peek() >= 0 && reader.Peek() != ',' && reader.Peek() != '\r' && reader.Peek() != '\n')
            {
                int c = reader.Read();
                if (c == '"')
                    throw new InvalidDataException($"{path} 第 {row} 条记录中引号需要转义");
                field.Append((char)c);
            }
        }
        int next = reader.Peek();
        if (next >= 0 && next != ',' && next != '\r' && next != '\n')
            throw new InvalidDataException($"{path} 第 {row} 条记录的闭合引号后有多余字符");
        return field.ToString();
    }

    internal static void UpdateCodeLocations(string path, IReadOnlyDictionary<string, string> locations)
    {
        var rows = Read(path);
        var header = rows.FirstOrDefault() ?? Array.Empty<string>();
        int keyColumn = Array.IndexOf(header, "key");
        int locationColumn = Array.IndexOf(header, CodeLocation);
        if (keyColumn < 0 || locationColumn < 0)
            throw new InvalidDataException($"{path} 表头缺少 key 或 {CodeLocation}");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Length <= keyColumn || row[keyColumn].Length == 0) continue;
            string key = row[keyColumn];
            if (!seen.Add(key))
                throw new InvalidDataException($"{path} 第 {i + 1} 条记录的 key 重复: {key}");
            if (row.Length < header.Length)
                Array.Resize(ref row, header.Length);
            row[locationColumn] = locations.TryGetValue(key, out string location) ? location : "";
            rows[i] = row;
        }
        foreach (var entry in locations)
        {
            if (seen.Contains(entry.Key)) continue;
            var row = new string[header.Length];
            row[keyColumn] = entry.Key;
            row[locationColumn] = entry.Value;
            rows.Add(row);
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new StreamWriter(temp, false, new UTF8Encoding(true)))
            {
                writer.NewLine = "\r\n";
                foreach (var row in rows)
                    writer.WriteLine(string.Join(",", row.Select(Escape)));
            }
            File.Replace(temp, path, null);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.IndexOfAny(SpecialCharacters) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
