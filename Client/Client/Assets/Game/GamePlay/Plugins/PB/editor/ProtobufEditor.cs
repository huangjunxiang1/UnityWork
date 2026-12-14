using UnityEditor;
using UnityEngine;

internal static class ProtobufEditor
{
    [MenuItem("Tools/生成pb", false, int.MaxValue - 10)]
    internal static void Generate()
    {
        ProcessHelper.Execute(Application.dataPath + "/../../../PB/pb_cs.bat");
    }
}
