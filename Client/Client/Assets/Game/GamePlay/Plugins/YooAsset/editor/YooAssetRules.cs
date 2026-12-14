using System;
using System.IO;
using Shit.Editor;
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
internal class UnityWorkShareResAddress : IAddressRule
{
    public string GetAssetAddress(AddressRuleData data)
    {
        if (string.IsNullOrWhiteSpace(data.UserData))
            throw new InvalidDataException($"共享资源收集器需要填写类型标识：{data.CollectPath}");
        return $"{data.UserData}_{Path.GetFileNameWithoutExtension(data.AssetPath)}";
    }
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
        if (data.CollectPath != GameModuleCatalog.Root) return false;
        var module = GameModuleCatalog.FindResourceOwner(data.AssetPath, out string packageFolder);
        if (module == null || !Array.Exists(module.Extensions(packageFolder), ext => string.Equals(ext, Path.GetExtension(data.AssetPath), StringComparison.OrdinalIgnoreCase))) return false;
        return Enum.TryParse<ResourcePackageName>(packageFolder, true, out var package) &&
               package.ToString() == data.UserData;
    }
}
