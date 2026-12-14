#if FairyGUI
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FairyGUI;
using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static partial class UIBindingGenerator
{
    internal static void GenerateFGUI(string modulePath, string packagePath, string prefabFolder, bool showDialog)
    {
        var addresses = YooAssetLocationGenerator.GenerateResReferences();

        UIObjectFactory.Clear();
        UIPackage.RemoveAllPackages();
        FontManager.Clear();
        FairyGUI.UIConfig.defaultFont = "Impact";
        var pkg = UIPackage.AddPackage(packagePath);

        var scriptNames = FindGameScriptNames();

        StringBuilder code = new StringBuilder(100000);
        code.AppendLine("using FairyGUI;");
        code.AppendLine("using FairyGUI.Utils;");

        code.AppendLine("class FUIBinder");
        code.AppendLine("{");
        code.AppendLine("    public static void Binding()");
        code.AppendLine("    {");
        foreach (var item in pkg.GetItems())
        {
            if (item.exported)
            {
                if (item.name.StartsWith("FUI"))
                    continue;
                code.AppendLine($"        UIObjectFactory.SetPackageItemExtension(G_{item.name}.URL, typeof(G_{item.name}));");
            }
        }
        code.AppendLine("    }");
        code.AppendLine("}");
        foreach (var item in pkg.GetItems())
        {
            if (item.exported)
            {
                if (item.name.StartsWith("FUI3D"))
                    continue;
                var obj = item.owner.CreateObject(item.name).asCom;
                if (obj == null)
                {
                    Debug.LogError(item.name + "不是FGUI组件类型");
                    continue;
                }
                StringBuilder fieldCode = new();
                StringBuilder bindingCode = new();

                if (item.name.StartsWith("FUI"))
                {
                    appendField("", "ui", obj, fieldCode, bindingCode);
                    code.AppendLine($"partial class {item.name} : FUI");
                    code.AppendLine("{");
                    code.AppendLine($"    public sealed override string url => \"{UIPackage.GetItemURL(item.owner.name, item.name)}\";");
                    code.AppendLine(fieldCode.ToString());

                    code.AppendLine($"    protected sealed override void Binding()");
                    code.AppendLine("    {");
                    code.AppendLine("        GComponent ui = this.ui;");
                    code.Append(bindingCode.ToString());
                    code.AppendLine("    }");
                    code.AppendLine("    public override void Dispose()");
                    code.AppendLine("    {");
                    code.AppendLine("        base.Dispose();");
                    code.AppendLine("    }");
                    code.AppendLine("}");

                    if (scriptNames.Add(item.name))
                    {
                        StringBuilder logic = new(1000);

                        logic.AppendLine("using System.Collections;");
                        logic.AppendLine("using System.Collections.Generic;");
                        logic.AppendLine("using UnityEngine;");
                        logic.AppendLine("using FairyGUI;");
                        logic.AppendLine("using System.Threading.Tasks;");
                        logic.AppendLine("using System;");
                        logic.AppendLine();
                        logic.AppendLine($"partial class {item.name}");
                        logic.AppendLine("{");
                        logic.AppendLine("    protected override void OnEnter()");
                        logic.AppendLine("    {");
                        logic.AppendLine();
                        logic.AppendLine("    }");
                        logic.AppendLine("    protected override void OnExit()");
                        logic.AppendLine("    {");
                        logic.AppendLine();
                        logic.AppendLine("    }");
                        logic.AppendLine("    protected override void OnView()");
                        logic.AppendLine("    {");
                        logic.AppendLine();
                        logic.AppendLine("    }");
                        logic.AppendLine("}");

                        WriteDefaultUILogic(modulePath, item.name, logic);
                    }
                }
                else
                {
                    appendField("", "this", obj, fieldCode, bindingCode);
                    code.AppendLine($"partial class G_{item.name} : {obj.GetType().Name}");
                    code.AppendLine("{");
                    code.AppendLine($"    static G_{item.name} _inst;");
                    code.AppendLine($"    public static G_{item.name} Inst");
                    code.AppendLine($"    {{");
                    code.AppendLine($"        get");
                    code.AppendLine($"        {{");
                    code.AppendLine($"            if (_inst == null || _inst.isDisposed) ");
                    code.AppendLine($"                _inst = Create();");
                    code.AppendLine($"            return _inst;");
                    code.AppendLine($"        }}");
                    code.AppendLine($"    }}");
                    code.AppendLine($"    public static readonly string URL = \"{UIPackage.GetItemURL(item.owner.name, item.name)}\";");
                    code.AppendLine(fieldCode.ToString());

                    code.AppendLine($"    public override void ConstructFromXML(XML xml)");
                    code.AppendLine("    {");
                    code.Append(bindingCode.ToString());
                    code.AppendLine("        this.OnEnter();");
                    code.AppendLine("    }");
                    code.AppendLine("    partial void OnEnter();");
                    code.AppendLine("    partial void OnExit();");
                    code.AppendLine($"    public static G_{item.name} Create() => (G_{item.name})UIPackage.CreateObjectFromURL(URL);");
                    code.AppendLine("    public override void Dispose()");
                    code.AppendLine("    {");
                    code.AppendLine("        base.Dispose();");
                    code.AppendLine("        this.OnExit();");
                    code.AppendLine("    }");

                    code.AppendLine("}");
                }
                obj.Dispose();
            }
        }

        appendFUI3DCode(code, addresses, pkg, prefabFolder);
        UIPackage.RemoveAllPackages();
        File.WriteAllText(GeneratedBindingPath(modulePath, "FUI.cs"), code.ToString());
        AssetDatabase.Refresh();

        if (showDialog)
            EditorUtility.DisplayDialog("完成", "创建完成", "确定");
    }
    static void appendField(string name, string path, FairyGUI.GComponent obj, StringBuilder field, StringBuilder binding)
    {
        var cs = obj.GetChildren();
        for (int i = 0; i < cs.Length; i++)
        {
            var c = cs[i];
            if (!c.name.StartsWith("_"))
                continue;

            if (c is GComponent)
            {
                if (c.packageItem != null && c.packageItem.exported)
                {
                    field.AppendLine($"    public G_{c.packageItem.name} {name + c.name} {{ get; private set; }}");
                    binding.AppendLine($"        {name + c.name} = (G_{c.packageItem.name}){path}.GetChildAt({i});");
                }
                else
                {
                    field.AppendLine($"    public {c.GetType().Name} {name + c.name} {{ get; private set; }}");
                    binding.AppendLine($"        {name + c.name} = ({c.GetType().Name}){path}.GetChildAt({i});");
                    appendField(name + c.name, path + c.name, c.asCom, field, binding);
                }
            }
            else
            {
                field.AppendLine($"    public {c.GetType().Name} {name + c.name} {{ get; private set; }}");
                binding.AppendLine($"        {name + c.name} = ({c.GetType().Name}){path}.GetChildAt({i});");
            }
        }
        for (int i = 0; i < obj.Controllers.Count; i++)
        {
            if (!obj.Controllers[i].name.StartsWith("_"))
                continue;
            field.AppendLine($"    public Controller {name + obj.Controllers[i].name} {{ get; private set; }}");
            binding.AppendLine($"        {name + obj.Controllers[i].name} = {path}.GetControllerAt({i});");
        }
        for (int i = 0; i < obj.Transitions.Count; i++)
        {
            if (!obj.Transitions[i].name.StartsWith("_"))
                continue;
            field.AppendLine($"    public Transition {name + obj.Transitions[i].name} {{ get; private set; }}");
            binding.AppendLine($"        {name + obj.Transitions[i].name} = {path}.GetTransitionAt({i});");
        }
    }
    static void appendFUI3DCode(StringBuilder code, Dictionary<string, string> addresses, FairyGUI.UIPackage pkg, string prefabFolder)
    {
        foreach (var ff in addresses.Keys.OrderBy(path => path, StringComparer.Ordinal))
        {
            if (!ff.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;
            bool inPrefabFolder = ff.StartsWith(GameModuleCatalog.SharedResourceRoot + "/UI/FUI/3DUI/", StringComparison.Ordinal) ||
                ff.StartsWith(prefabFolder, StringComparison.Ordinal);
            if (!inPrefabFolder && (GameModuleCatalog.FindResourceOwner(ff) == null ||
                !Path.GetFileNameWithoutExtension(ff).StartsWith("FUI3D", StringComparison.Ordinal))) continue;
            var g = AssetDatabase.LoadAssetAtPath<GameObject>(ff);
            UIPanel panel = g.GetComponentInChildren<UIPanel>();
            if (panel == null)
            {
                Debug.LogError($"{ff}非FUI3D对象");
                continue;
            }
            if (string.IsNullOrEmpty(panel.packageName) || string.IsNullOrEmpty(panel.componentName))
            {
                Debug.LogError("目录:" + ff + "  包名或组件名为空");
                continue;
            }
            if (panel.packageName != pkg.name)
            {
                Debug.LogError($"包名不一致 prefab设置包名{panel.packageName} UI包名{pkg.name}");
                continue;
            }
            if (!panel.componentName.StartsWith("FUI3D"))
            {
                Debug.LogError("目录:" + ff + "  3DUI以FUI3D开头");
                continue;
            }

            var obj = UIPackage.CreateObject(panel.packageName, panel.componentName).asCom;
            StringBuilder fieldCode = new();
            StringBuilder bindingCode = new();
            appendField("", "ui", obj, fieldCode, bindingCode);

            code.AppendLine($"partial class {g.name} : FUI3D");
            code.AppendLine("{");
            code.AppendLine($"    public sealed override string url => {addresses[ff]};");
            code.AppendLine(fieldCode.ToString());

            code.AppendLine($"    protected sealed override void Binding()");
            code.AppendLine("    {");
            code.AppendLine("        GComponent ui = this.ui;");
            code.Append(bindingCode.ToString());
            code.AppendLine("    }");
            code.AppendLine("    public override void Dispose()");
            code.AppendLine("    {");
            code.AppendLine("        base.Dispose();");
            code.AppendLine("    }");
            code.AppendLine("}");

            obj.Dispose();
        }
    }
}
#endif
