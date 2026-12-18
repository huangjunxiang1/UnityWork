using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEditor;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shit.Editor
{
    // Editor tools share this catalogue. Paths returned to callers are Unity asset paths.
    public static class GameModuleCatalog
    {
        public const string ResourceGroup = "Module";
        public const string AssetsRoot = "Assets";
        public const string GameRoot = AssetsRoot + "/Game";
        public const string SharedResourceGroup = "ShareAssets";
        public const string SharedAssetsRoot = AssetsRoot + "/" + SharedResourceGroup;
        public static string SharedRoot(ResourcePackageName package) => SharedAssetsRoot + "/" + package.FolderName();
        public static string SharedResourceRoot => SharedRoot(ResourcePackageName.Res);
        public const string MapFolder = "Map";
        public static string SharedMapRoot => SharedRoot(ResourcePackageName.Raw) + "/" + MapFolder;
        public static bool IsSharedMap(string path) =>
            path.StartsWith(SharedMapRoot + "/", StringComparison.Ordinal) &&
            path.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("/" + nameof(ModuleFolder.Resources) + "/", StringComparison.OrdinalIgnoreCase) < 0;
        public static string SharedAddress(string type, string path) =>
            $"{type}_{Path.GetFileNameWithoutExtension(path)}";
        private static Dictionary<string, GameModuleManifest> byPath;

        private static string Parent(string path)
        {
            int end = path.LastIndexOf('/');
            return end < 0 ? null : path.Substring(0, end);
        }

        public static IEnumerable<string> ResourceFolders() => Discover().SelectMany(module => module.ResourceFolders);

        internal static string ScriptPath([CallerFilePath] string source = "") => ModulePaths.Virtual(source);

        public static string PhysicalPath(string path) => ModulePaths.Physical(path);
        public static string OutputPath(string path)
        {
            if (!ModulePaths.Writable(path) || path.Split('/').Contains(".."))
                throw new InvalidOperationException($"不允许向只读包生成文件：{path}");
            return PhysicalPath(path);
        }

        public static string GetModuleDirectory(ResourcePackageName package, [CallerFilePath] string source = "") =>
            package.In(GetModuleDirectory(source));

        public static string GetModuleDirectory(ModuleFolder folder, [CallerFilePath] string source = "") =>
            folder.In(GetModuleDirectory(source));

        public static string GetModuleDirectory([CallerFilePath] string source = "")
        {
            string path = ScriptPath(source);
            return FindModule(path)?.DirectoryPath ??
                throw new InvalidDataException($"脚本未归属模块包：{path}");
        }

        public static GameModuleManifest FindProjectModule(string assetPath) =>
            !string.IsNullOrEmpty(assetPath) && ModulePaths.IsProject(assetPath)
                ? FindModule(assetPath) : null;

        public static GameModuleManifest FindModule(string assetPath)
        {
            var modules = GetIndex();
            for (string dir = Parent(assetPath); dir != null; dir = Parent(dir))
                if (modules.TryGetValue(dir, out var module))
                    return module.IsGroup ? null : module;
            return null;
        }

        public static GameModuleManifest FindResourceOwner(string assetPath) => FindResourceOwner(assetPath, out _);

        // Match against the nearest manifest so a nested module cannot leak into its parent.
        public static GameModuleManifest FindResourceOwner(string assetPath, out string packageFolder)
        {
            packageFolder = null;
            if (assetPath.IndexOf("/" + nameof(ModuleFolder.Resources) + "/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                !assetPath.Contains("/" + ModuleFolders.Assets + "/")) return null;
            var module = FindModule(assetPath);
            if (module == null) return null;
            foreach (var folder in ModuleFolders.Packages)
            {
                if (!assetPath.StartsWith(folder.In(module.DirectoryPath) + "/", StringComparison.Ordinal)) continue;
                packageFolder = folder.FolderName();
                return module;
            }
            return null;
        }

        public static GameModuleManifest[] Discover() => GetIndex().Values
            .OrderBy(module => module.ModulePath, StringComparer.Ordinal).ToArray();

        public static IEnumerable<string> ManifestPaths() => GetIndex().Values.Select(m => m.ManifestPath);
        internal static void Invalidate() => byPath = null;

        private static Dictionary<string, GameModuleManifest> GetIndex()
        {
            if (byPath != null) return byPath;
            var modules = new Dictionary<string, GameModuleManifest>(StringComparer.Ordinal);
            var packages = new Dictionary<string, GameModuleManifest>(StringComparer.Ordinal);
            foreach (string path in ModulePaths.Manifests())
            {
                var module = Read(path, out _);
                string folder = Parent(path);
                module.ModulePath = folder;
                modules.Add(folder, module);
                if (module.IsGroup) continue;
                if (packages.TryGetValue(module.Name, out var other))
                    throw new InvalidDataException($"模块包标识 {module.Name} 重复：{other.ManifestPath} 和 {path}");
                packages.Add(module.Name, module);
            }

            foreach (var entry in modules)
            {
                var module = entry.Value;
                for (string ancestor = Parent(entry.Key); ancestor != null; ancestor = Parent(ancestor))
                    if (modules.TryGetValue(ancestor, out var parent) && parent.IsGroup)
                    {
                        module.GroupPath = parent.ModulePath;
                        break;
                    }
                foreach (string dependency in module.Dependencies)
                {
                    if (dependency == module.Name || !packages.ContainsKey(dependency))
                        throw new InvalidDataException($"{module.ManifestPath} 引用了无效的模块依赖：{dependency}");
                }
            }
            byPath = modules;

            return modules;
        }

        private static GameModuleManifest Read(string path, out JObject json) => Parse(path, File.ReadAllText(PhysicalPath(path)), out json);

        internal static GameModuleManifest Parse(string path, string content, out JObject json)
        {
            try
            {
                json = JObject.Parse(content, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                });
                if (json["name"] is JToken name && name.Type != JTokenType.String && name.Type != JTokenType.Null)
                    throw new InvalidDataException($"{path} 的 name 必须是字符串。");
                Upgrade(json, path);
                var serializer = JsonSerializer.Create(new JsonSerializerSettings
                {
                    MissingMemberHandling = MissingMemberHandling.Error
                });
                var module = json.ToObject<GameModuleManifest>(serializer);
                module.Validate(path);
                return module;
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"{path} 的模块清单格式无效：{e.Message}", e);
            }
        }
        private static void Upgrade(JObject json, string path)
        {
            if ((int?)json["schemaVersion"] != 1)
            {
                if (json["collect"] is JArray shared)
                    json["collect"] = new JObject(ModuleFolders.Packages.Select(folder => new JProperty(folder.FolderName(), shared.DeepClone())));
                return;
            }
            if (json["collect"] is JObject sides)
            {
                var byPackage = new JObject();
                foreach (var side in sides.Properties())
                {
                    if ((side.Name != nameof(ModuleFolder.Main) && side.Name != nameof(ModuleFolder.HotFix)) || side.Value is not JObject packages)
                        throw new InvalidDataException($"{path} 的旧版 collect 目录无效。");
                    foreach (var pack in packages.Properties())
                    {
                        if (string.IsNullOrWhiteSpace(pack.Name) || ModuleResourceProvider.Current?.IsPackageName(pack.Name) == false)
                            throw new InvalidDataException($"{path} 含未知资源包 {pack.Name}。");
                        if (pack.Value is not JArray list) throw new InvalidDataException($"{path} 需要后缀数组。");
                        string key = pack.Name.ToLowerInvariant();
                        var merged = new SortedSet<string>((byPackage[key] as JArray)?.Values<string>() ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                        merged.UnionWith(list.Values<string>());
                        byPackage[key] = new JArray(merged);
                    }
                }
                json["collect"] = byPackage;
            }
            json["schemaVersion"] = 2;
            if (json["collect"] is JArray) Upgrade(json, path);
        }

        internal static void SetExtension(string path, string bucket, string extension, bool selected)
            => SetSelection(path, bucket, extension, selected, false);

        internal static void SetFolder(string path, string bucket, string folder, bool selected)
            => SetSelection(path, bucket, folder, selected, true);

        static void SetSelection(string path, string bucket, string value, bool selected, bool folders)
        {
            string physical = OutputPath(path);
            // Re-read on each edit so changes made outside the window are retained.
            var current = Read(path, out var json);
            if (current.IsGroup) throw new InvalidDataException($"{path} 是模块组，资源由组内的模块包收集。");
            var map = folders ? current.CollectFolders : current.Collect;
            string key = folders ? "collectFolders" : "collect";
            var values = new SortedSet<string>(folders ? current.SelectedFolders(bucket) : current.Extensions(bucket),
                folders ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            if (value == null) values.Clear();
            else if (selected) values.Add(value); else values.Remove(value);
            if (values.Count == 0) map.Remove(bucket); else map[bucket] = values.ToArray();
            current.Validate(path);
            json["schemaVersion"] = 2;
            if (map.Count == 0) json.Remove(key); else json[key] = JObject.FromObject(map);
            string temp = Path.Combine(Path.GetDirectoryName(physical), "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, json.ToString(Formatting.Indented) + "\n", new UTF8Encoding(false));
                File.Replace(temp, physical, null);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            byPath = null;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
    }

    public sealed class GameModuleManifest
    {
        public int SchemaVersion { get; set; }
        public string Type { get; set; } = "module";
        [JsonProperty("name")] public string Name { get; private set; }
        public string Version { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string[] Features { get; set; } = Array.Empty<string>();
        public string[] Dependencies { get; set; } = Array.Empty<string>();
        public Dictionary<string, string[]> Collect { get; set; } = new();
        public Dictionary<string, string[]> CollectFolders { get; set; } = new();

        [JsonIgnore] public string ManifestPath { get; private set; }
        [JsonIgnore] public string DirectoryPath => ManifestPath.Substring(0, ManifestPath.LastIndexOf('/'));
        [JsonIgnore] public bool IsReadOnly => !ModulePaths.Writable(ManifestPath);
        [JsonIgnore] public bool IsGroup => Type == "group";
        [JsonIgnore] public string GroupPath { get; internal set; } = string.Empty;
        [JsonIgnore] public string ModulePath { get; internal set; }
        [JsonIgnore] public IEnumerable<string> CoreFolders => ExistingFolders(ModuleFolder.Core.RelativePath());
        [JsonIgnore] public IEnumerable<string> MainFolders => ExistingFolders(ModuleFolder.Main.RelativePath());
        [JsonIgnore] public IEnumerable<string> HotFixFolders => ExistingFolders(ModuleFolder.HotFix.RelativePath());
        [JsonIgnore] public IEnumerable<string> EditorFolders => ExistingFolders(ModuleFolder.Editor.RelativePath());
        [JsonIgnore] public IEnumerable<string> TestFolders => ExistingFolders(ModuleFolder.Test.RelativePath());
        [JsonIgnore] public IEnumerable<string> ResourceFolders => ModuleFolders.Packages.SelectMany(folder => ExistingFolders(folder.RelativePath()));

        private IEnumerable<string> ExistingFolders(string directory)
        {
            string path = DirectoryPath + "/" + directory;
            if (!IsGroup && Directory.Exists(GameModuleCatalog.PhysicalPath(path))) yield return path;
        }

        [JsonIgnore] public IEnumerable<(string label, string path)> Folders
        {
            get
            {
                foreach (string directory in ModuleFolders.Paths)
                    foreach (string path in ExistingFolders(directory))
                        yield return (directory, path);
            }
        }

        public string[] Extensions(string bucket) => Collect.TryGetValue(bucket, out var values) ? values : Array.Empty<string>();
        public string[] SelectedFolders(string bucket) => CollectFolders.TryGetValue(bucket, out var values) ? values : Array.Empty<string>();

        public bool IncludesFolder(string bucket, string assetPath)
        {
            string root = DirectoryPath + "/" + ModuleFolders.Assets + "/" + bucket + "/";
            if (!assetPath.StartsWith(root, StringComparison.Ordinal)) return false;
            var folders = SelectedFolders(bucket);
            return folders.Length == 0 || folders.Any(folder => assetPath.StartsWith(root + folder + "/", StringComparison.Ordinal));
        }

        internal void Validate(string path)
        {
            ManifestPath = path;
            Name = string.IsNullOrWhiteSpace(Name) ? Path.GetFileName(Path.GetDirectoryName(path)) : Name.Trim();
            if (Type != "module" && Type != "group") throw new InvalidDataException($"{path} 的 type 应为 module 或 group。");
            if (SchemaVersion != 2 || string.IsNullOrWhiteSpace(Name) ||
                string.IsNullOrWhiteSpace(DisplayName) || string.IsNullOrWhiteSpace(Description))
                throw new InvalidDataException($"{path} 需要 schemaVersion 2、displayName 和 description。");
            if (Version != null && !Regex.IsMatch(Version, @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z"))
                throw new InvalidDataException($"{path} 的 version 应为三段数字，例如 1.0.0。");
            if (Collect == null || CollectFolders == null || Features == null || Dependencies == null ||
                Features.Any(string.IsNullOrWhiteSpace) || Dependencies.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException($"{path} 的列表或说明包含空值。");
            if (IsGroup && (Collect.Count > 0 || CollectFolders.Count > 0 || Dependencies.Length > 0))
                throw new InvalidDataException($"{path} 是模块组，collect 和 dependencies 应写在所属模块包清单中。");
            if (Dependencies.Distinct(StringComparer.Ordinal).Count() != Dependencies.Length)
                throw new InvalidDataException($"{path} 有重复的模块依赖。");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in CollectFolders)
            {
                if (!ModuleFolders.Packages.Any(folder => folder.FolderName() == pair.Key) || pair.Value == null ||
                    pair.Value.Distinct(StringComparer.Ordinal).Count() != pair.Value.Length ||
                    pair.Value.Any(dir => string.IsNullOrWhiteSpace(dir) || dir.Contains("\\") || dir.Contains(":") ||
                        dir.Split('/').Any(part => string.IsNullOrWhiteSpace(part) || part == "." || part == ".." ||
                            part.Equals(nameof(ModuleFolder.Resources), StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidDataException($"{path} 的 collectFolders 需要分包填写不重复的相对目录。");
            }
            foreach (var pair in Collect)
            {
                if (!ModuleFolders.Packages.Any(folder => folder.FolderName() == pair.Key) || pair.Value == null)
                    throw new InvalidDataException($"{path} 的 collect 需要 res 或 raw 后缀数组。");
                seen.Clear();
                foreach (string extension in pair.Value)
                    if (extension == null || !Regex.IsMatch(extension, @"\A\.[a-zA-Z0-9_-]+\z") || !seen.Add(extension))
                        throw new InvalidDataException($"{path} 的 collect 含无效或重复的后缀：{extension}");
            }
        }
    }
}
