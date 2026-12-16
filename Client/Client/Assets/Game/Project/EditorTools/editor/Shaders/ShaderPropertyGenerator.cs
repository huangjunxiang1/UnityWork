using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Shit.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 从资源目录、示例专属资源和启用的构建场景收集 Shader，并合并其引用的 HLSL/CGINC 声明。
/// - Shader 与 HLSL 统一输出到 ShaderProperties.cs，类名 ShaderProperties
/// 统一规则：
///   - 属性（Property / HLSL 全局变量） 前缀 PT_
///   - 关键字（Keyword）                前缀 KW_
/// 过滤掉带 [HideInInspector] 的属性（Shader Graph 自动生成的内部属性）。
/// </summary>
public static class ShaderPropertyGenerator
{
    private const string OutputPath = "Assets/Game/_Gen/hotfix/ShaderProperties.cs";
    private const string TopClassName = "ShaderProperties";
    private const string MenuPath = "Tools/Shader Property Generator";

    private const string PropPrefix = "PT_";
    private const string KeywordPrefix = "KW_";

    private const string PipelineRoot = "Assets/URP";
    private static readonly Regex IncludeRegex = new Regex(
        @"^[ \t]*#[ \t]*include(?:_with_pragmas)?[ \t]*[""<](?<path>[^"">\r\n]+)["">]",
        RegexOptions.Multiline);
    private static readonly Regex FunctionSourceRegex = new Regex(
        @"""m_FunctionSource""\s*:\s*""(?<guid>[0-9a-fA-F]{32})""");
    private static readonly Regex SourceComments = new Regex(@"/\*[\s\S]*?\*/|//[^\r\n]*");

    // HLSL 全局变量声明匹配
    private static readonly Regex HlslGlobalRegex = new Regex(
        @"^\s*(?:uniform\s+)?(?<type>[A-Za-z_][A-Za-z0-9_]*)(?:\s*<[^>]+>)?\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:\[[^\]]*\])?\s*(?:=[^;]*)?;\s*$",
        RegexOptions.Compiled);

