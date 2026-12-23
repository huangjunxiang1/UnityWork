using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;

public sealed class Builder : BuilderArgs
{
    [RPCQuery]
    static async Task<BuilderQueryResult> query(Builder args) =>
        new BuilderQueryResult { vs = await args.PublishedVersion(args.PackageName) };

    [RPC(1)]
    static Task GitOrSvnPull(Builder args) => BuildSource.GitOrSvnPull(args);

    [RPC(3)]
    static async Task<string> Build_Bundle(Builder args)
    {
        args.ReportProgress(null, "查询资源版本");
        var version = await args.ResourceVersion(args.PackageName, args.vs);
        args.ReportProgress(null, $"构建 {args.PackageName} 资源包");
        return BuilderTools.BuildBundle(args, version);
    }

    [RPC(4)]
    static IAsyncEnumerable<string> Up_Bundles(Builder args) =>
        BuilderTools.UploadBundlesAsync(args, args.PackageName,
            args.MethodResults.TryGetValue(nameof(Build_Bundle), out var version) ? version : args.vs?.Trim(),
            args.uploadConcurrency);
}

static class BuilderTools
{
    public static string BuildBundle(BuilderArgs args, string version)
    {
        if (args.PackageName == ResourcePackageName.Raw)
        {
            args.ReportProgress(null, "编译并导出 Game.HotFix.dll");
            HotFixAssemblyExport.CopyCode();
        }
        return YooAssetPackageBuilder.Build(args.PackageName, version, PrepareFonts);
    }

    static void PrepareFonts()
    {
        string[] guids = AssetDatabase.FindAssets("t:TMP_FontAsset");
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var asset = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(path);
            if (asset != null && asset.atlasPopulationMode != TMPro.AtlasPopulationMode.Static)
                asset.ClearFontAssetData(true);
        }
        AssetDatabase.Refresh();
    }

    public static async IAsyncEnumerable<string> UploadBundlesAsync(UploadArgs args, ResourcePackageName package,
        string version, int lanes = 4, List<Action> deferredCleanup = null)
    {
        string versionDir = YooAssetPackageBuilder.GetPublishedDirectory(package, version);
        if (lanes < 1 || lanes > 16) throw new ArgumentOutOfRangeException(nameof(lanes), "并发数必须为 1 到 16");
        string relative = package.ToString();
        if (package != ResourcePackageName.Raw)
            relative += "/" + EditorUserBuildSettings.activeBuildTarget;
        string directory = string.IsNullOrEmpty(args.uploadPath) ? relative : args.uploadPath.TrimEnd('/') + "/" + relative;
        var connect = BuildTransfer.ConnectionFactory(args.uploadMethod, args.uploadHost,
            args.username, args.password, args.sshKey,
            directory, lanes);
        await foreach (var message in BundleUpload.Run(versionDir, lanes, connect, args, package.ToString(), deferredCleanup))
            yield return message;
    }
}
