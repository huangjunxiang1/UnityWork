Shader "UnityChan/Eye - Transparent"
{
	Properties
	{
		_Color ("Main Color", Color) = (1, 1, 1, 1)
		_ShadowColor ("Shadow Color", Color) = (0.8, 0.8, 1, 1)
		
		_MainTex ("Diffuse", 2D) = "white" {}
		_FalloffSampler ("Falloff Control", 2D) = "white" {}
		_RimLightSampler ("RimLight Control", 2D) = "white" {}
	}

	SubShader
	{
		Blend SrcAlpha OneMinusSrcAlpha, One One 
		Tags
		{
			"Queue"="Geometry+1" // Transparent+1"
			"IgnoreProjector"="True"
			"RenderType"="Overlay"
			"RenderPipeline"="UniversalPipeline"
		}

		Pass
		{
			Tags { "LightMode"="UniversalForwardOnly" }
			Cull Back
			ZTest LEqual
HLSLPROGRAM
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
#pragma target 3.5
#pragma vertex vert
#pragma fragment frag
#include "CharaInput.hlsl"
#include "CharaSkin.cg"
ENDHLSL
		}
	}

	FallBack "Transparent/Cutout/Diffuse"
}
