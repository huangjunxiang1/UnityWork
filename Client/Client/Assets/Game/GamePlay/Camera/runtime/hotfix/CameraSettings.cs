public static partial class SettingL
{
    private static FreedomCameraSetting freedom;
    private static LockingCameraSetting locking;

    public static FreedomCameraSetting FreedomCameraSetting =>
        freedom ??= Game.Loader.Load<FreedomCameraSetting>("Module_Camera_FreedomCameraSetting");

    public static LockingCameraSetting LockingCameraSetting =>
        locking ??= Game.Loader.Load<LockingCameraSetting>("Module_Camera_LockingCameraSetting");
}
