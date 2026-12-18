using System;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

static class Box
{
    static VisualElement dialog;
    static Action cancel;
    static VisualElement tip;
    static Label tipText;
    static IVisualElementScheduledItem timer;

    static VisualElement Overlay(string name, PickingMode picking)
    {
        var layer = new VisualElement { name = name, pickingMode = picking };
        layer.StretchToParentSize();
        Game.UI.TGUIRoot.Add(layer);
        return layer;
    }

    public static bool TryCloseTop()
    {
        if (dialog == null) return false;
        Finish(dialog, cancel);
        return true;
    }

    public static void Tips(string message)
    {
        if (tip == null || tip.parent != Game.UI.TGUIRoot)
        {
            ClearTip();
            tip = Overlay("Tips", PickingMode.Ignore);
            var card = Card(tip,460,74,.5f,.18f);
            card.pickingMode = PickingMode.Ignore;
            tipText = Text(card,"",14,4,432,66,17,Paper,TextAnchor.MiddleCenter);
            tipText.style.whiteSpace = WhiteSpace.Normal;
        }
        tip.BringToFront();
        tipText.text = message;
        timer?.Pause();
        timer = tip.schedule.Execute(ClearTip).StartingIn(2400);
    }

    public static void Op_YesOrNo(string title, string text, string yes, string no, Action onYes = null, Action onNo = null)
    {
        ClearDialog();
        var layer = Overlay("Confirm", PickingMode.Position);
        dialog = layer;
        cancel = onNo;
        layer.style.backgroundColor = new Color(0,.04f,.05f,.65f);
        var card = Card(layer,412,225);
        Text(card,title,26,18,360,46,26,Gold);
        Text(card,text,26,69,360,70,18,Paper).style.whiteSpace = WhiteSpace.Normal;
        ActionButton(card,no,26,152,172,46,() => Finish(layer,onNo));
        ActionButton(card,yes,214,152,172,46,() => Finish(layer,onYes),true);
        tip?.BringToFront();
    }

    static void Finish(VisualElement layer, Action callback)
    {
        if (dialog != layer) return;
        ClearDialog();
        callback?.Invoke();
    }

    static void ClearDialog()
    {
        dialog?.RemoveFromHierarchy();
        dialog = null;
        cancel = null;
    }

    static void ClearTip()
    {
        timer?.Pause();
        timer = null;
        tip?.RemoveFromHierarchy();
        tip = null;
        tipText = null;
    }

    [Event(typeof(Event.EC_SceneTransitionStarted))]
    [Event(typeof(Event.EC_WorldDisposed))]
    static void Clear()
    {
        ClearDialog();
        ClearTip();
    }
}
