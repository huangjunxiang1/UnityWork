[Scene(AssetAddresses.Res.ShareRes.scene_Empty)]
[System.ComponentModel.DisplayName("归汐")]
[System.ComponentModel.Description("在金鱼身旁执灯，引鱼群点亮三座潮门。")]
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
