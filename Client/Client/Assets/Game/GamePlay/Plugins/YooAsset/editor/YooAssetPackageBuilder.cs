using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using YooAsset;
using YooAsset.Editor;

internal static class YooAssetPackageBuilder
{
    internal static string LatestPublishedVersion(ResourcePackageName package) =>
        PublishedVersions(package).FirstOrDefault();

    internal static string GetPublishedDirectory(ResourcePackageName package, string requestedVersion)
    {
        string version = string.IsNullOrEmpty(requestedVersion)
            ? PublishedVersions(package).FirstOrDefault() ?? throw new InvalidOperationException($"未找到 {package} 的构建版本。")
            : ResolveVersion(requestedVersion, null);
        if (!PublishedVersions(package).Contains(version))
            throw new InvalidOperationException($"{package} 的版本 {version} 尚未构建完成。");
        return Path.Combine(GetPackageOutputDirectory(package), version);
    }

    static IEnumerable<string> PublishedVersions(ResourcePackageName packageName)
    {
        string marker = YooAssetConfiguration.GetPackageVersionFileName(packageName.ToString());
        foreach (var dir in BuildVersions(packageName))
        {
            string file = Path.Combine(dir, marker);
            if (!File.Exists(file)) continue;
            string version = File.ReadAllText(file).Trim();
            if (version == Path.GetFileName(dir)) yield return version;
        }
    }

    internal static string Build(ResourcePackageName package, string requestedVersion, Action prepareAssets = null)
    {
        string version = ResolveVersion(requestedVersion, GetNextBuildVersion(package));
        if (package == ResourcePackageName.Raw)
            BuildRaw(package, version);
        else
        {
            prepareAssets?.Invoke();
            BuildRes(package, version);
        }
        return version;
    }

    static void BuildRaw(ResourcePackageName package, string version)
    {
        string PackageName = package.ToString();
        var PipelineName = BundleBuilderSetting.GetPackageBuildPipeline(PackageName);

        var fileNameStyle = BundleBuilderSetting.GetPackageFileNameStyle(PackageName, PipelineName);
        var clearBuildCache = BundleBuilderSetting.GetPackageClearBuildCache(PackageName, PipelineName);
        var useAssetDependencyDB = BundleBuilderSetting.GetPackageUseAssetDependencyDB(PackageName, PipelineName);

        RawFileBuildParameters buildParameters = new RawFileBuildParameters();
        // 不同表可能有相同的字节，使用相对路径区分包，同时保持各构建机的哈希一致。
        buildParameters.IncludePathInHash = true;
        buildParameters.BuildOutputRoot = Path.GetRelativePath(Directory.GetCurrentDirectory(), BundleBuilderHelper.GetDefaultBuildOutputRoot()).Replace('\\', '/');
        buildParameters.BundledFileRoot = BundleBuilderHelper.GetStreamingAssetsRoot();
        buildParameters.BuildPipeline = PipelineName.ToString();
        buildParameters.BuildBundleType = (int)EBundleType.RawBundle;
        buildParameters.BuildTarget = EditorUserBuildSettings.activeBuildTarget;
        buildParameters.PackageName = PackageName;
        buildParameters.PackageVersion = version;
        buildParameters.VerifyBuildingResult = true;
        buildParameters.FileNameStyle = fileNameStyle;
        buildParameters.ClearBuildCacheFiles = clearBuildCache;
        buildParameters.UseAssetDependencyDB = useAssetDependencyDB;
        buildParameters.BundleEncryptor = CreateBundleEncryptorInstance(package);
        buildParameters.ManifestEncryptor = CreateManifestEncryptorInstance(package);
        buildParameters.ManifestDecryptor = CreateManifestDecryptorInstance(package);

        RawFileBuildPipeline pipeline = new RawFileBuildPipeline();
        var buildResult = pipeline.Run(buildParameters, true);
        if (!buildResult.Success)
            throw new Exception($"构建失败 [{buildResult.ErrorInfo}]");

        RemoveBuildReports(package, version);
    }
    static void BuildRes(ResourcePackageName package, string version)
    {
        string PackageName = package.ToString();
        var PipelineName = BundleBuilderSetting.GetPackageBuildPipeline(PackageName);

        var fileNameStyle = BundleBuilderSetting.GetPackageFileNameStyle(PackageName, PipelineName);
        var compressOption = BundleBuilderSetting.GetPackageCompressOption(PackageName, PipelineName);
        var clearBuildCache = BundleBuilderSetting.GetPackageClearBuildCache(PackageName, PipelineName);
        var useAssetDependencyDB = BundleBuilderSetting.GetPackageUseAssetDependencyDB(PackageName, PipelineName);

        ScriptableBuildParameters buildParameters = new ScriptableBuildParameters();
        buildParameters.BuildOutputRoot = BundleBuilderHelper.GetDefaultBuildOutputRoot();
        buildParameters.BundledFileRoot = BundleBuilderHelper.GetStreamingAssetsRoot();
        buildParameters.BuildPipeline = PipelineName.ToString();
        buildParameters.BuildBundleType = (int)EBundleType.AssetBundle;
        buildParameters.BuildTarget = EditorUserBuildSettings.activeBuildTarget;
        buildParameters.PackageName = PackageName;
        buildParameters.PackageVersion = version;
        buildParameters.EnableSharePackRule = true;
        buildParameters.VerifyBuildingResult = true;
        buildParameters.FileNameStyle = fileNameStyle;
        buildParameters.CompressOption = compressOption;
        buildParameters.ClearBuildCacheFiles = clearBuildCache;
        buildParameters.UseAssetDependencyDB = useAssetDependencyDB;
        buildParameters.BundleEncryptor = CreateBundleEncryptorInstance(package);
        buildParameters.ManifestEncryptor = CreateManifestEncryptorInstance(package);
        buildParameters.ManifestDecryptor = CreateManifestDecryptorInstance(package);
        buildParameters.BuiltinShadersBundleName = GetBuiltinShaderBundleName(package);

        ScriptableBuildPipeline pipeline = new ScriptableBuildPipeline();
        var buildResult = pipeline.Run(buildParameters, true);
        if (!buildResult.Success)
            throw new Exception($"构建失败 [{buildResult.ErrorInfo}]");

        RemoveBuildReports(package, version);
    }
    static IBundleEncryptor CreateBundleEncryptorInstance(ResourcePackageName package)
    {
        string PackageName = package.ToString();
        var className = BundleBuilderSetting.GetPackageBundleEncryptorClassName(PackageName, BundleBuilderSetting.GetPackageBuildPipeline(PackageName));
        var classTypes = EditorAssemblyUtility.GetAssignableTypes(typeof(IBundleEncryptor));
        var classType = classTypes.Find(x => x.FullName.Equals(className));
        if (classType != null)
            return (IBundleEncryptor)Activator.CreateInstance(classType);

        UnityEngine.Debug.LogWarning($"Bundle encryptor class type not found: '{className}'.");
        return null;
    }
    static IManifestEncryptor CreateManifestEncryptorInstance(ResourcePackageName package)
    {
        string PackageName = package.ToString();
        var className = BundleBuilderSetting.GetPackageManifestEncryptorClassName(PackageName, BundleBuilderSetting.GetPackageBuildPipeline(PackageName));
        var classTypes = EditorAssemblyUtility.GetAssignableTypes(typeof(IManifestEncryptor));
        var classType = classTypes.Find(x => x.FullName.Equals(className));
        if (classType != null)
            return (IManifestEncryptor)Activator.CreateInstance(classType);

        UnityEngine.Debug.LogWarning($"Manifest encryptor class type not found: '{className}'.");
        return null;
    }
    static IManifestDecryptor CreateManifestDecryptorInstance(ResourcePackageName package)
    {
        string PackageName = package.ToString();
        var className = BundleBuilderSetting.GetPackageManifestDecryptorClassName(PackageName, BundleBuilderSetting.GetPackageBuildPipeline(PackageName));
        var classTypes = EditorAssemblyUtility.GetAssignableTypes(typeof(IManifestDecryptor));
        var classType = classTypes.Find(x => x.FullName.Equals(className));
        if (classType != null)
            return (IManifestDecryptor)Activator.CreateInstance(classType);

        UnityEngine.Debug.LogWarning($"Manifest decryptor class type not found: '{className}'.");
        return null;
    }
    static string GetBuiltinShaderBundleName(ResourcePackageName package)
    {
        string PackageName = package.ToString();
        var uniqueBundleName = BundleCollectorSettingData.Setting.UniqueBundleName;
        var packRuleResult = DefaultBundlePackRule.CreateShadersPackRuleResult();
        return packRuleResult.GetBundleName(PackageName, uniqueBundleName);
    }

