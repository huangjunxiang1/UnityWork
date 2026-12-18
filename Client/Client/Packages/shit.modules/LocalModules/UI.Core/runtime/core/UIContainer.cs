using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Core;

public abstract class UIContainer : STree
{
    bool closing;

    internal void RefreshChildren()
    {
        if (closing || Disposed) return;
        foreach (var child in GetChildren().ToArray())
            if (child is UIBase view && view.Parent == this)
                view.RefreshView();
    }

    protected virtual bool IsRootContainer => false;
    protected virtual void OnUIOpened(UIBase ui) { }

    T FindReusable<T>() where T : UIBase
    {
        // A completion callback can retry before the failed child leaves the tree.
        foreach (var child in GetChildren())
        {
            if (child is not T ui || ui.Disposed) continue;
            var ready = ui.onCompleted;
            if (ready != null && (ready.IsFaulted || ready.IsCanceled)) continue;
            return ui;
        }
        return null;
    }

    public T Open<T>(params object[] data) where T : UIBase, new()
    {
        CheckAvailable();
        var existing = FindReusable<T>();
        if (existing != null)
        {
            if (existing.onCompleted?.IsSucceeded == true) BringToFront(existing);
            return existing;
        }
        return Create<T>(data, asyncLoad: false, independent: false);
    }

    public STask<T> OpenAsync<T>(params object[] data) where T : UIBase, new() =>
        OpenAsyncCore<T>(data, independent: false);

    protected async STask<T> OpenAsyncCore<T>(object[] data, bool independent) where T : UIBase, new()
    {
        CheckAvailable();
        var existing = independent ? null : FindReusable<T>();
        if (existing != null) return await Reopen(existing);

        // Create attaches the child before loading, so reentrant opens can share its completion.
        if (!independent) SSetting.ViewSetting.EnableUIInput(false);
        try
        {
            var ui = Create<T>(data, asyncLoad: true, independent);
            await ui.onCompleted;
            if (ui.Disposed) throw new OperationCanceledException();
            return ui;
        }
        finally
        {
            if (!independent) SSetting.ViewSetting.EnableUIInput(true);
        }
    }

    async STask<T> Reopen<T>(T ui) where T : UIBase
    {
        var ready = ui.onCompleted;
        if (ready != null && !ready.IsCompleted)
        {
            // The first request will show it once for all waiters.
            await ready;
        }
        else
        {
            ready?.GetResult();
            BringToFront(ui);
        }
        if (ui.Disposed) throw new OperationCanceledException();
        return ui;
    }

    void BringToFront(UIBase ui)
    {
        var children = GetChildren();
        if (children.Remove(ui)) children.Add(ui);
        ui.Show();
    }

    protected T Create<T>(object[] data, bool asyncLoad, bool independent) where T : UIBase, new()
    {
        CheckAvailable();
        var config = typeof(T).GetCustomAttribute<UIConfig>() ?? UIConfig.Default;
        var ui = new T { isCrucialRoot = IsRootContainer && !independent };
        var ready = new STask<T>();
        ui.Prepare(config, data, ready);
        AddChild(ui);
        Load(ui, config, ready, asyncLoad, independent).Forget();
        if (!independent && !ready.IsCompleted) WatchLoading(ui, ready);
        if (!asyncLoad)
        {
            if (ready.IsCompleted) ready.GetResult();
            else ready.Forget();
        }
        return ui;
    }

    static void WatchLoading(UIBase ui, STask ready)
    {
        var stop = new CancellationTokenSource();
        var token = stop.Token;
        // Unlike AddEvent, this callback also runs on failure and cancellation.
        ((INotifyCompletion)ready).OnCompleted(() =>
        {
            try { stop.Cancel(); }
            finally
            {
                stop.Dispose();
                SSetting.ViewSetting.LoadingView(ui, false);
            }
        });
        if (!token.IsCancellationRequested) MonitorLoading(ui, token).Forget();
    }

    static async STask MonitorLoading(UIBase ui, CancellationToken stop)
    {
        int delay = SSetting.ViewSetting.LoadingViewDelayBeginTimeMs;
        int timeout = SSetting.ViewSetting.LoadingViewTimeOutTimeMs;
        var deadline = Task.Delay(timeout, stop);
        if (delay >= 0 && (timeout < 0 || delay < timeout))
        {
            await Task.Delay(delay, stop);
            if (stop.IsCancellationRequested || ui.Disposed) return;
            if (!deadline.IsCompleted)
            {
                try { SSetting.ViewSetting.LoadingView(ui, true); }
                catch (Exception error) { Loger.Error(error.ToString()); }
            }
        }
        await deadline;
        if (!stop.IsCancellationRequested && !ui.Disposed) ui.Dispose();
    }

    async STask Load<T>(T ui, UIConfig config, STask<T> ready, bool asyncLoad, bool independent) where T : UIBase
    {
        try
        {
            if (ui.Disposed) return;
            await (asyncLoad ? ui.LoadConfigAsync(config, ready) : ui.LoadConfig(config, ready));
            if (ui.Disposed || ready.IsCompleted) return;
            if (!independent)
            {
                OnUIOpened(ui);
                if (!ui.Disposed) BringToFront(ui);
            }
            ready.TrySetResult(ui);
        }
        catch (Exception error)
        {
            ready.SetException(error);
            if (!ui.Disposed) ui.Dispose();
        }
    }

    void CheckAvailable()
    {
        if (closing || Disposed) throw new ObjectDisposedException(GetType().Name);
    }

    public void CloseUI(Func<UIBase, bool> test = null)
    {
        if (closing || Disposed) return;
        foreach (var child in ToChildren())
            if (child is UIBase ui && !ui.Disposed && (test == null || test(ui))) ui.Dispose();
    }

    public override void Dispose()
    {
        if (closing || Disposed) return;
        closing = true;
        base.Dispose();
    }
}
