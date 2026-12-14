using Core;
using FairyGUI;
using UnityEngine;

partial class FUIWorld
{
    SGameObject player;
    GGraph pointer;
    protected override void OnEnter()
    {
        player = this.GetParam<SGameObject>(0);
        if (player == null || player.Disposed) return;
        player.AddComponent<ViewHexComponent>().ui = this;
        var panel = new GGraph { touchable = false };
        panel.DrawRect(515,76,0,Color.clear,new Color(.035f,.105f,.12f,.94f));
        panel.SetXY(15,15);
        ui.AddChildAt(panel,0);
        var compass = new GGraph { touchable = false };
        compass.DrawEllipse(43,43,new Color(.18f,.29f,.28f));
        compass.SetXY(30,31);
        ui.AddChild(compass);
        pointer = new GGraph { touchable = false };
        pointer.DrawPolygon(20,28,new[] { new Vector2(10,0),new Vector2(20,28),new Vector2(10,21),new Vector2(0,28) },new Color(1f,.78f,.41f));
        pointer.SetPivot(.5f,.5f,true);
        pointer.SetXY(51.5f,52.5f);
        ui.AddChild(pointer);
        _hex.SetXY(86,23); _res.SetXY(86,57);
        _hex.textFormat.size=21; _res.textFormat.size=15;
        _hex.color=new Color(.99f,.87f,.61f);
        _res.color=new Color(.75f,.85f,.77f);
        OnView();
    }

    [Event] void EC_ResChange(EC_ResChange e) => this.OnView();

    [InSystem]
    static void In(PlayerComponent p)
    {
        var ui = Game.UI.GetChild<FUIWorld>();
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
        public FUIWorld ui;
    }

    [Timer(.2f,-1)]
    void RefreshRoute()
    {
        if (player == null || player.Disposed || pointer == null || !(Game.Scene is WorldScene world) || world.Survey == null) return;
        Vector3 position = player.Transform.position;
        _hex.text = world.Survey.Status(position);
        pointer.visible = world.Survey.TryGetBearing(position, out float bearing);
        pointer.rotation = bearing;
    }

    protected override void OnView()
    {
        RefreshRoute();
        WorldData.Inst.Res.TryGetValue((int)ResID.Wood, out var v_wood);
        _res.text = $"木材  {v_wood}     ·     WASD 行走     L 伐木     K 建墙";
    }
}
