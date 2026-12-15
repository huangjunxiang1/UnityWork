partial class UUILogin : UUI
{
    public sealed override string url => AssetAddresses.Res.Module.UGUI_UUILogin;

    public UnityEngine.UI.InputField _acInputField { get; private set; }
    public UnityEngine.UI.InputField _pwInputField { get; private set; }
    public UnityEngine.UI.Button _loginButton { get; private set; }
    public UnityEngine.UI.Dropdown _UITypeDropdown { get; private set; }
    public UnityEngine.UI.Dropdown _GameTypeDropdown { get; private set; }
    public UnityEngine.UI.Text _sceneIDText { get; private set; }

    protected sealed override void Binding()
    {
        UnityEngine.RectTransform ui = this.ui;
        UnityEngine.Transform c;
        c = ui.GetChild(0);
        this._acInputField = (UnityEngine.UI.InputField)c.GetComponent(typeof(UnityEngine.UI.InputField));
        c = ui.GetChild(1);
        this._pwInputField = (UnityEngine.UI.InputField)c.GetComponent(typeof(UnityEngine.UI.InputField));
        c = ui.GetChild(2);
        this._loginButton = (UnityEngine.UI.Button)c.GetComponent(typeof(UnityEngine.UI.Button));
        c = ui.GetChild(3);
        this._UITypeDropdown = (UnityEngine.UI.Dropdown)c.GetComponent(typeof(UnityEngine.UI.Dropdown));
        c = ui.GetChild(4);
        this._GameTypeDropdown = (UnityEngine.UI.Dropdown)c.GetComponent(typeof(UnityEngine.UI.Dropdown));
        c = ui.GetChild(5);
        this._sceneIDText = (UnityEngine.UI.Text)c.GetComponent(typeof(UnityEngine.UI.Text));
    }
    public override void Dispose()
    {
        base.Dispose();
    }
}
