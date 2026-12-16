using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

[Scene(AssetAddresses.Res.ShareAssets.scene_Empty)]
[System.ComponentModel.DisplayName("林海星标")]
[System.ComponentModel.Description("穿过林地采集木材，点亮三座星标")]
class WorldScene : Scene
{
    public GameObject hex;
    ComputeShader_GridCulling gridCulling;
    GPUInstanceRender tree_render;
    GPUInstanceRender wall_render;
    SGameObject player;
    LockingCamera playerCamera;
    TUIWorld hud;
    internal SurveyRoute Survey { get; private set; }
    public override void OnEnter()
    {
        player = new() { ActorId = 1 };
        Game.Scene.AddChild(player);
        player.GameObject.gameRoot.transform.SetParent(root.transform, false);
        CreateEnvironment(player.GameObject.gameRoot);
        player.GameObject.LoadGameObject(AssetAddresses.Res.Module.World_chan);
        player.AddComponent<PlayerComponent>().scene = this;
        player.AddComponent<MoveComponent>();
        player.KV.Set((int)KType.MoveSpeed, 5, (int)KSource.Base);
        player.KV.Set((int)KType.RotateSpeed, 20, (int)KSource.Base);

        hex = this.Loader.LoadGameObject(AssetAddresses.Res.Module.World_hex);
        hex.transform.SetParent(root.transform, false);

        wall_render = new GPUInstanceRender(root.transform, new[] { Loader.LoadGameObject(AssetAddresses.Res.Module.World_hex2) }, viewEnable: true, maxInstance: ((WorldGrid.CellCount - 1) / 32 + 1) * 32 * 9);
        this.AddChild(wall_render);
        gridCulling = new();
        gridCulling.wall_args = wall_render.ArgsBuffer;
        gridCulling.wall_Visible = wall_render.VisibleBuffer;
        gridCulling.wall_datas = wall_render.GetOrCreateBuffer<float2>(ShaderProperties.Shader_Graphs_Hex2Lit.PT_wall_datas);

        List<GameObject> lst = new();
        for (int i = 0; i < GPUConstDefine.Tree_TypeCount; i++)
        {
            for (int j = 0; j < GPUConstDefine.Tree_StyleCount; j++)
                lst.Add(Game.Scene.Loader.LoadGameObject(AssetAddresses.Res.Module.fmt_World_Tree($"{i + 1}_{j + 1}")));
        }
        //单位格子最多3个树
        tree_render = new GPUInstanceRender(root.transform, lst, viewEnable: true, maxInstance: ((WorldGrid.CellCount * 3 - 1) / 32 + 1) * 32 * 9);
        gridCulling.tree_args = tree_render.ArgsBuffer;
        gridCulling.tree_Visible = tree_render.VisibleBuffer;
        gridCulling.tree_datas = tree_render.GetOrCreateBuffer<float2>(ShaderProperties.Shader_Graphs_TreeLit.PT_tree_datas);
        this.AddChild(tree_render);

        gridCulling.maxBatchInstance = tree_render.MaxInstance;

        var start = WorldGrid.GetCell(player.Transform.position.xz);
        CreateRoundGrid(WorldGrid.GetQuadCenterGrid(start),start);
        GridChange(start);
        Survey = new SurveyRoute(root.transform, Loader.Load<Material>(AssetAddresses.Res.Module.World_SurveySurface));
        hud = Game.UI.Open<TUIWorld>(player);
    }

    void CreateEnvironment(GameObject target)
    {
        var sun = new GameObject("Directional Light").AddComponent<Light>();
        sun.transform.SetParent(root.transform, false);
        sun.type = LightType.Directional;
        sun.color = new Color(1f, .87f, .70f);
        sun.intensity = 1f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        var volume = new GameObject("World Volume").AddComponent<Volume>();
        volume.transform.SetParent(root.transform, false);
        volume.isGlobal = true;
        volume.sharedProfile = Loader.Load<VolumeProfile>(AssetAddresses.Res.Module.World_WorldVolume);

        var output = Camera.main;
        if (!output)
        {
            output = new GameObject("Main Camera").AddComponent<Camera>();
            output.transform.SetParent(root.transform, false);
            output.tag = "MainCamera";
            if (!UnityEngine.Object.FindAnyObjectByType<AudioListener>()) output.gameObject.AddComponent<AudioListener>();
        }
        if (!output.TryGetComponent<CinemachineBrain>(out var brain))
        {
            brain = output.gameObject.AddComponent<CinemachineBrain>();
            brain.LensModeOverride.Enabled = true;
        }

        var view = new GameObject("World Camera").AddComponent<CinemachineCamera>();
        view.transform.SetParent(root.transform, false);
        view.Priority = 100;
        view.Lens.ModeOverride = LensSettings.OverrideModes.Perspective;
        view.Lens.FieldOfView = 60;
        view.Lens.FarClipPlane = 5000;
        var follow = view.gameObject.AddComponent<CinemachineFollow>();
        follow.FollowOffset = new Vector3(0, 12f, -9.4f);
        follow.TrackerSettings.BindingMode = Unity.Cinemachine.TargetTracking.BindingMode.WorldSpace;
        follow.TrackerSettings.PositionDamping = Vector3.zero;
        view.gameObject.AddComponent<CinemachineHardLookAt>();
        playerCamera = new LockingCamera(brain, view);
        BaseCamera.SetCamera(playerCamera);
        playerCamera.Init(target);
        playerCamera.EnableCamera();
    }

