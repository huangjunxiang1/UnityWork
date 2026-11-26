using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FairyGUI;
using Event;
using UnityEngine;

public class UIPkg
{
    public static UIPackage ComPkg { get; private set; }
    public static UIPackage ResPkg { get; private set; }
    public static UIPackage Items { get; private set; }

    public static UnityEngine.U2D.SpriteAtlas uui_items { get; private set; }
    public static UnityEngine.U2D.SpriteAtlas uui_res { get; private set; }

    [Event(-1)]
    static async STask Init(EC_GameStart e)
    {
        FUIBinder.Binding();
        UIPkg.ComPkg = UIPackage.AddPackage(Pkg.LoadRaw(AssetsID.Raw.raw.ComPkg_ComPkg_fui), "ComPkg", fguiLoader);
        UIPkg.ResPkg = UIPackage.AddPackage((await Game.Loader.LoadAsync<TextAsset>(AssetsID.Res.UI.ResPkg_fui)).bytes, "ResPkg", fguiLoader);
        UIPkg.Items = UIPackage.AddPackage((await Game.Loader.LoadAsync<TextAsset>(AssetsID.Res.UI.Items_fui)).bytes, "Items", fguiLoader);
        SSetting.ViewSetting.isTouchUI += UIHelper.IsOnTouchFUI;

        if (Game.Loader.package.IsLocationValid(AssetsID.Res.UI.Items))
            uui_items = await Game.Loader.LoadAsync<UnityEngine.U2D.SpriteAtlas>(AssetsID.Res.UI.Items);
        if (Game.Loader.package.IsLocationValid(AssetsID.Res.UI.UIAtlas))
            uui_res = await Game.Loader.LoadAsync<UnityEngine.U2D.SpriteAtlas>(AssetsID.Res.UI.UIAtlas);
    }
    static async void fguiLoader(string name, string extension, System.Type type, PackageItem item)
    {
        switch (item.type)
        {
            case PackageItemType.Sound:
            case PackageItemType.Atlas:
                item.owner.SetItemAsset(item, await Game.Loader.LoadAsync<UnityEngine.Object>($"UI_{name}"), DestroyMethod.Custom);
                break;
            default:
                Loger.Error("未定义加载->" + item.type);
                break;
        }
    }
}
