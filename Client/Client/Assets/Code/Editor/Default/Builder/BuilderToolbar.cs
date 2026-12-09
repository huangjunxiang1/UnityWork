using System;
using System.IO;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

internal static class BuilderToolbar
{
    [Serializable]
    private sealed class WebSettings
    {
        public string webUrl = "";
        public string listenUrl = "";
    }

    [MainToolbarElement("RPC 工作台", defaultDockPosition = MainToolbarDockPosition.Right)]
    private static MainToolbarElement CreateButton() =>
        new MainToolbarButton(new MainToolbarContent("RPC 工作台", "在浏览器中打开 RPC 工作台"), OpenWorkbench);

    [MenuItem("Tools/RPC 工作台")]
    private static void OpenWorkbench()
    {
        var config = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Tools/RPC/config.json"));
        try
        {
            var settings = File.Exists(config) ? JsonUtility.FromJson<WebSettings>(File.ReadAllText(config)) : null;
            var value = string.IsNullOrWhiteSpace(settings?.webUrl) ? settings?.listenUrl : settings.webUrl;
            var uri = new Uri(string.IsNullOrWhiteSpace(value) ? "http://localhost:8088/" : value, UriKind.Absolute);
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                throw new FormatException("工作台地址需要使用 HTTP 或 HTTPS。");
            if (uri.Host is "0.0.0.0" or "[::]" or "::")
                uri = new UriBuilder(uri) { Host = "localhost" }.Uri;
            Application.OpenURL(uri.AbsoluteUri);
        }
        catch (Exception e)
        {
            Debug.LogError($"无法打开 RPC 工作台，请检查 {config}\n{e.Message}");
        }
    }
}
