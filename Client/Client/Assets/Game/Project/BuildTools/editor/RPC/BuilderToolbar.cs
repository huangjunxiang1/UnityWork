using Shit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

internal static class BuilderToolbar
{
    private static string Setting(string key) => RepositoryConfig.Read(Application.dataPath, key);

    [MainToolbarElement("RPC 工作台", defaultDockPosition = MainToolbarDockPosition.Right)]
    private static MainToolbarElement CreateButton() =>
        new MainToolbarButton(new MainToolbarContent("RPC 工作台", "在浏览器中打开 RPC 工作台"), OpenWorkbench);

    [MenuItem("Tools/RPC 工作台")]
    private static void OpenWorkbench() => Application.OpenURL($"https://{Setting("LanIP")}:{Setting("RpcWebPort")}/");
}
