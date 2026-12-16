using Core;
using UnityEditor;
using UnityEngine;

static class CoreFolderSync
{
    static readonly string[] dirs =
    {
        "/../Packages/shit.modules",
        "/../Packages/Shit"
    };
    [MenuItem("Tools/文件夹 同步到x", priority = int.MaxValue - 10)]
    static void SyncDirsTo()
    {
        var src = ShitSettings.Inst.src;
        foreach (string dir in dirs)
            FileHelper.SyncDirectories(Application.dataPath + dir, Application.dataPath + src + dir);
    }
    [MenuItem("Tools/文件夹 从x同步", priority = int.MaxValue - 10)]
    static void SyncDirsFrom()
    {
        var src = ShitSettings.Inst.src;
        foreach (string dir in dirs)
            FileHelper.SyncDirectories(Application.dataPath + src + dir, Application.dataPath + dir);
        AssetDatabase.Refresh();
    }

}
