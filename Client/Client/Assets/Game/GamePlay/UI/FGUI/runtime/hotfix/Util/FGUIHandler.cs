using System.Collections.Generic;
using Event;
using FairyGUI;

static class FGUIHandler
{
    [Event(-100)]
    static void Init(EC_GamePrepare e)
    {

        SSetting.ViewSetting.isTouchUI = UIHelper.IsOnTouchFUI;
        SSetting.ViewSetting.isTouchUIAt = UIHelper.IsOnTouchFUI;
        GRoot.inst.SetContentScaleFactor(1334, 750);
    }

    [Event(-100)]
    static void ApplyTranslations(EC_LanguageChanged change)
    {
        if (change.InterfaceTexts == null)
        {
            TranslationHelper.strings = null;
            return;
        }

        var strings = new Dictionary<string, Dictionary<string, string>>();
        foreach (var pair in change.InterfaceTexts)
        {
            int separator = pair.Key.IndexOf('-');
            if (separator < 0) continue;
            string component = pair.Key.Substring(0, separator);
            if (!strings.TryGetValue(component, out var fields))
                strings.Add(component, fields = new Dictionary<string, string>());
            fields[pair.Key.Substring(separator + 1)] = pair.Value;
        }
        TranslationHelper.strings = strings;
    }

    [Event]
    static void EC_GameQuit(EC_GameQuit e)
    {
        SSetting.ViewSetting.isTouchUI -= UIHelper.IsOnTouchFUI;
        SSetting.ViewSetting.isTouchUIAt -= UIHelper.IsOnTouchFUI;
    }
}
