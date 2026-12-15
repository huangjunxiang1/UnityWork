using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
 
#if FairyGUI
using FairyGUI;

public abstract class FUI3D : FUIBase
{
    UIStatus _states;

    public sealed override UIStatus uiStates => _states;
    public sealed override GComponent ui => this.Panel.ui;
    public sealed override int sortOrder
    {
        get { return this.Panel.sortingOrder; }
        set { this.Panel.SetSortingOrder(value, true); }
    }
    public sealed override bool isShow
    {
        get { return base.isShow; }
        set
        {
            base.isShow = value;
            if (this.goRoot)
                this.goRoot.SetActive(value);
        }
    }
    public GameObject goRoot { get; private set; }
    public UIPanel Panel { get; private set; }

    public sealed override STask LoadConfig(UIConfig config, STask completed) =>
        LoadView(config, completed, false);

    public sealed override STask LoadConfigAsync(UIConfig config, STask completed) =>
        LoadView(config, completed, true);

    async STask LoadView(UIConfig config, STask completed, bool asyncLoad)
    {
        await (asyncLoad ? base.LoadConfigAsync(config, completed) : base.LoadConfig(config, completed));
        if (!BeginLoad(ref _states)) return;

        var owner = Game.Scene.Loader;
        var instance = asyncLoad
            ? await owner.LoadGameObjectAsync(url, ReleaseMode.Destroy)
            : owner.LoadGameObject(url, ReleaseMode.Destroy);
        if (Disposed || Game.Scene?.Loader != owner)
        {
            SLoader.ReleaseOrDestroy(instance);
            throw new OperationCanceledException();
        }
        goRoot = instance;
        goRoot.transform.SetParent(Game.World.transform);
        Panel = goRoot.GetComponentInChildren<UIPanel>();
        Binding();
        if (Disposed) return;
        _states = UIStatus.OnTask;
        await onTask;
        if (Disposed) return;
        if (Game.Scene?.Loader != owner) throw new OperationCanceledException();
        _states = UIStatus.Success;
        goRoot.SetActive(isShow);
        OnEnter();
    }

    public override void Dispose()
    {
        if (this.goRoot)
        {
            if (this.uiStates == UIStatus.Success)
                HideForDispose(() => SLoader.ReleaseOrDestroy(this.goRoot));
            else
                SLoader.ReleaseOrDestroy(this.goRoot);
        }
        base.Dispose();
    }
}
#endif
