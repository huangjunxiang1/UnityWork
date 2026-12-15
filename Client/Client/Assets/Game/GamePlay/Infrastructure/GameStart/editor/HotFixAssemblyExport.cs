using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

internal static class HotFixAssemblyExport
{
    const string ResourceRoot = "Assets/Game/GamePlay/Infrastructure/GameStart/assets";

#if HybridCLR
    [MenuItem("Tools/AOT_Copy")]
    static void copyAotDll()
    {
        // The package generates this type only after its AOT analysis has run.
        var generated = typeof(GameStart).Assembly.GetType("AOTGenericReferences");
        if (generated?.GetField("PatchedAOTAssemblyList")?.GetValue(null) is not IEnumerable<string> assemblies)
            throw new System.InvalidOperationException("请先运行 HybridCLR/Generate/AOTGenericReference，再导出 AOT 元数据。");
        string srcDir = HybridCLR.SettingsUtil.GetAssembliesPostIl2CppStripDir(EditorUserBuildSettings.activeBuildTarget);
        const string dstDir = ResourceRoot + "/Resources/AOT";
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
                AssetDatabase.DeleteAsset(obsolete.Replace('\\', '/'));
        }
        AssetDatabase.Refresh();
    }
#endif

    [MenuItem("Tools/Code_Copy")]
    static void copyCode()
    {
        const string dstDir = ResourceRoot + "/raw/HotFix";
        if (!Directory.Exists(dstDir))
            Directory.CreateDirectory(dstDir);
        var bs = File.ReadAllBytes($"{Application.dataPath}/../Library/ScriptAssemblies/Game.HotFix.dll");
        File.WriteAllBytes($"{dstDir}/code.bytes", bs);
        AssetDatabase.Refresh();
    }
}
