using System;
using System.Collections.Generic;
using System.Linq;
using Shit.Editor;
using YooAsset.Editor;

internal sealed class YooAssetModuleResources : ModuleResourceProvider
{
    protected override Dictionary<string, string> GenerateReferences() => YooAssetLocationGenerator.GenerateResReferences();
    public override void ValidateCollection() => YooAssetCollectorValidation.Check();

    public override IEnumerable<ModuleAsset> DiscoverAssets(Action<string, string> report = null)
    {
        foreach (var package in BundleCollectorSettingData.Setting.Packages)
        {
            var group = package.Groups.FirstOrDefault(g => g.GroupName == GameModuleCatalog.ResourceGroup);
            if (group == null) continue;
            List<CollectAssetInfo> collected;
            try
            {
                collected = group.GetAllCollectAssets(YooAssetLocationGenerator.CreatePreviewCommand(package));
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
                        var command = YooAssetLocationGenerator.CreatePreviewCommand(package);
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
                var module = GameModuleCatalog.FindResourceOwner(path);
                if (module != null) yield return new ModuleAsset(module.Name, path, package.PackageName, asset.Address);
            }
        }
    }
    public override bool IsIgnoredExtension(string extension) => DefaultAssetIgnoreRule.IsIgnoreFileExtension(extension);

    public override bool IsPackageName(string name) => Enum.IsDefined(typeof(ResourcePackageName), name);
}
