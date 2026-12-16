public static partial class SettingL
{
    private static FreedomCameraSetting freedom;
    private static LockingCameraSetting locking;

    public static FreedomCameraSetting FreedomCameraSetting =>
        freedom ??= Game.Loader.Load<FreedomCameraSetting>(AssetAddresses.Res.Module.Camera_FreedomCameraSetting);

    public static LockingCameraSetting LockingCameraSetting =>
        locking ??= Game.Loader.Load<LockingCameraSetting>(AssetAddresses.Res.Module.Camera_LockingCameraSetting);
}
