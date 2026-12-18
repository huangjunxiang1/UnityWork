using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shit.Editor
{
    internal sealed class ModuleChangeWindow : EditorWindow
    {
        bool accepted;

        internal static bool Confirm(ModuleInstall plan, string name, bool install)
        {
            var window = CreateInstance<ModuleChangeWindow>();
            window.titleContent = new GUIContent("模块变更");
            window.minSize = new Vector2(420, 300);
            var host = EditorGUIUtility.GetMainWindowPosition();
            var size = new Vector2(500, Mathf.Clamp(255 + plan.Downloads.Count * 38 + plan.Changes.Count * 42, 320, 620));
            window.position = new Rect(host.center - size / 2, size);
            window.Build(plan, name, install);
            window.ShowModalUtility();
            return window.accepted;
        }

        void Build(ModuleInstall plan, string name, bool install)
        {
            var root = rootVisualElement;
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(
                System.IO.Path.GetDirectoryName(GameModuleCatalog.ScriptPath()).Replace('\\', '/') + "/ModuleGraphTab.uss");
            if (sheet != null) root.styleSheets.Add(sheet);
            root.AddToClassList("change-window");
            root.EnableInClassList("light", !EditorGUIUtility.isProSkin);
            var count = plan.Downloads.Count;
            string action = plan.Replacement != null ? "切换版本" : install ? count > 0 ? "安装" : "设为安装包" : plan.FilesChanged ? "移除" : "转为依赖包";
            Label Caption(VisualElement parent, string value, string css)
            {
                var label = new Label(value) { enableRichText = false, tooltip = value };
                label.AddToClassList(css);
                parent.Add(label);
                return label;
            }
            Caption(root, action + "  " + name, "change-title");
            if (count > 0)
                Caption(root, $"将下载 {count} 个模块，包含 {count - 1} 个新依赖", "change-muted");
            var list = new ScrollView();
            list.style.flexGrow = 1;
            list.style.minHeight = 0;
            root.Add(list);
            foreach (var item in plan.Downloads)
            {
                var row = new VisualElement();
                row.AddToClassList("change-row");
                list.Add(row);
                bool direct = item.module.Name == name;
                Caption(row, direct ? "安装包" : "依赖包", direct ? "change-primary" : "change-dependency");
                Caption(row, item.module.Name, "change-name");
                Caption(row, (direct ? item.git.ReleaseVersion : null) ?? item.module.Version ?? "", "change-muted");
            }
            foreach (var change in plan.Changes) Caption(list, change, "change-note");
            foreach (var git in plan.Downloads.Select(x => x.git).Distinct())
            {
                Caption(list, "Git 来源    ·    " + git.Commit.Substring(0, 8), "change-source");
                Caption(list, git.SourceUrl, "change-url");
            }
            var footer = new VisualElement();
            footer.AddToClassList("change-footer");
            root.Add(footer);
            footer.Add(new Button(Close) { text = "取消" });
            var apply = new Button(() => { accepted = true; Close(); }) { text = action };
            apply.AddToClassList(install ? "change-confirm" : "change-remove");
            footer.Add(apply);
            root.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) Close(); });
        }
    }
}
