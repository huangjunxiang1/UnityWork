using System.Collections.Generic;
using System.IO;
using Event;
using UnityEngine;

public static class Localization
{
    public static SystemLanguage Current { get; private set; } = SystemLanguage.Chinese;

    public static void ChangeLanguage(SystemLanguage language)
    {
        if (language == Current) return;
        if (Application.isPlaying) LoadLanguagePack(language);
        else Current = language;
    }

    static System.Func<SystemLanguage, byte[]> readPack;

    public static void Initialize(System.Func<SystemLanguage, byte[]> reader)
    {
        readPack = reader ?? throw new System.ArgumentNullException(nameof(reader));
        LoadLanguagePack(Current);
    }

    static void LoadLanguagePack(SystemLanguage language)
    {
        if (readPack == null)
            throw new System.InvalidOperationException("请先调用 Localization.Initialize 注册语言包读取函数");
        ApplyLanguagePack(language, readPack(language) ?? throw new FileNotFoundException($"找不到语言包 {language}"));
    }

    public static void ApplyLanguagePack(SystemLanguage language, byte[] bytes)
    {
        var buffer = new DBuffer(bytes);
        if (!buffer.ReadHeaderInfo())
            throw new InvalidDataException($"语言包 {language} 文件头无效");

        var translations = LanguageUtil.Read(buffer, SSetting.CoreSetting.Debug);
        Dictionary<string, string> texts = null;
        if (language != SystemLanguage.Chinese)
        {
            int count = buffer.Readint();
            texts = new Dictionary<string, string>();
            for (int i = 0; i < count; i++)
            {
                string key = buffer.Readstring();
                texts[key] = buffer.Readstring();
            }
        }

        LanguageUtil.Load(language, translations);
        Current = language;
        Game.Event?.RunEvent(new EC_LanguageChanged(texts));
    }
}
