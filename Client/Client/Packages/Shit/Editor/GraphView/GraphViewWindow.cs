using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.UIElements;

namespace Shit.Editor
{
    public interface IGraphViewTab
    {
        string Title { get; }
        VisualElement CreateContent();
    }

    [MovedFrom(true, "Shit.Editor", "Shit.Editor", "WorldGraphWindow")]
    public sealed class GraphViewWindow : EditorWindow
    {
        [MenuItem("Shit/GraphView")]
        public static void OpenWindow()
        {
            var window = GetWindow<GraphViewWindow>();
            window.Show();
            if (window.docked) return;

            Rect editor = EditorGUIUtility.GetMainWindowPosition();
            if (editor.width <= 0 || editor.height <= 0) return;
            Rect current = window.position;
            float width = Mathf.Max(current.width, Mathf.Min(1480, editor.width * .94f));
            float height = Mathf.Max(current.height, Mathf.Min(900, editor.height * .88f));
            if (width > current.width || height > current.height)
                window.position = new Rect(editor.center.x - width / 2, editor.center.y - height / 2, width, height);
        }

        private void OnEnable() => titleContent = new GUIContent("GraphView");
        private void OnDisable() => rootVisualElement.Clear();

        public void CreateGUI()
        {
            rootVisualElement.Clear();
#if UNITY_6000_0_OR_NEWER
            var tabs = new TabView { viewDataKey = "GraphView.Tabs" };
            tabs.style.flexGrow = 1;
            tabs.contentContainer.style.flexGrow = 1;
            rootVisualElement.Add(tabs);
#else
            var header = new UnityEditor.UIElements.Toolbar();
            var body = new VisualElement { style = { flexGrow = 1 } };
            rootVisualElement.Add(header);
            rootVisualElement.Add(body);
            UnityEditor.UIElements.ToolbarToggle active = null;
#endif

            var pages = TypeCache.GetTypesDerivedFrom<IGraphViewTab>()
                .Where(type => !type.IsAbstract && !type.ContainsGenericParameters)
                .OrderByDescending(type => type == typeof(WorldGraphTab))
                .ThenBy(type => type.FullName, StringComparer.Ordinal);
            foreach (var type in pages)
            {
                var page = (IGraphViewTab)Activator.CreateInstance(type, true);
#if UNITY_6000_0_OR_NEWER
                var tab = new Tab(page.Title) { viewDataKey = type.FullName };
                tab.style.flexGrow = 1;
                tab.contentContainer.style.flexGrow = 1;
                tab.Add(page.CreateContent());
                tabs.Add(tab);
                tab.tabHeader.style.minHeight = 32;
                var label = tab.tabHeader.Q<Label>();
                if (label != null) label.style.fontSize = 16;
#else
                var tab = new UnityEditor.UIElements.ToolbarToggle { text = page.Title };
                var content = page.CreateContent();
                content.style.flexGrow = 1;
                void Activate()
                {
                    active?.SetValueWithoutNotify(false);
                    tab.SetValueWithoutNotify(true);
                    active = tab;
                    foreach (var child in body.Children())
                        child.style.display = child == content ? DisplayStyle.Flex : DisplayStyle.None;
                }
                header.Add(tab);
                body.Add(content);
                tab.RegisterValueChangedCallback(_ => Activate());
                if (active == null) Activate();
                else content.style.display = DisplayStyle.None;
#endif
            }
        }
    }
}
