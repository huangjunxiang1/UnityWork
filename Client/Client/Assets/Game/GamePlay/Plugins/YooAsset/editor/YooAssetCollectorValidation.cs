using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shit.Editor;
using UnityEditor;
using YooAsset.Editor;

internal static class YooAssetCollectorValidation
{
    internal static void Check()
    {
        var packages = BundleCollectorSettingData.Setting.Packages;
        var configured = new HashSet<ResourcePackageName>();
        foreach (var pack in packages)
        {
            var id = Enum.Parse<ResourcePackageName>(pack.PackageName);
            if (Enum.GetName(typeof(ResourcePackageName), id) != pack.PackageName)
                throw new InvalidDataException($"未定义资源包 {pack.PackageName}。");
            if (!configured.Add(id)) throw new InvalidDataException($"重复的 YooAsset 包：{id}");
            if (id == ResourcePackageName.Res &&
                !pack.Groups.Any(group => group.GroupName == GameModuleCatalog.SharedResourceGroup && group.Collectors.Count > 0))
                throw new InvalidDataException($"{id}/{GameModuleCatalog.SharedResourceGroup} 需要配置共享资源的类型目录。");
            bool hasModuleCollector = false;
            foreach (var group in pack.Groups)
                foreach (var collector in group.Collectors)
                {
                    if (group.GroupName == GameModuleCatalog.ResourceGroup)
                    {
                        string root = collector.CollectPath;
                        if (root != GameModuleCatalog.Root || hasModuleCollector ||
                            collector.CollectorGUID != AssetDatabase.AssetPathToGUID(root) ||
                            collector.FilterRuleName != nameof(UnityWorkModuleFilter) ||
                            collector.AddressRuleName != nameof(UnityWorkModuleAddress) ||
                            !Enum.TryParse<ResourcePackageName>(collector.UserData, out var collectorPackage) ||
                            collectorPackage != id || collector.UserData != collectorPackage.ToString())
                            throw new InvalidDataException($"{id}/{GameModuleCatalog.ResourceGroup} 的收集器设置无效：{root}");
                        hasModuleCollector = true;
                    }
                    else
                    {
                        string path = collector.CollectPath;
                        if (id == ResourcePackageName.Res && group.GroupName != GameModuleCatalog.SharedResourceGroup)
                            throw new InvalidDataException($"{id}/{group.GroupName} 的共享资源应归入 {GameModuleCatalog.SharedResourceGroup} 组。");
                        if (!path.StartsWith(GameModuleCatalog.SharedResourceRoot + "/", StringComparison.Ordinal) ||
                            !AssetDatabase.IsValidFolder(path) || collector.CollectorGUID != AssetDatabase.AssetPathToGUID(path))
                            throw new InvalidDataException($"{id}/{group.GroupName} 的共享资源收集目录无效：{path}");
                    }
                }
            if ((id == ResourcePackageName.Raw || id == ResourcePackageName.Res) && !hasModuleCollector)
                throw new InvalidDataException($"{id}/{GameModuleCatalog.ResourceGroup} 需要收集 {GameModuleCatalog.Root}。");
        }
        foreach (ResourcePackageName id in Enum.GetValues(typeof(ResourcePackageName)))
            if (!configured.Contains(id)) throw new InvalidDataException($"YooAsset 中缺少包 {id}。");
    }
}
