using Shit.Editor;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEditor.Build;
using UnityEditor.Build.Player;
using System.Linq;

internal static class HotFixAssemblyExport
{
    internal const string Dll = "Game.HotFix.dll";

    internal static ScriptingImplementation Backend(BuildTarget target) =>
        PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target)));

    internal static bool IsCoreClr(BuildTarget target)
    {
#if UNITY_7000_0_OR_NEWER
        return Backend(target) == ScriptingImplementation.CoreCLR;
#else
        return false;
#endif
    }

    static void CompileAndCopy(BuildTarget target)
    {
#if UNITY_7000_0_OR_NEWER
        // Unity 7 MSBuild publishes to the Player assembly directory even when given another output folder.
        var project = UnityEditor.Compilation.CompilationPipeline
            .GetProjects(UnityEditor.Compilation.ProjectTarget.Player)
            .SingleOrDefault(item => item.name == Path.GetFileNameWithoutExtension(Dll));
        if (string.IsNullOrEmpty(project?.outputPath))
            throw new System.InvalidOperationException($"{target} 的 Player 程序集列表中找不到 {Dll}。");
        var output = Path.GetDirectoryName(project.outputPath);
#else
        var output = Path.GetFullPath(Path.Combine("Library", "HotFixPlayer", target.ToString(), Backend(target).ToString()));
#endif
        Directory.CreateDirectory(output);
        var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings
        {
            target = target, group = BuildPipeline.GetBuildTargetGroup(target)
        }, output);
        var source = Path.Combine(output, Dll);
        if (result.assemblies == null || !result.assemblies.Any(path => Path.GetFileName(path) == Dll) || !File.Exists(source))
            throw new System.InvalidOperationException($"{target} 编译未生成 {source}，请检查 Player 编译日志。");
        CopyDll(source);
    }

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
        if (runtime == CodeRuntime.Native || IsCoreClr(target))
        {
#if HybridCLR
            if (runtime == CodeRuntime.Native && !IsCoreClr(target) && HybridCLR.SettingsUtil.Enable)
                throw new System.InvalidOperationException("Native 构建请先关闭 HybridCLR。");
#endif
            if (exportCode) CompileAndCopy(target);
            return;
        }
#if HybridCLR
        bool enabled = HybridCLR.SettingsUtil.Enable;
        if (enabled != (runtime == CodeRuntime.Assembly))
            throw new System.InvalidOperationException("启动方式与 HybridCLR Settings 的 Enable 不一致，请先统一设置。");
        if (!enabled) return;
        if (!HybridCLR.SettingsUtil.HotUpdateAssemblyNamesExcludePreserved.Contains("Game.HotFix"))
            throw new System.InvalidOperationException("HybridCLR 必须将 Game.HotFix 配置为需要从主包剔除的热更程序集。");
        if (Backend(target) != ScriptingImplementation.IL2CPP)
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
        if (exportCode) CopyDll(Path.Combine(HybridCLR.SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target), Dll));
#else
        if (runtime != CodeRuntime.Native)
            throw new System.InvalidOperationException($"当前后端 {Backend(target)} 无法直接打热更包，请选择 CoreCLR、安装 HybridCLR 的 IL2CPP 或使用 Native。");
#endif
    }

    [MenuItem("Tools/Code_Copy")]
    internal static void CopyCode() => CompileAndCopy(EditorUserBuildSettings.activeBuildTarget);

    static void CopyDll(string source)
    {
        string dstDir = GameModuleCatalog.OutputPath(GameModuleCatalog.GetModuleDirectory(ResourcePackageName.Raw) + "/HotFix");
        Directory.CreateDirectory(dstDir);
        File.Copy(source, Path.Combine(dstDir, "code.bytes"), true);
        AssetDatabase.Refresh();
    }
}

// Only exclude the assembly during the actual CoreCLR player build, never during DLL export.
internal sealed class CoreClrHotFixFilter : IFilterBuildAssemblies
{
    public int callbackOrder => 0;
    static bool exclude;

    public static UnityEditor.Build.Reporting.BuildReport Build(BuildPlayerOptions options, CodeRuntime runtime)
    {
        exclude = runtime == CodeRuntime.Assembly && HotFixAssemblyExport.IsCoreClr(options.target);
        try { return BuildPipeline.BuildPlayer(options); }
        finally { exclude = false; }
    }

    public string[] OnFilterAssemblies(BuildOptions options, string[] assemblies) =>
        exclude ? assemblies.Where(path => Path.GetFileName(path) != HotFixAssemblyExport.Dll).ToArray() : assemblies;
}
