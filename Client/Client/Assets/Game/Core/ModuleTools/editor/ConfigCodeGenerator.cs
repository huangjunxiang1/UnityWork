using System;
using System.IO;
using System.Linq;
using System.Text;
using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static class ConfigCodeGenerator
{
    [MenuItem("Tools/生成Config代码", false, int.MaxValue - 100)]
    static void CreateConfigCode() => Generate(!Application.isBatchMode);

    internal static void Generate(bool showDialog)
    {
        var references = YooAssetLocationGenerator.GenerateResReferences();
        var so = new StringBuilder("using UnityEngine;").AppendLine().AppendLine("using System;").AppendLine()
            .AppendLine("public static partial class SettingL").AppendLine("{");
        var input = new StringBuilder().AppendLine();
        foreach (var asset in references.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            string path = asset.Key;
#if ENABLE_INPUT_SYSTEM
            if (path.EndsWith(".inputactions", StringComparison.OrdinalIgnoreCase))
            {
                var actions = AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(path);
                if (actions != null) appendInputSystemCode(actions, input, asset.Value);
                continue;
            }
#endif
            if (path.StartsWith(GameModuleCatalog.SharedResourceRoot + "/Config/SO/", StringComparison.Ordinal) &&
                AssetDatabase.LoadMainAssetAtPath(path) is ScriptableObject config)
            {
                string type = config.GetType().FullName;
                so.AppendLine($"\tstatic {type} _{config.name};");
                so.AppendLine($"\tpublic static {type} {config.name} => _{config.name} ??= ({type})Game.Loader.Load<ScriptableObject>({asset.Value});");
            }
        }
        const string output = "Assets/Game/_Gen/hotfix/Config.cs";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, so.AppendLine("}").Append(input).ToString());
        AssetDatabase.Refresh();
        if (showDialog) EditorUtility.DisplayDialog("成功", "成功", "OK", "取消");
    }

#if ENABLE_INPUT_SYSTEM
    static void appendInputSystemCode(UnityEngine.InputSystem.InputActionAsset input, StringBuilder str, string address)
    {
        str.AppendLine($"public class {input.name}");
        str.AppendLine("{");
        str.AppendLine($"    public {input.name}()");
        str.AppendLine("    {");
        str.AppendLine($"        this.Asset = Game.Loader.Load<UnityEngine.InputSystem.InputActionAsset>({address});");
        str.AppendLine("        this.Asset.Enable();");

        foreach (var item in input.actionMaps)
        {
            var bs = item.id.ToByteArray();
            str.AppendLine($"        this.{item.name} = this.Asset.FindActionMap(new Guid(0x{bs[3]:x2}{bs[2]:x2}{bs[1]:x2}{bs[0]:x2}, 0x{bs[5]:x2}{bs[4]:x2}, 0x{bs[7]:x2}{bs[6]:x2}, 0x{bs[8]:x2}, 0x{bs[9]:x2}, 0x{bs[10]:x2}, 0x{bs[11]:x2}, 0x{bs[12]:x2}, 0x{bs[13]:x2}, 0x{bs[14]:x2}, 0x{bs[15]:x2}));");
            foreach (var act in item.actions)
            {
                bs = act.id.ToByteArray();
                str.AppendLine($"        this.{item.name}{act.name} = this.{item.name}.FindAction(new Guid(0x{bs[3]:x2}{bs[2]:x2}{bs[1]:x2}{bs[0]:x2}, 0x{bs[5]:x2}{bs[4]:x2}, 0x{bs[7]:x2}{bs[6]:x2}, 0x{bs[8]:x2}, 0x{bs[9]:x2}, 0x{bs[10]:x2}, 0x{bs[11]:x2}, 0x{bs[12]:x2}, 0x{bs[13]:x2}, 0x{bs[14]:x2}, 0x{bs[15]:x2}));");
            }
        }

        str.AppendLine(@"    }

    public UnityEngine.InputSystem.InputActionAsset Asset { get; }
");

        foreach (var item in input.actionMaps)
        {
            str.AppendLine($"    public UnityEngine.InputSystem.InputActionMap {item.name} {{ get; }}");
            foreach (var act in item.actions)
            {
                str.AppendLine($"    public UnityEngine.InputSystem.InputAction {item.name}{act.name} {{ get; }}");
            }
        }

        str.AppendLine();
        str.AppendLine("    public void Dispose()");
        str.AppendLine("    {");
        str.AppendLine("        Game.Loader.Release(Asset);");
        foreach (var item in input.actionMaps)
        {
            str.AppendLine($"        this.{item.name}.Dispose();");
        }
        str.AppendLine("    }");
        str.AppendLine(@"}");
    }
#endif
}
