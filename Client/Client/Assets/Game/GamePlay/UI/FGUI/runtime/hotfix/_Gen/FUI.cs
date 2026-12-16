using FairyGUI;
using FairyGUI.Utils;
class FUIBinder
{
    public static void Binding()
    {
    }
}
partial class FUILogin : FUI
{
    public sealed override string url => "ui://zvziziwiqgu22";
    public GButton _btnLogin { get; private set; }
    public GLabel _acc { get; private set; }
    public GLabel _pw { get; private set; }
    public GComboBox _scenes { get; private set; }

    protected sealed override void Binding()
    {
        GComponent ui = this.ui;
        _btnLogin = (GButton)ui.GetChildAt(1);
        _acc = (GLabel)ui.GetChildAt(2);
        _pw = (GLabel)ui.GetChildAt(3);
        _scenes = (GComboBox)ui.GetChildAt(5);
    }
    public override void Dispose()
    {
        base.Dispose();
    }
}
