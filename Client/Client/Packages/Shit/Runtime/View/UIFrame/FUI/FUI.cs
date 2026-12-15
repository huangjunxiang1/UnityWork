using System;


#if FairyGUI
using FairyGUI;
using Unity.Mathematics;
using UnityEngine;

public enum AdaptStyle
{
    FullScreen,
    Center,
    Left,
    Right,
    Top,
    Bottom,
}

public abstract class FUI : FUIBase
{
    GComponent _ui;
    UIStatus _states;

    public sealed override UIStatus uiStates => _states;
    public sealed override GComponent ui => this._ui;
    public sealed override int sortOrder
    {
        get { return this._ui.sortingOrder; }
        set { this._ui.sortingOrder = value; }
    }
    public sealed override bool isShow
    {
        get { return base.isShow; }
        set
        {
            base.isShow = value;
            if (this._ui?.displayObject != null && !this._ui.displayObject.isDisposed)
                this._ui.visible = value;
        }
    }
    public GObject Close { get; private set; }

    public sealed override STask LoadConfig(UIConfig config, STask completed) =>
        LoadView(config, completed, false);

    public sealed override STask LoadConfigAsync(UIConfig config, STask completed) =>
        LoadView(config, completed, true);

    async STask LoadView(UIConfig config, STask completed, bool asyncLoad)
    {
        await (asyncLoad ? base.LoadConfigAsync(config, completed) : base.LoadConfig(config, completed));
        if (!BeginLoad(ref _states)) return;

        GObject component;
        if (asyncLoad)
        {
            var load = new STask<GObject>();
            UIPackage.CreateObjectFromURL(url, value => load.TrySetResult(value));
            component = await load;
        }
        else component = UIPackage.CreateObjectFromURL(url);

        if (Disposed)
        {
            component?.Dispose();
            return;
        }
        BindComponent(component);
        if (Disposed) return;
        _states = UIStatus.OnTask;
        await onTask;
        if (Disposed) return;
        _success();
    }

    void BindComponent(GObject component)
    {
        _ui = component?.asCom;
        if (_ui == null)
        {
            component?.Dispose();
            throw new InvalidOperationException($"Expected a FairyGUI component at {url}.");
        }
        (Close = _ui.GetChild("Close")
            ?? _ui.GetChild("Lable")?.asCom?.GetChild("Close")
            ?? _ui.GetChild("_Lable")?.asCom?.GetChild("Close"))?.onClick.Add(Dispose);
        _ui.visible = false;
        Binding();
        if (!Disposed) setConfig();
    }

    public override void Dispose()
    {
        if (Disposed) return;
        if (this._ui != null)
        {
            if (this.uiStates == UIStatus.Success)
                HideForDispose(this._ui.Dispose);
            else
                this._ui.Dispose();
        }
        base.Dispose();
    }

    public void SetAdapt(AdaptStyle style)
    {
        this._ui.relations.ClearAll();
        switch (style)
        {
            case AdaptStyle.FullScreen:
                {
                    this._ui.MakeFullScreen();
                    this._ui.xy = new(0, 0);
                    this._ui.AddRelation(this._ui.parent, RelationType.Size);
                    this._ui.AddRelation(this._ui.parent, RelationType.Center_Center);
                }
                break;
            case AdaptStyle.Center:
                this._ui.Center();
                this._ui.AddRelation(this._ui.parent, RelationType.Center_Center);
                break;
            case AdaptStyle.Left:
                this._ui.height = this._ui.parent.height;
                this._ui.xy = new(0, 0);
                this._ui.AddRelation(this._ui.parent, RelationType.Height);
                break;
            case AdaptStyle.Right:
                this._ui.height = this._ui.parent.height;
                this._ui.xy = new(this._ui.parent.width - this._ui.width, 0);
                this._ui.AddRelation(this._ui.parent, RelationType.Height);
                this._ui.AddRelation(this._ui.parent, RelationType.Right_Right);
                break;
            case AdaptStyle.Top:
                this._ui.width = this._ui.parent.width;
                this._ui.xy = new(0, 0);
                this._ui.AddRelation(this._ui.parent, RelationType.Width);
                break;
            case AdaptStyle.Bottom:
                this._ui.width = this._ui.parent.width;
                this._ui.xy = new(0, this._ui.parent.height - this._ui.height);
                this._ui.AddRelation(this._ui.parent, RelationType.Width);
                this._ui.AddRelation(this._ui.parent, RelationType.Bottom_Bottom);
                break;
            default:
                break;
        }
    }
   
    public void AutoAdapt()
    {
        UIContentScaler scaler = Stage.inst.gameObject.GetComponent<UIContentScaler>();
        float2 abs = math.abs(this.ui.size - new UnityEngine.Vector2(scaler.designResolutionX, scaler.designResolutionY));
        if (abs.x < 0.1f)
        {
            if (abs.y < 0.1f)
                this.SetAdapt(AdaptStyle.FullScreen);
            else
                this.SetAdapt(AdaptStyle.Bottom);
        }
        else
        {
            if (abs.y > 0.1f)
                this.SetAdapt(AdaptStyle.Center);
            else
                this.SetAdapt(AdaptStyle.Left);
        }
    }

    void setConfig()
    {
        this._ui.sortingOrder = this.uiConfig.SortOrder + UIConfig.SortOrderRange;
        Game.UI.FGUIRoot.AddChild(this._ui);
        this.AutoAdapt();
        this._ui.fairyBatching = true;
    }
    void _success()
    {
        this._states = UIStatus.Success;
        this._ui.visible = this.isShow;
        this.OnEnter();
    }
}
#endif
