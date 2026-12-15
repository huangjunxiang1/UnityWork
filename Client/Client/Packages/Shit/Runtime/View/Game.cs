using Core;
using Event;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using UnityEngine;

[SkipSetChangeFlag]
public sealed class World : STree
{
    public World() : base()
    {
        gameObject = new("World");
        if (Application.isPlaying)
        {
            GameObject.DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<OnBeforeUpdate>();
            gameObject.AddComponent<OnUpdate>();
        }
        else
            gameObject.hideFlags |= HideFlags.HideInHierarchy;
        transform = gameObject.transform;
    }
    public GameObject gameObject { get; private set; }
    public Transform transform { get; private set; }

    public override void Dispose()
    {
        base.Dispose();
        GameObject.DestroyImmediate(gameObject);
    }
}

public sealed class Game : SCore<Game>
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
        Event.RunEvent(new EC_QuitGame());
    }
#endif
    public static World World { get; private set; }
    public static SocketManager Socket { get; private set; }
    public static DataManager Data { get; private set; }
    public static Scene Scene { get; private set; }
    public static UIManager UI { get; private set; }
    public static SLoader Loader { get; private set; }

    public static void Initialize(List<Type> types)
    {
        InitializeCore(types);
        World = new();
        World.Initialize();
        Socket = new();
        Data = new();
        Loader = new("Game");
        World.AddChild(UI = new());

        Event.RunEvent(new EC_ClientLanucher());
    }
    public static void Close()
    {
        if (World == null) return;
        UnInitialize();
        var w = World;
        World = null;
        transition = null;
        try { w.Dispose(); }
        finally
        {
            Scene = null;
            Loader.Dispose();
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
            UI.CloseUI();
            await Event.RunEventAsync(new EC_OutScene());
            if (transition != request) return;

            var loaded = await Loader.LoadSceneAsync(attr.AssetPath);
            await Awaitable.NextFrameAsync();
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
            await Event.RunEventAsync(new EC_InScene());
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
