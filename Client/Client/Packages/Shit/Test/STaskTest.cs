using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

internal class STaskTest
{
    public static void test()
    {
        Array.Clear(array, 0, array.Length);
        wait1(0).Forget();
        wait1(1).Forget();
    }

    static async STask<int> Relay(STask<int> source) => await source;

    [NUnit.Framework.Test]
    public static void CompletionIsStable()
    {
        var source = new STask<int>();
        var first = Relay(source);
        var second = Relay(source);
        if (source.IsCompleted || first.IsCompleted) throw new Exception("Premature completion");
        source.TrySetResult(7);
        source.TryCancel();
        source.TrySetResult(8);
        if (!source.IsSucceeded || first.GetResult() != 7 || second.GetResult() != 7 ||
            Relay(source).GetResult() != 7) throw new Exception("Result changed or waiter lost");
    }

    [NUnit.Framework.Test]
    public static void CancellationResumesWaiters()
    {
        var source = new STask<int>();
        var waiting = Relay(source);
        source.TryCancel();
        if (!waiting.IsCompleted || !waiting.IsCanceled || !Relay(source).IsCanceled)
            throw new Exception("Cancellation did not propagate");
        try { waiting.GetResult(); }
        catch (OperationCanceledException) { return; }
        throw new Exception("Missing cancellation exception");
    }

    [NUnit.Framework.Test]
    public static void FaultPreservesException()
    {
        var source = new STask<int>();
        var waiting = Relay(source);
        var error = new InvalidOperationException("expected");
        source.SetException(error);
        if (!waiting.IsFaulted || Relay(source).Exception != error)
            throw new Exception("Fault did not propagate");
        try { waiting.GetResult(); }
        catch (InvalidOperationException ex) when (ex == error) { return; }
        throw new Exception("Missing original exception");
    }

    [NUnit.Framework.Test]
    public static void CombinatorsAndTaskBridge()
    {
        var first = new STask<int>();
        var second = new STask<int>();
        var any = STask.AnyAfterCancel(first, second);
        second.TrySetResult(42);
        if (!first.IsCanceled || any.GetResult() != 42) throw new Exception("Wrong race result");
        var wrapped = new STask<int>(Task.FromResult(9));
        var all = STask.All(wrapped, second).GetResult();
        if (all[0] != 9 || all[1] != 42) throw new Exception("Wrong result order");
        var failed = new STask<int>(Task.FromException<int>(new Exception("expected")));
        if (!STask.Any(failed, second).IsFaulted || !STask.All(first, failed).IsFaulted)
            throw new Exception("Lost failure");
    }

    static int[] array = new int[2];
    static async STask wait1(int index)
    {
        using (await STaskLocker.Lock(5))
        {
            await Task.Delay(500 - index * 100);
            array[index]++;
            if (index == 0)
            {
                if (array[1] != 0)
                    throw new Exception();
                else
                    Debug.Log("STaskTest succ " + index);
            }
            else if (index == 1)
            {
                if (array[0] != 1)
                    throw new Exception();
                else
                    Debug.Log("STaskTest succ " + index);
            }
        }
    }
}
