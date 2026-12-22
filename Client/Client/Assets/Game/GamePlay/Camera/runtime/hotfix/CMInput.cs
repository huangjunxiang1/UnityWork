using UnityEngine.InputSystem;

internal sealed class CMInput : System.IDisposable
{
    public readonly InputActionAsset Asset;
    public readonly InputAction CMEditorMouseClick, CMEditorMouseMove, CMEditorMouseWheel, CMEditorMousePosition;

    public CMInput()
    {
        Asset = Game.Loader.Load<InputActionAsset>(AssetAddresses.Res.Module.Camera_CMInput);
        var map = Asset.FindActionMap("CMEditor", true);
        CMEditorMouseClick = map.FindAction("MouseClick", true);
        CMEditorMouseMove = map.FindAction("MouseMove", true);
        CMEditorMouseWheel = map.FindAction("MouseWheel", true);
        CMEditorMousePosition = map.FindAction("MousePosition", true);
        Asset.Enable();
    }

    public void Dispose() => Game.Loader.Release(Asset);
}
