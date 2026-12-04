using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 从当前构建目标的编译结果读取绑定。Unity 7 的 ComputeShader 编译入口是 Editor 内部 API。
internal sealed class ComputeShaderBindings
{
    internal sealed class Kernel
    {
        public string name;
        public readonly SortedSet<string> buffers = new(StringComparer.Ordinal);
        public readonly SortedSet<string> textures = new(StringComparer.Ordinal);
    }

    internal readonly SortedDictionary<string, Kernel> kernels = new(StringComparer.Ordinal);
    internal readonly SortedDictionary<string, string> uniforms = new(StringComparer.Ordinal);

    private delegate ShaderData.VariantCompileInfo CompileVariant(ComputeShader shader, int kernel,
        string[] keywords, GraphicsDeviceType api, BuildTarget target);

    private static readonly CompileVariant Compile = typeof(ShaderUtil).GetMethod("CompileComputeShaderVariant",
        BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null,
        new[] { typeof(ComputeShader), typeof(int), typeof(string[]), typeof(GraphicsDeviceType), typeof(BuildTarget) }, null)
        ?.CreateDelegate(typeof(CompileVariant)) as CompileVariant;

    internal static ComputeShaderBindings Read(string path)
    {
        if (Compile == null)
            throw new MissingMethodException("当前 Unity 编辑器缺少 ShaderUtil.CompileComputeShaderVariant，无法读取 ComputeShader 绑定。");
        var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
        if (!shader) throw new InvalidDataException($"无法加载 ComputeShader: {path}");

        var result = new ComputeShaderBindings();
        var target = EditorUserBuildSettings.activeBuildTarget;
        var apis = PlayerSettings.GetGraphicsAPIs(target);
        using var serialized = new SerializedObject(shader);
        var platforms = serialized.FindProperty("variants");
        foreach (var platform in Elements(platforms, path))
        {
            var api = (GraphicsDeviceType)platform.FindPropertyRelative("targetRenderer").intValue;
            if (!apis.Contains(api)) continue;
            int index = 0;
            foreach (var entry in Elements(platform.FindPropertyRelative("kernels"), path))
            {
                var name = entry.FindPropertyRelative("name").stringValue;
                if (!result.kernels.TryGetValue(name, out var kernel))
                    result.kernels.Add(name, kernel = new Kernel { name = name });

                var variants = entry.FindPropertyRelative("uniqueVariants");
                if (variants == null || variants.arraySize == 0)
                    throw new InvalidDataException($"{path}: {api}/{name} 缺少导入的变体。");
                foreach (var variant in Elements(variants, path))
                {
                    var keywords = Elements(variant.FindPropertyRelative("keywords"), path).Select(k => k.stringValue).ToArray();
                    var info = Compile(shader, index, keywords, api, target);
                    if (!info.Success)
                        throw new InvalidDataException($"{path}: {api}/{name} [{string.Join(" ", keywords)}] "
                            + string.Join("\n", info.Messages.Select(m => m.message)));
                    result.AddVariant(kernel, info, path);
                }
                index++;
            }
        }
        if (result.kernels.Count == 0)
            throw new InvalidDataException($"{path}: {target} 没有可生成的 kernel。");

        // 优化器会剔除尚未使用的全局参数。保留主文件中显式声明的简单参数，兼容现有包装类。
        result.AddUnconditionalGlobals(File.ReadAllText(path));
        return result;
    }

    private static IEnumerable<SerializedProperty> Elements(SerializedProperty array, string path)
    {
        if (array == null || !array.isArray)
            throw new InvalidDataException($"{path}: 无法识别当前 Unity 版本的 ComputeShader 变体格式。");
        for (int i = 0; i < array.arraySize; i++) yield return array.GetArrayElementAtIndex(i);
    }

    private void AddVariant(Kernel kernel, ShaderData.VariantCompileInfo info, string path)
    {
        foreach (var resource in info.ResourceBindings)
        {
            switch (resource.Kind)
            {
                case ShaderData.ResourceKind.Buffer:
                case ShaderData.ResourceKind.TypedBuffer:
                    kernel.buffers.Add(resource.Name);
                    break;
                case ShaderData.ResourceKind.Texture:
                case ShaderData.ResourceKind.CombinedTextureSampler:
                    kernel.textures.Add(resource.Name);
                    break;
            }
        }

        foreach (var buffer in info.ConstantBuffers)
        foreach (var field in buffer.Fields)
        {
            var scalar = field.DataType switch
            {
                ShaderParamType.Float or ShaderParamType.Half => "float",
                ShaderParamType.Int or ShaderParamType.Short => "int",
                ShaderParamType.UInt => "uint",
                ShaderParamType.Bool => "bool",
                _ => null
            };
            if (scalar == null || field.ArraySize > 0 || field.ConstantType == ShaderConstantType.Struct)
                throw new InvalidDataException($"{path}: {kernel.name}/{field.Name} 的常量类型或数组布局尚未支持。");
            var type = scalar;
            if (field.ConstantType == ShaderConstantType.Matrix) type += $"{field.Rows}x{field.Columns}";
            else if (field.Columns > 1) type += field.Columns;
            if (uniforms.TryGetValue(field.Name, out var previous) && type != previous)
                throw new InvalidDataException($"{path}: {field.Name} 在不同 kernel 或变体中的类型不一致 ({previous}, {type})。");
            uniforms[field.Name] = type;
        }
    }

    private static readonly Regex Declaration = new(
        @"^\s*(?:uniform\s+)?(?<type>(?:float|int|uint|bool)(?:[2-4](?:x[2-4])?)?)\s+(?<name>[A-Za-z_]\w*)\s*;\s*$");

    private void AddUnconditionalGlobals(string source)
    {
        source = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\r\n]*", " ");
        int braces = 0, conditional = 0;
        using var lines = new StringReader(source);
        string line;
        while ((line = lines.ReadLine()) != null)
        {
            if (line.TrimStart().StartsWith("#"))
            {
                if (Regex.IsMatch(line, @"^\s*#\s*if(?:def|ndef)?\b")) conditional++;
                else if (Regex.IsMatch(line, @"^\s*#\s*endif\b")) conditional--;
                continue;
            }
            if (braces == 0 && conditional == 0)
            {
                var match = Declaration.Match(line);
                if (match.Success)
                    uniforms.TryAdd(match.Groups["name"].Value, match.Groups["type"].Value);
            }
            foreach (char c in line)
            {
                if (c == '{') braces++;
                else if (c == '}') braces--;
            }
        }
    }
}
