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
        private const string HotFixTemplate = "runtime/hotfix/" + Seed + "Module.cs";
        private static readonly string[] TemplateFiles =
        {
            "module.json", "runtime/main/Game.Main.asmref", "runtime/hotfix/Game.HotFix.asmref", HotFixTemplate,
            "editor/Game.Editor.asmref", "test/Game.Test.asmref", "test/" + Seed + "Tests.cs",
            "assets/res/.gitkeep", "assets/raw/.gitkeep", "assets/Resources/.gitkeep"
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
            if (string.Equals(new DirectoryInfo(parent).Name, name, StringComparison.Ordinal) && !IsGroup(parent))
                parent = Directory.GetParent(parent).FullName;
            string target = Path.Combine(parent, name);
            string className = name.Replace(".", "_");
            if (Directory.Exists(target) && IsGroup(target))
                throw new IOException("请选择模块包，或在模块组下创建子模块。");
            // Keep staging on the same volume. Unity ignores directories with a leading dot.
            string staging = Path.Combine(parent, ".module-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                foreach (string file in TemplateFiles)
                {
                    string output = Path.Combine(staging, file.Replace(Seed, className));
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    File.WriteAllText(output, ReadTemplate(file).Replace(Seed, file == "module.json" ? name : className), new UTF8Encoding(false));
                }
                if (!Directory.Exists(target))
                    Directory.Move(staging, target);
                else
                {
                    foreach (string file in TemplateFiles)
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
            return Path.Combine(target, HotFixTemplate.Replace(Seed, className));
        }

        internal static bool IsGroup(string folder)
        {
            string manifest = Path.Combine(folder, "module.json");
            return File.Exists(manifest) && Regex.IsMatch(File.ReadAllText(manifest), @"""type""\s*:\s*""group""");
        }

        private static string ReadTemplate(string file)
        {
#if UNITY_EDITOR
            string tools = Path.Combine(UnityEngine.Application.dataPath, "../../Tools/ModuleTemplate");
            return File.ReadAllText(Path.Combine(tools, file));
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
