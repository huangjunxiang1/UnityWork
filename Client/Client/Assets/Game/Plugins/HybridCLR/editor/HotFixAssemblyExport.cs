using Shit.Editor;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

internal static class HotFixAssemblyExport
{

#if HybridCLR
    [MenuItem("Tools/AOT_Copy")]
    static void copyAotDll()
    {
        // The package generates this type only after its AOT analysis has run.
        var generated = typeof(CodeRuntime).Assembly.GetType("AOTGenericReferences");
        if (generated?.GetField("PatchedAOTAssemblyList")?.GetValue(null) is not IEnumerable<string> assemblies)
            throw new System.InvalidOperationException("请先运行 HybridCLR/Generate/AOTGenericReference，再导出 AOT 元数据。");
        string srcDir = HybridCLR.SettingsUtil.GetAssembliesPostIl2CppStripDir(EditorUserBuildSettings.activeBuildTarget);
        string assetDir = GameModuleCatalog.GetModuleDirectory(ModuleFolder.Resources) + "/AOT";
        string dstDir = GameModuleCatalog.OutputPath(assetDir);
        Directory.CreateDirectory(dstDir);
        var keep = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in assemblies)
        {
            string file = assembly + ".bytes";
            File.Copy(Path.Combine(srcDir, assembly), Path.Combine(dstDir, file), true);
            keep.Add(file);
        }
        foreach (var obsolete in Directory.GetFiles(dstDir, "*.bytes"))
        {
            if (!keep.Contains(Path.GetFileName(obsolete)))
                AssetDatabase.DeleteAsset(assetDir + "/" + Path.GetFileName(obsolete));
        }
        AssetDatabase.Refresh();
    }
#endif

    [MenuItem("Tools/Code_Copy")]
    static void copyCode()
    {
        string dstDir = GameModuleCatalog.OutputPath(GameModuleCatalog.GetModuleDirectory(ResourcePackageName.Raw) + "/HotFix");
        if (!Directory.Exists(dstDir))
            Directory.CreateDirectory(dstDir);
        var bs = File.ReadAllBytes($"{Application.dataPath}/../Library/ScriptAssemblies/Game.HotFix.dll");
        File.WriteAllBytes($"{dstDir}/code.bytes", bs);
        AssetDatabase.Refresh();
    }
}
