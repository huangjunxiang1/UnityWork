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
        _mask.style.backgroundColor = new Color(0.035f, .055f, .14f, .55f);
        _mask.style.alignItems = Align.Center;
        _mask.style.justifyContent = Justify.Center;
        TUIStyle.Apply(_mask);
        var panel = new VisualElement();
        var style = panel.style;
        style.width = 248;
        style.height = 96;
        style.backgroundColor = (Color)new Color32(25, 38, 77, 250);
        style.borderTopLeftRadius = style.borderTopRightRadius =
            style.borderBottomLeftRadius = style.borderBottomRightRadius = 18;
        _mask.Add(panel);
        TUIStyle.Text(panel, "正在加载…", 0, 16, 248, 36, 18, Color.white, TextAnchor.MiddleCenter);
        var progress = new LaunchProgress();
        TUIStyle.Place(progress, 32, 64, 184, 4);
        panel.Add(progress);
        Game.UI.TGUIRoot.Add(_mask);
    }

    [Event]
    static void Quit(EC_GameQuit _)
    {
        SSetting.ViewSetting.LoadingChanged = null;
        Loading(false);
    }
}
#endif
