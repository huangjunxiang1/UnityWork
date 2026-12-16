using System;
using UnityEngine;

#if UGUI
public abstract class UUI : UUIBase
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
        instance.SetActive(false);
        _canvas = instance.GetComponent<Canvas>();
        Binding();
        if (Disposed) return;
        setConfig();
        if (Disposed) return;
        _states = UIStatus.OnTask;
        await onTask;
        if (Disposed) return;
        _success();
    }

    void setConfig()
    {
        this._ui.SetParent(Game.UI.UGUIRoot);
        this._ui.localScale = Vector3.one;
        this._ui.rotation = Quaternion.identity;
        this._ui.sizeDelta = Game.UI.UGUIRoot.sizeDelta;
        this._ui.anchorMin = default;
        this._ui.anchorMax = Vector2.one;
        this._ui.anchoredPosition = default;

        this._canvas.sortingOrder = this.uiConfig.SortOrder + UIConfig.SortOrderRange;
    }
    void _success()
    {
        this._states = UIStatus.Success;
        this._ui.gameObject.SetActive(this.isShow);
        this.OnEnter();
    }
}
#endif
