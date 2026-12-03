#if URP
using System;
using FairyGUI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if UNITY_6000_0_OR_NEWER
using UnityEngine.Rendering.RenderGraphModule;
#endif

public class FGUIURPRenderFeature : ScriptableRendererFeature
{
    [Serializable]
    class Setting
    {
        public RenderPassEvent Event = RenderPassEvent.AfterRenderingPostProcessing;
        public LayerMask LayerMask;
    }

    [SerializeField] Setting setting = new();
    FGUIURPRenderPass pass;
    Camera disabledStageCamera;

    public override void Create()
    {
#if UNITY_6000_0_OR_NEWER
        RenderPipelineManager.beginCameraRendering -= BeginCameraRendering;
        RenderPipelineManager.beginCameraRendering += BeginCameraRendering;
        RenderPipelineManager.endCameraRendering -= EndCameraRendering;
        RenderPipelineManager.endCameraRendering += EndCameraRendering;
#endif
        pass = new FGUIURPRenderPass { renderPassEvent = setting.Event };
    }

#if UNITY_6000_0_OR_NEWER
    void BeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (isActive && camera == Camera.main)
            pass.SetContext(context, camera);
    }

    void EndCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        pass.ClearContext(camera);
        if (!isActive)
            RestoreStageCamera();
    }
#endif

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var camera = renderingData.cameraData.camera;
        var stage = StageCamera.main;
        if (!Application.isPlaying || camera.cameraType != CameraType.Game || camera != Camera.main || !stage || stage == camera)
            return;

        var data = camera.GetComponent<UniversalAdditionalCameraData>();
        if (data && data.cameraStack?.Contains(stage) == true)
        {
            RestoreStageCamera();
            return;
        }

        int layerMask = setting.LayerMask.value;
        if (layerMask == 0)
            layerMask = stage.cullingMask;
        if (!pass.Setup(stage, layerMask))
            return;

        if (disabledStageCamera != stage)
            RestoreStageCamera();
        if (stage.enabled)
        {
            disabledStageCamera = stage;
            stage.enabled = false;
        }

        renderer.EnqueuePass(pass);
    }

    void RestoreStageCamera()
    {
        if (disabledStageCamera)
            disabledStageCamera.enabled = true;
        disabledStageCamera = null;
    }

    protected override void Dispose(bool disposing)
    {
#if UNITY_6000_0_OR_NEWER
        RenderPipelineManager.beginCameraRendering -= BeginCameraRendering;
        RenderPipelineManager.endCameraRendering -= EndCameraRendering;
#endif
        RestoreStageCamera();
        base.Dispose(disposing);
    }

    class FGUIURPRenderPass : ScriptableRenderPass
    {
        static readonly ShaderTagId Unlit = new("SRPDefaultUnlit");
        static readonly ShaderTagId Forward = new("UniversalForward");
        static readonly ShaderTagId ForwardOnly = new("UniversalForwardOnly");
        readonly ProfilingSampler sampler = new(nameof(FGUIURPRenderPass));

        ScriptableCullingParameters cullingParameters;
        DrawingSettings drawingSettings;
        FilteringSettings filteringSettings;
        Matrix4x4 stageView;
        Matrix4x4 stageProjection;

        public bool Setup(Camera stage, int layerMask)
        {
            if (!stage.TryGetCullingParameters(out cullingParameters))
                return false;

            cullingParameters.cullingMask = (uint)layerMask;
            cullingParameters.cullingOptions &= ~(CullingOptions.OcclusionCull | CullingOptions.ShadowCasters);
            drawingSettings = new DrawingSettings(Unlit, new SortingSettings(stage)
            {
                criteria = SortingCriteria.CommonTransparent,
            });
            drawingSettings.SetShaderPassName(1, Forward);
            drawingSettings.SetShaderPassName(2, ForwardOnly);
            filteringSettings = new FilteringSettings(RenderQueueRange.transparent, layerMask);
            stageView = stage.worldToCameraMatrix;
            stageProjection = stage.projectionMatrix;
            return true;
        }

#if !UNITY_6000_0_OR_NEWER || FAIRYGUI_URP_LEGACY_PASS
#pragma warning disable CS0618, CS0672
        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            var culled = context.Cull(ref cullingParameters);
            var cameraData = renderingData.cameraData;
            var cmd = CommandBufferPool.Get();
            using (new ProfilingScope(cmd, sampler))
            {
                RenderingUtils.SetViewAndProjectionMatrices(cmd, stageView,
                    GL.GetGPUProjectionMatrix(stageProjection, cameraData.IsCameraProjectionMatrixFlipped()), false);
                context.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                var renderState = new RenderStateBlock(RenderStateMask.Depth)
                {
                    depthState = new DepthState(false, CompareFunction.Always),
                };
                context.DrawRenderers(culled, ref drawingSettings, ref filteringSettings, ref renderState);
                RenderingUtils.SetViewAndProjectionMatrices(cmd, cameraData.GetViewMatrix(),
                    cameraData.GetGPUProjectionMatrix(), false);
            }
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
#pragma warning restore CS0618, CS0672
#endif

#if UNITY_6000_0_OR_NEWER
        ScriptableRenderContext renderContext;
        Camera contextCamera;

        public void SetContext(ScriptableRenderContext context, Camera camera)
        {
            renderContext = context;
            contextCamera = camera;
        }

        public void ClearContext(Camera camera)
        {
            if (contextCamera != camera)
                return;
            contextCamera = null;
            renderContext = default;
        }

        class PassData
        {
            public RendererListHandle renderers;
            public Matrix4x4 stageView, stageProjection, cameraView, cameraProjection;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            if (contextCamera != cameraData.camera)
                return;

            var resources = frameData.Get<UniversalResourceData>();
            var color = resources.activeColorTexture;
            if (!color.IsValid())
                return;
            var culled = renderContext.Cull(ref cullingParameters);
            var desc = new RendererListParams(culled, drawingSettings, filteringSettings);
            var target = graph.GetRenderTargetInfo(color);
            var depth = graph.CreateTexture(new TextureDesc(target.width, target.height)
            {
                name = "FairyGUI Depth Stencil",
                depthBufferBits = DepthBits.Depth24,
                msaaSamples = (MSAASamples)target.msaaSamples,
                bindTextureMS = target.bindMS,
                clearBuffer = true,
            });
            bool intoTexture = !resources.isActiveTargetBackBuffer;

            using (var builder = graph.AddRasterRenderPass<PassData>(nameof(FGUIURPRenderPass), out var data, sampler))
            {
                data.renderers = graph.CreateRendererList(desc);
                data.stageView = stageView;
                data.stageProjection = GL.GetGPUProjectionMatrix(stageProjection, intoTexture);
                data.cameraView = cameraData.GetViewMatrix();
                data.cameraProjection = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), intoTexture);
                builder.UseRendererList(data.renderers);
                builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData passData, RasterGraphContext context) =>
                {
                    RenderingUtils.SetViewAndProjectionMatrices(context.cmd, passData.stageView, passData.stageProjection, false);
                    context.cmd.DrawRendererList(passData.renderers);
                    RenderingUtils.SetViewAndProjectionMatrices(context.cmd, passData.cameraView, passData.cameraProjection, false);
                });
            }
        }
#endif
    }
}
#endif
