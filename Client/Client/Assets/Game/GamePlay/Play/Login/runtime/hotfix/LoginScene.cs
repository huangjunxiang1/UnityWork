using Event;
using UnityEngine.InputSystem;

[Scene(AssetAddresses.Res.ShareRes.scene_Empty)]
class LoginScene : Scene
{
    public override async void OnEnter()
    {
        Game.Data.Clear();
        await Game.UI.OpenAsync<FUILogin>();
    }
}

sealed class AtlasNavigation : Core.SObject
{
    [Event]
    static async STask EnterLogin(EC_GameStart _) => await Game.InScene<LoginScene>();

    [Event]
    static async STask ReturnToLogin(EC_ReturnToLogin _) => await Game.InScene<LoginScene>();

    [Event(101, Queue = true)]
    static void EnterScene(EC_InScene _)
    {
        if (Game.Scene != null && Game.Scene is not LoginScene)
            Game.Scene.AddChild(new AtlasNavigation());
    }

    [Timer(0, -1)]
    void CheckReturn()
    {
        if (Keyboard.current?.escapeKey.wasPressedThisFrame == true && Game.Scene == Parent)
            _ = Game.InScene<LoginScene>();
    }
}
