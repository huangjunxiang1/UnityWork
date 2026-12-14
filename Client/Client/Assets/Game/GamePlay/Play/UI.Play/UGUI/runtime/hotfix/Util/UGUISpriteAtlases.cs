using Event;
using UnityEngine;
using UnityEngine.U2D;

public partial class UIPkg
{
    public static SpriteAtlas uui_items { get; private set; }
    public static SpriteAtlas uui_res { get; private set; }

    [Event(-1)]
    static async STask LoadUGUIAtlases(EC_GamePreview e)
    {
        if (Game.Loader.package.IsLocationValid(AssetAddresses.Res.Module.UGUI_Items))
            uui_items = await Game.Loader.LoadAsync<SpriteAtlas>(AssetAddresses.Res.Module.UGUI_Items);
        if (Game.Loader.package.IsLocationValid(AssetAddresses.Res.Module.UGUI_UIAtlas))
            uui_res = await Game.Loader.LoadAsync<SpriteAtlas>(AssetAddresses.Res.Module.UGUI_UIAtlas);
    }
}

static partial class UIAssetLookup
{
    public static Sprite ToUUIItemUrl(this string name) => UIPkg.uui_items.GetSprite(name);
    public static Sprite ToUUIResUrl(this string name) => UIPkg.uui_res.GetSprite(name);
}
