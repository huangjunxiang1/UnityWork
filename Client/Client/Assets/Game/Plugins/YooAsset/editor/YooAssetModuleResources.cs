using System;
using System.Collections.Generic;
using System.Linq;
using Shit.Editor;
using YooAsset.Editor;

internal sealed class YooAssetModuleResources : ModuleResourceProvider
{
    protected override Dictionary<string, string> GenerateReferences() => YooAssetLocationGenerator.GenerateResReferences();
    public override void ValidateCollection() => YooAssetCollectorValidation.Check();

    public override IEnumerable<ModuleAsset> DiscoverAssets()
    {
        foreach (var package in BundleCollectorSettingData.Setting.Packages)
        {
            var group = package.Groups.FirstOrDefault(g => g.GroupName == GameModuleCatalog.ResourceGroup);
            if (group == null) continue;
            var command = YooAssetLocationGenerator.CreatePreviewCommand(package);
            foreach (var asset in group.GetAllCollectAssets(command))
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
