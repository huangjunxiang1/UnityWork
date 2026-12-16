#if TGUI
using Event;
using UnityEngine;
using UnityEngine.UIElements;

static class TGUITheme
{
    static VisualElement _mask;

    [Event(-100)]
    static void Init(EC_GamePrepare _)
    {
        Game.UI.TGUITheme = Resources.Load<ThemeStyleSheet>("GameTGUITheme");
        SSetting.ViewSetting.LoadingChanged = Loading;
    }

    static void Loading(bool visible)
    {
        _mask?.RemoveFromHierarchy();
        _mask = null;
        if (!visible || Game.UI == null || Game.UI.Disposed) return;
        _mask = new VisualElement { name = "Connecting" };
        _mask.StretchToParentSize();
        _mask.style.backgroundColor = new Color(0,.06f,.08f,.48f);
        Game.UI.TGUIRoot.Add(_mask);
        var card = TUIStyle.Card(_mask,250,76);
        TUIStyle.Text(card,"正在加载…",0,0,250,76,19,TUIStyle.Paper,TextAnchor.MiddleCenter);
    }

    [Event]
    static void Quit(EC_GameQuit _)
    {
        SSetting.ViewSetting.LoadingChanged = null;
        Loading(false);
    }

    [Event]
    static void Message(EC_MessageReceived e)
    {
        if (!string.IsNullOrEmpty(e.message.error)) Box.Tips(e.message.error);
    }
}
#endif
