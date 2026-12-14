using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

internal static class ProjectGeneration
{
    [MainToolbarElement("全部事项生成", defaultDockPosition = MainToolbarDockPosition.Right)]
    private static MainToolbarElement CreateButton() =>
     new MainToolbarButton(new MainToolbarContent("全部事项生成", "全部事项生成"), GenAll);
    [MenuItem("Tools/全部事项生成")]
    static void GenAll()
    {
#if UGUI
        UGUIPlayEditor.Generate(false);
#endif
#if FairyGUI
        FGUIPlayEditor.Generate(false);
#endif
        ConfigCodeGenerator.Generate(false);
        ComputeShaderCodeGenerator.Generate();
        ShaderPropertyGenerator.Generate();
        YooAssetLocationGenerator.Generate();
        LubanTableEditor.ExportTables();
        ProtobufEditor.Generate();
        if (!Application.isBatchMode) EditorUtility.DisplayDialog("成功", "成功", "OK");
    }
}