    public override void Dispose()
    {
        if (hud != null && !hud.Disposed) hud.Dispose();
        Survey?.Dispose();
        playerCamera?.Dispose();
        base.Dispose();
        gridCulling?.Dispose();
    }
    [Timer(0, -1)]
    void update()
    {
        if (Survey == null || player == null) return;
        Survey.Tick();
        if (player.GameObject.gameObject)
            player.GameObject.gameObject.transform.localPosition = Vector3.up * Survey.DeckHeight(player.Transform.position);
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.eKey.wasPressedThisFrame && Survey.Light(player.Transform.position))
            Game.Event.RunEvent(new EC_WorldResourcesChanged());
        if (keyboard.kKey.wasPressedThisFrame)
        {
            int2 xy = WorldGrid.GetCell(player.Transform.position.xz);
            this.SetWall(xy, !keyboard.leftAltKey.isPressed);
        }
        if (keyboard.lKey.wasPressedThisFrame)
        {
            int2 xy = WorldGrid.GetCell(player.Transform.position.xz);
            this.Logging(xy);
        }
    }

    public void CreateRoundGrid(int2 center, int2 xy)
    {
        // Three quads per axis are loaded. Include one extra cell for the canopy overhang.
        int2 halfExtent = WorldGrid.Size + WorldGrid.HalfSize + 1;
        Vector3 minimum = WorldGrid.GetPosition(center-halfExtent);
        Vector3 maximum = WorldGrid.GetPosition(center+halfExtent);
        minimum.y = -1f;
        maximum.y = 12f;
        var bounds = new Bounds();
        bounds.SetMinMax(minimum,maximum);
        tree_render.SetWorldBounds(bounds);
        wall_render.SetWorldBounds(bounds);
        WorldData.Inst.CopyTreeVisibleToGraphicsBuffer(tree_render.VisibleBuffer, xy);
        WorldData.Inst.CopyWallVisibleToGraphicsBuffer(wall_render.VisibleBuffer, xy);
    }
    public void GridChange(int2 xy)
    {
        gridCulling.playerPos_xy = xy;
        gridCulling.Culling_DispatchThreadXYZ();
        hex.transform.position = WorldGrid.GetPosition(xy);
    }
    static bool HasTree(int2 grid)
    {
        float2 pos = WorldGrid.GetPosition(grid).xz;
        // Match the streambank cleared by GridCulling before granting wood here.
        if (math.abs(pos.x + 5.7f - 2.6f * math.sin(pos.y * .22f) - .9f * math.sin(pos.y * .59f)) <= 1.8f)
            return false;
        float height = noise.snoise(pos * GPUConstDefine.Define_World_Scale);
        return height > 0 && !SurveyRoute.IsClearing(pos.x, pos.y) && maths.random_uint2Touint((uint2)grid) % 100 < 49;
    }

    public void Logging(int2 xy)
    {
        if (!HasTree(xy))
            return;
        if (!WorldData.Inst.Logging(xy))
            return;
        WorldData.Inst.CopyTreeVisibleToGraphicsBuffer(tree_render.VisibleBuffer, xy);
        gridCulling.Culling_DispatchThreadXYZ();
    }
    public void SetWall(int2 xy, bool visible)
    {
        if (!WorldData.Inst.SetWall(xy, visible))
            return;
        WorldData.Inst.CopyWallVisibleToGraphicsBuffer(wall_render.VisibleBuffer, xy);
        gridCulling.Culling_DispatchThreadXYZ();
    }
}
