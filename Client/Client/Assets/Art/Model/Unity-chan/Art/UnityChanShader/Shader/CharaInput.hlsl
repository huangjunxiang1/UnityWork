#ifndef UNITYCHAN_URP_INPUT_INCLUDED
#define UNITYCHAN_URP_INPUT_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _Color;
    float4 _ShadowColor;
    float4 _MainTex_ST;
    float _SpecularPower;
    float _EdgeThickness;
CBUFFER_END

struct CharaAttributes
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float4 tangent : TANGENT;
    float4 texcoord : TEXCOORD0;
};
#endif
