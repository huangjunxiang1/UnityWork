using Event;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

[UIConfig(70, HideIfOpenOtherUI = false)]
internal sealed class TUILoading : TUI
{
    [Event(-100, Queue = true)]
    static void Begin(EC_SceneTransitionStarted _) => Game.UI.Open<TUILoading>();

    [Event(100, Queue = true)]
    static void End(EC_SceneEntered _) => Game.UI.GetChild<TUILoading>()?.Dispose();

    protected override void Binding()
    {
        ui.pickingMode = PickingMode.Position;
        ui.style.backgroundColor = Ink;
        var card = Card(ui,350,120);
        Text(card,"山 海 图 鉴",0,8,350,50,30,Paper,TextAnchor.MiddleCenter);
        Text(card,"正在进入玩法",0,60,350,28,15,Mint,TextAnchor.MiddleCenter);
        Block(card,0,108,350,2,Field);
        var glint = Block(card,0,107,90,4,Gold);
        ui.schedule.Execute(() =>
        {
            if (Disposed) return;
            glint.style.left = Mathf.PingPong(Time.unscaledTime*185,260);
            if (!Game.IsChangingScene) Dispose();
        }).Every(16);
    }
}
