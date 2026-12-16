using System.Collections.Generic;
using UnityEngine;
using System;

public static class LanguageUtil
{
    internal class Language
    {
        public Dictionary<string, Mapping> kvs_str;
        public DBuffer buff;
    }
    internal struct Mapping
    {
        public int index;
        public string value;
    }

    static readonly Dictionary<SystemLanguage, Language> languages = new();

    public static string ToLan(this string key)
    {
        if (!languages.TryGetValue(Localization.Current, out var lan))
        {
            Loger.Error($"没有加载语言包 SystemLanguage={Localization.Current}");
            return string.Empty;
        }

        if (!lan.kvs_str.TryGetValue(key, out Mapping kv))
        {
            Loger.Error($"Language没有key:{key} SystemLanguage={Localization.Current}");
            return string.Empty;
        }

        if (kv.value == null)
        {
            lan.buff.Seek(kv.index);
            kv.value = lan.buff.Readstring();
            lan.kvs_str[key] = kv;
        }

        return kv.value;
    }
    public static string ToLan(this string key, params object[] args) => string.Format(key.ToLan(), args);
    public static string ToLanx(this string key)
    {
        if (Localization.Current == SystemLanguage.Chinese || Localization.Current == SystemLanguage.ChineseSimplified)
            return key;
        return key.ToLan();
    }
    public static string ToLanx(this string key, params object[] args)
    {
        if (Localization.Current == SystemLanguage.Chinese || Localization.Current == SystemLanguage.ChineseSimplified)
            return string.Format(key, args);
        return key.ToLan(args);
    }
    internal static Language Read(DBuffer buff, bool readValue)
    {
        var lan = new Language();
        lan.buff = buff;

        int len = buff.Readint();
        lan.kvs_str = new Dictionary<string, Mapping>(len);
        for (int i = 0; i < len; i++)
        {
            Mapping map = new();
            string key = buff.Readstring();
            map.index = buff.Position;
            if (readValue) map.value = buff.Readstring();
            else buff.Seek(buff.Readint() + buff.Position);
            lan.kvs_str.Add(key, map);
        }
        return lan;
    }

    internal static void Load(SystemLanguage language, Language translations) => languages[language] = translations;
    public static void Load(SystemLanguage language, DBuffer buffer, bool readValue) =>
        Load(language, Read(buffer, readValue));

    public static void Clear() => languages.Clear();
    public static void Clear(SystemLanguage language) => languages.Remove(language);
}