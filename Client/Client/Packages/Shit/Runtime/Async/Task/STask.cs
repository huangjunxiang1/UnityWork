using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

public enum STaskStatus { Pending, Succeeded, Faulted, Canceled }

[AsyncMethodBuilder(typeof(STaskBuilder))]
public class STask : ICriticalNotifyCompletion, IDispose
{
    readonly object gate = new();
    volatile STaskStatus status;
    ExceptionDispatchInfo error;
    Action continuations;

    public STask() { }
    public STask(object tag) => Tag = tag;
    public STask(Task warpTask)
    {
        WarpTask = warpTask ?? throw new ArgumentNullException(nameof(warpTask));
        Observe(warpTask);
    }

    public object Tag { get; }
    public Task WarpTask { get; protected set; }
    public STaskStatus Status => status;
    public bool IsCompleted => status != STaskStatus.Pending;
    public bool IsSucceeded => status == STaskStatus.Succeeded;
    public bool IsCanceled => status == STaskStatus.Canceled;
    public bool IsFaulted => status == STaskStatus.Faulted;
    public Exception Exception => error?.SourceException;
    // Compatibility with IDispose. Use Status to distinguish outcomes.
    public bool Disposed => IsCompleted;
    public bool AutoCancel { get; private set; }
    public IDispose Target { get; private set; }
    public STask MakeAutoCancel(bool autoCancel = true)
    {
        AutoCancel = autoCancel;
        return this;
    }
    public static STask Completed { get; } = new STask { status = STaskStatus.Succeeded };

    public STask GetAwaiter() => this;
    public void GetResult()
    {
        var state = status;
        if (state == STaskStatus.Pending) throw new InvalidOperationException("STask is still pending.");
        if (state == STaskStatus.Canceled && error == null) throw new OperationCanceledException();
        error?.Throw();
    }

    public void TryCancel() => Finish(STaskStatus.Canceled);
    public void Dispose() => TryCancel();
    public void TrySetResult() => Finish(STaskStatus.Succeeded);
    public virtual void TrySetResult(object result) => TrySetResult();
    public void SetException(Exception exception)
    {
        if (exception == null) throw new ArgumentNullException(nameof(exception));
        Finish(exception is OperationCanceledException ? STaskStatus.Canceled : STaskStatus.Faulted, exception);
    }

    private protected bool Finish(STaskStatus outcome, Exception failure = null, Action publish = null)
    {
        Action callbacks;
        lock (gate)
        {
            if (IsCompleted) return false;
            publish?.Invoke();
            if (failure != null) error = ExceptionDispatchInfo.Capture(failure);
            status = outcome;
            callbacks = continuations;
            continuations = null;
        }
        if (callbacks != null)
        {
            foreach (Action callback in callbacks.GetInvocationList())
            {
                try { callback(); }
                catch (Exception ex) { Loger.Error(ex.ToString()); }
            }
        }
        return true;
    }

    void Register(Action callback)
    {
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        lock (gate)
        {
            if (!IsCompleted)
            {
                continuations += callback;
                return;
            }
        }
        callback();
    }

    void INotifyCompletion.OnCompleted(Action callback) => Register(callback);
    void ICriticalNotifyCompletion.UnsafeOnCompleted(Action callback) => Register(callback);

    // Existing AddEvent users bind success actions such as showing a loaded window.
    public void AddEvent(Action callback)
    {
        if (callback != null) Register(() => { if (IsSucceeded) callback(); });
    }

    public void Forget() => Register(() =>
    {
        if (IsFaulted) Loger.Error(Exception.ToString());
    });

    async void Observe(Task task)
    {
        try { await task; TrySetResult(); }
        catch (Exception ex) { SetException(ex); }
    }

    public static STask SyncMainThread()
    {
        STask task = new();
        Game.ThreadSync.Post(static s => ((STask)s).TrySetResult(), task);
        return task;
    }

    public static STask All(params STask[] tasks) => All(tasks, false);
    public static async STask All(IEnumerable<STask> itor, bool toArray = true)
    {
        if (itor == null) return;
        ExceptionDispatchInfo failure = null;
        foreach (var task in toArray ? itor.ToArray() : itor)
        {
            try { await task; }
            catch (Exception ex)
            {
                if (failure == null || failure.SourceException is OperationCanceledException)
                    failure = ExceptionDispatchInfo.Capture(ex);
            }
        }
        failure?.Throw();
    }

    public static STask<T[]> All<T>(params STask<T>[] tasks) => All<T>(tasks, false);
    public static async STask<T[]> All<T>(IEnumerable<STask<T>> itor, bool toArray = true)
    {
        if (itor == null) return Array.Empty<T>();
        var tasks = !toArray && itor is IList<STask<T>> list ? list : itor.ToArray();
        await All((IEnumerable<STask>)tasks, false);
        var result = new T[tasks.Count];
        for (int i = 0; i < result.Length; i++) result[i] = tasks[i].GetResult();
        return result;
    }

    public static STask Any(params STask[] tasks) => Any(tasks, false);
    public static STask Any(IEnumerable<STask> itor, bool toArray = true) =>
        Race(itor, new STask(), false, toArray);
    public static STask<T> Any<T>(params STask<T>[] tasks) => Any<T>(tasks, false);
    public static STask<T> Any<T>(IEnumerable<STask<T>> itor, bool toArray = true) =>
        Race(itor, new STask<T>(), false, toArray);

    public static STask AnyAfterCancel(params STask[] tasks) => AnyAfterCancel(tasks, false);
    public static STask AnyAfterCancel(IEnumerable<STask> itor, bool toArray = true) =>
        Race(itor, new STask(), true, toArray);
    public static STask<T> AnyAfterCancel<T>(params STask<T>[] tasks) => AnyAfterCancel<T>(tasks, false);
    public static STask<T> AnyAfterCancel<T>(IEnumerable<STask<T>> itor, bool toArray = true) =>
        Race(itor, new STask<T>(), true, toArray);

    void Unregister(Action callback)
    {
        lock (gate) continuations -= callback;
    }

    internal virtual object ResultObject => null;

    static TTask Race<TTask>(IEnumerable<TTask> source, TTask waiter, bool cancelRest, bool snapshot)
        where TTask : STask
    {
        var tasks = source == null ? Array.Empty<TTask>() :
            !snapshot && source is TTask[] array ? array : source.ToArray();
        if (tasks.Length == 0) { waiter.TrySetResult(); return waiter; }
        if (Array.Exists(tasks, t => t == null)) throw new ArgumentException("Null task.", nameof(source));
        var callbacks = new Action[tasks.Length];
        waiter.Register(() =>
        {
            for (int i = 0; i < tasks.Length; i++)
            {
                if (callbacks[i] != null) tasks[i].Unregister(callbacks[i]);
                if (cancelRest) tasks[i].TryCancel();
            }
        });
        for (int i = 0; i < tasks.Length && !waiter.IsCompleted; i++)
        {
            var task = tasks[i];
            Action callback = callbacks[i] = () =>
            {
                if (task.IsCanceled) waiter.TryCancel();
                else if (task.IsFaulted) waiter.SetException(task.Exception);
                else waiter.TrySetResult(task.ResultObject);
            };
            task.Register(callback);
            if (waiter.IsCompleted) task.Unregister(callback);
        }
        return waiter;
    }
}
