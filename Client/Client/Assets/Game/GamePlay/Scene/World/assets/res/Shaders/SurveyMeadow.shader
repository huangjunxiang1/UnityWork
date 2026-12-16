Shader "UnityWork/World/Survey Meadow"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "WorldGrid.hlsl"
            #include "SurveyTerrain.hlsl"
            struct Input { float4 positionOS : POSITION; };
            struct Output { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; };
            Output vert(Input v)
            {
                Output o;
                o.world = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.world);
                return o;
            }
            float hash(float2 p)
            {
                float3 h = frac(p.xyx * .1031);
                h += dot(h, h.yzx + 33.33);
                return frac((h.x + h.y) * h.z);
            }
            float noiseAt(float2 p)
            {
                float2 k = floor(p), t = smoothstep(0., 1., frac(p));
                return lerp(lerp(hash(k),hash(k+float2(1,0)),t.x),
                            lerp(hash(k+float2(0,1)),hash(k+1),t.x),t.y);
            }
            half4 frag(Output i) : SV_Target
            {
                float2 p = i.world.xz;
                float broad = noiseAt(p * .18) * .75 + noiseAt(p * .53) * .25;
                float blade = noiseAt(float2(p.x * 3.2 + p.y, p.y * 8.));
                float sun = smoothstep(.20,.86,broad + blade*.11);
                float3 grass = lerp(float3(.034,.128,.104),float3(.266,.411,.171),sun);
                // Patches of four-petalled flowers grow together along the clearings.
                float2 cell = floor(p*3.4), f = frac(p*3.4)-.5;
                f -= .42 * (float2(hash(cell),hash(cell+23.))-.5);
                float petal = length(f) - .095 - .042*cos(4.*atan2(f.y,f.x+1e-5));
                float flower = (1.-smoothstep(-.01,.035 + fwidth(p.x),petal))
                             * smoothstep(.48,.64,broad)*step(.56,hash(cell+16.));
                grass = lerp(grass, lerp(float3(.87,.56,.21),float3(.93,.82,.56),hash(cell+11.)),flower);
                // A meandering watercourse gives the survey route a landmark at walking height.
                float bank = SurveyStreamDistance(p) - (1.05+.5*noiseAt(p*.31));
                float ripple = sin(p.y*10.+p.x*2.+8.*noiseAt(p*1.35)-_Time.y*1.1);
                float shoal = smoothstep(-1.4,.02,bank);
                float3 water = lerp(float3(.025,.14,.19), float3(.13,.39,.34),shoal);
                water += float3(.14,.28,.24)*smoothstep(.91,.99,ripple)*smoothstep(.39,.68,noiseAt(p*2.3+_Time.y*.11));
                float pebble = noiseAt(p*8.);
                water+=shoal*float3(.12,.13,.07)*smoothstep(.68,.91,pebble);
                float3 ground = lerp(water,grass,smoothstep(-.06,.09,bank));
                ground = lerp(ground,float3(.58,.56,.30),.48*(1.-smoothstep(.04,.21,abs(bank))));
                // Subtle cell boundaries keep the logging/building grid legible.
                int2 grid = Hex_GetGridxy(p,HexWidth,0,0);
                float2 h = abs(p-Hex_GetPositon(grid,HexWidth,0,0).xz);
                float border = HexWidth*.5-max(h.x,dot(h,float2(.5,.8660254)));
                ground *= .89+.11*smoothstep(.003,.019+fwidth(p.x),border);
                float shadow = GetMainLight(TransformWorldToShadowCoord(i.world)).shadowAttenuation;
                ground *= lerp(float3(.53,.69,.78),float3(1.,1.,1.),shadow);
                return half4(ground,1.);
            }
            ENDHLSL
        }
    }
}
