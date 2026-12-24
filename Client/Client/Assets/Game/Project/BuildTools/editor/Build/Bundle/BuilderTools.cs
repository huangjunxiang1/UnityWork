using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;

public sealed class Builder : BuilderArgs
{
    internal override async Task<object> Query() =>
        new BuilderQueryResult { vs = await PublishedVersion(PackageName) };

    internal override async Task<object> Build()
    {
        ReportProgress(null, "查询资源版本");
        var version = await ResourceVersion(PackageName, vs);
        ReportProgress(null, $"构建 {PackageName} 资源包");
        version = BuilderTools.BuildBundle(this, version);
        return new {
            artifact = "bundle", version, package = PackageName.ToString(),
            directory = System.IO.Path.GetFullPath(YooAssetPackageBuilder.GetPublishedDirectory(PackageName, version)),
            destination = AssetPackages.PackageDirectory(PackageName), origin = AssetPackages.TestOrigin
        };
    }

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

}
