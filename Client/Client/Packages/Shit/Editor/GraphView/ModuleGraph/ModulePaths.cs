using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Shit.Editor
{
    // Use Unity's registered packages, never arbitrary versions left in Library/PackageCache.
    internal static class ModulePaths
    {
        private static Dictionary<string, PackageInfo> packages;
        private static Dictionary<string, PackageInfo> Packages => packages ??=
            PackageInfo.GetAllRegisteredPackages()
                .Where(p => !string.IsNullOrEmpty(p.resolvedPath) && !string.IsNullOrEmpty(p.assetPath))
                .ToDictionary(p => p.assetPath, StringComparer.Ordinal);

        static ModulePaths()
        {
            Events.registeredPackages += _ =>
            {
                packages = null;
                suffixCache.Clear();
                GameModuleCatalog.Invalidate();
            };
        }

        static readonly Dictionary<string, (string[] selection, string[] extensions)> suffixCache =
            new(StringComparer.OrdinalIgnoreCase);

        internal static string[] ResourceExtensions(GameModuleManifest module, string bucket)
        {
            string root = module.DirectoryPath + "/" + ModuleFolders.Assets + "/" + bucket;
            var selection = module.SelectedFolders(bucket);
            if (suffixCache.TryGetValue(root, out var cached) && cached.selection.SequenceEqual(selection))
                return cached.extensions;

            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string directory = Physical(root);
            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext.Length <= 1 || ext == ".meta" || extensions.Contains(ext)) continue;
                    string path = Virtual(file);
                    if (module.IncludesFolder(bucket, path) &&
                        GameModuleCatalog.FindResourceOwner(path)?.ModulePath == module.ModulePath)
                        extensions.Add(ext);
                }
            }
            var result = extensions.ToArray();
            suffixCache[root] = (selection.ToArray(), result);
            return result;
        }

        internal static void InvalidateExtensions(IEnumerable<string> changes)
        {
            if (suffixCache.Count == 0) return;
            var roots = suffixCache.Keys.ToArray();
            foreach (string path in changes)
            {
                if (path.EndsWith("/module.json", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith("/package.json", StringComparison.OrdinalIgnoreCase))
                {
                    suffixCache.Clear();
                    return;
                }
                foreach (var root in roots)
                    if (Within(path, root) || Within(root, path)) suffixCache.Remove(root);
                if (suffixCache.Count == 0) return;
            }

            static bool Within(string path, string root) =>
                path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                (path.Length == root.Length || path[root.Length] == '/');
        }

        internal static bool IsProject(string path) =>
            path == "Assets" || path.StartsWith("Assets/", StringComparison.Ordinal);

        private static PackageInfo Package(string path)
        {
            if (!path.StartsWith("Packages/", StringComparison.Ordinal)) return null;
            int end = path.IndexOf('/', "Packages/".Length);
            Packages.TryGetValue(end < 0 ? path : path.Substring(0, end), out var p);
            return p;
        }

        internal static bool Writable(string path)
        {
            if (IsProject(path)) return true;
            var package = Package(path);
            return package != null && (package.source == PackageSource.Embedded || package.source == PackageSource.Local)
                && !InCache(package.resolvedPath);
        }

        private static bool InCache(string path) => Path.GetFullPath(path).Replace('\\', '/')
            .StartsWith(Path.GetFullPath("Library/PackageCache").Replace('\\', '/') + "/", StringComparison.OrdinalIgnoreCase);

        internal static string Physical(string path)
        {
            if (IsProject(path)) return path;
            if (path.StartsWith(ModuleInstall.Root, StringComparison.Ordinal) && Package(path) == null &&
                !path.Replace('\\','/').Split('/').Contains("..")) return path;
            var package = Package(path) ?? throw new DirectoryNotFoundException($"未注册的 Unity 包路径：{path}");
            return Path.Combine(package.resolvedPath, path.Substring(package.assetPath.Length).TrimStart('/'));
        }

        internal static string Virtual(string source)
        {
            string path = source.Replace('\\', '/');
            if (IsProject(path) || Package(path) != null) return path;
            string full = Path.GetFullPath(path).Replace('\\', '/');
            string relative = Path.GetRelativePath(".", full).Replace('\\', '/');
            if (IsProject(relative) || Package(relative) != null) return relative;
            foreach (var package in Packages.Values.OrderByDescending(p => p.resolvedPath.Length))
            {
                string root = package.resolvedPath.Replace('\\', '/').TrimEnd('/');
                if (full.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                    return package.assetPath + full.Substring(root.Length);
            }
            // Compiler path mapping may replace the physical project prefix.
            foreach (string marker in new[] { "/Packages/", "/Assets/" })
            {
                int index = path.IndexOf(marker, StringComparison.Ordinal);
                if (index < 0) continue;
                string candidate = path.Substring(index + 1);
                if ((IsProject(candidate) || Package(candidate) != null) && File.Exists(Physical(candidate)))
                    return candidate;
            }
            throw new InvalidDataException($"无法定位 Unity 文件：{source}");
        }

        internal static bool ManagedPackageRegistered => Package(ModuleInstall.Root) != null;

        // Modules.config and the downloads can exist before Unity registers the embedded package.
        internal static IEnumerable<string> InstalledManifests()
        {
            string root = Physical(ModuleInstall.Root);
            if (!Directory.Exists(root)) yield break;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden,
                IgnoreInaccessible = false
            };
            foreach (var file in Directory.EnumerateFiles(root, "module.json", options))
                yield return ModuleInstall.Root + Path.GetRelativePath(root, file).Replace('\\','/');
        }

        internal static IEnumerable<string> Manifests()
        {
            foreach (var path in InstalledManifests()) yield return path;
            foreach (var path in AssetDatabase.GetAllAssetPaths())
                if (path.EndsWith("/module.json", StringComparison.Ordinal) &&
                    !path.StartsWith(ModuleInstall.Root, StringComparison.Ordinal) &&
                    (IsProject(path) || Package(path) != null) && File.Exists(Physical(path)))
                    yield return path;
        }
    }

    internal sealed class ModuleManifestChanges : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] previous)
        {
            var changes = imported.Concat(deleted).Concat(moved).Concat(previous);
            ModulePaths.InvalidateExtensions(changes);
            if (changes.Any(path =>
                path.EndsWith("/module.json", StringComparison.Ordinal) ||
                path.EndsWith("/package.json", StringComparison.Ordinal) || !Path.HasExtension(path)))
                GameModuleCatalog.Invalidate();
        }
    }
}
