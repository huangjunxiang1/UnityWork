using Shit.Editor;
using System.IO;
using UnityEditor;
using UnityEngine;

static class LubanTableEditor
{
    [MenuItem("Tools/生成表数据")]
    internal static void ExportTables()
    {
        ProcessHelper.Execute(Path.Combine(RepositoryConfig.GetPath(Application.dataPath, "Excel"), "Client_luban.bat"));
    }

    [MenuItem("Tools/热重载配置表")]
    static void ReloadConfig()
    {
        if (!Application.isPlaying) return;

        string tablesPath = GameModuleCatalog.PhysicalPath(GameModuleCatalog.GetModuleDirectory(ResourcePackageName.Raw));
        LubanTables.Load((format, name) => File.ReadAllBytes(Path.Combine(tablesPath, $"{format}_{name}.bytes")));
        EditorUtility.DisplayDialog("完成", "重载完成", "确定");
    }
}
