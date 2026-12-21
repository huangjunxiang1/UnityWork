using Core;

using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;

static class _main
{
    internal static STree Root { get; private set; }

    [Test]
    public static void test()
    {
        List<Type> types = new();
        types.AddRange(typeof(Game).Assembly.GetTypes());
        types.AddRange(typeof(_main).Assembly.GetTypes());
        Game.Initialize(types);
        Root = new STree();
        Root.Initialize();
        try
        {
            TypeLstCheck.test();
            EcsSystem.test();
            EventTest.Test();
            foreach (bool boxed in new[] { false, true })
                foreach (bool awaitDispatch in new[] { false, true })
                    EventDispatchTests.WaitForListener(boxed, awaitDispatch);
            STaskTest.test();
        }
        finally
        {
            Root.Dispose();
            Root = null;
            Game.Close();
        }
    }
}
