using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Shit.Editor.Templates
{
    // Work from Unity's project items and fill gaps in the module's IDE tree.
    public static class ModuleProjectPostprocessor
    {
        public static string IncludeModuleFolders(string path, string content, IEnumerable<string> moduleFolders,
            IEnumerable<string> additionalBrowseItems = null)
        {
            var project = XDocument.Parse(content).Root;
            var items = project.Elements(project.Name.Namespace + "ItemGroup").Elements().ToArray();
            var comparer = Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var included = new HashSet<string>(comparer);
            foreach (var item in items)
            {
                var include = ((string)item.Attribute("Include"))?.Replace('\\', '/').TrimEnd('/');
                if (string.IsNullOrEmpty(include)) continue;
                MarkVisible(include);
            }

            string projectFolder = Path.GetDirectoryName(Path.GetFullPath(path));
            var additions = new List<XElement>();
            foreach (var root in moduleFolders.OrderBy(folder => folder, StringComparer.Ordinal))
            {
                string module = Path.Combine(projectFolder, root);
                Add("None", root + "/module.json");
                foreach (var directory in new[] { "runtime/main", "runtime/hotfix", "editor", "test", "assets/res", "assets/raw", "assets/Resources" })
                {
                    if (!Directory.Exists(Path.Combine(module, directory))) continue;
                    string folder = root + "/" + directory;
                    Add("Folder", folder);
                    IncludeFiles(folder + "/**/*");
                }
            }
            if (additionalBrowseItems != null)
            {
                foreach (string item in additionalBrowseItems.Where(item => !string.IsNullOrEmpty(item))
                    .Select(item => item.Replace('\\', '/')).OrderBy(item => item, StringComparer.Ordinal))
                    IncludeFiles(item);
            }
            if (additions.Count == 0) return content;

            string newline = content.Contains("\r\n") ? "\r\n" : "\n";
            string group = "  <ItemGroup>" + newline +
                string.Join(newline, additions.Select(item => "    " + item.ToString(SaveOptions.DisableFormatting))) +
                newline + "  </ItemGroup>" + newline;
            return content.Insert(content.LastIndexOf("</Project>", StringComparison.Ordinal), group);

            // Add browse items after Unity's items so each script keeps its actual compile owner.
            void IncludeFiles(string pattern)
            {
                if (MarkVisible(pattern))
                    additions.Add(new XElement("None", new XAttribute("Include", pattern),
                        new XAttribute("Exclude", "@(Compile);@(None);@(Content);@(EmbeddedResource);**/*.meta;**/.gitkeep")));
            }

            void Add(string type, string include)
            {
                if (MarkVisible(include))
                    additions.Add(new XElement(type, new XAttribute("Include", include + (type == "Folder" ? "/" : ""))));
            }

            bool MarkVisible(string include)
            {
                if (!included.Add(include)) return false;
                // Both IDEs already display the parent directories of included files.
                for (int i = include.LastIndexOf('/'); i > 0; i = include.LastIndexOf('/', i - 1))
                    if (!included.Add(include.Substring(0, i))) break;
                return true;
            }
        }
    }
}
