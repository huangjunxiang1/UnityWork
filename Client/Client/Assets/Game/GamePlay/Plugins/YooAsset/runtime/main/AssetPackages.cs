using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using YooAsset;

public enum ResourcePackageName { Raw = 0, Res = 1 }

public static class AssetPackages
{
    public static ResourcePackage Get(ResourcePackageName name) =>
        YooAssets.IsInitialized && YooAssets.TryGetPackage(name.ToString(), out var package) ? package : null;
    public static ResourcePackage Raw => Get(ResourcePackageName.Raw);
    public static ResourcePackage Res => Get(ResourcePackageName.Res);

    public static async Task Initialize(EPlayMode mode, string baseUrl, Action<string, float?> reportProgress = null)
    {
        YooAssets.Initialize();
        foreach (ResourcePackageName name in Enum.GetValues(typeof(ResourcePackageName)))
        {
            var package = YooAssets.CreatePackage(name.ToString());
            await InitializePackage(package, name, mode, baseUrl, reportProgress);
        }
    }

    private static async Task InitializePackage(ResourcePackage package, ResourcePackageName name, EPlayMode mode,
        string baseUrl, Action<string, float?> reportProgress)
    {
        InitializePackageOperation initializationOperation = null;
        // 编辑器下的模拟模式
        if (mode == EPlayMode.EditorSimulateMode)
        {
            var buildResult = EditorSimulateBuildInvoker.Build(package.PackageName, name == ResourcePackageName.Raw ? (int)EBundleType.VirtualRawBundle : (int)EBundleType.VirtualAssetBundle);
            var packageRoot = buildResult.PackageRootDirectory;
            var createParameters = new EditorSimulateModeOptions();
            createParameters.EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(packageRoot);
            createParameters.EditorFileSystemParameters.AddParameter(EFileSystemParameter.VirtualWebglMode, false);
            createParameters.EditorFileSystemParameters.AddParameter(EFileSystemParameter.VirtualDownloadMode, false);
            createParameters.EditorFileSystemParameters.AddParameter(EFileSystemParameter.VirtualDownloadSpeed, 1024 * 1000);
            createParameters.EditorFileSystemParameters.AddParameter(EFileSystemParameter.AsyncSimulateMinFrame, 5);
            createParameters.EditorFileSystemParameters.AddParameter(EFileSystemParameter.AsyncSimulateMaxFrame, 10);
            initializationOperation = package.InitializePackageAsync(createParameters);
        }

        // 单机运行模式
        if (mode == EPlayMode.OfflinePlayMode)
        {
            var createParameters = new OfflinePlayModeOptions();
            createParameters.BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters();
            initializationOperation = package.InitializePackageAsync(createParameters);
        }

        // 联机运行模式
        if (mode == EPlayMode.HostPlayMode)
        {
            IRemoteService remoteService = new RemoteServices(GetPackageUrl(baseUrl, name));
            var createParameters = new HostPlayModeOptions();
            createParameters.BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters();
            createParameters.BuiltinFileSystemParameters.AddParameter(EFileSystemParameter.CopyBuiltinPackageManifest, true);
            createParameters.CacheFileSystemParameters = FileSystemParameters.CreateDefaultSandboxFileSystemParameters(remoteService);
            createParameters.CacheFileSystemParameters.AddParameter(EFileSystemParameter.DownloadMaxConcurrency, 5);
            createParameters.CacheFileSystemParameters.AddParameter(EFileSystemParameter.DownloadMaxRequestPerFrame, 1);
            createParameters.CacheFileSystemParameters.AddParameter(EFileSystemParameter.DownloadWatchdogTimeout, 10);
            initializationOperation = package.InitializePackageAsync(createParameters);
        }

        // WebGL运行模式
        if (mode == EPlayMode.WebPlayMode)
        {
            var createParameters = new WebPlayModeOptions();
#if UNITY_WEBGL && (WEIXINMINIGAME || UNITY_WECHATMINIGAME) && !UNITY_EDITOR
            createParameters.WebNetworkFileSystemParameters = WechatFileSystemCreater.CreateFileSystemParameters(new RemoteServices(GetPackageUrl(baseUrl, name)));
#else
            createParameters.WebServerFileSystemParameters = FileSystemParameters.CreateDefaultWebServerFileSystemParameters();
#endif
            initializationOperation = package.InitializePackageAsync(createParameters);
        }

        reportProgress?.Invoke($"init {package.PackageName}", null);
        if (initializationOperation == null)
            throw new NotSupportedException($"Unsupported resource package play mode: {mode}");
        await initializationOperation;
        if (initializationOperation.Status != EOperationStatus.Succeeded)
            throw new InvalidOperationException(initializationOperation.Error);

        var version = package.RequestPackageVersionAsync();
        reportProgress?.Invoke($"request {package.PackageName} version", null);
        await version;
        if (version.Status != EOperationStatus.Succeeded)
            throw new InvalidOperationException(version.Error);

        {
            reportProgress?.Invoke($"update {package.PackageName} manifest vs={version.PackageVersion}", null);
            var options = new LoadPackageManifestOptions(version.PackageVersion, 60);
            var manifest = package.LoadPackageManifestAsync(options);
            await manifest;
            if (manifest.Status != EOperationStatus.Succeeded)
                throw new InvalidOperationException(manifest.Error);
        }

        if (mode == EPlayMode.HostPlayMode)
        {
            var options = new ResourceDownloaderOptions(10, 3);
            var downloader = package.CreateResourceDownloader(options);
            reportProgress?.Invoke($"download {package.PackageName} 0/{downloader.TotalDownloadCount} 0/{FormatSize(downloader.TotalDownloadBytes)} vs={version.PackageVersion}", 0);
            downloader.DownloadProgressChanged += t =>
            {
                reportProgress?.Invoke($"download {package.PackageName} {t.CurrentDownloadCount}/{t.TotalDownloadCount} {FormatSize(t.CurrentDownloadBytes)}/{FormatSize(t.TotalDownloadBytes)} vs={version.PackageVersion}", t.Progress);
            };
            downloader.StartDownload();
            await downloader;
            if (downloader.Status != EOperationStatus.Succeeded)
                throw new InvalidOperationException(downloader.Error);
        }

        await package.ClearCacheAsync(new ClearCacheOptions(ClearCacheMethods.ClearUnusedBundleFiles));
        await package.ClearCacheAsync(new ClearCacheOptions(ClearCacheMethods.ClearUnusedManifestFiles));
    }

