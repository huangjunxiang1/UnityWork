using Shit.Editor;
using UnityEditor;
using UnityEngine;

internal static class UGUIPlayEditor
{
    static string ModulePath => GameModuleCatalog.GetModuleDirectory();
    internal static string ResourceRoot => ResourcePackageName.Res.In(ModulePath) + "/";

#if UGUI
    [MenuItem("Tools/生成UGUI代码", false, int.MaxValue - 100)]
    static void CreateUUICode() => Generate(!Application.isBatchMode);

    internal static void Generate(bool showDialog) => UIBindingGenerator.GenerateUGUI(ModulePath, showDialog);
#endif
}
