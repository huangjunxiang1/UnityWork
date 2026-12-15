using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using UnityScene = UnityEngine.SceneManagement.Scene;

public interface IResourceLease : IDisposable
{
    Object AssetObject { get; }
    GameObject InstantiateSync();
    Task<GameObject> InstantiateAsync();
}

public interface IResourceProvider
{
    bool HasAsset(string address);
    bool HasRaw(string address);
    byte[] LoadRaw(string address);
    Task<byte[]> LoadRawAsync(string address);
    IResourceLease LoadAsset<T>(string address) where T : Object;
    Task<IResourceLease> LoadAssetAsync<T>(string address) where T : Object;
    UnityScene LoadScene(string address, LoadSceneMode mode);
    Task<UnityScene> LoadSceneAsync(string address, LoadSceneMode mode);
}

public enum ReleaseMode
{
    Destroy = 1,
    PutToPool = 2,
}

public class SLoader : IDisposable
{
    sealed class UrlRef : MonoBehaviour
    {
        public ReleaseMode mode;
        public string fullPath;
        [NonSerialized] public bool pooled;
        [NonSerialized] public IResourceLease handle;
        [NonSerialized] public SLoader loader;
        bool wasEnabled;

        void OnEnable() => wasEnabled = true;
        void OnDestroy() => ReleaseLease();

        public void DestroyInstance()
        {
            var instance = gameObject;
            instance.SetActive(false);
            if (!instance) return;
            if (!Application.isPlaying)
            {
                Object.DestroyImmediate(instance);
                ReleaseLease();
                return;
            }

            Object.Destroy(instance);
            if (!wasEnabled) ReleaseAfterDestroy();
        }

        // Unity can skip OnDestroy for objects that were never active.
        async void ReleaseAfterDestroy()
        {
            while (this && loader != null && !loader.isDisposed) await Task.Yield();
            ReleaseLease();
        }

        void ReleaseLease()
        {
            var owner = loader;
            var lease = handle;
            loader = null;
            handle = null;
            // Dispose owns all remaining leases once loader shutdown begins.
            if (owner == null || owner.isDisposed || !owner.handles.Remove(lease)) return;
            try { lease.Dispose(); }
            catch (Exception error) { Debug.LogException(error); }
        }
    }

    sealed class Item
    {
        public string url;
        public IResourceLease asset;
        public int count;
    }

    static GameObject poolRoot;
    readonly GameObject loaderRoot;
    readonly IResourceProvider provider;
    readonly HashSet<IResourceLease> handles = new();
    readonly Dictionary<string, Queue<GameObject>> pool = new();
    readonly Dictionary<string, Item> byUrl = new();
    readonly Dictionary<Object, Item> byObject = new();

    public static IResourceProvider DefaultProvider { get; private set; }
    public static void Initialize(IResourceProvider provider) =>
        DefaultProvider = provider ?? throw new ArgumentNullException(nameof(provider));

    public bool isDisposed { get; private set; }

    public SLoader(string name, IResourceProvider package = null)
    {
        provider = package ?? DefaultProvider;
        if (!Application.isPlaying) return;
        if (!poolRoot)
        {
            poolRoot = new GameObject("PoolRoot");
            Object.DontDestroyOnLoad(poolRoot);
            poolRoot.SetActive(false);
        }
        loaderRoot = new GameObject(name);
        loaderRoot.transform.SetParent(poolRoot.transform, false);
    }

    void CheckAlive()
    {
        if (isDisposed) throw new ObjectDisposedException(nameof(SLoader));
    }

    IResourceProvider Provider
    {
        get
        {
            CheckAlive();
            return provider ?? throw new InvalidOperationException("SLoader.Initialize must run before creating resource loaders.");
        }
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        foreach (var handle in handles)
        {
            try { handle.Dispose(); }
            catch (Exception error) { Debug.LogException(error); }
        }
        handles.Clear();
        pool.Clear();
        byUrl.Clear();
        byObject.Clear();
        if (loaderRoot) Object.Destroy(loaderRoot);
    }

    public byte[] LoadRaw(string address) => Provider.LoadRaw(address);
    public async Task<byte[]> LoadRawAsync(string address)
    {
        var bytes = await Provider.LoadRawAsync(address);
        CheckAlive();
        return bytes;
    }
    public bool HasAsset(string address) => Provider.HasAsset(address);
    public bool HasRaw(string address) => Provider.HasRaw(address);

    public UnityScene LoadScene(string url, LoadSceneMode mode = LoadSceneMode.Single) => Provider.LoadScene(url, mode);
    public async Task<UnityScene> LoadSceneAsync(string url, LoadSceneMode mode = LoadSceneMode.Single)
    {
        var scene = await Provider.LoadSceneAsync(url, mode);
        CheckAlive();
        return scene;
    }

