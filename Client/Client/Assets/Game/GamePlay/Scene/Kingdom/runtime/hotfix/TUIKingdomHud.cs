using System;
using UnityEngine;
using UnityEngine.UIElements;

[UIConfig(0, HideIfOpenOtherUI = false)]
internal sealed class TUIKingdomHud : TUIOverlay
{
    readonly Button[] _buttons = new Button[3];

    public void Decree(int index, string title, Rect rect, bool ready, bool selected, Color ink, Color surface)
    {
        var button = _buttons[index];
        if (button == null)
        {
            var issue = GetParam<Action<int>>(1);
            button = _buttons[index] = TUIStyle.ActionButton(ui,title+"   "+(index+3),0,0,0,0,() => issue(index));
        }
        TUIStyle.Place(button,rect.x,rect.y,rect.width,rect.height);
        button.SetEnabled(ready);
        button.style.fontSize = rect.height*.48f;
        button.style.color = ink;
        button.style.backgroundColor = surface;
        button.style.borderBottomWidth = 2;
        button.style.borderBottomColor = selected ? TUIStyle.Gold : TUIStyle.Field;
    }
}
