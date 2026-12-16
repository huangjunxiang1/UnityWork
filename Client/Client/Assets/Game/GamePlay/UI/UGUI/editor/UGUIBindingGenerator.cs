#if UGUI
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Shit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

internal static partial class UIBindingGenerator
{
    internal static void GenerateUGUI(string defaultModule, bool showDialog)
    {
        var addresses = ModuleResourceProvider.GenerateAddresses();

        StringBuilder code = new StringBuilder(100000);

        code.AppendLine();
        appendUUICode(addresses, code, FindGameScriptNames(), defaultModule);

        File.WriteAllText(GeneratedBindingPath(defaultModule, "UUI.cs"), code.ToString());
        AssetDatabase.Refresh();

        if (showDialog)
            EditorUtility.DisplayDialog("完成", "创建完成", "确定");
    }
    static void appendUUICode(Dictionary<string, string> addresses, StringBuilder code, HashSet<string> scriptNames, string defaultModule)
    {
        var generated = new Dictionary<string, string>(StringComparer.Ordinal);
        var prefabs = addresses.Keys.Where(path => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            .Select(path => (path, name: Path.GetFileNameWithoutExtension(path)))
            .Where(p => p.name.StartsWith("UUI", StringComparison.Ordinal) || p.name.StartsWith("_", StringComparison.Ordinal))
            .OrderBy(p => p.name.StartsWith("UUI", StringComparison.Ordinal)).ThenBy(p => p.name, StringComparer.Ordinal);
        string sharedPrefabs = GameModuleCatalog.SharedResourceRoot + "/UI/UUI/Prefab/";
        var widgets = new HashSet<string>(prefabs.Where(p => p.name.StartsWith("_", StringComparison.Ordinal) &&
                (GameModuleCatalog.FindResourceOwner(p.path) != null || p.path.StartsWith(sharedPrefabs, StringComparison.Ordinal)))
            .Select(p => p.path), StringComparer.Ordinal);
        foreach (var (path, name) in prefabs)
        {
            var owner = GameModuleCatalog.FindResourceOwner(path);
            if (owner == null && !path.StartsWith(sharedPrefabs, StringComparison.Ordinal)) continue;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null || go.transform is not RectTransform) continue;
            if (generated.TryGetValue(name, out var existing))
                throw new InvalidDataException($"UGUI 绑定类名重复：{existing}、{path}");
            generated.Add(name, path);
            string address = addresses[path];
            StringBuilder fieldCode = new StringBuilder();
            StringBuilder getUICode = new StringBuilder();
            StringBuilder disposeStr = new StringBuilder();

            var coms = go.GetComponents<Component>().ToList();
            Filter(coms, true);
            if (coms.Find(t => t is Selectable) != null)
                coms.RemoveAll(t => t is UnityEngine.UI.Image);
            coms.Remove(go.transform);
            for (int i = 0; i < coms.Count; i++)
            {
                var c = coms[i];
                fieldCode.AppendLine($@"    public {c.GetType().FullName} UI_{c.GetType().Name} {{ get; private set; }}");
                getUICode.AppendLine($@"        this.UI_{c.GetType().Name} = ({c.GetType().FullName})ui.GetComponent(typeof({c.GetType().FullName}));");
            }

            fieldCode.AppendLine();
            for (int i = 0; i < go.transform.childCount; i++)
                genFieldCode(go, widgets, go.transform.GetChild(i), fieldCode, getUICode, disposeStr);

            if (go.name.StartsWith("UUI"))
            {
                if (go.GetComponent<Canvas>() == null)
                {
                    Debug.LogError(go.name + "不是Canvas对象");
                    continue;
                }
                var baseType = go.name.StartsWith("UUI3D") ? "UUI3D" : "UUI";
                code.AppendLine($"partial class {go.name} : {baseType}");

                code.AppendLine(@"{");
                code.AppendLine($"    public sealed override string url => {address};");
                code.Append(fieldCode.ToString());
                code.AppendLine(@"");
                code.AppendLine(@"    protected sealed override void Binding()");
                code.AppendLine(@"    {");
                code.AppendLine(@"        UnityEngine.RectTransform ui = this.ui;");
                code.AppendLine($"        UnityEngine.Transform c;");
                code.Append(getUICode.ToString());
                code.AppendLine(@"    }");
                code.AppendLine(@"    public override void Dispose()");
                code.AppendLine(@"    {");
                code.Append(disposeStr.ToString());
                code.AppendLine(@"        base.Dispose();");
                code.AppendLine(@"    }");
                code.AppendLine(@"}");

                if (scriptNames.Add(go.name))
                {
                    StringBuilder logic = new(1000);

                    logic.AppendLine("using System.Collections;");
                    logic.AppendLine("using System.Collections.Generic;");
                    logic.AppendLine("using UnityEngine;");
                    logic.AppendLine("using System.Threading.Tasks;");
                    logic.AppendLine("using System;");
                    logic.AppendLine();
                    logic.AppendLine($"partial class {go.name}");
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

                    string module = GameModuleCatalog.FindProjectModule(path)?.DirectoryPath ?? defaultModule;
                    WriteDefaultUILogic(module, go.name, logic, module == defaultModule ? "" : "UGUI");
                }
            }
            else
            {
                if (go.name.StartsWith("_"))
                {
                    code.AppendLine($"partial class U{go.name}");
                    code.AppendLine($"{{");
                    code.AppendLine($"    public UnityEngine.RectTransform ui {{ get; private set; }}");
                    code.AppendLine(fieldCode.ToString());
                    code.AppendLine($"    public U{go.name}(UnityEngine.Transform ui)");
                    code.AppendLine($"    {{");
                    code.AppendLine($"        this.ui = (UnityEngine.RectTransform)ui;");
                    code.AppendLine($"        UnityEngine.Transform c;");
                    code.Append(getUICode.ToString());
                    code.AppendLine($"        this.Enter();");
                    code.AppendLine($"    }}");
                    code.AppendLine($"    public U{go.name}(ReleaseMode mode = ReleaseMode.Destroy) : this(Game.Loader.LoadGameObject({address}, mode).transform) {{ }}");
                    code.AppendLine($"    partial void Enter();");
                    code.AppendLine($"    public void Dispose()");
                    code.AppendLine($"    {{");
                    code.Append(disposeStr.ToString());
                    code.AppendLine($"    }}");
                    code.AppendLine($"}}");
                }
            }
        }
    }
    static void Filter(List<Component> coms, bool isRoot)
    {
        if (isRoot)
        {
            coms.RemoveAll(t =>
            {
                if (t is Mask) return true;
                if (t is ContentSizeFitter) return true;
                if (t is Shadow) return true;
                if (t is Outline) return true;
                if (t is CanvasRenderer) return true;

                if (t is Canvas) return true;
                if (t is CanvasScaler) return true;
                if (t is GraphicRaycaster) return true;
                return false;
            });
        }
        else
        {
            coms.RemoveAll(t =>
            {
                if (t is Mask) return true;
                if (t is ContentSizeFitter) return true;
                if (t is Shadow) return true;
                if (t is Outline) return true;
                if (t is CanvasRenderer) return true;
                return false;
            });
        }
    }
    static void genFieldCode(GameObject go, HashSet<string> widgets, Transform child, StringBuilder fieldCode, StringBuilder getUICode, StringBuilder disposeStr)
    {
        var g = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
        string p = g ? AssetDatabase.GetAssetPath(g) : null;
        if (child.name.StartsWith("_"))
        {
            var temp = child;
            List<int> idxs = new List<int>();
            idxs.Add(temp.GetSiblingIndex());
            while (temp.transform.parent != go.transform)
            {
                temp = temp.transform.parent;
                idxs.Add(temp.GetSiblingIndex());
            }
            getUICode.Append($@"        c = ui");
            for (int i = idxs.Count - 1; i >= 0; i--)
                getUICode.Append($".GetChild({idxs[i]})");
            getUICode.AppendLine(";");

            if (g && widgets.Contains(p) && g == AssetDatabase.LoadAssetAtPath<GameObject>(p))
            {
                fieldCode.AppendLine($"    public U{g.name} {child.name} {{ get; private set; }}");
                getUICode.AppendLine($"        this.{child.name} = new(c);");
                disposeStr.AppendLine($"        this.{child.name}.Dispose();");
                return;
            }
            var coms = child.GetComponents<Component>().ToList();
            Filter(coms, false);

            if (coms.Find(t => t is Selectable) != null)
                coms.RemoveAll(t => t is UnityEngine.UI.Image);

            if (coms.Count > 1)
                coms.Remove(child.GetComponent<Transform>());


            for (int i = 0; i < coms.Count; i++)
            {
                var c = coms[i];
                string fieldName = c.name + c.GetType().Name;
                fieldCode.AppendLine($@"    public {c.GetType().FullName} {fieldName} {{ get; private set; }}");
                getUICode.AppendLine($@"        this.{fieldName} = ({c.GetType().FullName})c.GetComponent(typeof({c.GetType().FullName}));");
            }
        }

        if (!g)
        {
            for (int i = 0; i < child.childCount; i++)
                genFieldCode(go, widgets, child.GetChild(i), fieldCode, getUICode, disposeStr);
        }
    }
}
#endif