    GameObject Rent(string url, ReleaseMode mode)
    {
        CheckAlive();
        if (!pool.TryGetValue(url, out var queue)) return null;
        while (queue.Count > 0)
        {
            var instance = queue.Dequeue();
            if (!instance) continue;
            var info = instance.GetComponent<UrlRef>();
            info.pooled = false;
            info.mode = mode;
            instance.transform.SetParent(null, false);
            return instance;
        }
        return null;
    }

    GameObject Track(string url, ReleaseMode mode, GameObject instance, IResourceLease handle)
    {
        if (!instance) throw new InvalidOperationException($"Cannot instantiate {url}");
        try
        {
            CheckAlive();
            var info = instance.AddComponent<UrlRef>();
            info.fullPath = url;
            info.mode = mode;
            info.handle = handle;
            info.loader = this;
            handles.Add(handle);
            return instance;
        }
        catch
        {
            Object.Destroy(instance);
            throw;
        }
    }

    public GameObject LoadGameObject(string url, ReleaseMode releaseMode = ReleaseMode.PutToPool)
    {
        var cached = Rent(url, releaseMode);
        if (cached) return cached;
        var handle = Provider.LoadAsset<GameObject>(url);
        try { return Track(url, releaseMode, handle.InstantiateSync(), handle); }
        catch { handle.Dispose(); throw; }
    }

    public async Task<GameObject> LoadGameObjectAsync(string url, ReleaseMode releaseMode = ReleaseMode.PutToPool)
    {
        var cached = Rent(url, releaseMode);
        if (cached) return cached;
        var handle = await Provider.LoadAssetAsync<GameObject>(url);
        try
        {
            CheckAlive();
            return Track(url, releaseMode, await handle.InstantiateAsync(), handle);
        }
        catch { handle.Dispose(); throw; }
    }

    static T Require<T>(string url, Object asset) where T : Object
    {
        if (!asset || asset is not T value || asset is GameObject)
            throw new InvalidOperationException($"Invalid resource {url} for {typeof(T).Name}. Use LoadGameObject for prefabs.");
        return value;
    }

    bool TryRetain<T>(string url, out T value) where T : Object
    {
        CheckAlive();
        if (typeof(T) == typeof(GameObject)) throw new InvalidOperationException("Use LoadGameObject for prefabs.");
        value = null;
        if (!byUrl.TryGetValue(url, out var item)) return false;
        value = Require<T>(url, item.asset.AssetObject);
        item.count++;
        return true;
    }

    T Commit<T>(string url, IResourceLease handle) where T : Object
    {
        try
        {
            // Another load may have completed while this request was pending.
            if (TryRetain<T>(url, out var cached)) return cached;
            var asset = Require<T>(url, handle.AssetObject);
            if (byObject.TryGetValue(asset, out var existing))
            {
                existing.count++;
                return asset;
            }
            var item = new Item { url = url, asset = handle, count = 1 };
            byObject.Add(asset, item);
            byUrl.Add(url, item);
            handles.Add(handle);
            handle = null;
            return asset;
        }
        finally { handle?.Dispose(); }
    }

    public T Load<T>(string url) where T : Object =>
        TryRetain<T>(url, out var cached) ? cached : Commit<T>(url, Provider.LoadAsset<T>(url));

    public async Task<T> LoadAsync<T>(string url) where T : Object =>
        TryRetain<T>(url, out var cached) ? cached : Commit<T>(url, await Provider.LoadAssetAsync<T>(url));

    public void Release(Object obj)
    {
        if (!obj || isDisposed) return;
        if (obj is GameObject instance)
        {
            if (!instance.TryGetComponent<UrlRef>(out var root) || root.loader != this)
            {
                Loger.Error($"Cannot release an instance not owned by this loader: {instance.name}");
                return;
            }
            if (root.pooled) return;
            var refs = instance.GetComponentsInChildren<UrlRef>(true);
            for (int i = refs.Length - 1; i >= 0; i--)
            {
                var info = refs[i];
                if (info && info.loader != null) info.loader.Return(info);
            }
            return;
        }
        if (!byObject.TryGetValue(obj, out var item) || --item.count != 0) return;
        byObject.Remove(obj);
        byUrl.Remove(item.url);
        handles.Remove(item.asset);
        item.asset.Dispose();
    }

    internal static void ReleaseOrDestroy(GameObject instance)
    {
        if (!instance) return;
        if (instance.TryGetComponent<UrlRef>(out var info) && info.loader != null && !info.loader.isDisposed)
            info.loader.Release(instance);
        else
        {
            instance.SetActive(false);
            instance.transform.SetParent(null, false);
            if (Application.isPlaying) Object.Destroy(instance);
            else Object.DestroyImmediate(instance);
        }
    }

    void Return(UrlRef info)
    {
        if (info.pooled || isDisposed) return;
        info.pooled = true;
        if (info.mode != ReleaseMode.PutToPool)
        {
            info.DestroyInstance();
            return;
        }

        if (!pool.TryGetValue(info.fullPath, out var queue)) pool.Add(info.fullPath, queue = new());
        info.transform.SetParent(loaderRoot.transform, false);
        queue.Enqueue(info.gameObject);
    }
}
