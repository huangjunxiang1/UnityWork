Shader "Login/OrbitEmission"
{
    Properties { [HDR] _EmissionColor ("Emission", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _EmissionColor;
            CBUFFER_END
            float4 vert(float3 pos : POSITION) : SV_POSITION { return TransformObjectToHClip(pos); }
            half4 frag() : SV_Target { return half4(_EmissionColor.rgb * 2.4, 1); }
            ENDHLSL
        }
    }
}
