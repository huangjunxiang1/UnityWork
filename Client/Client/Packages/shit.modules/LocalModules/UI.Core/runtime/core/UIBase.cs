using System;
using System.Threading;
using System.Threading.Tasks;
using Core;

public abstract class UIBase : UIContainer
{
    internal object[] _paramObjects;

    [SkipSetChangeFlag]
    public UIConfig uiConfig { get; private set; }
    public abstract string url { get; }

    public abstract UIStatus uiStates { get; }
    /// <summary>
    /// UI层级
    /// </summary>
    public virtual int sortOrder { get; set; }
    /// <summary>
    /// UI隐藏
    /// </summary>
    public virtual bool isShow { get; set; }
    /// <summary>
    /// 自定义界面是否已经可以打开
    /// </summary>
    public virtual STask onTask { get; private set; }

    protected bool BeginLoad(ref UIStatus state)
    {
        OnAwake();
        if (Disposed) return false;
        state = UIStatus.Loading;
        // Start work before allocating a view, even if the resource is already cached.
        var task = OnTask() ?? STask.Completed;
        if (Disposed) return false;
        // Only cancel this view's wait. Another view may share the same data request.
        onTask = task.IsCompleted ? task : STask.Any(task);
        if (onTask.IsCompleted) onTask.GetResult();
        return true;
    }
    /// <summary>
    /// 加载中异步
    /// </summary>
    [SkipSetChangeFlag]
    public STask onCompleted { get; private set; }

    internal void Prepare(UIConfig config, object[] data, STask ready)
    {
        uiConfig = config;
        _paramObjects = data;
        onCompleted = ready;
    }

    public virtual STask LoadConfig(UIConfig config, STask completed)
    {
        Prepare(config, _paramObjects, completed);
        return STask.Completed;
    }
    public virtual STask LoadConfigAsync(UIConfig config, STask completed)
    {
        Prepare(config, _paramObjects, completed);
        return STask.Completed;
    }
    sealed class VisibilityChange
    {
        public readonly bool showing;
        public readonly STask task = new();
        public Action stop;
        public float duration;
        public CancellationTokenSource timeout;
        public VisibilityChange(bool showing) => this.showing = showing;

        public void EndAnimation(bool interrupt)
        {
            if (stop == null) return;
            var cancelPlayback = stop;
            stop = null;
            timeout?.Cancel();
            timeout?.Dispose();
            timeout = null;
            try { if (interrupt) cancelPlayback(); }
            catch (Exception error) { Loger.Error(error.ToString()); }
            finally { SSetting.ViewSetting.EnableUIInput(true); }
        }
    }

    VisibilityChange current;
    bool releasingView;

    protected virtual Action StartAnimation(bool showing, Action done) => null;

    protected void SetAnimationDuration(float seconds)
    {
        if (current != null && seconds > 0 && !float.IsInfinity(seconds))
            current.duration = seconds;
    }

