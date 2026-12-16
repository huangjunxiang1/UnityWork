using Core;
using Event;
using System;
using System.Collections.Generic;
using System.Threading;

public sealed partial class Game
{
    public static SynchronizationContext ThreadSync { get; private set; }
    public static EventSystem Event { get; private set; }
    public static STimer Timer { get; } = new();
    public static ObjectManager ObjectManager { get; } = new();
    public static Types Types { get; } = new();
    public static float DeltaTime { get; private set; }
    public static bool IsInitialized { get; private set; }
    static bool closing;
    internal static SSystem System { get; private set; }

    public static void Initialize(List<Type> types)
    {
        if (IsInitialized) throw new InvalidOperationException("Game is already initialized.");
        Checker.Check(types);
        ThreadSync = SynchronizationContext.Current;
        Event = new();
        System = new();

        var methods = Types.Parse(types);
        Event.Load(methods);
        Timer.Load(methods);
        System.Load(methods);
        IsInitialized = true;
        Event.RunEvent(new EC_Initialize());
    }

    public static void Close()
    {
        if (!IsInitialized || closing) return;
        closing = true;
        try { Event.RunEvent(new EC_GameQuit()); }
        finally
        {
            IsInitialized = false;
            closing = false;
        }
    }

    public static void BeforeUpdate(float time)
    {
        DeltaTime = time;
        System.beforeUpdate();
    }

    public static void Update()
    {
        System.update();
        Timer.Update(DeltaTime);
    }

    public static void LateUpdate()
    {
        System.lateUpdate();
        Event.LateUpdate();
        ObjectManager.LateUpdate();
    }
}
