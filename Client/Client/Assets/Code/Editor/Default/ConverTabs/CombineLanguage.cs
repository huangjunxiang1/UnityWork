using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

internal static class CombineLanguage
{
    public static void Excute(string excelPath)
    {
        string sourcePath = Path.Combine(excelPath, "UIText_Chinese.txt");
        if (!File.Exists(sourcePath))
        {
            Console.WriteLine("UIText_Chinese.txt not found");
            return;
        }

        var source = ReadEntries(sourcePath);
        foreach (string path in Directory.GetFiles(excelPath, "UIText_*.txt"))
        {
            if (Path.GetFileName(path) == "UIText_Chinese.txt") continue;

            var target = ReadEntries(path, allowEmpty: true);
            var pending = new List<XNode>();
            var translated = new List<XNode>();
            foreach (var entry in source)
            {
                string original = entry.Value.Text;
                string note = OriginalNote(original);
                bool keepTranslation = target.TryGetValue(entry.Key, out var previous)
                    && previous.Text.Length > 0 && previous.Text != original
                    && previous.Note == note;

                var group = keepTranslation ? translated : pending;
                var element = new XElement("string", new XAttribute("name", entry.Key),
                    keepTranslation ? previous.Text : original);
                // XML 注释不能包含连续减号，回车也会在解析时归一化。这两种情况用原文属性保真。
                if (original.Contains("--") || original.Contains("\r"))
                    element.SetAttributeValue("cn", original);
                else
                    group.Add(new XComment(note));
                group.Add(element);
            }

            var root = new XElement("resources", pending);
            if (pending.Count > 0 && translated.Count > 0)
                root.Add(new XComment(" 已翻译 "));
            root.Add(translated);
            Save(path, new XDocument(root));
        }
        Console.WriteLine("合并语言包成功");
    }

    private static string OriginalNote(string text) => $" 原文：{text} ";

    private static Dictionary<string, (string Text, string Note)> ReadEntries(string path, bool allowEmpty = false)
    {
        var entries = new Dictionary<string, (string Text, string Note)>(StringComparer.Ordinal);
        string xml = File.ReadAllText(path);
        if (allowEmpty && string.IsNullOrWhiteSpace(xml)) return entries;

        var root = XDocument.Parse(xml, LoadOptions.PreserveWhitespace).Root;
        if (root?.Name != "resources")
            throw new InvalidDataException($"{path} 缺少 resources 根节点");
        string precedingComment = null;
        foreach (var node in root.Nodes())
        {
            if (node is XText spacing && string.IsNullOrWhiteSpace(spacing.Value)) continue;
            if (node is XElement entry && entry.Name == "string")
            {
                string name = (string)entry.Attribute("name");
                if (string.IsNullOrEmpty(name))
                    throw new InvalidDataException($"{path} 的 string 缺少 name");
                string cn = (string)entry.Attribute("cn");
                entries[name] = (entry.Value, cn == null ? precedingComment : OriginalNote(cn));
            }
            precedingComment = (node as XComment)?.Value;
        }
        return entries;
    }

    private static void Save(string path, XDocument document)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                Indent = true,
                NewLineHandling = NewLineHandling.Entitize
            };
            using (var writer = XmlWriter.Create(temp, settings))
                document.Save(writer);
            File.Replace(temp, path, null);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
