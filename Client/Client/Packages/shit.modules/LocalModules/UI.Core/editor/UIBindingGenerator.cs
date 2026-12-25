using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Shit.Editor;
using UnityEditor.Compilation;

internal static partial class UIBindingGenerator
{
    static Dictionary<string, string> PrefabUrls()
    {
        var provider = ModuleResourceProvider.Current ?? throw new InvalidOperationException("未注册模块资源收集器。");
        return provider.DiscoverAssets(includeShared: true)
            .Where(a => a.Package == nameof(ResourcePackageName.Res) && a.Path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(a => a.Path, a => Newtonsoft.Json.JsonConvert.ToString(a.Address), StringComparer.Ordinal);
    }

    internal static string GeneratedBindingPath(string modulePath, string fileName)
    {
        string folder = GameModuleCatalog.OutputPath(ModuleFolder.HotFix.In(modulePath) + "/" + ModuleFolders.Generated);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, fileName);
    }

    static HashSet<string> FindGameScriptNames()
    {
        return UnityEditor.AssetDatabase.GetAllAssetPaths()
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                           !path.Contains("/" + ModuleFolders.Generated + "/") &&
                           GameModuleCatalog.FindModule(path) != null &&
                           CompilationPipeline.GetAssemblyNameFromScriptPath(path) == "Game.HotFix.dll")
            .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
    }

    static void WriteDefaultUILogic(string modulePath, string className, StringBuilder logic, string subfolder = "")
    {
        string hotfix = ModuleFolder.HotFix.In(modulePath);
        string folder = Path.Combine(hotfix, subfolder).Replace('\\', '/');
        Directory.CreateDirectory(GameModuleCatalog.OutputPath(folder));
        if (CompilationPipeline.GetAssemblyNameFromScriptPath($"{folder}/{className}.cs") != "Game.HotFix.dll")
        {
            string reference = GameModuleCatalog.OutputPath(hotfix + "/Game.HotFix.asmref");
            if (!File.Exists(reference)) File.WriteAllText(reference, "{\"reference\":\"Game.HotFix\"}\n");
        }
        string file = GameModuleCatalog.OutputPath(folder + "/" + className + ".cs");
        if (!File.Exists(file)) File.WriteAllText(file, logic.ToString());
    }
}
