using System.Collections.Generic;
using System.IO;
using Event;
using FairyGUI;
using UnityEngine;

static partial class SettingL
{
    static SystemLanguage _languageType = SystemLanguage.Chinese;

    public static SystemLanguage LanguageType
    {
        get => _languageType;
        set
        {
            if (!Application.isPlaying)
                _languageType = value;
            else if (_languageType != value)
                LoadLanguagePack(value);
        }
    }

    [Event(-100)]
    static void InitLanguage(EC_GamePreview e) => LoadLanguagePack(_languageType);

    static void LoadLanguagePack(SystemLanguage language)
    {
        string address = $"Module_Language_{language}";
        var bytes = AssetPackages.LoadRaw(address);
        if (bytes == null)
            throw new FileNotFoundException($"找不到语言包 {address}");
        ApplyLanguagePack(language, bytes);
    }

    public static void ApplyLanguagePack(SystemLanguage language, byte[] bytes)
    {
        var buffer = new DBuffer(bytes);
        if (!buffer.ReadHeaderInfo())
            throw new InvalidDataException($"语言包 {language} 文件头无效");

        LanguageUtil.Load((int)language, buffer, SSetting.CoreSetting.Debug);
        Dictionary<string, Dictionary<string, string>> strings = null;
        if (language != SystemLanguage.Chinese)
        {
            strings = new Dictionary<string, Dictionary<string, string>>();
            int count = buffer.Readint();
            for (int i = 0; i < count; i++)
            {
                string key = buffer.Readstring();
                string text = buffer.Readstring();
                int separator = key.IndexOf('-');
                if (separator < 0) continue;
                string component = key.Substring(0, separator);
                if (!strings.TryGetValue(component, out var fields))
                    strings.Add(component, fields = new Dictionary<string, string>());
                fields[key.Substring(separator + 1)] = text;
            }
        }

        TranslationHelper.strings = strings;
        _languageType = language;
        Game.Event?.RunEvent(new EC_LanguageChange());
    }
}
