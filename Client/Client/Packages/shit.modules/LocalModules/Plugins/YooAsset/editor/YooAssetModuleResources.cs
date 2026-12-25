using System;
using System.Collections.Generic;
using System.Linq;
using Shit.Editor;
using YooAsset.Editor;

internal sealed class YooAssetModuleResources : ModuleResourceProvider
{
    static CollectCommand CreatePreviewCommand(BundleCollectorPackage package)
    {
        var command = new CollectCommand(package.PackageName,
            BundleCollectorSettingData.GetAssetIgnoreRuleInstance(package.IgnoreRuleName))
        {
            EnableAddressable = package.EnableAddressable,
            UniqueBundleName = BundleCollectorSettingData.Setting.UniqueBundleName,
            AutoCollectShaders = package.AutoCollectShaders
        };
        command.SetSimulateBuild(true);
        return command;
    }

    public override void ValidateCollection() => YooAssetCollectorValidation.Check();

    public override IEnumerable<ModuleAsset> DiscoverAssets(Action<string, string> report = null, bool includeShared = false)
    {
        foreach (var package in BundleCollectorSettingData.Setting.Packages)
        foreach (var group in package.Groups)
        {
            bool moduleGroup = group.GroupName == GameModuleCatalog.ResourceGroup;
            if (!moduleGroup && !includeShared) continue;
            List<CollectAssetInfo> collected;
            try
            {
                collected = group.GetAllCollectAssets(CreatePreviewCommand(package));
            }
            catch (Exception groupError) when (report != null)
            {
                // Only retry a failed preview, isolating each module's collector.
                collected = new List<CollectAssetInfo>();
                bool isolated = false;
                foreach (var collector in group.Collectors)
                {
                    try
                    {
                        var command = CreatePreviewCommand(package);
                        collected.AddRange(collector.GetAllCollectAssets(command, group));
                    }
                    catch (Exception error)
                    {
                        isolated = true;
                        report(collector.CollectPath, error.Message);
                    }
                }
                if (!isolated) report(null, groupError.Message);
            }
            foreach (var asset in collected)
            {
                string path = asset.AssetInfo.AssetPath;
                if (string.IsNullOrEmpty(asset.Address)) continue;
                var module = moduleGroup ? GameModuleCatalog.FindResourceOwner(path) : null;
                if (module != null || !moduleGroup)
                    yield return new ModuleAsset(module?.Name, path, package.PackageName, asset.Address);
            }
        }
    }
    public override bool IsIgnoredExtension(string extension) => DefaultAssetIgnoreRule.IsIgnoreFileExtension(extension);

    public override bool IsPackageName(string name) => Enum.IsDefined(typeof(ResourcePackageName), name);
}
