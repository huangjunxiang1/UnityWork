using UnityEngine;

#if UGUI
public abstract class UUI3D : UUIBase
{
    RectTransform _ui;
    Canvas _canvas;
    UIStatus _states;

    public sealed override UIStatus uiStates => _states;
    public sealed override Canvas Canvas => this._canvas;
    public sealed override RectTransform ui => this._ui;

    public sealed override STask LoadConfig(UIConfig config, STask completed) =>
        LoadView(config, completed, false);

    public sealed override STask LoadConfigAsync(UIConfig config, STask completed) =>
        LoadView(config, completed, true);

    async STask LoadView(UIConfig config, STask completed, bool asyncLoad)
    {
        await (asyncLoad ? base.LoadConfigAsync(config, completed) : base.LoadConfig(config, completed));
        if (!BeginLoad(ref _states)) return;

        var owner = Game.Loader;
        var instance = asyncLoad
            ? await owner.LoadGameObjectAsync(url, ReleaseMode.Destroy)
            : owner.LoadGameObject(url, ReleaseMode.Destroy);
        if (Disposed)
        {
            SLoader.ReleaseOrDestroy(instance);
            return;
        }
        _ui = instance.transform as RectTransform;
        if (!_ui)
        {
            SLoader.ReleaseOrDestroy(instance);
            throw new System.InvalidOperationException($"Expected a RectTransform at {url}.");
        }
        _ui.SetParent(Game.UI.UGUIRoot);
        _ui.localScale = Vector3.one;
        _ui.rotation = Quaternion.identity;
        _ui.anchoredPosition = default;
        _canvas = _ui.GetComponentInChildren<Canvas>();
        Binding();
        if (Disposed) return;
        _states = UIStatus.OnTask;
        await onTask;
        if (Disposed) return;
        _states = UIStatus.Success;
        OnEnter();
    }
}
#endif