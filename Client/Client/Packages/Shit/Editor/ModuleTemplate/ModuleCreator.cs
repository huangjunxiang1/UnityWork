using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Shit.Editor.Templates
{
    internal static class ModuleCreator
    {
        private const string Seed = "ModuleSeed";
        private static readonly string HotFixTemplate = ModuleFolder.HotFix.RelativePath() + "/" + Seed + "Module.cs";
        private static readonly string[] TemplateFiles =
        {
            "module.json", ModuleFolder.Core.RelativePath() + "/Shit.Runtime.asmref", ModuleFolder.Core.RelativePath() + "/" + Seed + "Core.cs",
            ModuleFolder.Main.RelativePath() + "/Game.Main.asmref", ModuleFolder.Main.RelativePath() + "/" + Seed + "Main.cs",
            ModuleFolder.HotFix.RelativePath() + "/Game.HotFix.asmref", HotFixTemplate,
            ModuleFolder.Editor.RelativePath() + "/Game.Editor.asmref", ModuleFolder.Test.RelativePath() + "/Game.Test.asmref", ModuleFolder.Test.RelativePath() + "/" + Seed + "Tests.cs",
            ResourcePackageName.Res.RelativePath() + "/.gitkeep", ResourcePackageName.Raw.RelativePath() + "/.gitkeep", ModuleFolder.Resources.RelativePath() + "/.gitkeep"
        };

        internal static bool CanCreateIn(string folder) => Directory.Exists(folder);

        internal static string Create(string folder, string name)
        {
            if (!CanCreateIn(folder))
                throw new DirectoryNotFoundException("请选择现有的目标文件夹。");
            if (string.IsNullOrEmpty(name) || name.Split('.').Any(part => !Regex.IsMatch(part, @"\A[_\p{L}][\p{L}\p{M}\p{Nd}\p{Pc}]*\z"))
                || Regex.IsMatch(name, @"\A(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new ArgumentException("模块名须以字母或下划线开头，可包含数字，并且可用作文件夹名称。");

            string parent = Path.GetFullPath(folder);
            string target = Path.Combine(parent, name);
            if (Directory.Exists(target) || File.Exists(target))
                throw new IOException("同名目录或文件已存在。请选中已有模块使用“补全模组”。");
            WriteFiles(target, name, TemplateFiles, false);
            return Path.Combine(target, HotFixTemplate.Replace(Seed, name.Replace(".", "_")));
        }

        internal static bool CanComplete(string folder) => FindModule(folder, out _) != null;

        private static string FindModule(string folder, out string prefix)
        {
            prefix = "";
            if (!Directory.Exists(folder)) return null;
            for (var current = new DirectoryInfo(folder); current != null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName, "module.json")))
                {
                    string selected = prefix;
                    if (IsGroup(current.FullName) || !TemplateFiles.Any(file => file.StartsWith(selected, StringComparison.Ordinal)))
                        return null;
                    return current.FullName;
                }
                prefix = current.Name + "/" + prefix;
                string scope = "/" + prefix;
                if (!TemplateFiles.Any(file => ("/" + file).Contains(scope))) return null;
            }
            return null;
        }

        internal static string Complete(string folder)
        {
            string target = FindModule(folder, out string prefix);
            if (target == null)
                throw new ArgumentException("请选择已有模块包或模板目录，如 runtime、runtime/core、runtime/main、editor、test 或 assets。");
            var files = TemplateFiles.Where(file => file != "module.json" &&
                file.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            WriteFiles(target, new DirectoryInfo(target).Name, files, true);
            return target;
        }

        private static void WriteFiles(string target, string name, string[] files, bool complete)
        {
            string className = name.Replace(".", "_");
            string parent = Path.GetDirectoryName(target);
            string templates = FindTemplates(complete ? target : parent);
            // Keep staging on the same volume. Unity ignores directories with a leading dot.
            string staging = Path.Combine(parent, ".module-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                foreach (string file in files)
                {
                    string output = Path.Combine(staging, file.Replace(Seed, className));
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    File.WriteAllText(output, ReadTemplate(templates, file).Replace(Seed, file == "module.json" ? name : className), new UTF8Encoding(false));
                }
                if (!complete)
                    Directory.Move(staging, target);
                else
                {
                    foreach (string file in files)
                    {
                        string relative = file.Replace(Seed, className);
                        string destination = Path.Combine(target, relative);
                        if (File.Exists(destination)) continue;
                        string directory = Path.GetDirectoryName(destination);
                        if (file.EndsWith(".asmref", StringComparison.Ordinal) && Directory.Exists(directory) &&
                            (Directory.EnumerateFiles(directory, "*.asmref").Any() || Directory.EnumerateFiles(directory, "*.asmdef").Any()))
                            continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        try { File.Move(Path.Combine(staging, relative), destination); }
                        catch (IOException) when (File.Exists(destination)) { }
                    }
                }
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
        }

        internal static bool IsGroup(string folder)
        {
            string manifest = Path.Combine(folder, "module.json");
            return File.Exists(manifest) && Regex.IsMatch(File.ReadAllText(manifest), @"""type""\s*:\s*""group""");
        }

        private static string FindTemplates(string folder)
        {
            string root = RepositoryConfig.FindRoot(folder);
#if UNITY_EDITOR
            if (root == null || !File.Exists(Path.Combine(root, "Repository.config")))
                root = UnityEngine.Application.dataPath;
            return Path.Combine(RepositoryConfig.GetPath(root, "Tools"), "ModuleMenu", "ModuleTemplate");
#else
            if (root == null || !File.Exists(Path.Combine(root, "Repository.config"))) return null;
            string path = Path.Combine(RepositoryConfig.GetPath(root, "Tools"), "ModuleMenu", "ModuleTemplate");
            return Directory.Exists(path) ? path : null;
#endif
        }

        private static string ReadTemplate(string templates, string file)
        {
            if (templates != null)
                return File.ReadAllText(Path.Combine(templates, file));
#if UNITY_EDITOR
            throw new DirectoryNotFoundException("找不到 Tools/ModuleMenu/ModuleTemplate 模板目录。");
#else
            var assembly = typeof(ModuleCreator).Assembly;
            using (var stream = assembly.GetManifestResourceStream("ModuleTemplate." + file))
            {
                if (stream == null)
                    throw new FileNotFoundException("安装包中缺少模块模板文件：" + file);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
#endif
        }
    }
}
