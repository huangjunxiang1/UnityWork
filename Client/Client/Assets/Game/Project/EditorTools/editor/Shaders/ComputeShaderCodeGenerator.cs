using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static class ComputeShaderCodeGenerator
{
    [MenuItem("Tools/生成ComputerShader代码")]
    public static void Generate()
    {
        var references = ModuleResourceProvider.GenerateAddresses();

        StringBuilder code = new(10000);
        code.AppendLine("using UnityEngine;");
        code.AppendLine("using Unity.Mathematics;");
        code.AppendLine();

        var paths = references.Keys.Where(path => AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(ComputeShader))
            .OrderBy(path => path, StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string fileName = Path.GetFileNameWithoutExtension(path);
            var bindings = ComputeShaderBindings.Read(path);
            var kernels = bindings.kernels.Values;
            code.AppendLine($"public partial class ComputeShader_{fileName}");
            code.AppendLine($"{{");
            code.AppendLine($"    public ComputeShader_{fileName}()");
            code.AppendLine($"    {{");
            code.AppendLine($"        this.Shader = Game.Loader.Load<ComputeShader>({references[path]});");

            var allBuffNames = new SortedSet<string>(kernels.SelectMany(k => k.buffers), StringComparer.Ordinal);
            var allTextureNames = new SortedSet<string>(kernels.SelectMany(k => k.textures), StringComparer.Ordinal);
            if (allBuffNames.Overlaps(allTextureNames) || bindings.uniforms.Keys.Any(n => allBuffNames.Contains(n) || allTextureNames.Contains(n)))
                throw new InvalidDataException($"{path}: 同名参数在不同编译结果中具有不同的资源类型。");

            // 构造函数里 FindKernel
            foreach (var key in kernels)
                code.AppendLine($"        {key.name}_kernel = Shader.FindKernel(\"{key.name}\");");
            code.AppendLine($"    }}");
            code.AppendLine();
            code.AppendLine($"    public ComputeShader Shader {{ get; private set; }}");
            code.AppendLine();

            // ============================================================
            // 普通字段
            // ============================================================
            foreach (var field in bindings.uniforms)
                AppendComputeUniform(code, field.Key, field.Value);

            // ============================================================
            // Kernel 索引字段（每个 kernel 一个）
            // ============================================================
            foreach (var key in kernels)
                code.AppendLine($"    public int {key.name}_kernel {{ get; private set; }}");

            // ============================================================
            // Buffer 字段（每个 buffer 唯一一份，setter 自动绑定所有引用的 kernel）
            // ============================================================
            foreach (var item in allBuffNames)
            {
                code.AppendLine();
                code.AppendLine($"    GraphicsBuffer _{item};");
                code.AppendLine($"    public GraphicsBuffer {item}");
                code.AppendLine($"    {{");
                code.AppendLine($"        get => _{item};");
                code.AppendLine($"        set");
                code.AppendLine($"        {{");
                code.AppendLine($"            if (_{item} == value) return;");
                code.AppendLine($"            if (_{item} != null && _{item}.IsValid())");
                code.AppendLine($"                _{item}.Dispose();");
                code.AppendLine($"            _{item} = value;");
                code.AppendLine($"            if (value != null && value.IsValid())");
                code.AppendLine($"            {{");
                foreach (var key in kernels)
                {
                    if (key.buffers.Contains(item))
                        code.AppendLine($"                Shader.SetBuffer({key.name}_kernel, \"{item}\", value);");
                }
                code.AppendLine($"            }}");
                code.AppendLine($"        }}");
                code.AppendLine($"    }}");
                code.AppendLine();
            }

            // ============================================================
            // Texture 字段（每个 texture 唯一一份，setter 自动绑定所有引用的 kernel）
            // ============================================================
            foreach (var item in allTextureNames)
            {
                code.AppendLine();
                code.AppendLine($"    Texture _{item};");
                code.AppendLine($"    public Texture {item}");
                code.AppendLine($"    {{");
                code.AppendLine($"        get => _{item};");
                code.AppendLine($"        set");
                code.AppendLine($"        {{");
                code.AppendLine($"            _{item} = value;");
                code.AppendLine($"            if (value == null) return;");
                foreach (var key in kernels)
                {
                    if (key.textures.Contains(item))
                        code.AppendLine($"            Shader.SetTexture({key.name}_kernel, \"{item}\", value);");
                }
                code.AppendLine($"        }}");
                code.AppendLine($"    }}");
                code.AppendLine();
            }

            // ============================================================
            // 每个 kernel 的 Dispatch 方法
            // ============================================================
            foreach (var key in kernels)
            {
                code.AppendLine($"    public void {key.name}_Dispatch(int2 dispatch_xy) => {key.name}_Dispatch(dispatch_xy.x, dispatch_xy.y);");
                code.AppendLine($"    public void {key.name}_Dispatch(int3 dispatch_xyz) => {key.name}_Dispatch(dispatch_xyz.x, dispatch_xyz.y, dispatch_xyz.z);");
                code.AppendLine($"    public void {key.name}_Dispatch(int dispatch_x = 1, int dispatch_y = 1, int dispatch_z = 1)");
                code.AppendLine("    {");
                code.AppendLine($"        Shader.GetKernelThreadGroupSizes({key.name}_kernel, out uint x, out uint y, out uint z);");
                code.AppendLine("        dispatch_x = (dispatch_x - 1) / (int)x + 1;");
                code.AppendLine("        dispatch_y = (dispatch_y - 1) / (int)y + 1;");
                code.AppendLine("        dispatch_z = (dispatch_z - 1) / (int)z + 1;");
                code.AppendLine($"        {key.name}_DispatchThreadXYZ(dispatch_x, dispatch_y, dispatch_z);");
                code.AppendLine("    }");
                code.AppendLine($"    public void {key.name}_DispatchThreadXYZ(int threadx = 1, int thready = 1, int threadz = 1) => Shader.Dispatch({key.name}_kernel, threadx, thready, threadz);");
                code.AppendLine();
            }

            // ============================================================
            // Dispose
            // ============================================================
            code.AppendLine("    public void Dispose()");
            code.AppendLine("    {");
            foreach (var item in allBuffNames)
            {
                code.AppendLine($"        if (_{item} != null && _{item}.IsValid())");
                code.AppendLine($"            _{item}.Dispose();");
            }
            code.AppendLine("    }");

            code.AppendLine($"}}");
        }

        const string output = "Assets/Game/_Gen/hotfix/ComputerShaderCode.cs";
        string content = code.ToString();
        if (!File.Exists(output) || File.ReadAllText(output) != content) File.WriteAllText(output, content);
        AssetDatabase.Refresh();
    }
    static void AppendComputeUniform(StringBuilder code, string name, string type)
    {
        string scalar = type.TrimEnd('2', '3', '4', 'x');
        string shape = type.Substring(scalar.Length);
        string api;
        var values = new List<string>();
        if (shape.Length == 0)
        {
            api = scalar == "float" ? "Float" : scalar == "bool" ? "Bool" : "Int";
            values.Add(scalar == "uint" ? "unchecked((int)value)" : "value");
        }
        else
        {
            api = scalar == "float" ? "Floats" : "Ints";
            bool matrix = shape.Length == 3;
            int rows = shape[0] - '0';
            int columns = matrix ? shape[2] - '0' : 1;
            for (int col = 0; col < columns; col++)
            {
                for (int row = 0; row < rows; row++)
                {
                    string v = matrix ? $"value[{col}][{row}]" : $"value[{row}]";
                    values.Add(scalar == "uint" ? $"unchecked((int){v})" : scalar == "bool" ? $"{v} ? 1 : 0" : v);
                }
                // HLSL 常量缓冲区的矩阵列从 16 字节边界开始。
                if (col + 1 < columns)
                    for (int pad = rows; pad < 4; pad++) values.Add("0");
            }
        }
        code.AppendLine($"    {type} _{name};");
        code.AppendLine($"    public {type} {name}");
        code.AppendLine("    {");
        code.AppendLine($"        get => _{name};");
        code.AppendLine("        set");
        code.AppendLine("        {");
        code.AppendLine($"            _{name} = value;");
        code.AppendLine($"            Shader.Set{api}(\"{name}\", {string.Join(", ", values)});");
        code.AppendLine("        }");
        code.AppendLine("    }");
        code.AppendLine();
    }
}
