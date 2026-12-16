using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static class FGUIPlayEditor
{
    static string ModulePath => GameModuleCatalog.GetModuleDirectory();
    internal static string ResourceRoot => ResourcePackageName.Res.In(ModulePath) + "/";
    internal static string RawRoot => ResourcePackageName.Raw.In(ModulePath) + "/";

#if FairyGUI
    [MenuItem("Tools/生成FGUI代码", false, int.MaxValue - 100)]
    static void CreateFUICode() => Generate(!Application.isBatchMode);

    internal static void Generate(bool showDialog) => UIBindingGenerator.GenerateFGUI(ModulePath,
        RawRoot + "ComPkg/ComPkg", ResourceRoot + "3DUI/", showDialog);
#endif
}
