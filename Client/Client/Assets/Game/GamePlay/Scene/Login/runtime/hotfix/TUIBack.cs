using UnityEngine;
using UnityEngine.UIElements;

[UIConfig(40, HideIfOpenOtherUI = false)]
internal sealed class TUIBack : TUI
{
    protected override void Binding()
    {
        var button = TUIStyle.ActionButton(ui,"返回登录",0,0,108,40,AtlasNavigation.Back);
        void Layout()
        {
            var safe = Screen.safeArea;
            float scale = Mathf.Min(safe.height/800f,safe.width/540f);
            float x = safe.xMax - 70*scale;
            float y = Screen.height-safe.yMax+38*scale;
            if (Game.UI.TGUIRoot.Q("AtlasBackSlot") is VisualElement slot)
            {
                var bounds = slot.worldBound;
                if (bounds.width > 0)
                {
                    x = bounds.center.x;
                    y = bounds.center.y;
                    scale = bounds.width/108f;
                }
            }
            button.style.left = x-54;
            button.style.top = y-20;
            button.style.scale = new Scale(new Vector3(scale,scale,1));
        }
        ui.schedule.Execute(Layout);
        ui.RegisterCallback<GeometryChangedEvent>(_ => Layout());
    }
}
