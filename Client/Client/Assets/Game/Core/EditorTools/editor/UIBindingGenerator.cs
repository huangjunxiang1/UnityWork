using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Shit.Editor;
using UnityEditor.Compilation;

internal static partial class UIBindingGenerator
{
    internal static string GeneratedBindingPath(string modulePath, string fileName)
    {
        string folder = $"{GameModuleCatalog.Root}/{modulePath}/runtime/hotfix/_Gen";
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, fileName);
    }

    static HashSet<string> FindGameScriptNames()
    {
        return Directory.EnumerateFiles(GameModuleCatalog.Root, "*.cs", SearchOption.AllDirectories)
            .Select(path => path.Replace('\\', '/'))
            .Where(path => path.IndexOf("/_Gen/", StringComparison.Ordinal) < 0 &&
                           CompilationPipeline.GetAssemblyNameFromScriptPath(path) == "Game.HotFix.dll")
            .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
    }

    static void WriteDefaultUILogic(string modulePath, string className, StringBuilder logic, string subfolder = "")
    {
        string hotfix = $"{GameModuleCatalog.Root}/{modulePath}/runtime/hotfix";
        string folder = Path.Combine(hotfix, subfolder).Replace('\\', '/');
        Directory.CreateDirectory(folder);
        if (CompilationPipeline.GetAssemblyNameFromScriptPath($"{folder}/{className}.cs") != "Game.HotFix.dll")
        {
            string reference = Path.Combine(hotfix, "Game.HotFix.asmref");
            if (!File.Exists(reference)) File.WriteAllText(reference, "{\"reference\":\"Game.HotFix\"}\n");
        }
        string file = Path.Combine(folder, className + ".cs");
        if (!File.Exists(file)) File.WriteAllText(file, logic.ToString());
    }
}
