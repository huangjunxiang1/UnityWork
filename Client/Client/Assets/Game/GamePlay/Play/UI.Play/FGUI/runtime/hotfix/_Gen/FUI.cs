using FairyGUI;
using FairyGUI.Utils;
class FUIBinder
{
    public static void Binding()
    {
        UIObjectFactory.SetPackageItemExtension(G_Box_YesOrNo.URL, typeof(G_Box_YesOrNo));
        UIObjectFactory.SetPackageItemExtension(G_Connecting.URL, typeof(G_Connecting));
        UIObjectFactory.SetPackageItemExtension(G_test.URL, typeof(G_test));
        UIObjectFactory.SetPackageItemExtension(G_Tips.URL, typeof(G_Tips));
    }
}
partial class G_Box_YesOrNo : GComponent
{
    static G_Box_YesOrNo _inst;
    public static G_Box_YesOrNo Inst
    {
        get
        {
            if (_inst == null || _inst.isDisposed) 
                _inst = Create();
            return _inst;
        }
    }
    public static readonly string URL = "ui://zvziziwirjgbf";
    public GButton _yes { get; private set; }
    public GButton _no { get; private set; }
    public GTextField _title { get; private set; }
    public GTextField _text { get; private set; }

    public override void ConstructFromXML(XML xml)
    {
        _yes = (GButton)this.GetChildAt(1);
        _no = (GButton)this.GetChildAt(2);
        _title = (GTextField)this.GetChildAt(3);
        _text = (GTextField)this.GetChildAt(4);
        this.OnEnter();
    }
    partial void OnEnter();
    partial void OnExit();
    public static G_Box_YesOrNo Create() => (G_Box_YesOrNo)UIPackage.CreateObjectFromURL(URL);
    public override void Dispose()
    {
        base.Dispose();
        this.OnExit();
    }
}
partial class G_Connecting : GLabel
{
    static G_Connecting _inst;
    public static G_Connecting Inst
    {
        get
        {
            if (_inst == null || _inst.isDisposed) 
                _inst = Create();
            return _inst;
        }
    }
    public static readonly string URL = "ui://zvziziwik8hcu";

    public override void ConstructFromXML(XML xml)
    {
        this.OnEnter();
    }
    partial void OnEnter();
    partial void OnExit();
    public static G_Connecting Create() => (G_Connecting)UIPackage.CreateObjectFromURL(URL);
    public override void Dispose()
    {
        base.Dispose();
        this.OnExit();
    }
}
partial class FUIGame : FUI
{
    public sealed override string url => "ui://zvziziwibe98p";
    public G_Tips _tips2 { get; private set; }
    public GButton _genMap { get; private set; }

    protected sealed override void Binding()
    {
        GComponent ui = this.ui;
        _tips2 = (G_Tips)ui.GetChildAt(1);
        _genMap = (GButton)ui.GetChildAt(2);
    }
    public override void Dispose()
    {
        base.Dispose();
    }
}
partial class FUILoading : FUI
{
    public sealed override string url => "ui://zvziziwiodqh0";
    public GProgressBar _loadingBar { get; private set; }

    protected sealed override void Binding()
    {
        GComponent ui = this.ui;
        _loadingBar = (GProgressBar)ui.GetChildAt(1);
    }
    public override void Dispose()
    {
        base.Dispose();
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
partial class FUIWorld : FUI
{
    public sealed override string url => "ui://zvziziwiuy8jv";
    public GTextField _hex { get; private set; }
    public GTextField _res { get; private set; }

    protected sealed override void Binding()
    {
        GComponent ui = this.ui;
        _hex = (GTextField)ui.GetChildAt(0);
        _res = (GTextField)ui.GetChildAt(1);
    }
    public override void Dispose()
    {
        base.Dispose();
    }
}
partial class G_test : GLabel
{
    static G_test _inst;
    public static G_test Inst
    {
        get
        {
            if (_inst == null || _inst.isDisposed) 
                _inst = Create();
            return _inst;
        }
    }
    public static readonly string URL = "ui://zvziziwioxwqn";
    public GTextField _n0_b { get; private set; }
    public GLoader _a { get; private set; }
    public G_Tips _tips { get; private set; }
    public Controller _c2 { get; private set; }
    public Transition _t0 { get; private set; }

    public override void ConstructFromXML(XML xml)
    {
        _n0_b = (GTextField)this.GetChildAt(0);
        _a = (GLoader)this.GetChildAt(2);
        _tips = (G_Tips)this.GetChildAt(3);
        _c2 = this.GetControllerAt(1);
        _t0 = this.GetTransitionAt(0);
        this.OnEnter();
    }
    partial void OnEnter();
    partial void OnExit();
    public static G_test Create() => (G_test)UIPackage.CreateObjectFromURL(URL);
    public override void Dispose()
    {
        base.Dispose();
        this.OnExit();
    }
}
partial class G_Tips : GComponent
{
    static G_Tips _inst;
    public static G_Tips Inst
    {
        get
        {
            if (_inst == null || _inst.isDisposed) 
                _inst = Create();
            return _inst;
        }
    }
    public static readonly string URL = "ui://zvziziwiqnthd";

    public override void ConstructFromXML(XML xml)
    {
        this.OnEnter();
    }
    partial void OnEnter();
    partial void OnExit();
    public static G_Tips Create() => (G_Tips)UIPackage.CreateObjectFromURL(URL);
    public override void Dispose()
    {
        base.Dispose();
        this.OnExit();
    }
}
partial class FUI3DHeader : FUI3D
{
    public sealed override string url => AssetAddresses.Res.Module.FGUI_FUI3DHeader;
    public GTextField _title { get; private set; }

    protected sealed override void Binding()
    {
        GComponent ui = this.ui;
        _title = (GTextField)ui.GetChildAt(0);
    }
    public override void Dispose()
    {
        base.Dispose();
    }
}
