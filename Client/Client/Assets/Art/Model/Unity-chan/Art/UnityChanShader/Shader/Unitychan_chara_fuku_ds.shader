Shader "UnityChan/Clothing - Double-sided"
{
	Properties
	{
		_Color ("Main Color", Color) = (1, 1, 1, 1)
		_ShadowColor ("Shadow Color", Color) = (0.8, 0.8, 1, 1)
		_SpecularPower ("Specular Power", Float) = 20
		_EdgeThickness ("Outline Thickness", Float) = 1
				
		_MainTex ("Diffuse", 2D) = "white" {}
		_FalloffSampler ("Falloff Control", 2D) = "white" {}
		_RimLightSampler ("RimLight Control", 2D) = "white" {}
		_SpecularReflectionSampler ("Specular / Reflection Mask", 2D) = "white" {}
		_EnvMapSampler ("Environment Map", 2D) = "" {} 
		_NormalMapSampler ("Normal Map", 2D) = "" {} 
	}

	SubShader
	{
		Tags
		{
			"RenderType"="Opaque"
			"Queue"="Geometry"
			"RenderPipeline"="UniversalPipeline"
		}		

		Pass
		{
			Tags { "LightMode"="UniversalForwardOnly" }
			Cull Off
			ZTest LEqual
HLSLPROGRAM
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
#pragma target 3.5
#pragma vertex vert
#pragma fragment frag
#include "CharaInput.hlsl"
#define ENABLE_NORMAL_MAP
#include "CharaMain.cg"
ENDHLSL
		}

		Pass
		{
			Tags { "LightMode"="SRPDefaultUnlit" }
			Cull Front
			ZTest Less
HLSLPROGRAM
#pragma target 3.5
#pragma vertex vert
#pragma fragment frag
#include "CharaInput.hlsl"
#include "CharaOutline.cg"
ENDHLSL
		}

	}

	FallBack "Transparent/Cutout/Diffuse"
}
