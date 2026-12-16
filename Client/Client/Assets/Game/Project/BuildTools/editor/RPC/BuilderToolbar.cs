using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

internal static class BuilderToolbar
{
    private const string WorkbenchUrl = "http://192.168.50.198:8088/";

    [MainToolbarElement("RPC 工作台", defaultDockPosition = MainToolbarDockPosition.Right)]
    private static MainToolbarElement CreateButton() =>
        new MainToolbarButton(new MainToolbarContent("RPC 工作台", "在浏览器中打开 RPC 工作台"), OpenWorkbench);

    [MenuItem("Tools/RPC 工作台")]
    private static void OpenWorkbench() => Application.OpenURL(WorkbenchUrl);
}
