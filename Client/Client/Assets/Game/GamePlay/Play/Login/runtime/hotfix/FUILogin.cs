using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using UnityEngine;

partial class FUILogin
{
    const string LastSceneKey = "Module.LastScene";
    List<Type> _sceneTypes;

    protected override void OnEnter()
    {
        _acc.text = SettingL.Account;
        _pw.text = SettingL.Password;
        _acc.GetTextField().asTextInput.onChanged.Add(() => SettingL.Account = _acc.text);
        _pw.GetTextField().asTextInput.onChanged.Add(() => SettingL.Password = _pw.text);
        _btnLogin.onClick.Add(login);

        _sceneTypes = GetType().Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.IsSubclassOf(typeof(Scene)) && t != typeof(LoginScene))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        _scenes.items = _sceneTypes.Select(SceneTitle).ToArray();

        const string oldKey = "Gameplay.LastScene";
        if (PlayerPrefs.HasKey(oldKey))
        {
            if (!PlayerPrefs.HasKey(LastSceneKey))
                PlayerPrefs.SetString(LastSceneKey, PlayerPrefs.GetString(oldKey));
            PlayerPrefs.DeleteKey(oldKey);
        }
        string last = PlayerPrefs.GetString(LastSceneKey);
        int saved = _sceneTypes.FindIndex(t => t.FullName == last);
        _scenes.selectedIndex = _sceneTypes.Count == 0 ? -1 :
            Mathf.Clamp(saved >= 0 ? saved : PlayerPrefs.GetInt("_sceneTypes"), 0, _sceneTypes.Count - 1);
        _btnLogin.enabled = _sceneTypes.Count > 0;
        BuildAtlas();
        _scenes.onChanged.Add(() =>
        {
            if (_scenes.selectedIndex >= 0)
                PlayerPrefs.SetString(LastSceneKey, _sceneTypes[_scenes.selectedIndex].FullName);
        });
    }

    static string SceneTitle(Type scene) => scene.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName
        ?? (scene.Name.EndsWith("Scene", StringComparison.Ordinal) ? scene.Name.Substring(0, scene.Name.Length - 5) : scene.Name);

    string SelectedDescription() => _scenes.selectedIndex < 0 ? "暂无可进入的玩法" :
        _sceneTypes[_scenes.selectedIndex].GetCustomAttribute<DescriptionAttribute>()?.Description ?? "";

    async void login()
    {
        if (!_btnLogin.enabled || _scenes.selectedIndex < 0 || _scenes.selectedIndex >= _sceneTypes.Count) return;
        _btnLogin.enabled = false;
        try
        {
            var type = _sceneTypes[_scenes.selectedIndex];
            var method = typeof(Game).GetMethod(nameof(Game.InScene), BindingFlags.Public | BindingFlags.Static);
            await (STask)method.MakeGenericMethod(type).Invoke(null, new object[] { Array.Empty<object>() });
        }
        finally
        {
            if (!_btnLogin.isDisposed) _btnLogin.enabled = true;
        }
    }
}
