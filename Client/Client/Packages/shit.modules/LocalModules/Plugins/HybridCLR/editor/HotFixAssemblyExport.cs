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
        // The menu is used after Unity has imported the generated list.
        var generated = typeof(CodeRuntime).Assembly.GetType("AOTGenericReferences");
        if (generated?.GetField("PatchedAOTAssemblyList")?.GetValue(null) is not IEnumerable<string> assemblies)
            throw new System.InvalidOperationException("请先运行 HybridCLR/Generate/AOTGenericReference，再导出 AOT 元数据。");
        ExportMetadata(assemblies);
    }

    static void ExportMetadata(IEnumerable<string> assemblies)
    {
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

    internal static void PreparePlayer(CodeRuntime runtime, BuildTarget target, bool exportCode)
    {
#if HybridCLR
        bool enabled = HybridCLR.SettingsUtil.Enable;
        if (enabled != (runtime == CodeRuntime.Assembly))
            throw new System.InvalidOperationException("启动方式与 HybridCLR Settings 的 Enable 不一致，请先统一设置。");
        if (!enabled) return;
        if (!HybridCLR.SettingsUtil.HotUpdateAssemblyNamesExcludePreserved.Contains("Game.HotFix"))
            throw new System.InvalidOperationException("HybridCLR 必须将 Game.HotFix 配置为需要从主包剔除的热更程序集。");
        if (PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(
            BuildPipeline.GetBuildTargetGroup(target))) != ScriptingImplementation.IL2CPP)
            throw new System.InvalidOperationException("HybridCLR 构建需要 IL2CPP。");

        HybridCLR.Commands.PrebuildCommand.GenerateAll();
        // Read this build's list before Unity reloads the generated script.
        string listPath = Path.Combine(Application.dataPath, HybridCLR.SettingsUtil.HybridCLRSettings.outputAOTGenericReferenceFile);
        var list = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(listPath),
            @"PatchedAOTAssemblyList\s*=[^{]+\{(?<files>[^}]*)\}");
        if (!list.Success) throw new InvalidDataException($"无法解析 AOT 程序集清单：{listPath}");
        var names = new List<string>();
        foreach (string entry in list.Groups["files"].Value.Split(','))
        {
            var name = entry.Trim();
            if (name.Length == 0) continue;
            if (!name.StartsWith("\"") || !name.EndsWith(".dll\"") || name.Contains("/") || name.Contains("\\"))
                throw new InvalidDataException($"无效的 AOT 程序集名称：{name}");
            names.Add(name.Trim('"'));
        }
        ExportMetadata(names);
        if (exportCode) copyCode();
#else
        if (runtime != CodeRuntime.Native)
            throw new System.InvalidOperationException("当前未安装 HybridCLR，请使用 Native 或先安装兼容版本。");
#endif
    }

#if HybridCLR
    [MenuItem("Tools/Code_Copy")]
    static void copyCode()
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        string source = Path.Combine(HybridCLR.SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target), "Game.HotFix.dll");
        string dstDir = GameModuleCatalog.OutputPath(GameModuleCatalog.GetModuleDirectory(ResourcePackageName.Raw) + "/HotFix");
        Directory.CreateDirectory(dstDir);
        File.Copy(source, Path.Combine(dstDir, "code.bytes"), true);
        AssetDatabase.Refresh();
    }
#endif
}
