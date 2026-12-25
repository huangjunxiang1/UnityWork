using Event;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

[UIConfig(70, HideIfOpenOtherUI = false)]
internal sealed class TUILoading : TUI
{
    [Event(-100)]
    static void Begin(EC_SceneTransitionStarted _) => Game.UI.Open<TUILoading>();

    [Event(100)]
    static void End(EC_SceneEntered _) => Game.UI.GetChild<TUILoading>()?.Dispose();

    protected override void Binding()
    {
        ui.pickingMode = PickingMode.Position;
        Apply(ui);
        ui.Add(new SceneBackdrop());
        var dock = Block(ui, 0, 0, 440, 98, Color.clear);
        Text(dock, "正在进入场景", 0, 0, 440, 42, 27, Color.white, TextAnchor.MiddleCenter);
        var progress = new LaunchProgress();
        Place(progress, 0, 64, 440, 5);
        dock.Add(progress);
        void Layout()
        {
            float scale = Mathf.Min(Screen.height / 750f, Screen.width / 540f);
            dock.style.left = Screen.width * .5f - 220;
            dock.style.top = Screen.height * .53f + 49 * (scale - 1);
            dock.style.scale = new Scale(new Vector3(scale, scale, 1));
        }
        Layout();
        ui.RegisterCallback<GeometryChangedEvent>(_ => Layout());
        ui.schedule.Execute(() =>
        {
            if (!Disposed && !Game.IsChangingScene) Dispose();
        }).Every(50);
    }
}