    // Use real time: the game's timer or the animation itself may have stopped.
    async STask WatchAnimation(VisibilityChange change)
    {
        const int graceMs = 1000;
        int delay = (int)Math.Min(int.MaxValue, change.duration * 1000d + graceMs);
        var token = change.timeout.Token;
        try { await Task.Delay(delay, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        if (current == change) FinishAnimation(change, true);
    }

    void FinishAnimation(VisibilityChange change, bool timedOut)
    {
        if (current != change) return;
        current = null;
        try
        {
            change.EndAnimation(timedOut);
            if (!change.showing && current == null) isShow = false;
            change.task.TrySetResult();
        }
        catch (Exception error) { change.task.SetException(error); }
    }

    STask ChangeVisibility(bool showing, bool playAnimation)
    {
        if (showing && (releasingView || Disposed))
        {
            var canceled = new STask();
            canceled.TryCancel();
            return canceled;
        }
        var previous = current;
        if (previous?.showing == showing) return previous.task;

        // Install the new request first: cancellation can synchronously reopen the view.
        var change = current = new VisibilityChange(showing);
        if (previous != null)
        {
            previous.EndAnimation(true);
            previous.task.TryCancel();
        }

        void Finish() => FinishAnimation(change, false);

        try
        {
            if (current != change) return change.task;
            if (showing)
            {
                isShow = true;
                if (current == change) OnShow();
            }
            else OnHide();
            if (current == change)
            {
                if (showing) ShowChildren(playAnimation);
                else HideChildren(playAnimation);
            }
            if (current != change) return change.task;

            var stop = playAnimation ? StartAnimation(showing, Finish) : null;
            // FairyGUI can complete a transition inside Play().
            if (current == change)
            {
                if (stop == null) Finish();
                else
                {
                    change.stop = stop;
                    change.timeout = new CancellationTokenSource();
                    SSetting.ViewSetting.EnableUIInput(false);
                    if (current == change) WatchAnimation(change).Forget();
                }
            }
        }
        catch (Exception error)
        {
            if (current == change) current = null;
            change.EndAnimation(true);
            change.task.SetException(error);
        }
        return change.task;
    }

    protected void HideForDispose(Action release)
    {
        if (releasingView) return;
        releasingView = true;
        var task = HideAsync();
        ((System.Runtime.CompilerServices.INotifyCompletion)task).OnCompleted(release);
        task.Forget();
    }

    public virtual void Hide(bool playAnimation = true, Action callBack = null)
    {
        var task = HideAsync(playAnimation);
        task.AddEvent(callBack);
        task.Forget();
    }

    public virtual void Show(bool playAnimation = true, Action callBack = null)
    {
        var task = ShowAsync(playAnimation);
        task.AddEvent(callBack);
        task.Forget();
    }

    public virtual STask HideAsync(bool playAnimation = true) =>
        ChangeVisibility(false, playAnimation);

    public virtual STask ShowAsync(bool playAnimation = true) =>
        ChangeVisibility(true, playAnimation);

    void HideChildren(bool playAnimation)
    {
        var children = GetChildren();
        for (int i = children.Count - 1; i >= 0; i--)
            if (children[i] is UIBase child) child.Hide(playAnimation);
    }

    void ShowChildren(bool playAnimation)
    {
        var children = GetChildren();
        for (int i = children.Count - 1; i >= 0; i--)
            if (children[i] is UIBase child) child.Show(playAnimation);
        OnView();
    }

    public override void Dispose()
    {
        if (this.uiStates == UIStatus.Success)
        {
            //enter异步正在执行过程中 关闭了UI 则不播放上一个动画的打开
            //先显示上一个UI 这样可以在_onDispose事件里面访问到当前显示的UI
            var lst = this.Parent?.GetChildren();
            if (lst?.FindLast(t => t is UIBase) == this)
            {
                for (int i = lst.Count - 2; i >= 0; i--)
                {
                    if (lst[i] is UIBase ui && !ui.Disposed && ui.onCompleted?.IsSucceeded == true)
                    {
                        if (!ui.isShow || ui.current?.showing == false)
                            ui.Show();
                        break;
                    }
                }
            }
        }

        try { base.Dispose(); }
        finally
        {
            onCompleted?.TryCancel();
            onTask?.TryCancel();
        }

        //先执行退出逻辑
        if (this.uiStates >= UIStatus.Success)
            this.OnExit();
    }
    public T GetParam<T>(int index)
    {
        if (_paramObjects != null && index < _paramObjects.Length)
            return (T)_paramObjects[index];
        return default;
    }

    protected virtual void OnAwake() { }//open 的时候立刻调用
    /// <summary>在加载资源前启动，和资源加载并行。此时控件尚未绑定，在 OnEnter 中使用控件。</summary>
    protected virtual STask OnTask()
    {
        return STask.Completed;
    }

    protected virtual void OnEnter() { }//UI加载完毕调用
    protected virtual void OnExit() { }//UI关闭调用

    protected virtual void OnShow() { }//UI每次重显示调用 包括第一次打开
    protected virtual void OnHide() { }//UI每次隐藏时调用 

    /// <summary>
    /// 刷新已显示的界面。
    /// </summary>
    protected virtual void OnView() { }//UI刷新

    internal void RefreshView()
    {
        if (Disposed || !isShow || uiStates != UIStatus.Success || current?.showing == false) return;
        OnView();
        if (!Disposed && isShow) RefreshChildren();
    }

    protected abstract void Binding();//UI元件绑定

    public sealed override bool EventEnable { get => base.EventEnable && isShow; set => base.EventEnable = value; }
    public sealed override bool TimerEnable { get => base.TimerEnable && isShow; set => base.TimerEnable = value; }
    public sealed override void AddChild(SObject child) => base.AddChild(child);
    public sealed override int GetChildIndex(SObject child) => base.GetChildIndex(child);
    public sealed override void Remove(SObject child) => base.Remove(child);
    public sealed override bool Enable { get => base.Enable; set => base.Enable = value; }
}
