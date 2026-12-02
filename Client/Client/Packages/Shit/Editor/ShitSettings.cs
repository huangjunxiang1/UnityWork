using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditorInternal;
using UnityEngine;

[Serializable]
public class DirectoryItem
{
    public bool rootIsAppDataPath;
    public string self;
    public string target;
}
[CreateAssetMenu(menuName = "Shit/" + nameof(ShitSettings), fileName = nameof(ShitSettings), order = 1)]
public class ShitSettings : ScriptableObject
{
    public string src;
    public float PathNodeDrawLineRadius = 0.5f;
    public bool enableWorldGraphReport = true;

    static ShitSettings _inst;
    public static ShitSettings Inst => get();
    public const string SettingsPath = "ProjectSettings/" + nameof(ShitSettings) + ".asset";

    static ShitSettings get()
    {
        if (!_inst)
        {
            _inst = InternalEditorUtility.LoadSerializedFileAndForget(SettingsPath).FirstOrDefault() as ShitSettings;
            if (!_inst)
            {
                _inst = CreateInstance<ShitSettings>();
                _inst.Save();
            }
        }
        return _inst;
    }

    internal void Save() => InternalEditorUtility.SaveToSerializedFileAndForget(new UnityEngine.Object[] { this }, SettingsPath, true);

}
class ShitProvider : SettingsProvider
{
    public ShitProvider() : base($"Project/Shit", SettingsScope.Project)
    {
        
    }
    public override void OnGUI(string searchContext)
    {
        var settings = ShitSettings.Inst;
        EditorGUI.BeginChangeCheck();
        settings.src = EditorGUILayout.TextField(nameof(settings.src), settings.src);
        settings.PathNodeDrawLineRadius = EditorGUILayout.FloatField(nameof(settings.PathNodeDrawLineRadius), settings.PathNodeDrawLineRadius);
        bool wasEnabled = settings.enableWorldGraphReport;
        settings.enableWorldGraphReport = EditorGUILayout.Toggle(
            new GUIContent("WorldGraph Report 插桩", "在编辑器中记录组件属性读写和系统回调。切换后会重新编译脚本。"),
            wasEnabled);
        if (EditorGUI.EndChangeCheck())
        {
            settings.Save();
            if (settings.enableWorldGraphReport != wasEnabled)
                CompilationPipeline.RequestScriptCompilation(RequestScriptCompilationOptions.CleanBuildCache);
        }
    }

    static ShitProvider provider;
    [SettingsProvider]
    static SettingsProvider CreateMyCustomSettingsProvider()
    {
        if (provider == null)
            provider = new ShitProvider();
        return provider;
    }
}

