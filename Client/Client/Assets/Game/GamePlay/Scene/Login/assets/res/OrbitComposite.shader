Shader "Hidden/Login/OrbitComposite"
{
    Properties { _MainTex ("Source", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex, _NearGlow, _MidGlow, _FarGlow;
        float4 _MainTex_TexelSize;

        float3 filter4(float2 uv, float radius)
        {
            float2 d = _MainTex_TexelSize.xy * radius;
            return (tex2D(_MainTex, uv+d).rgb + tex2D(_MainTex, uv-d).rgb +
                    tex2D(_MainTex, uv+float2(d.x,-d.y)).rgb +
                    tex2D(_MainTex, uv+float2(-d.x,d.y)).rgb) * .25;
        }

        float4 bright(v2f_img i) : SV_Target
        {
            float3 c = min(filter4(i.uv,.5), 10);
            float peak = max(c.r,max(c.g,c.b));
            return float4(c * smoothstep(.5,2.2,peak),1);
        }

        float4 blur(v2f_img i) : SV_Target
        {
            return float4((filter4(i.uv,1.35) + tex2D(_MainTex,i.uv).rgb)*.5,1);
        }

        float4 compose(v2f_img i) : SV_Target
        {
            float2 uv = i.uv;
            float3 src = filter4(uv,.35);
            float3 glow = tex2D(_NearGlow,uv).rgb*.13 + tex2D(_MidGlow,uv).rgb*.17
                        + tex2D(_FarGlow,uv).rgb*.12;
            float3 c = max(0,src*.52 + glow*.44);
            float3 color = saturate(c*(2.51*c+.03)/(c*(2.43*c+.59)+.14));
            float coverage = smoothstep(.0001,.018,max(src.r,max(src.g,src.b)));
            float alpha = max(coverage,max(color.r,max(color.g,color.b)));
            float fade = 1-smoothstep(.43,.5,length(uv-.5));
            return float4(color/max(alpha,.001),alpha*fade);
        }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment bright
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment blur
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment compose
            ENDCG
        }
    }
}
