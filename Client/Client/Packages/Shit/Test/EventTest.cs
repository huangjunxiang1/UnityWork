using System;
using System.Collections.Generic;
using System.Linq;
using Core;

// ========== 测试用事件类型 ==========
public class MyEvent { public int Id; }
public class EventA { }
public class EventB { }
public class EC_TestEvent { public string Data; }

// ========== 测试类：继承 Core.SObject ==========
public class EventTestClass : Core.SObject
{
    public static List<string> Log = new List<string>();

    // ---------- 字段测试（无需 EventType） ----------
    [Event(50, Channel = 1)]
    public static MyEvent StaticField_Type1;

    [Event(60, Channel = 2)]
    public MyEvent InstanceField_Type2;

    // ---------- 属性测试（无需 EventType） ----------
    [Event(70, Channel = 3)]
    public static MyEvent StaticProperty_Type3 { get; set; }

    [Event(80, Channel = 4)]
    public MyEvent InstanceProperty_Type4 { get; set; }

    // ---------- 静态方法（未注册，仅占位） ----------
    [Event(typeof(MyEvent))]
    public static void Static_NoParam_Default() => Log.Add("Static_NoParam_Default");
    [Event(typeof(MyEvent), 5)]
    public static void Static_NoParam_CustomSort() => Log.Add("Static_NoParam_CustomSort");
    [Event(1)] // 有参，无 EventType
    public static void Static_Param(MyEvent e) => Log.Add($"Static_Param Id={e.Id}");
    [Event(typeof(EventA), 1)]
    [Event(typeof(EventB), 2)]
    public static void Static_MultipleEvents() => Log.Add("Static_MultipleEvents");

    // ---------- 委托注册的目标方法（不需要标签） ----------
    public static void DelegateTarget(MyEvent e) => Log.Add($"DelegateTarget Id={e.Id}");

    // ---------- 基本实例方法（无参 + EventType） ----------
    [Event(typeof(MyEvent), Channel = 10)]
    public void Instance_NoParam_Default() => Log.Add("Instance_NoParam_Default");
    [Event(typeof(MyEvent), 7, Channel = 10)]
    public void Instance_NoParam_CustomSort() => Log.Add("Instance_NoParam_CustomSort");

    // ---------- 基本实例方法（有参，无 EventType） ----------
    [Event(1, Channel = 10)]
    public void Instance_Param(MyEvent e) => Log.Add($"Instance_Param Id={e.Id}");

    // ---------- 其他事件类型（有参，无 EventType） ----------
    [Event(20, Channel = 20)]
    public void OnTestEvent(EC_TestEvent e) => Log.Add($"OnTestEvent: {e.Data}");

    // ---------- EventHandler 中断测试 (Channel=30, 有参+无 EventType) ----------
    [Event(5, Channel = 30)]
    public static void BeforeBreak(MyEvent e, EventHandler handler) { handler.SetValue(123); Log.Add("BeforeBreak called, value set to 123"); }
    [Event(10, Channel = 30)]
    public static void BreakHandler(MyEvent e, EventHandler handler) { handler.BreakEvent(); handler.SetValue(999); Log.Add("BreakHandler called, value set to 999"); }
    [Event(20, Channel = 30)]
    public void AfterBreak(MyEvent e) => Log.Add("AfterBreak should not be called");

    // ---------- ActorId/gid 过滤 (Channel=40, 有参) ----------
    [Event(90, Channel = 40)]
    public void OnActorIdEvent(MyEvent e) => Log.Add($"ActorId_{ActorId}");
    [Event(91, Channel = 40)]
    public void OnGidEvent(MyEvent e) => Log.Add($"Gid_{gid}");

    // ---------- 组合测试：有参方法覆盖 Order, Channel, STask ----------
    [Event(100, Channel = 50)]
    public void Combo_SortOnly(MyEvent e) => Log.Add("Combo_SortOnly");

    [Event(101, Channel = 50)]
    public STask Combo_Sort_Queue(MyEvent e) { Log.Add("Combo_Sort_Queue"); return STask.Completed; }




    [Event(Channel = 50)]
    public STask Combo_QueueOnly(MyEvent e) { Log.Add("Combo_QueueOnly"); return STask.Completed; }


    [Event(Channel = 50)]
    public void Combo_Default(MyEvent e) => Log.Add("Combo_Default");

    // ---------- 无参方法组合 (仅含 Order, Channel, STask) ----------
    [Event(typeof(MyEvent), 200, Channel = 60)]
    public void NoParam_SortOnly() => Log.Add("NoParam_SortOnly");
    [Event(typeof(MyEvent), 201, Channel = 60)]
    public STask NoParam_Sort_Queue() { Log.Add("NoParam_Sort_Queue"); return STask.Completed; }
}

// ---------- 基类 ----------
public class BaseEventClass : Core.SObject
{
    [Event(Channel = 10)]
    public virtual void BaseMethod(MyEvent e) => EventTestClass.Log.Add("BaseMethod");
}
public class DerivedEventClass : BaseEventClass { }

