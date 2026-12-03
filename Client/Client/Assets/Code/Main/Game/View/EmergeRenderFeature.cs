using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class EmergeRenderFeature : FullScreenPassRendererFeature
{
    public static Material ActiveMaterial { get; set; }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (!ActiveMaterial || renderingData.cameraData.camera != Camera.main) return;
        passMaterial = ActiveMaterial;
        base.AddRenderPasses(renderer, ref renderingData);
        passMaterial = null;
    }
}
