using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static class UGUIPlayEditor
{
    const string ModulePath = "GamePlay/Play/UI.Play/UGUI";
    internal const string ResourceRoot = GameModuleCatalog.Root + "/" + ModulePath + "/assets/res/";

#if UGUI
    [MenuItem("Tools/生成UGUI代码", false, int.MaxValue - 100)]
    static void CreateUUICode() => Generate(!Application.isBatchMode);

    internal static void Generate(bool showDialog) => UIBindingGenerator.GenerateUGUI(ModulePath, showDialog);
#endif
}
