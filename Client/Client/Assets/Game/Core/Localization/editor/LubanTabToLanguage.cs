using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

class LubanTabToLanguage
{
    public static void Excute(string excelPath, string assetsPath)
    {
        Console.WriteLine("--->Language");
        var tableMap = new Dictionary<string, Dictionary<string, string>>();
        var txtMap = new Dictionary<string, Dictionary<string, string>>();
        var allLanguages = new HashSet<string>();
        var files = Directory.GetFiles(excelPath, "*.csv");
        Array.Sort(files, StringComparer.Ordinal);
        foreach (string path in files)
        {
            if (Path.GetFileName(path).StartsWith("~", StringComparison.Ordinal)) continue;
            var rows = LanguageCsv.Read(path);
            var header = rows.Count == 0 ? Array.Empty<string>() : rows[0];
            int keyColumn = Array.IndexOf(header, "key");
            if (keyColumn < 0)
                throw new InvalidDataException($"{path} 表头缺少 key");
            bool lubanHeader = header[0] == "##";
            for (int col = 0; col < header.Length; col++)
            {
                string language = header[col].Trim();
                if (col == keyColumn || language.Length == 0 || language == LanguageCsv.CodeLocation ||
                    (lubanHeader && col == 0)) continue;
                if (!tableMap.TryGetValue(language, out var entries))
                    tableMap.Add(language, entries = new Dictionary<string, string>());
                allLanguages.Add(language);
                for (int i = 1; i < rows.Count; i++)
                {
                    var row = rows[i];
                    if (lubanHeader && row[0].StartsWith("##", StringComparison.Ordinal)) continue;
                    if (row.Length <= keyColumn || row[keyColumn].Length == 0) continue;
                    string key = row[keyColumn];
                    if (entries.ContainsKey(key))
                        throw new InvalidDataException($"{path} 第 {i + 1} 条记录的 key 重复: {key} ({language})");
                    entries.Add(key, col < row.Length ? row[col] : "");
                }
            }
        }

        // UI 文本继续写入语言包的第二段。
        foreach (string txtPath in GetAllLanguageTxtFiles(excelPath))
        {
            string lanName = ExtractLanFromFileName(txtPath);
            if (string.IsNullOrEmpty(lanName))
                continue;

            allLanguages.Add(lanName);

            if (!txtMap.TryGetValue(lanName, out var tKv))
                txtMap[lanName] = tKv = new Dictionary<string, string>();

            XDocument doc = XDocument.Load(txtPath);
            foreach (var elem in doc.Root?.Elements("string") ?? Array.Empty<XElement>())
            {
                string nameAttr = elem.Attribute("name")?.Value?.Trim();
                if (string.IsNullOrEmpty(nameAttr))
                    continue;

                string textVal = elem.Value ?? string.Empty;

                if (tKv.ContainsKey(nameAttr))
                {
                    Console.WriteLine($"k={nameAttr} 已经包含 (lan={lanName}, file={Path.GetFileName(txtPath)})");
                    Console.ReadLine();
                    return;
                }

                tKv.Add(nameAttr, textVal);
            }
        }

        if (!string.IsNullOrEmpty(assetsPath))
        {
            Directory.CreateDirectory(assetsPath);
        }

        // 保持二进制格式：先写表格条目，再写 UI 文本条目。
        foreach (string lanName in allLanguages)
        {
            using var buffer = new DBuffer(100000);
            tableMap.TryGetValue(lanName, out var eKv);
            txtMap.TryGetValue(lanName, out var tKv);

            int eCount = eKv?.Count ?? 0;
            int tCount = tKv?.Count ?? 0;

            buffer.Seek(11);

            buffer.Write(eCount);
            if (eKv != null)
            {
                foreach (var kv in eKv)
                {
                    buffer.Write(kv.Key);
                    buffer.Write(kv.Value);
                }
            }

            buffer.Write(tCount);
            if (tKv != null)
            {
                foreach (var kv in tKv)
                {
                    buffer.Write(kv.Key);
                    buffer.Write(kv.Value);
                }
            }

            int len = buffer.Length;
            buffer.Seek(0);
            buffer.WriteHeaderInfo();
            buffer.Seek(len);
            File.WriteAllBytes(Path.Combine(assetsPath, $"{lanName}.bytes"), buffer.ToBytes());
        }
    }

    private static IEnumerable<string> GetAllLanguageTxtFiles(string excelPath)
    {
        HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(excelPath) || !Directory.Exists(excelPath))
            return result;

        foreach (string file in Directory.GetFiles(excelPath, "*_*.txt", SearchOption.AllDirectories))
        {
            result.Add(file);
        }

        return result;
    }

    private static string ExtractLanFromFileName(string filePath)
    {
        string nameWithoutExt = Path.GetFileNameWithoutExtension(filePath);
        int underscoreIdx = nameWithoutExt.LastIndexOf('_');
        if (underscoreIdx < 0 || underscoreIdx >= nameWithoutExt.Length - 1)
            return null;

        return nameWithoutExt.Substring(underscoreIdx + 1).Trim();
    }
}
