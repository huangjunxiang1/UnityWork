using System.IO;
using System.Linq;
using Shit.Editor;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

public class Tool
{
    [MenuItem("Tools/Module/检查模块清单")]
    public static void CheckGameModules()
    {
        var modules = GameModuleCatalog.Discover();
        ModuleResourceProvider.Current?.ValidateCollection();
        foreach (var module in modules.Where(m => !m.IsGroup && !m.IsReadOnly))
        {
            foreach (var folder in module.CoreFolders) CheckModuleReference(folder, "Shit.Runtime");
            foreach (var folder in module.MainFolders) CheckModuleReference(folder, "Game.Main");
            foreach (var folder in module.HotFixFolders)
            {
                string probe = folder + "/Module.cs";
                if (CompilationPipeline.GetAssemblyNameFromScriptPath(probe) != "Game.HotFix.dll")
                    throw new InvalidDataException($"{folder} 应归入 Game.HotFix 程序集。");
            }
            foreach (var folder in module.EditorFolders) CheckModuleReference(folder, "Game.Editor");
            foreach (var folder in module.TestFolders) CheckModuleReference(folder, "Game.Test");
        }
        Debug.Log($"模块清单检查通过（{modules.Count(m => m.IsGroup)} 个组，{modules.Count(m => !m.IsGroup)} 个包）\n" +
                  string.Join("\n", modules.Select(m => $"{m.DisplayName}  {m.ManifestPath}")));
    }

    private static void CheckModuleReference(string folder, string assembly)
    {
        folder = GameModuleCatalog.PhysicalPath(folder);
        if (!Directory.Exists(folder)) return;
        var references = Directory.GetFiles(folder, "*.asmref");
        if (references.Length != 1)
            throw new InvalidDataException($"{folder} 需要一份指向 {assembly} 的 asmref。");
        var target = (string)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(references[0]))["reference"];
        if (target != assembly)
            throw new InvalidDataException($"{references[0]} 的 reference 应填写程序集名称 {assembly}。");
    }
}
