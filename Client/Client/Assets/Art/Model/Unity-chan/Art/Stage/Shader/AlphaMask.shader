Shader "Custom/AlphaMask" {
	Properties {
		_MainTex ("Base (RGB)", 2D) = "white" {}
		_AlphaMask ("Mask (A)", 2D) = "white" {}
	}
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_AlphaMask); SAMPLER(sampler_AlphaMask);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _AlphaMask_ST;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float4 uv : TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = float4(TRANSFORM_TEX(v.uv, _MainTex), TRANSFORM_TEX(v.uv, _AlphaMask));
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                Light light = GetMainLight();
                half3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv.xy).rgb;
                half alpha = SAMPLE_TEXTURE2D(_AlphaMask, sampler_AlphaMask, i.uv.zw).a;
                clip(alpha - 0.0001h);
                return half4(albedo * light.color * saturate(dot(normalize(i.normalWS), light.direction)), alpha);
            }
            ENDHLSL
        }
    }
}
