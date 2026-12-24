using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using YooAsset;
using YooAsset.Editor;

internal static class YooAssetPackageBuilder
{
    internal static string GetPublishedDirectory(ResourcePackageName package, string requestedVersion)
    {
        string version = string.IsNullOrEmpty(requestedVersion)
            ? PublishedVersions(package).FirstOrDefault() ?? throw new InvalidOperationException($"未找到 {package} 的构建版本。")
            : ResolveVersion(requestedVersion);
        if (!PublishedVersions(package).Contains(version))
            throw new InvalidOperationException($"{package} 的版本 {version} 尚未构建完成。");
        return Path.Combine(GetPackageOutputDirectory(package), version);
    }

    internal static async Task StagePublished(ResourcePackageName package, string version, string staging,
        Func<string, string, Task> download)
    {
        if (!Version.TryParse(version, out _) || version.Any(c => c != '.' && (c < '0' || c > '9')))
            throw new ArgumentException($"请填写已发布的 {package} 完整版本号：{version}");
        string name = package.ToString();
        string destination = Path.Combine(staging, name);
        Directory.CreateDirectory(destination);
        string hashFile = YooAssetConfiguration.GetPackageHashFileName(name, version);
        string manifestFile = YooAssetConfiguration.GetManifestBinaryFileName(name, version);
        string hashPath = Path.Combine(destination, hashFile);
        string manifestPath = Path.Combine(destination, manifestFile);
        await download(hashFile, hashPath);
        await download(manifestFile, manifestPath);
        if (HashUtility.ComputeFileCrc32(manifestPath) != File.ReadAllText(hashPath).Trim())
            throw new InvalidDataException($"{name} {version} 清单校验失败。");
        File.WriteAllText(Path.Combine(destination, YooAssetConfiguration.GetPackageVersionFileName(name)), version);
        var decryptor = CreateManifestDecryptorInstance(package);
        // YooAsset keeps the manifest reader and builtin catalog writer internal.
        // Use its own format and naming rules, without copying reports or old bundles.
        var assembly = typeof(YooAssetConfiguration).Assembly;
        System.Reflection.MethodInfo Method(string type, string method) =>
            assembly.GetType("YooAsset." + type, true).GetMethod(method,
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)
            ?? throw new MissingMethodException(type, method);
        var manifest = Method("PackageManifestHelper", "DeserializeManifestFromBinary")
            .Invoke(null, new object[] { File.ReadAllBytes(Path.Combine(destination, manifestFile)), decryptor });
        var type = manifest.GetType();
        if ((string)type.GetField("PackageName").GetValue(manifest) != name ||
            (string)type.GetField("PackageVersion").GetValue(manifest) != version)
            throw new InvalidDataException($"资源清单与 {name} {version} 不匹配。");
        foreach (var bundle in (System.Collections.IEnumerable)type.GetField("BundleList").GetValue(manifest))
        {
            var bundleType = bundle.GetType();
            string file = (string)bundleType.GetMethod("GetFileName", Type.EmptyTypes).Invoke(bundle, null);
            if (string.IsNullOrWhiteSpace(file) || file == "." || file == ".." ||
                Path.GetFileName(file) != file || file.Contains('\\') || file.Contains('/') || file.Contains(':'))
                throw new InvalidDataException($"非法资源文件名：{file}");
            var path = Path.Combine(destination, file);
            await download(file, path);
            if (new FileInfo(path).Length != (long)bundleType.GetField("FileSize").GetValue(bundle) ||
                HashUtility.ComputeFileCrc32AsUInt(path) != (uint)bundleType.GetField("FileCrc").GetValue(bundle))
                throw new InvalidDataException($"{name} {version} 文件校验失败：{file}");
        }
        if (!(bool)Method("BuiltinCatalogHelper", "CreateFile").Invoke(null, new object[] { decryptor, name, destination }))
            throw new InvalidDataException($"生成 {name} {version} 内置目录失败。");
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
        string version = ResolveVersion(requestedVersion);
        string output = Path.Combine(GetPackageOutputDirectory(package), version);
        if (Directory.Exists(output))
            throw new IOException($"资源版本已存在，禁止覆盖：{package} {version}");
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

    static string ResolveVersion(string requested)
    {
        string version = requested?.Trim();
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

    // ============================================================
    // 构建报告不参与发布，待传资源由目标服务器的实际内容决定。
    internal static bool IsBuildReport(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".xml", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".report", StringComparison.OrdinalIgnoreCase);
    }

    static void RemoveBuildReports(ResourcePackageName package, string version)
    {
        string dir = Path.Combine(GetPackageOutputDirectory(package), version);
        foreach (var file in new DirectoryInfo(dir).GetFiles())
        {
            if (IsBuildReport(file.Name))
                file.Delete();
        }
    }
}
