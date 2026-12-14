using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static class FGUIPlayEditor
{
    const string ModulePath = "GamePlay/Play/UI.Play/FGUI";
    const string AssetsRoot = GameModuleCatalog.Root + "/" + ModulePath + "/assets/";
    internal const string ResourceRoot = AssetsRoot + "res/";
    internal const string RawRoot = AssetsRoot + "raw/";

#if FairyGUI
    [MenuItem("Tools/生成FGUI代码", false, int.MaxValue - 100)]
    static void CreateFUICode() => Generate(!Application.isBatchMode);

    internal static void Generate(bool showDialog) => UIBindingGenerator.GenerateFGUI(ModulePath,
        RawRoot + "ComPkg/ComPkg", ResourceRoot + "3DUI/", showDialog);
#endif
}
