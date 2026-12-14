using System;
using FairyGUI;
using Event;
using UnityEngine;

public partial class UIPkg
{
    public static UIPackage ComPkg { get; private set; }
    public static UIPackage ResPkg { get; private set; }
    public static UIPackage Items { get; private set; }

    [Event(-1)]
    static async STask Init(EC_GamePreview e)
    {
        FUIBinder.Binding();
        ComPkg = UIPackage.AddPackage(AssetPackages.LoadRaw(AssetAddresses.Raw.Module.FGUI_ComPkg_fui), "ComPkg", LoadItem);
        var resPackage = await Game.Loader.LoadAsync<TextAsset>(AssetAddresses.Res.Module.FGUI_ResPkg_fui);
        ResPkg = UIPackage.AddPackage(resPackage.bytes, "ResPkg", LoadItem);
        var itemsPackage = await Game.Loader.LoadAsync<TextAsset>(AssetAddresses.Res.Module.FGUI_Items_fui);
        Items = UIPackage.AddPackage(itemsPackage.bytes, "Items", LoadItem);
        SSetting.ViewSetting.isTouchUI += UIHelper.IsOnTouchFUI;
    }

    static async void LoadItem(string name, string extension, Type type, PackageItem item)
    {
        switch (item.type)
        {
            case PackageItemType.Sound:
            case PackageItemType.Atlas:
                item.owner.SetItemAsset(item, await Game.Loader.LoadAsync<UnityEngine.Object>($"Module_FGUI_{name}"), DestroyMethod.Custom);
                break;
            default:
                Loger.Error("未定义加载->" + item.type);
                break;
        }
    }
}
