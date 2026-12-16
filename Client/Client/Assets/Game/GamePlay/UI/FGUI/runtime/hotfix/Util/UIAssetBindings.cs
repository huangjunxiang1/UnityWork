using FairyGUI;

static partial class UIAssetLookup
{
    public static string ToFUIItemUrl(this string name) => UIPackage.GetItemURL(UIPkg.Items.name, name);
    public static string ToFUIResUrl(this string name) => UIPackage.GetItemURL(UIPkg.ResPkg.name, name);
}
