using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public const string Root = "Assets/Game";
        public const string SharedResourceGroup = "ShareRes";
        public const string SharedResourceRoot = Root + "/" + SharedResourceGroup;
        private static readonly string[] ModuleRoots = { Root + "/Core", Root + "/GamePlay" };
        private const string FileName = "module.json";
        private static Dictionary<string, GameModuleManifest> byPath;
        private static uint catalogVersion;

        private static string Parent(string path)
        {
            int end = path.LastIndexOf('/');
            return end < 0 ? null : path.Substring(0, end);
        }

        public static IEnumerable<string> ResourceFolders() => Discover().SelectMany(module => module.ResourceFolders);

        public static GameModuleManifest FindResourceOwner(string assetPath) => FindResourceOwner(assetPath, out _);

        // Match against the nearest manifest so a nested module cannot leak into its parent.
        public static GameModuleManifest FindResourceOwner(string assetPath, out string packageFolder)
        {
            packageFolder = null;
            if (!assetPath.StartsWith(Root + "/", StringComparison.Ordinal) ||
                (!assetPath.Contains("/assets/res/") && !assetPath.Contains("/assets/raw/")) ||
                assetPath.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            var modules = GetIndex();
            for (string dir = Parent(assetPath); dir != null; dir = Parent(dir))
                if (modules.TryGetValue(dir, out var module))
                {
                    if (module.IsGroup) return null;
                    if (assetPath.StartsWith(dir + "/assets/res/", StringComparison.Ordinal)) packageFolder = "res";
                    else if (assetPath.StartsWith(dir + "/assets/raw/", StringComparison.Ordinal)) packageFolder = "raw";
                    else return null;
                    return module;
                }
            return null;
        }

        public static GameModuleManifest[] Discover() => GetIndex(refresh: true).Values
            .OrderBy(module => module.ModulePath, StringComparer.Ordinal).ToArray();

        public static IEnumerable<string> ManifestPaths()
        {
            foreach (string root in ModuleRoots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string file in Directory.EnumerateFiles(root, FileName, SearchOption.AllDirectories))
                    if (Path.GetFileName(file) == FileName) yield return file.Replace('\\', '/');
            }
        }

        private static Dictionary<string, GameModuleManifest> GetIndex(bool refresh = false)
        {
            uint version = AssetDatabase.GlobalArtifactDependencyVersion;
            if (!refresh && byPath != null && catalogVersion == version) return byPath;
            byPath = null;
            var modules = new Dictionary<string, GameModuleManifest>(StringComparer.Ordinal);
            var packages = new Dictionary<string, GameModuleManifest>(StringComparer.Ordinal);
            foreach (string path in ManifestPaths())
            {
                var module = Read(path, out _);
                string folder = Parent(path);
                module.ModulePath = folder.Substring(Root.Length + 1);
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
            catalogVersion = version;
            return modules;
        }

        private static GameModuleManifest Read(string path, out JObject json)
        {
            try
            {
                json = JObject.Parse(File.ReadAllText(path), new JsonLoadSettings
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
                    json["collect"] = new JObject { ["res"] = shared.DeepClone(), ["raw"] = shared.DeepClone() };
                return;
            }
            if (json["collect"] is JObject sides)
            {
                var byPackage = new JObject();
                foreach (var side in sides.Properties())
                {
                    if ((side.Name != "Main" && side.Name != "HotFix") || side.Value is not JObject packages)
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
        {
            // Re-read on each edit so changes made outside the window are retained.
            var current = Read(path, out var json);
            if (current.IsGroup) throw new InvalidDataException($"{path} 是模块组，资源由组内的模块包收集。");
            var suffixes = new SortedSet<string>(current.Extensions(bucket), StringComparer.OrdinalIgnoreCase);
            if (selected) suffixes.Add(extension); else suffixes.Remove(extension);
            if (suffixes.Count == 0) current.Collect.Remove(bucket); else current.Collect[bucket] = suffixes.ToArray();
            current.Validate(path);
            json["schemaVersion"] = 2;
            if (current.Collect.Count == 0) json.Remove("collect"); else json["collect"] = JObject.FromObject(current.Collect);
            string temp = Path.Combine(Path.GetDirectoryName(path), "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, json.ToString(Formatting.Indented) + "\n", new UTF8Encoding(false));
                File.Replace(temp, path, null);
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
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string[] Features { get; set; } = Array.Empty<string>();
        public string[] Dependencies { get; set; } = Array.Empty<string>();
        public Dictionary<string, string[]> Collect { get; set; } = new();

        [JsonIgnore] public string ManifestPath { get; private set; }
        [JsonIgnore] public bool IsGroup => Type == "group";
        [JsonIgnore] public string GroupPath { get; internal set; } = string.Empty;
        [JsonIgnore] public string ModulePath { get; internal set; }
        [JsonIgnore] public IEnumerable<string> MainFolders => ExistingFolders("runtime/main");
        [JsonIgnore] public IEnumerable<string> HotFixFolders => ExistingFolders("runtime/hotfix");
        [JsonIgnore] public IEnumerable<string> EditorFolders => ExistingFolders("editor");
        [JsonIgnore] public IEnumerable<string> TestFolders => ExistingFolders("test");
        [JsonIgnore] public IEnumerable<string> ResourceFolders => ExistingFolders("assets/res").Concat(ExistingFolders("assets/raw"));

        private IEnumerable<string> ExistingFolders(string directory)
        {
            string path = ManifestPath.Substring(0, ManifestPath.LastIndexOf('/') + 1) + directory;
            if (!IsGroup && Directory.Exists(path)) yield return path;
        }

        [JsonIgnore] public IEnumerable<(string label, string path)> Folders
        {
            get
            {
                foreach (string directory in new[] { "runtime/main", "runtime/hotfix", "editor", "test", "assets/res", "assets/raw", "assets/Resources" })
                    foreach (string path in ExistingFolders(directory))
                        yield return (directory, path);
            }
        }

        public string[] Extensions(string bucket) => Collect.TryGetValue(bucket, out var values) ? values : Array.Empty<string>();

        internal void Validate(string path)
        {
            ManifestPath = path;
            Name = string.IsNullOrWhiteSpace(Name) ? Path.GetFileName(Path.GetDirectoryName(path)) : Name.Trim();
            if (Type != "module" && Type != "group") throw new InvalidDataException($"{path} 的 type 应为 module 或 group。");
            if (SchemaVersion != 2 || string.IsNullOrWhiteSpace(Name) ||
                string.IsNullOrWhiteSpace(DisplayName) || string.IsNullOrWhiteSpace(Description))
                throw new InvalidDataException($"{path} 需要 schemaVersion 2、displayName 和 description。");
            if (Collect == null || Features == null || Dependencies == null ||
                Features.Any(string.IsNullOrWhiteSpace) || Dependencies.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException($"{path} 的列表或说明包含空值。");
            if (IsGroup && (Collect.Count > 0 || Dependencies.Length > 0))
                throw new InvalidDataException($"{path} 是模块组，collect 和 dependencies 应写在所属模块包清单中。");
            if (Dependencies.Distinct(StringComparer.Ordinal).Count() != Dependencies.Length)
                throw new InvalidDataException($"{path} 有重复的模块依赖。");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in Collect)
            {
                if ((pair.Key != "res" && pair.Key != "raw") || pair.Value == null)
                    throw new InvalidDataException($"{path} 的 collect 需要 res 或 raw 后缀数组。");
                seen.Clear();
                foreach (string extension in pair.Value)
                    if (extension == null || !Regex.IsMatch(extension, @"\A\.[a-zA-Z0-9_-]+\z") || !seen.Add(extension))
                        throw new InvalidDataException($"{path} 的 collect 含无效或重复的后缀：{extension}");
            }
        }
    }
}
