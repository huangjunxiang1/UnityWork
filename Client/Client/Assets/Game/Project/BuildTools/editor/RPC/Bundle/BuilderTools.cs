using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;


public sealed class Builder : BuilderArgs
{
    [RPCQuery]
    static BuilderQueryResult query(Builder args) => new BuilderQueryResult { vs = YooAssetPackageBuilder.LatestPublishedVersion(args.PackageName) ?? "" };

    [RPC(1)]
    static Task GitOrSvnPull(Builder args) => BuildSource.GitOrSvnPull();

    [RPC(3)]
    static void Build_Bundle(Builder args) => BuilderTools.BuildBundle(args);

    [RPC(4)]
    static IAsyncEnumerable<string> Up_Bundles(Builder args) =>
        BuilderTools.UploadBundlesAsync(args, args.PackageName, args.vs, args.uploadConcurrency);
}

static class BuilderTools
{
    public static void BuildBundle(BuilderArgs args)
    {
        args.vs = YooAssetPackageBuilder.Build(args.PackageName, args.vs, PrepareFonts);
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
        string version, int lanes = 4)
    {
        string versionDir = YooAssetPackageBuilder.GetPublishedDirectory(package, version);
        if (lanes < 1 || lanes > 16) throw new ArgumentOutOfRangeException(nameof(lanes), "并发数必须为 1 到 16");
        string directory = (args.path ?? "").TrimEnd('/');
        directory += "/" + package;
        if (package != ResourcePackageName.Raw)
            directory += "/" + EditorUserBuildSettings.activeBuildTarget;
        if (string.IsNullOrEmpty(args.path)) directory = directory.TrimStart('/');
        var connect = BuildTransfer.ConnectionFactory(args.upmethod, args.url,
            args.user, args.pass, args.sshKey,
            directory, lanes);
        await foreach (var message in BundleUpload.Run(versionDir, lanes, connect))
            yield return message;
        yield return $"版本={Path.GetFileName(versionDir)}";
    }
}
