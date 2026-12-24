using Shit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

internal static class BuilderToolbar
{
    private static string Setting(string key) => RepositoryConfig.Read(Application.dataPath, key);

    [MainToolbarElement("发布工作台", defaultDockPosition = MainToolbarDockPosition.Right)]
    private static MainToolbarElement CreateButton() =>
        new MainToolbarButton(new MainToolbarContent("发布工作台", "在浏览器中打开 发布工作台"), OpenWorkbench);

    [MenuItem("Tools/发布工作台")]
    private static void OpenWorkbench() => Application.OpenURL($"https://{Setting("LanIP")}:{Setting("ReleasePort")}/");
}
