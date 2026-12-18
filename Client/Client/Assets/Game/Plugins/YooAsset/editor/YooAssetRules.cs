using System;
using System.IO;
using System.Linq;
using Shit.Editor;
using UnityEditor;
using YooAsset.Editor;

[DisplayName("UnityWork · 组名、目录名和文件名")]
internal class UnityWorkAddressGroupDirectoryFile : IAddressRule
{
    public string GetAssetAddress(AddressRuleData data)
    {
        var fi = new FileInfo(data.AssetPath);
        return $"{data.GroupName}_{fi.Directory.Name}_{Path.GetFileNameWithoutExtension(data.AssetPath)}";
    }
}

[DisplayName("UnityWork · 共享 UI（图集源图随依赖收集）")]
internal class UnityWorkCollectUIAssets : IAssetFilterRule
{
    public string FindAssetType => EAssetFilterType.All.ToString();

    public bool IsCollectAsset(AssetFilterRuleData data)
    {
        // Items 和 UIAtlas 已经按文件夹收集这些源图。
        return !data.AssetPath.StartsWith(data.CollectPath + "/UUI/icons/", StringComparison.Ordinal);
    }
}

[DisplayName("UnityWork · 共享资源类型和文件名")]
internal class UnityWorkShareAssetsAddress : IAddressRule
{
    public string GetAssetAddress(AddressRuleData data)
    {
        if (string.IsNullOrWhiteSpace(data.UserData))
            throw new InvalidDataException($"共享资源收集器需要填写类型标识：{data.CollectPath}");
        return GameModuleCatalog.SharedAddress(data.UserData, data.AssetPath);
    }
}

[DisplayName("UnityWork · 共享地图")]
internal sealed class UnityWorkSharedMapFilter : IAssetFilterRule
{
    public string FindAssetType => EAssetFilterType.All.ToString();
    public bool IsCollectAsset(AssetFilterRuleData data) => GameModuleCatalog.IsSharedMap(data.AssetPath);
}

[DisplayName("UnityWork · 模块资源地址")]
internal class UnityWorkModuleAddress : IAddressRule
{
    public string GetAssetAddress(AddressRuleData data)
    {
        var module = GameModuleCatalog.FindResourceOwner(data.AssetPath);
        if (module == null)
            throw new InvalidDataException($"模块资源路径无效：{data.AssetPath}");
        return $"{data.GroupName}_{module.Name}_{Path.GetFileNameWithoutExtension(data.AssetPath)}";
    }
}

[DisplayName("UnityWork · 模块清单资源过滤")]
internal class UnityWorkModuleFilter : IAssetFilterRule
{
    public string FindAssetType => EAssetFilterType.All.ToString();

    public bool IsCollectAsset(AssetFilterRuleData data)
    {
        var module = GameModuleCatalog.FindResourceOwner(data.AssetPath, out string packageFolder);
        if (module == null || !module.IncludesFolder(packageFolder, data.AssetPath) ||
            !Array.Exists(module.Extensions(packageFolder), ext => string.Equals(ext, Path.GetExtension(data.AssetPath), StringComparison.OrdinalIgnoreCase))) return false;
        return Enum.TryParse<ResourcePackageName>(packageFolder, true, out var package) &&
               package.ToString() == data.UserData && data.CollectPath == package.In(module.DirectoryPath);
    }
}

// YooAsset calls the group rule before both config validation and asset discovery.
// Rebuild only the managed group, leaving shared collectors untouched.
[DisplayName("UnityWork · 动态模块目录")]
internal sealed class UnityWorkModuleGroup : IGroupActiveRule
{
    public bool IsActiveGroup(GroupActiveRuleData data)
    {
        if (data.GroupName != GameModuleCatalog.ResourceGroup) return false;
        Refresh();
        return true;
    }

    internal static void Refresh()
    {
        var modules = GameModuleCatalog.Discover();
        foreach (var pack in BundleCollectorSettingData.Setting.Packages)
        {
            if (!Enum.TryParse<ResourcePackageName>(pack.PackageName, out var id)) continue;
            foreach (var group in pack.Groups.Where(g => g.GroupName == GameModuleCatalog.ResourceGroup &&
                                                         g.ActiveRuleName == nameof(UnityWorkModuleGroup)))
            {
                var paths = modules.Where(m => !m.IsGroup && m.Extensions(id.FolderName()).Length > 0)
                    .Select(m => id.In(m.DirectoryPath)).Where(AssetDatabase.IsValidFolder);
                group.Collectors = paths.Select(path => new BundleCollector
                {
                    CollectPath = path,
                    CollectorGUID = AssetDatabase.AssetPathToGUID(path),
                    AddressRuleName = nameof(UnityWorkModuleAddress),
                    FilterRuleName = nameof(UnityWorkModuleFilter),
                    PackRuleName = id == ResourcePackageName.Raw ? nameof(PackRawFile) : nameof(PackDirectory),
                    UserData = id.ToString()
                }).ToList();
            }
        }
    }
}
