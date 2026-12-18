using Event;
using System;
using System.Linq;
using UnityEngine;

public sealed partial class Game
{
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    static void Init()
    {
        UnityEditor.Compilation.CompilationPipeline.compilationFinished -= Reload;
        UnityEditor.Compilation.CompilationPipeline.compilationFinished += Reload;
    }
    static void Reload(object o)
    {
        if (World == null) return;
        Close();
    }
#endif
    public static World World { get; private set; }
    public static DataManager Data { get; private set; }
    public static Scene Scene { get; private set; }
    public static SLoader Loader { get; private set; }

    [Event(-1000)]
    static void InitializeUnity(EC_Initialize _)
    {
        World = new();
        World.Initialize();
        Data = new();
        Loader = new("Game");
#if UNITY_EDITOR
        UnityTrace.WorldGraphAccessTrace.ReadRoot = () => World?.gameObject != null ? (World, Data) : default;
#endif
    }

    [Event(int.MaxValue)]
    static void CloseUnity(EC_GameQuit _)
    {
        if (World == null) return;
        var w = World;
        World = null;
#if UNITY_EDITOR
        UnityTrace.WorldGraphAccessTrace.ReadRoot = null;
#endif
        transition = null;
        try { w.Dispose(); }
        finally
        {
            Scene = null;
            try { Event.RunEvent(new EC_WorldDisposed()); }
            finally
            {
                var loader = Loader;
                Loader = null;
                Data = null;
                loader?.Dispose();
            }
        }
    }

    static object transition;
    public static bool IsChangingScene => transition != null;

    public static async STask InScene<T>(params object[] os) where T : Scene, new()
    {
        var attr = typeof(T).GetCustomAttributes(typeof(SceneAttribute), true).FirstOrDefault() as SceneAttribute ?? throw new Exception($"Scene {typeof(T).FullName} need SceneAttribute");
        if (string.IsNullOrEmpty(attr.AssetPath))
            throw new Exception($"Scene {typeof(T).FullName} SceneAttribute name is null or empty");

        if (transition != null)
        {
            Debug.LogWarning($"Scene change already in progress. Ignoring {typeof(T).Name}.");
            return;
        }

        var request = transition = new object();
        T entering = null;
        try
        {
            Scene?.Dispose();
            Scene = null;
            await Event.RunEventAsync(new EC_SceneTransitionStarted());
            if (transition != request) return;

            var loaded = await Loader.LoadSceneAsync(attr.AssetPath);
#if UNITY_2023_1_OR_NEWER
            await Awaitable.NextFrameAsync();
#else
            int loadedFrame = Time.frameCount;
            do { await global::System.Threading.Tasks.Task.Yield(); }
            while (Time.frameCount == loadedFrame && transition == request);
#endif
            if (transition != request) return;
            if (!loaded.IsValid() || !loaded.isLoaded)
                throw new InvalidOperationException($"Scene not ready: {attr.AssetPath}");

            entering = new T { _paramObjects = os };
            Scene = entering;
            World.AddChild(entering);
            if (transition != request || entering.Disposed) return;
            entering.OnEnter();
            if (transition != request || entering.Disposed) return;
            await entering.OnEnterAsync();
            if (transition != request || entering.Disposed) return;

            // Entry is complete. A failing event subscriber must not tear down the scene.
            entering = null;
            await Event.RunEventAsync(new EC_SceneEntered());
        }
        finally
        {
            if (transition == request)
            {
                if (entering != null && ReferenceEquals(Scene, entering))
                {
                    Scene = null;
                    try { if (!entering.Disposed) entering.Dispose(); }
                    catch (Exception error) { Debug.LogException(error); }
                }
                if (transition == request) transition = null;
            }
        }
    }
}
