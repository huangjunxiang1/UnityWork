using Event;

public sealed partial class Game
{
    public static UIManager UI { get; private set; }

    [Event(-100)]
    static void InitializeUI(EC_Initialize _)
    {
        World.AddChild(UI = new UIManager());
    }

    // Close existing screens before the loading overlay opens at -100.
    [Event(-200, Queue = true)]
    static void CloseSceneUI(EC_SceneTransitionStarted _) => UI.CloseUI();

    [Event(100)]
    static void ReleaseUI(EC_WorldDisposed _) => UI = null;
}
