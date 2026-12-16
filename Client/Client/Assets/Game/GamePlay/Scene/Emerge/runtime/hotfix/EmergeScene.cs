[Scene(AssetAddresses.Res.ShareAssets.scene_Empty)]
[System.ComponentModel.DisplayName("归汐")]
[System.ComponentModel.Description("拖灯引鱼，沿途放下莲灯，借流光绕过礁石，点亮三座潮门。")]
public sealed class EmergeScene : Scene
{
    readonly Emerge.Tide.TidePoolGame pond = new();

    public override void OnEnter() => pond.Open(root);

    [Timer(0, -1)]
    void UpdatePond() => pond.Tick();

    public override void Dispose()
    {
        pond.Dispose();
        base.Dispose();
    }
}
