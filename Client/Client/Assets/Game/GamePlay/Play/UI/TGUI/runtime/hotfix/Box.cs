using System;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

static class Box
{
    public static bool TryCloseTop()
    {
        var dialog = Game.UI.GetChild<TUIConfirm>();
        if (dialog == null || dialog.Disposed) return false;
        dialog.Finish(false);
        return true;
    }

    public static void Tips(string message) => Game.UI.Open<TUITips>().ShowMessage(message);

    public static void Op_YesOrNo(string title, string text, string yes, string no, Action onYes = null, Action onNo = null)
    {
        Game.UI.Open<TUIConfirm>(title,text,yes,no,onYes,onNo);
    }
}

[UIConfig(90, HideIfOpenOtherUI = false)]
internal sealed class TUIConfirm : TUI
{
    protected override void Binding()
    {
        ui.pickingMode = PickingMode.Position;
        ui.style.backgroundColor = new Color(0,.04f,.05f,.65f);
        var card = Card(ui,412,225);
        Text(card,GetParam<string>(0),26,18,360,46,26,Gold);
        Text(card,GetParam<string>(1),26,69,360,70,18,Paper).style.whiteSpace = WhiteSpace.Normal;
        ActionButton(card,GetParam<string>(3),26,152,172,46,() => Finish(false));
        ActionButton(card,GetParam<string>(2),214,152,172,46,() => Finish(true),true);
    }

    internal void Finish(bool yes)
    {
        if (Disposed) return;
        var action = GetParam<Action>(yes ? 4 : 5);
        Dispose();
        action?.Invoke();
    }
}

[UIConfig(100, HideIfOpenOtherUI = false)]
internal sealed class TUITips : TUI
{
    Label _text;
    IVisualElementScheduledItem _timer;
    protected override void Binding()
    {
        var card = Card(ui,460,74,.5f,.18f);
        card.pickingMode = PickingMode.Ignore;
        _text = Text(card,"",14,4,432,66,17,Paper,TextAnchor.MiddleCenter);
        _text.style.whiteSpace = WhiteSpace.Normal;
    }

    internal void ShowMessage(string message)
    {
        _text.text = message;
        _timer?.Pause();
        _timer = ui.schedule.Execute(() => { if (!Disposed) Dispose(); }).StartingIn(2400);
    }
}