    static string ResolveVersion(string requested, string fallback)
    {
        string version = string.IsNullOrEmpty(requested) ? fallback : requested;
        if (!Version.TryParse(version, out _)) throw new ArgumentException($"无效的资源版本: {version}");
        return version;
    }

    static string GetPackageOutputDirectory(ResourcePackageName package)
    {
        if (!Enum.IsDefined(typeof(ResourcePackageName), package)) throw new ArgumentOutOfRangeException(nameof(package));
        return Path.Combine(BundleBuilderHelper.GetDefaultBuildOutputRoot(), EditorUserBuildSettings.activeBuildTarget.ToString(), package.ToString());
    }

    static IEnumerable<string> BuildVersions(ResourcePackageName packageName)
    {
        string root = GetPackageOutputDirectory(packageName);
        if (!Directory.Exists(root)) return Enumerable.Empty<string>();
        return Directory.EnumerateDirectories(root)
            .Where(dir => Version.TryParse(Path.GetFileName(dir), out _))
            .OrderByDescending(dir => new Version(Path.GetFileName(dir)));
    }

    static string GetNextBuildVersion(ResourcePackageName packageName)
    {
        string latest = BuildVersions(packageName).FirstOrDefault();
        if (latest == null) return "1.0.0";
        var version = new Version(Path.GetFileName(latest));
        return $"{version.Major}.{version.Minor}.{version.Build + 1}";
    }

    // ============================================================
    // 构建报告不参与发布，待传资源由目标服务器的实际内容决定。
    static void RemoveBuildReports(ResourcePackageName package, string version)
    {
        string dir = Path.Combine(GetPackageOutputDirectory(package), version);
        foreach (var file in new DirectoryInfo(dir).GetFiles())
        {
            if (file.Extension == ".json" || file.Extension == ".xml" || file.Extension == ".report")
                file.Delete();
        }
    }
}