// ---------- 辅助类 ----------
public class ManualHandlerClass : Core.SObject
{
    [Event(30, Channel = 10)]
    public void OnMyEvent(MyEvent e) => EventTestClass.Log.Add($"Manual_InstanceMethod Id={e.Id}");
}

internal static class EventTest
{
    public static void Test()
    {
        EventTestClass.Log.Clear();

        // 重置字段/属性
        EventTestClass.StaticField_Type1 = null;
        EventTestClass.StaticProperty_Type3 = null;
        var testObj = new EventTestClass();
        testObj.InstanceField_Type2 = null;
        testObj.InstanceProperty_Type4 = null;

        // ===== 注册阶段 =====
        _main.Root.AddChild(testObj);
        _main.Root.AddChild(new DerivedEventClass());
        _main.Root.AddChild(new ManualHandlerClass());

        // 委托注册（默认 Channel=0）
        Action<MyEvent> act = EventTestClass.DelegateTarget;
        Delegate act1 = (Action<MyEvent>)EventTestClass.DelegateTarget;
        Game.Event.RigisteEvent<MyEvent>(act, 0, 40);
        Game.Event.RigisteEvent(act1, 70, 41);

        // 用于 ActorId/gid 测试的对象
        var obj1 = new EventTestClass { ActorId = 1001 };
        var obj2 = new EventTestClass { ActorId = 2002 };
        _main.Root.AddChild(obj1);
        _main.Root.AddChild(obj2);

        // ===== 触发事件 =====
        // 1. 触发字段/属性对应的 Type (1,2,3,4)
        Game.Event.RunEvent(new MyEvent { Id = 100 }, channel: 1);
        Game.Event.RunEvent(new MyEvent { Id = 100 }, channel: 2);
        Game.Event.RunEvent(new MyEvent { Id = 100 }, channel: 3);
        Game.Event.RunEvent(new MyEvent { Id = 100 }, channel: 4);

        // 2. Channel=10 测试（基础排序、队列）
        Game.Event.RunEvent(new MyEvent { Id = 100 }, channel: 10);
        Game.Event.RunEvent(new EventA());   // 触发静态多事件（无Type，默认0）
        Game.Event.RunEvent(new EventB());
        Game.Event.RunEvent("hello");        // 触发静态字符串
        Game.Event.RunEvent(new EC_TestEvent { Data = "manual" }, channel: 20); // EC_TestEvent，Channel=20

        // 3. Channel=30 中断测试
        Game.Event.RunEvent(new MyEvent { Id = 200 }, channel: 30);

        // 4. Channel=40 ActorId/gid 过滤
        Game.Event.RunEvent(new MyEvent { Id = 300 }, actorId: 1001, channel: 40);
        Game.Event.RunEvent(new MyEvent { Id = 301 }, gid: obj1.gid, channel: 40);
        Game.Event.RunEvent(new MyEvent { Id = 302 }, channel: 40);

        // 5. Channel=50 组合测试（有参方法的各种属性排列）
        Game.Event.RunEvent(new MyEvent { Id = 400 }, channel: 50);

        // 6. Channel=60 无参方法组合测试
        Game.Event.RunEvent(new MyEvent { Id = 500 }, channel: 60);

        // 7. 额外触发 Channel=0 默认事件（用于验证委托和静态方法）
        Game.Event.RunEvent(new MyEvent { Id = 600 });
        Game.Event.RunEvent(new MyEvent { Id = 700 }, actorId: 70);

        Game.Event.RemoveEvent(act);
        Game.Event.RemoveEvent(act1);

        // ===== 验证 =====
        Verify(testObj, obj1, obj2);

        Console.WriteLine("✅ 所有测试通过！");
    }