    // #pragma multi_compile / shader_feature 解析
    private static readonly Regex PragmaKeywordRegex = new Regex(
        @"^[ \t]*#[ \t]*pragma[ \t]+(?:multi_compile|shader_feature)(?:_local)?(?:_fragment|_vertex|_hull|_domain|_geometry|_raytracing)?[ \t]+(?<keywords>[^\r\n]+)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    [MenuItem(MenuPath)]
    public static void Generate()
    {
        var sb = CreateHeader(TopClassName);

        var shaders = CollectResourceShaders();
        var usedClasses = new HashSet<string>();
        int classCount = 0;
        int fieldCount = 0;

        foreach (var shader in shaders)
        {
            string shaderPath = AssetDatabase.GetAssetPath(shader);
            // ---- Properties（过滤 HideInInspector） ----
            var properties = new List<(string type, string rawName)>();
            var hiddenNames = new HashSet<string>();
            int propCount = shader.GetPropertyCount();
            for (int i = 0; i < propCount; i++)
            {
                string propName = shader.GetPropertyName(i);
                if (string.IsNullOrEmpty(propName)) continue;
                if ((shader.GetPropertyFlags(i) & ShaderPropertyFlags.HideInInspector) != 0)
                {
                    hiddenNames.Add(propName);
                    continue;
                }
                properties.Add((shader.GetPropertyType(i).ToString(), propName));
            }

            // ---- Keywords（keywordSpace 优先，pragma 兜底） ----
            var keywords = GetShaderLocalKeywords(shader, shaderPath);

            foreach (var include in CollectIncludes(shaderPath))
            {
                string content = File.ReadAllText(GameModuleCatalog.PhysicalPath(include));
                foreach (var property in ParseHlslGlobals(content))
                    if (!hiddenNames.Contains(property.name)) properties.Add(property);
                keywords.AddRange(ParseHlslKeywords(content));
            }
            if (properties.Count == 0 && keywords.Count == 0) continue;

            string className = SanitizeClassName(shader.name);
            if (string.IsNullOrEmpty(className)) continue;
            if (!usedClasses.Add(className))
            {
                string guid = AssetDatabase.AssetPathToGUID(shaderPath);
                className += "_" + guid;
                if (!usedClasses.Add(className))
                    throw new InvalidDataException($"Shader 类名冲突: {shader.name} ({shaderPath})");
            }

            sb.AppendLine($"    /// <summary>Shader: {shader.name} ({shaderPath})</summary>");
            sb.AppendLine($"    public static class {className}");
            sb.AppendLine("    {");

            var fieldNames = new Dictionary<string, string>();

            // ---- Properties：PT_xxx ----
            foreach (var (type, rawName) in properties)
            {
                string fieldName = MakeFieldName(PropPrefix, rawName, fieldNames);
                if (fieldName == null) continue;

                sb.AppendLine($"        /// <summary>{type}  ({rawName})</summary>");
                sb.AppendLine($"        public static readonly int {fieldName} = Shader.PropertyToID(\"{rawName}\");");
                fieldCount++;
            }

            // ---- Keywords：KW_xxx ----
            foreach (var kw in keywords)
            {
                string fieldName = MakeFieldName(KeywordPrefix, kw, fieldNames);
                if (fieldName == null) continue;

                sb.AppendLine($"        /// <summary>Keyword  ({kw})</summary>");
                sb.AppendLine($"        public const string {fieldName} = \"{kw}\";");
                fieldCount++;
            }

            sb.AppendLine("    }");
            sb.AppendLine();

            classCount++;
        }

        sb.AppendLine("}");

        WriteFile(OutputPath, sb.ToString());

        AssetDatabase.Refresh();
        Debug.Log($"[ShaderPropertyGenerator] 生成完成: {classCount} 个类 / {fieldCount} 个字段 -> {OutputPath}");
    }

    // ================================================================
    //                          辅助方法
    // ================================================================

    private static List<Shader> CollectResourceShaders()
    {
        if (!AssetDatabase.IsValidFolder(GameModuleCatalog.SharedResourceRoot))
            throw new DirectoryNotFoundException(GameModuleCatalog.SharedResourceRoot);

        var roots = new List<string>();
        var searchFolders = new List<string> { GameModuleCatalog.SharedResourceRoot };
        if (AssetDatabase.IsValidFolder(PipelineRoot)) searchFolders.Add(PipelineRoot);
        searchFolders.AddRange(GameModuleCatalog.ResourceFolders().Where(folder =>
            string.Equals(Path.GetFileName(folder), ResourcePackageName.Res.FolderName(), System.StringComparison.OrdinalIgnoreCase)));
        foreach (string guid in AssetDatabase.FindAssets("", searchFolders.ToArray()))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(path)) continue;
            if (!path.StartsWith(GameModuleCatalog.SharedResourceRoot + "/", System.StringComparison.Ordinal) &&
                !path.StartsWith(PipelineRoot + "/", System.StringComparison.Ordinal) &&
                (GameModuleCatalog.FindResourceOwner(path, out var packageFolder) == null ||
                 !string.Equals(packageFolder, ResourcePackageName.Res.FolderName(), System.StringComparison.OrdinalIgnoreCase))) continue;
            // 管线配置会间接引用整套内部 Shader，只从玩法资源和场景展开依赖。
            if (path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase))
            {
                var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                if (typeof(RenderPipelineAsset).IsAssignableFrom(type) ||
                    typeof(RenderPipelineGlobalSettings).IsAssignableFrom(type) ||
                    typeof(ScriptableRendererData).IsAssignableFrom(type)) continue;
            }
            roots.Add(path);
        }
        foreach (var scene in EditorBuildSettings.scenes)
            if (scene.enabled && !string.IsNullOrEmpty(scene.path)) roots.Add(scene.path);

        var shaders = new HashSet<Shader>();
        foreach (string path in AssetDatabase.GetDependencies(roots.ToArray(), true))
        {
            var type = AssetDatabase.GetMainAssetTypeAtPath(path);
            if (type == typeof(Shader))
                shaders.Add(AssetDatabase.LoadAssetAtPath<Shader>(path));
            else if (type == typeof(Material))
                shaders.Add(AssetDatabase.LoadAssetAtPath<Material>(path)?.shader);
            else if (type == typeof(GameObject))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab) CollectRendererShaders(prefab, shaders);
            }
            else if (type == typeof(SceneAsset))
                CollectSceneShaders(path, shaders);
            // A serialized asset or imported model can contain materials as sub-assets.
            if (path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase) ||
                (type == typeof(GameObject) && AssetImporter.GetAtPath(path) is ModelImporter))
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (asset is Material material) shaders.Add(material.shader);
        }

        shaders.Remove(null);
        var ordered = new List<Shader>(shaders);
        ordered.Sort((a, b) =>
        {
            int byName = string.CompareOrdinal(a.name, b.name);
            return byName != 0 ? byName : string.CompareOrdinal(AssetDatabase.GetAssetPath(a), AssetDatabase.GetAssetPath(b));
        });
        return ordered;
    }

    private static void CollectRendererShaders(GameObject root, HashSet<Shader> shaders)
    {
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            foreach (var material in renderer.sharedMaterials)
                if (material) shaders.Add(material.shader);
    }

    private static void CollectSceneShaders(string path, HashSet<Shader> shaders)
    {
        var scene = EditorSceneManager.OpenPreviewScene(path);
        try
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                CollectRendererShaders(root, shaders);
                foreach (var component in root.GetComponentsInChildren<Component>(true))
                {
                    if (!component || component is Transform) continue;
#if UGUI
                    if (component is UnityEngine.UI.Graphic graphic && graphic.material)
                        shaders.Add(graphic.material.shader);
#endif
                    // 读取组件自身的引用，避免沿 Shader 继续收集渲染管线的内部依赖。
                    using var serialized = new SerializedObject(component);
                    using var property = serialized.GetIterator();
                    var visited = new HashSet<long>();
                    bool enterChildren = true;
                    while (property.Next(enterChildren))
                    {
                        enterChildren = property.propertyType == SerializedPropertyType.Generic ||
                            (property.propertyType == SerializedPropertyType.ManagedReference && visited.Add(property.managedReferenceId));
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var referenced = property.objectReferenceValue;
                        if (referenced is Material material) shaders.Add(material.shader);
                        else if (referenced is Shader shader) shaders.Add(shader);
                    }
                }
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    private static SortedSet<string> CollectIncludes(string shaderPath)
    {
        var includes = new SortedSet<string>(System.StringComparer.Ordinal);
        var visited = new HashSet<string>();
        void Visit(string path)
        {
            if (string.IsNullOrEmpty(path) || (!path.StartsWith("Assets/", System.StringComparison.Ordinal) && GameModuleCatalog.FindModule(path) == null) || !visited.Add(path))
                return;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".hlsl" || ext == ".cginc")
                includes.Add(path);
            else if (ext != ".shader" && ext != ".shadergraph" && ext != ".shadersubgraph")
                return;

            string source = File.ReadAllText(GameModuleCatalog.PhysicalPath(path));
            if (ext == ".shadergraph" || ext == ".shadersubgraph")
            {
                foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                    if (Path.GetExtension(dependency) == ".shadersubgraph") Visit(dependency);
                foreach (Match match in FunctionSourceRegex.Matches(source))
                    Visit(AssetDatabase.GUIDToAssetPath(match.Groups["guid"].Value));
                return;
            }

            source = SourceComments.Replace(source, " ");
            foreach (Match match in IncludeRegex.Matches(source))
            {
                string include = match.Groups["path"].Value;
                if (include.StartsWith("Packages/") && GameModuleCatalog.FindModule(include) == null) continue;
                if (!include.StartsWith("Assets/") && !include.StartsWith("Packages/")) include = Path.Combine(Path.GetDirectoryName(path), include);
                include = FileUtil.GetProjectRelativePath(Path.GetFullPath(include).Replace('\\', '/'));
                if (!string.IsNullOrEmpty(include) && File.Exists(GameModuleCatalog.PhysicalPath(include))) Visit(include);
            }
        }
        Visit(shaderPath);
        return includes;
    }

    /// <summary>
    /// 生成带前缀的字段名。去掉原始名称开头的下划线，避免 PT__Color。
    /// 例：_Color -> PT_Color；_EMISSION -> KW_EMISSION。
    /// </summary>
    private static string MakeFieldName(string prefix, string rawName, Dictionary<string, string> fieldNames)
    {
        if (string.IsNullOrEmpty(rawName)) return null;

        string trimmed = rawName.TrimStart('_');
        if (string.IsNullOrEmpty(trimmed)) trimmed = rawName;

        string baseName = prefix + trimmed;
        string fieldName = baseName;
        for (int suffix = 2; fieldNames.TryGetValue(fieldName, out var previous); suffix++)
        {
            if (previous == rawName) return null;
            fieldName = baseName + "_" + suffix;
        }
        fieldNames.Add(fieldName, rawName);
        return fieldName;
    }

    private static StringBuilder CreateHeader(string topClassName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//     此文件由 ShaderPropertyGenerator 自动生成，请勿手动修改。");
        sb.AppendLine($"//     重新生成: {MenuPath}");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine();
        sb.AppendLine("using UnityEngine;");
        sb.AppendLine();
        sb.AppendLine($"public static class {topClassName}");
        sb.AppendLine("{");
        return sb;
    }

    private static void WriteFile(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(path) && File.ReadAllText(path) == content)
            return;

        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    /// <summary>获取 Shader 的所有 Local Keyword（keywordSpace 优先，pragma 兜底）。</summary>
    private static List<string> GetShaderLocalKeywords(Shader shader, string shaderPath)
    {
        var result = new HashSet<string>();

        // ---- 优先：keywordSpace API ----
        try
        {
            var space = shader.keywordSpace;
            var kws = space.keywords;
            if (kws != null)
            {
                foreach (var kw in kws)
                {
                    string name = kw.name;
                    if (!string.IsNullOrEmpty(name))
                        result.Add(name);
                }
            }
        }
        catch { /* keywordSpace 不可用时忽略 */ }

        // ---- 回退：解析 #pragma ----
        if (result.Count == 0 && !string.IsNullOrEmpty(shaderPath) &&
            (shaderPath.StartsWith("Assets/") || shaderPath.StartsWith("Packages/")))
        {
            string fullPath = GameModuleCatalog.PhysicalPath(shaderPath);
            if (File.Exists(fullPath))
            {
                string source;
                try { source = File.ReadAllText(fullPath); }
                catch { source = null; }

                if (!string.IsNullOrEmpty(source))
                {
                    result.UnionWith(ParseHlslKeywords(source));
                }
            }
        }

        var list = new List<string>(result);
        list.Sort(System.StringComparer.Ordinal);
        return list;
    }

    /// <summary>从 HLSL 内容中解析 #pragma multi_compile / shader_feature 定义的 keyword。</summary>
    private static List<string> ParseHlslKeywords(string content)
    {
        var result = new HashSet<string>();

        if (string.IsNullOrEmpty(content)) return new List<string>();

        foreach (Match m in PragmaKeywordRegex.Matches(SourceComments.Replace(content, " ")))
        {
            var tokens = m.Groups["keywords"].Value
                .Split(new[] { ' ', '\t', '\r' }, System.StringSplitOptions.RemoveEmptyEntries);

            foreach (var token in tokens)
            {
                if (token.Trim('_').Length == 0 || !Regex.IsMatch(token, @"^[A-Za-z_][A-Za-z0-9_]*$")) continue;
                result.Add(token);
            }
        }

        var list = new List<string>(result);
        list.Sort(System.StringComparer.Ordinal);
        return list;
    }

    /// <summary>提取 HLSL 文件中处于大括号深度 0 的全局 uniform 变量。</summary>
    private static List<(string type, string name)> ParseHlslGlobals(string content)
    {
        var result = new List<(string, string)>();
        int depth = 0;
        bool inBlockComment = false;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine;

            if (inBlockComment)
            {
                int end = line.IndexOf("*/", System.StringComparison.Ordinal);
                if (end < 0) continue;
                line = line.Substring(end + 2);
                inBlockComment = false;
            }
            int blockStart = line.IndexOf("/*", System.StringComparison.Ordinal);
            if (blockStart >= 0)
            {
                int blockEnd = line.IndexOf("*/", blockStart + 2, System.StringComparison.Ordinal);
                if (blockEnd >= 0)
                    line = line.Substring(0, blockStart) + line.Substring(blockEnd + 2);
                else
                {
                    line = line.Substring(0, blockStart);
                    inBlockComment = true;
                }
            }

            int c = line.IndexOf("//", System.StringComparison.Ordinal);
            if (c >= 0) line = line.Substring(0, c);

            var trimmed = line.TrimStart();
            if (trimmed.Length == 0) continue;
            if (trimmed[0] == '#') continue;

            if (depth == 0)
            {
                var m = HlslGlobalRegex.Match(line);
                if (m.Success)
                {
                    string type = m.Groups["type"].Value;
                    string name = m.Groups["name"].Value;

                    if (type != "static" && type != "const" && type != "uniform"
                        && type != "struct" && type != "cbuffer" && type != "typedef"
                        && type != "class" && type != "interface")
                    {
                        result.Add((type, name));
                    }
                }
            }

            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '{') depth++;
                else if (line[i] == '}') depth = System.Math.Max(0, depth - 1);
            }
        }

        return result;
    }

    /// <summary>仅用于「类名」的清理，字段名保留原始命名 + 前缀。</summary>
    private static string SanitizeClassName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;

        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw)
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');

        var result = Regex.Replace(sb.ToString(), "_+", "_").Trim('_');
        if (string.IsNullOrEmpty(result)) return null;
        if (char.IsDigit(result[0])) result = "_" + result;
        return result;
    }
}
