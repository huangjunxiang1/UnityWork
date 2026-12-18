using System;
using System.IO;
using Shit.Editor;
using UnityEditor;
using UnityScene = UnityEngine.SceneManagement.Scene;

[InitializeOnLoad]
#if UNITY_7000_0_OR_NEWER
internal sealed class PathFindingMap : AssetPostprocessor
#else
internal sealed class PathFindingMap : UnityEditor.Build.IProcessSceneWithReport
#endif
{
    static PathFindingMap()
    {
        PathFindingAStar.ResolveMapFile = (scene, path) => Resolve(scene, path).file;
        PathFindingAStar.ResolveViewMaterial = () =>
            AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(
                GameModuleCatalog.GetModuleDirectory(ResourcePackageName.Res) + "/AStarView_Mat.mat");
    }

    internal static (string file, string address, bool collected) Resolve(string scenePath, string sharedPath)
    {
        if (string.IsNullOrEmpty(scenePath) ||
            !scenePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) return default;

        var module = GameModuleCatalog.FindProjectModule(scenePath);
        string name = Path.GetFileNameWithoutExtension(scenePath);
        string file;
        if (module != null)
            file = $"{ResourcePackageName.Raw.In(module.DirectoryPath)}/{GameModuleCatalog.MapFolder}/{name}.bytes";
        else
        {
            if (string.IsNullOrWhiteSpace(sharedPath)) return default;
            string path = sharedPath.Trim().Replace('\\', '/').TrimEnd('/');
            if (path == GameModuleCatalog.SharedResourceGroup ||
                path.StartsWith(GameModuleCatalog.SharedResourceGroup + "/", StringComparison.Ordinal))
                path = GameModuleCatalog.SharedAssetsRoot + path.Substring(GameModuleCatalog.SharedResourceGroup.Length);
            if (path == GameModuleCatalog.SharedAssetsRoot || path == GameModuleCatalog.SharedRoot(ResourcePackageName.Raw))
                path = GameModuleCatalog.SharedMapRoot;
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return default;
            foreach (string part in path.Split('/'))
                if (part.Length == 0 || part.StartsWith(".", StringComparison.Ordinal) ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return default;
            file = path.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase) ? path : $"{path}/{name}.bytes";
            if (GameModuleCatalog.IsSharedMap(file))
                return (file, GameModuleCatalog.SharedAddress(GameModuleCatalog.MapFolder, file), true);
            module = GameModuleCatalog.FindProjectModule(file);
            if (module == null) return default;
            name = Path.GetFileNameWithoutExtension(file);
        }
        if (GameModuleCatalog.FindResourceOwner(file, out var bucket) != module ||
            bucket != ResourcePackageName.Raw.FolderName()) return default;
        bool collected = Array.Exists(module.Extensions(ResourcePackageName.Raw.FolderName()),
            ext => string.Equals(ext, ".bytes", StringComparison.OrdinalIgnoreCase));
        return (file, $"{GameModuleCatalog.ResourceGroup}_{module.Name}_{name}", collected);
    }

#if UNITY_7000_0_OR_NEWER
    public override uint GetVersion() => 4;
    void OnProcessScene(UnityScene scene, UnityEditor.Build.Content.SceneImportContext sceneContext)
#else
    public int callbackOrder => 0;
    public void OnProcessScene(UnityScene scene, UnityEditor.Build.Reporting.BuildReport report)
#endif
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var grid in root.GetComponentsInChildren<PathFindingAStar>(true))
            {
                var map = Resolve(scene.path, grid.sharedMapPath);
                grid.bakedMapAddress = map.address ?? string.Empty;
#if UNITY_7000_0_OR_NEWER
                if (map.file != null && GameModuleCatalog.FindProjectModule(map.file) is GameModuleManifest owner)
                    context?.DependsOnSourceAsset(owner.ManifestPath);
#endif
            }
    }
}
