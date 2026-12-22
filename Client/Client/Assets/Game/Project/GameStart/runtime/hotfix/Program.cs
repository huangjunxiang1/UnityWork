using Event;
using System;
using System.Collections.Generic;
using UnityEngine;

public static class Program
{
    public async static void Main()
    {
#if DebugEnable
        const bool compiledDebug = true;
#else
        const bool compiledDebug = false;
#endif
        if (!Application.isEditor && GameStart.Inst.Runtime == CodeRuntime.Assembly &&
            (compiledDebug != SSetting.CoreSetting.Debug || compiledDebug != GameStart.Inst.Debug))
            throw new InvalidOperationException("启动场景、主包和热更代码的 DebugEnable 设置不一致。");
        long tick = DateTime.Now.Ticks;
        List<Type> types = Types.ReflectionAllTypes();
        Game.Initialize(types);

        long tick2 = DateTime.Now.Ticks;
        Loger.Info("框架初始化成功");
        Loger.Info($"耗时:{(tick2 - tick) / 10000}ms");

        await Resources.UnloadUnusedAssets().AsTask();
        DG.Tweening.DOTween.Init();
        Application.targetFrameRate = -1;
        await Game.Event.RunEventAsync(new EC_GamePrepare());

        long tick3 = DateTime.Now.Ticks;
        Loger.Info("游戏初始化成功");
        Loger.Info($"耗时:{(tick3 - tick2) / 10000}ms");

        // 通知已注册的模块测试，Unity Test Runner 测试由编辑器单独执行。
        if (GameStart.Inst.Debug)
        {
            long tick4 = DateTime.Now.Ticks;
            Game.Event.RunEvent(new EC_RunModuleTests());
            Loger.Info("已派发模块测试事件");
            Loger.Info($"耗时:{(tick4 - tick3) / 10000}ms");
        }

        await Game.Event.RunEventAsync(new EC_GameStart());
    }

}

