using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using YooAsset;

public static class AssetPackages
{
    public static string GetVersion(ResourcePackageName name) =>
        YooAssets.IsInitialized && YooAssets.TryGetPackage(name.ToString(), out var package)
            ? package.GetPackageVersion() : null;

    public static async Task Initialize(EPlayMode mode, string baseUrl, Action<string, float?> reportProgress = null, string fallbackUrl = null)
    {
        YooAssets.Initialize();
        foreach (ResourcePackageName name in Enum.GetValues(typeof(ResourcePackageName)))
        {
            var package = YooAssets.CreatePackage(name.ToString());
            await InitializePackage(package, name, mode, baseUrl, reportProgress, fallbackUrl);
        }
    }

    private static async Task<bool> HasBuiltinVersion(string packageName)
    {
        var path = System.IO.Path.Combine(Application.streamingAssetsPath,
            YooAssetConfiguration.GetYooFolderName() ?? "", packageName,
            YooAssetConfiguration.GetPackageVersionFileName(packageName));
        if (!path.Contains("://")) return System.IO.File.Exists(path);

        // Android StreamingAssets are inside the APK.
        using var request = UnityEngine.Networking.UnityWebRequest.Get(path.Replace('\\', '/'));
        var operation = request.SendWebRequest();
        while (!operation.isDone) await Task.Yield();
        return request.result == UnityEngine.Networking.UnityWebRequest.Result.Success;
    }

    private static async Task InitializePackage(ResourcePackage package, ResourcePackageName name, EPlayMode mode,
        string baseUrl, Action<string, float?> reportProgress, string fallbackUrl)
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
            IRemoteService remoteService = new RemoteServices(GetPackageUrl(baseUrl, name), string.IsNullOrWhiteSpace(fallbackUrl) ? null : GetPackageUrl(fallbackUrl, name));
            var createParameters = new HostPlayModeOptions();
            if (await HasBuiltinVersion(package.PackageName))
            {
                createParameters.BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters();
                createParameters.BuiltinFileSystemParameters.AddParameter(EFileSystemParameter.CopyBuiltinPackageManifest, true);
            }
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
            createParameters.WebNetworkFileSystemParameters = WechatFileSystemCreater.CreateFileSystemParameters(new RemoteServices(GetPackageUrl(baseUrl, name), string.IsNullOrWhiteSpace(fallbackUrl) ? null : GetPackageUrl(fallbackUrl, name)));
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
    public static string GetPackageUrl(string baseUrl, ResourcePackageName name)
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

    class RemoteServices : IRemoteService
    {
        readonly string baseUrl;
        readonly string fallback;
        public RemoteServices(string baseUrl, string fallback) { this.baseUrl = baseUrl; this.fallback = fallback; }
        public IReadOnlyList<string> GetRemoteUrls(string fileName) => string.IsNullOrEmpty(fallback) || fallback == baseUrl
            ? new[] { baseUrl + fileName } : new[] { baseUrl + fileName, fallback + fileName };
    }
}

internal sealed class YooResourceProvider : IResourceProvider
{
    private static ResourcePackage Get(ResourcePackageName name) =>
        YooAssets.IsInitialized && YooAssets.TryGetPackage(name.ToString(), out var package) ? package : null;
    private static ResourcePackage Raw => Get(ResourcePackageName.Raw);
    private static ResourcePackage Res => Get(ResourcePackageName.Res);

    public bool HasRaw(string address) => Raw?.PackageValid == true && Raw.IsLocationValid(address);
    public bool HasAsset(string address) =>
        Res?.PackageValid == true && Res.IsLocationValid(address);

    public byte[] LoadRaw(string address)
    {
        var raw = Raw;
        if (raw == null || !raw.PackageValid || !raw.IsLocationValid(address)) return null;
        using var handle = raw.LoadAssetSync<RawFileObject>(address);
        if (handle.Status != EOperationStatus.Succeeded)
            throw new InvalidOperationException($"Cannot load raw asset {address}: {handle.Error}");
        return handle.GetAssetObject<RawFileObject>().GetBytes();
    }

    public async Task<byte[]> LoadRawAsync(string address)
    {
        var raw = Raw;
        if (raw == null || !raw.PackageValid || !raw.IsLocationValid(address)) return null;
        using var handle = raw.LoadAssetAsync<RawFileObject>(address);
        await handle;
        if (handle.Status != EOperationStatus.Succeeded)
            throw new InvalidOperationException($"Cannot load raw asset {address}: {handle.Error}");
        return handle.GetAssetObject<RawFileObject>().GetBytes();
    }

    ResourcePackage RequireAsset(string address) => HasAsset(address) ? Res :
        throw new InvalidOperationException($"Res asset unavailable: {address}");

    public IResourceLease LoadAsset<T>(string address) where T : UnityEngine.Object
    {
        var handle = RequireAsset(address).LoadAssetSync<T>(address);
        try { return new Lease(handle, address); }
        catch { handle.Dispose(); throw; }
    }

    public async Task<IResourceLease> LoadAssetAsync<T>(string address) where T : UnityEngine.Object
    {
        var handle = RequireAsset(address).LoadAssetAsync<T>(address);
        try
        {
            await handle;
            return new Lease(handle, address);
        }
        catch { handle.Dispose(); throw; }
    }

    public UnityEngine.SceneManagement.Scene LoadScene(string address, UnityEngine.SceneManagement.LoadSceneMode mode)
        => RequireAsset(address).LoadSceneSync(address, mode).SceneObject;

    public async Task<UnityEngine.SceneManagement.Scene> LoadSceneAsync(string address, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        var handle = RequireAsset(address).LoadSceneAsync(address, mode);
        await handle;
        if (handle.Status != EOperationStatus.Succeeded)
            throw new InvalidOperationException($"Cannot load scene {address}: {handle.Error}");
        return handle.SceneObject;
    }

    private sealed class Lease : IResourceLease
    {
        private readonly AssetHandle handle;
        public Lease(AssetHandle handle, string address)
        {
            if (handle.Status != EOperationStatus.Succeeded || !handle.AssetObject)
                throw new InvalidOperationException($"Cannot load {address}: {handle.Error}");
            this.handle = handle;
        }
        public UnityEngine.Object AssetObject => handle.AssetObject;
        public GameObject InstantiateSync() => handle.InstantiateSync();
        public async Task<GameObject> InstantiateAsync()
        {
            var operation = handle.InstantiateAsync();
            await operation;
            return operation.Result;
        }
        public void Dispose() => handle.Dispose();
    }
}