    private static string FormatSize(long bytes)
    {
        if (bytes > 1024 * 1024 * 1024)
            return $"{bytes / (float)(1024 * 1024 * 1024):0.00#}GB";
        return $"{bytes / (float)(1024 * 1024):0.00#}MB";
    }
    private static string GetPackageUrl(string baseUrl, ResourcePackageName name)
    {
        string root = $"{baseUrl.TrimEnd('/')}/{name}/";
        if (name == ResourcePackageName.Raw) return root;
#if UNITY_EDITOR
        return root + UnityEditor.EditorUserBuildSettings.activeBuildTarget + "/";
#else
        return root + GetPlatformName(Application.platform) + "/";
#endif
    }
    static string GetPlatformName(RuntimePlatform platform)
    {
        if (platform == RuntimePlatform.WindowsEditor
            || platform == RuntimePlatform.WindowsPlayer)
            return "StandaloneWindows64";
        if (platform == RuntimePlatform.OSXPlayer) return "StandaloneOSX";
        if (platform == RuntimePlatform.LinuxPlayer) return "StandaloneLinux64";
        if (platform == RuntimePlatform.IPhonePlayer) return "iOS";
        if (platform == RuntimePlatform.Android)
            return "Android";
        if (platform == RuntimePlatform.WebGLPlayer)
            return "WebGL";
        Debug.LogError($"unknown platform={platform}");
        return "unknown";
    }

    public static byte[] LoadRaw(string location)
    {
        var package = Raw;
        if (package == null || !package.IsLocationValid(location))
            return null;
        using var handle = package.LoadAssetSync<RawFileObject>(location);
        return handle.GetAssetObject<RawFileObject>().GetBytes();
    }
    public static string LoadText(string location)
    {
        var package = Raw;
        if (package == null || !package.IsLocationValid(location))
            return null;
        using var handle = package.LoadAssetSync<RawFileObject>(location);
        return handle.GetAssetObject<RawFileObject>().GetText();
    }

    class RemoteServices : IRemoteService
    {
        readonly string baseUrl;
        public RemoteServices(string baseUrl) => this.baseUrl = baseUrl;
        public IReadOnlyList<string> GetRemoteUrls(string fileName) => new[] { baseUrl + fileName };
    }
}
