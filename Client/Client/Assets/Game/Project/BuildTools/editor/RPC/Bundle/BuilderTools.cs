using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using YooAsset;

public sealed class Builder : BuilderArgs
{
    [RPCQuery]
    static async Task<BuilderQueryResult> query(Builder args) =>
        new BuilderQueryResult { vs = await args.PublishedVersion(args.PackageName) };

    [RPC(1)]
    static Task GitOrSvnPull(Builder args) => BuildSource.GitOrSvnPull();

    [RPC(3)]
    static async Task<string> Build_Bundle(Builder args)
    {
        var version = await args.ResourceVersion(args.PackageName, args.vs);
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
    public static string BuildBundle(BuilderArgs args, string version) =>
        YooAssetPackageBuilder.Build(args.PackageName, version, PrepareFonts);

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
        await foreach (var message in BundleUpload.Run(versionDir, lanes, connect, deferredCleanup))
            yield return message;
        yield return $"版本={Path.GetFileName(versionDir)}";
        var marker = YooAssetConfiguration.GetPackageVersionFileName(package.ToString());
        if (args.TryDownloadLink($"{relative}/{marker}", out var link)) yield return $"版本文件 {link}";
    }
}