    private static void Verify(EventTestClass instance, EventTestClass obj1, EventTestClass obj2)
    {
        var log = EventTestClass.Log;

        // ---------- 验证 Channel=10 顺序 ----------
        var type10Logs = log.Where(x => x.Contains("Instance_") || x == "BaseMethod" || x == "Manual_InstanceMethod Id=100").ToList();
        string[] expectedOrderType10 = {
            "Instance_NoParam_Default",          // Order 0
            "BaseMethod",                        // Order 0
            "Instance_Param Id=100",             // Order 1
            "Instance_NoParam_CustomSort",       // Order 7
            "Manual_InstanceMethod Id=100"       // Order 30
        };
        int pos = 0;
        foreach (var exp in expectedOrderType10)
        {
            string prefix = exp.Split(' ')[0];
            int found = type10Logs.FindIndex(pos, x => x.StartsWith(prefix));
            if (found == -1)
                throw new Exception($"Type10 顺序错误: 未找到 '{exp}'");
            pos = found + 1;
        }

        // ---------- 验证委托注册（在 Channel=0 事件中调用） ----------
        if (!log.Any(x => x == "DelegateTarget Id=600"))
            throw new Exception("委托注册未在 Channel=0 事件中被调用");
        if (!log.Any(x => x == "DelegateTarget Id=700"))
            throw new Exception("委托注册未在 Channel=70 事件中被调用");

        // ---------- 字段/属性赋值验证 (Channel=1,2,3,4) ----------
        if (EventTestClass.StaticField_Type1 == null || EventTestClass.StaticField_Type1.Id != 100)
            throw new Exception("StaticField_Type1 错误");
        if (instance.InstanceField_Type2 == null || instance.InstanceField_Type2.Id != 100)
            throw new Exception("InstanceField_Type2 错误");
        if (EventTestClass.StaticProperty_Type3 == null || EventTestClass.StaticProperty_Type3.Id != 100)
            throw new Exception("StaticProperty_Type3 错误");
        if (instance.InstanceProperty_Type4 == null || instance.InstanceProperty_Type4.Id != 100)
            throw new Exception("InstanceProperty_Type4 错误");

        // ---------- EC_TestEvent 测试 ----------
        if (!log.Any(x => x == "OnTestEvent: manual"))
            throw new Exception("OnTestEvent 未调用");

        // ---------- EventHandler 中断 (Channel=30) ----------
        if (!log.Any(x => x.Contains("BeforeBreak called")))
            throw new Exception("BeforeBreak 未调用");
        if (!log.Any(x => x.Contains("BreakHandler called")))
            throw new Exception("BreakHandler 未调用");
        if (log.Any(x => x == "AfterBreak should not be called"))
            throw new Exception("中断失败");

        // ---------- ActorId/gid 过滤 (Channel=40) ----------
        var actorLogs = log.Where(x => x.StartsWith("ActorId_")).ToList();
        if (actorLogs.Count != 5) // 1次actorId + 1次gid + 3次通用 = 5
            throw new Exception($"ActorId 日志数量错误: 期望 5，实际 {actorLogs.Count}");
        if (actorLogs.Count(x => x == "ActorId_1001") != 3)
            throw new Exception("ActorId_1001 出现次数错误（应为3）");
        if (actorLogs.Count(x => x == "ActorId_2002") != 1)
            throw new Exception("ActorId_2002 出现次数错误（应为1）");
        var gidLogs = log.Where(x => x.StartsWith("Gid_")).ToList();
        if (gidLogs.Count != 5)
            throw new Exception($"Gid 日志数量错误: 期望 5，实际 {gidLogs.Count}");
        string gid1 = $"Gid_{obj1.gid}";
        string gid2 = $"Gid_{obj2.gid}";
        if (gidLogs.Count(x => x == gid1) != 3)
            throw new Exception($"Gid_{obj1.gid} 出现次数错误（应为3）");
        if (gidLogs.Count(x => x == gid2) != 1)
            throw new Exception($"Gid_{obj2.gid} 出现次数错误（应为1）");

        // ---------- Channel=50 组合测试（有参方法） ----------
        string[] expectedCombo50 = {
            "Combo_Default",                // Order 0
            "Combo_SortOnly",               // Order 100
            "Combo_Sort_Queue",             // 101
            "Combo_QueueOnly",              // 0
        };
        foreach (var exp in expectedCombo50)
            if (!log.Any(x => x == exp))
                throw new Exception($"Type50 组合方法 '{exp}' 未调用");

        // ---------- Channel=60 无参组合测试 ----------
        string[] expectedCombo60 = {
            "NoParam_SortOnly",
            "NoParam_Sort_Queue"
        };
        foreach (var exp in expectedCombo60)
            if (!log.Any(x => x == exp))
                throw new Exception($"Type60 无参方法 '{exp}' 未调用");

        // ---------- 静态多事件验证 ----------
        if (!log.Any(x => x == "Static_MultipleEvents"))
            throw new Exception("Static_MultipleEvents 未调用");
    }
}
internal static class EventDispatchTests
{
    sealed class Signal { }

    public static void WaitForListener(bool boxed, bool awaitDispatch)
    {
        var bus = new Core.EventSystem();
        var gate = new STask();
        int calls = 0;
        bus.RigisteEvent((Func<Signal, STask>)(_ => gate), order: -1);
        bus.RigisteEvent<Signal>(_ => calls++);
        var signal = new Signal();
        STask completion = null;
        if (awaitDispatch)
            completion = boxed ? bus.RunEventAsync((object)signal) : bus.RunEventAsync(signal);
        else if (boxed) bus.RunEvent((object)signal);
        else bus.RunEvent(signal);

        NUnit.Framework.Assert.AreEqual(0, calls);
        if (awaitDispatch) NUnit.Framework.Assert.IsFalse(completion.IsCompleted);
        gate.TrySetResult();
        NUnit.Framework.Assert.AreEqual(1, calls);
        if (awaitDispatch) NUnit.Framework.Assert.IsTrue(completion.IsCompleted);
    }
}