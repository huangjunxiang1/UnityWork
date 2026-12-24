using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEditor.Build;

[CustomEditor(typeof(GameStart))]
public class AppSettingEditor : Editor
{
    GameStart setting;
    void OnEnable()
    {
        setting = (GameStart)target;
    }
    public override void OnInspectorGUI()
    {
        base.OnInspectorGUI();

        EditorGUILayout.Space(20);
        EditorGUILayout.BeginVertical();
        if (GUILayout.Button("刷新程序集以及宏定义"))
        {
            refAsmdefAndDefine();
        }
        EditorGUILayout.EndVertical();
    }

    void refAsmdefAndDefine()
    {
        NamedBuildTarget[] groups = new NamedBuildTarget[]
        {
            NamedBuildTarget.Standalone,
            NamedBuildTarget.Android,
            NamedBuildTarget.iOS,
        };
        foreach (var group in groups) SetDebug(group, setting.Mode == GameMode.Test);
    }

    internal static bool SetDebug(NamedBuildTarget target, bool enabled)
    {
        string original = PlayerSettings.GetScriptingDefineSymbols(target);
        string symbol = SSetting.CoreSetting.DebugEnableString;
        var symbols = original.Split(';').Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        if (symbols.Contains(symbol) == enabled) return false;
        if (enabled) symbols.Add(symbol);
        else symbols.RemoveAll(s => s == symbol);
        PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", symbols));
        return true;
    }
}
