using Shit.Editor;
using System.Collections.Generic;
using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;
using UnityEditor;
using UnityEngine;

static class LanguageEditor
{
    static string SourcePath => Path.Combine(RepositoryConfig.GetPath(Application.dataPath, "Excel"), "l10n");
    static string PackPath => GameModuleCatalog.PhysicalPath(GameModuleCatalog.GetModuleDirectory(ResourcePackageName.Raw));

    [MenuItem("Tools/热重载语言包")]
    static void Reload()
    {
        if (!Application.isPlaying) return;

        var language = Localization.Current;
        var bytes = File.ReadAllBytes(Path.Combine(PackPath, language + ".bytes"));
        Localization.ApplyLanguagePack(language, bytes);
    }

    [MenuItem("Tools/导出代码直译语言包")]
    static void GenForLanString()
    {
        if (!File.Exists($"{Application.dataPath}/../Library/ScriptAssemblies/Game.HotFix.dll"))
        {
            EditorUtility.DisplayDialog("失败", "没有dll", "OK", "取消");
            return;
        }

        var dll = File.ReadAllBytes($"{Application.dataPath}/../Library/ScriptAssemblies/Game.HotFix.dll");
        var asm = AssemblyDefinition.ReadAssembly(new MemoryStream(dll));

        var types = new List<TypeDefinition>();
        void addTypes(TypeDefinition type)
        {
            types.Add(type);

            //遍历嵌套类型
            var arr = type.NestedTypes;
            for (int i = 0; i < arr.Count; i++)
                addTypes(arr[i]);
        }
        var arr = asm.MainModule.Types;
        for (int i = 0; i < arr.Count; i++)
            addTypes(arr[i]);
        types.RemoveAll(t => t.FullName == nameof(LanguageUtil));

        Dictionary<string, string> ret = new(10000);
        for (int i = 0; i < types.Count; i++)
        {
            var type = types[i];
            var methods = type.Methods;
            for (int j = 0; j < methods.Count; j++)
            {
                var method = methods[j];
                if (!method.HasBody)
                    continue;
                var body = method.Body;
                var instructions = body.Instructions;
                for (int k = 0; k < instructions.Count; k++)
                {
                    var instr = instructions[k];
                    if (instr.OpCode == OpCodes.Call)
                    {
                        var member = instr.Operand as MemberReference;
                        if (member == null)
                        {
                            Debug.LogError("未知 op");
                            continue;
                        }
                        if (member.FullName.Contains($"System.String {nameof(LanguageUtil)}::{nameof(LanguageUtil.ToLanx)}(System.String,System.Object[])"))
                        {
                            var last = instr.Previous;
                            while (last != null && last.OpCode != OpCodes.Newarr)
                                last = last.Previous;
                            if (last == null)
                            {
                                Debug.LogError($"未找到 Newarr {type.Name} {method.Name}");
                                continue;
                            }
                            last = last.Previous?.Previous;
                            if (last != null && last.OpCode == OpCodes.Ldstr)
                                ret.Add((string)last.Operand, $"{(type.DeclaringType ?? type).Name}[{method.Name}]");
                            else
                                Debug.LogError($"未识别OpCode {last?.OpCode} {last?.Operand} {type.Name} {method.Name}");
                        }
                        else if (member.FullName.Contains($"System.String {nameof(LanguageUtil)}::{nameof(LanguageUtil.ToLanx)}(System.String)"))
                        {
                            var last = instr.Previous;
                            if (last != null && last.OpCode == OpCodes.Ldstr)
                                ret.Add((string)last.Operand, $"{(type.DeclaringType ?? type).Name}[{method.Name}]");
                            else
                                Debug.LogError($"未识别OpCode {last?.OpCode} {last?.Operand} {(type.DeclaringType ?? type).Name} {method.Name}");
                        }
                    }
                }
            }
        }

        string csvPath = Path.Combine(SourcePath, "genFromCode.csv");
        LanguageCsv.UpdateCodeLocations(csvPath, ret);

        EditorUtility.DisplayDialog("完成", "完成导出", "OK", "取消");
    }
}
