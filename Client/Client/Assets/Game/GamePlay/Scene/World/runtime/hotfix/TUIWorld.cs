using Core;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

[UIConfig(0, HideIfOpenOtherUI = false)]
internal sealed class TUIWorld : TUI
{
    SGameObject player;
    Label pointer, _hex, _res;
    protected override void Binding()
    {
        var panel = Card(ui,540,86,0,0);
        panel.pickingMode = PickingMode.Ignore;
        pointer = Text(panel,"▲",12,10,60,64,32,Gold,TextAnchor.MiddleCenter);
        _hex = Text(panel,"",78,6,450,38,20,Paper);
        _res = Text(panel,"",78,44,450,30,15,Mint);
    }

    protected override void OnEnter()
    {
        player = GetParam<SGameObject>(0);
        if (player == null || player.Disposed) return;
        player.AddComponent<ViewHexComponent>().ui = this;
        OnView();
    }
    [Event] void EC_WorldResourcesChanged(EC_WorldResourcesChanged e) => this.OnView();

    [InSystem]
    static void In(PlayerComponent p)
    {
        var ui = Game.UI.GetChild<TUIWorld>();
        if (ui != null)
            p.Entity.AddComponent<ViewHexComponent>().ui = ui;
    }
    [ChangeSystem]
    static void Change(TransformComponent t, ViewHexComponent view)
    {
        view.ui?.RefreshRoute();
    }
    class ViewHexComponent : SComponent
    {
        public TUIWorld ui;
    }

    [Timer(.2f,-1)]
    void RefreshRoute()
    {
        if (player == null || player.Disposed || pointer == null || !(Game.Scene is WorldScene world) || world.Survey == null) return;
        Vector3 position = player.Transform.position;
        _hex.text = world.Survey.Status(position);
        pointer.visible = world.Survey.TryGetBearing(position, out float bearing);
        pointer.style.rotate = new Rotate(new Angle(bearing, AngleUnit.Degree));
    }

    protected override void OnView()
    {
        RefreshRoute();
        WorldData.Inst.Res.TryGetValue((int)ResID.Wood, out var v_wood);
        _res.text = $"木材  {v_wood}     ·     WASD 行走     L 伐木     K 建墙";
    }
}
