using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

[AsyncMethodBuilder(typeof(STaskBuilder1<>))]
public sealed class STask<T> : STask
{
    T result;
    public STask() { }
    public STask(object tag) : base(tag) { }
    public STask(Task<T> warpTask)
    {
        base.WarpTask = warpTask ?? throw new ArgumentNullException(nameof(warpTask));
        Observe(warpTask);
    }

    public new Task<T> WarpTask => (Task<T>)base.WarpTask;
    public new STask<T> GetAwaiter() => this;
    public new T GetResult()
    {
        base.GetResult();
        return result;
    }

    internal override object ResultObject => result;
    public void TrySetResult(T value) => Finish(STaskStatus.Succeeded, publish: () => result = value);
    public override void TrySetResult(object value)
    {
        if (IsCompleted) return;
        if (value == null) TrySetResult(default(T));
        else if (value is T typed) TrySetResult(typed);
        else SetException(new InvalidCastException($"Expected {typeof(T)}, received {value.GetType()}."));
    }

    public new STask<T> MakeAutoCancel(bool autoCancel = true)
    {
        base.MakeAutoCancel(autoCancel);
        return this;
    }

    async void Observe(Task<T> task)
    {
        try { TrySetResult(await task); }
        catch (Exception ex) { SetException(ex); }
    }
}
