#if TGUI
using UnityEngine.UIElements;

// Screen-space view. An empty address builds the tree entirely in Binding().
public abstract class TUI : TUIBase
{
    UIStatus _states;
    SLoader _loader;
    VisualTreeAsset _template;
    public override string url => string.Empty;
    public sealed override UIStatus uiStates => _states;

    public sealed override STask LoadConfig(UIConfig config, STask completed) =>
        LoadView(config, completed, false);

    public sealed override STask LoadConfigAsync(UIConfig config, STask completed) =>
        LoadView(config, completed, true);

    async STask LoadView(UIConfig config, STask completed, bool asyncLoad)
    {
        await (asyncLoad ? base.LoadConfigAsync(config, completed) : base.LoadConfig(config, completed));
        if (!BeginLoad(ref _states)) return;
        var address = url;
        if (!string.IsNullOrEmpty(address))
        {
            var loader = Game.Loader;
            var tree = asyncLoad ? await loader.LoadAsync<VisualTreeAsset>(address)
                                 : loader.Load<VisualTreeAsset>(address);
            if (Disposed)
            {
                loader.Release(tree);
                return;
            }
            _loader = loader;
            _template = tree;
        }

        CreateRoot();
        sortOrder = config.SortOrder;
        if (_template) _template.CloneTree(ui);
        Binding();
        if (Disposed) return;
        _states = UIStatus.OnTask;
        await onTask;
        if (Disposed) return;
        _states = UIStatus.Success;
        OnEnter();
    }

    void ReleaseView()
    {
        RemoveRoot();
        if (_template) _loader.Release(_template);
        _template = null;
        _loader = null;
    }

    public override void Dispose()
    {
        if (Disposed) return;
        try
        {
            if (_states == UIStatus.Success) HideForDispose(ReleaseView);
            else ReleaseView();
        }
        finally { base.Dispose(); }
    }
}
#endif
