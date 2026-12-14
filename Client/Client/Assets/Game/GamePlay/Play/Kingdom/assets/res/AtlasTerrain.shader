Shader "UnityWork/Kingdom/Atlas Terrain"
{
    Properties
    {
        [MainTexture] _BaseMap("Atlas",2D)="white"{}
        [HideInInspector] _Capital("Village centre",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
            float4 _Capital;
            CBUFFER_END
            struct Input { float4 positionOS:POSITION; float2 uv:TEXCOORD0; };
            struct Output { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float2 world:TEXCOORD1; };
            Output vert(Input v)
            {
                Output o;
                float3 w=TransformObjectToWorld(v.positionOS.xyz);
                o.pos=TransformWorldToHClip(w); o.world=w.xz; o.uv=v.uv; return o;
            }
            float hash(float2 p) { return frac(sin(dot(p,float2(73.13,37.9)))*4375.17); }
            float pigment(float2 p)
            {
                float2 cell=floor(p), f=smoothstep(0.,1.,frac(p));
                return lerp(lerp(hash(cell),hash(cell+float2(1,0)),f.x),
                            lerp(hash(cell+float2(0,1)),hash(cell+1),f.x),f.y);
            }
            float4 groundSwatch(float2 index)
            {
                float4 tile=SAMPLE_TEXTURE2D_LOD(_BaseMap,sampler_BaseMap,(index+.5)/1000.,0);
                float terrain=round(tile.a*255.);
                // River water is drawn along its continuous channel; retain silt beneath its banks.
                if(terrain==6) tile.rgb=float3(.28,.39,.25);
                return float4(tile.rgb,terrain==0 ? 1.:0.);
            }
            half4 frag(Output i):SV_Target
            {
                half4 tex=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv);
                float land=round(tex.a*255);
                float2 p=i.world;
                float wash=pigment(p*.26)*.65+pigment(p*.78)*.35;
                float2 grid=float2(p.x/1.5+.25,p.y/1.299038)+500.;
                grid+=(float2(pigment(p*.49),pigment(p*.51+15))-.5)*.44;
                float2 cellUV=floor(grid), blend=smoothstep(0.,1.,frac(grid));
                float4 region=lerp(lerp(groundSwatch(cellUV),groundSwatch(cellUV+float2(1,0)),blend.x),
                    lerp(groundSwatch(cellUV+float2(0,1)),groundSwatch(cellUV+1),blend.x),blend.y);
                tex.rgb=region.rgb;
                float meander=4.2+7.*sin(p.y*.056)+2.6*sin(p.y*.163+.4);
                float channel=abs(frac((p.x-meander)/88.+.5)*88.-44.)-1.65;
                float bank=min(channel, (.48-region.a)*3.);
                bank+=(pigment(p*1.8)-.5)*.15;
                float2 cell=floor(p*1.7);
                float2 q=frac(p*1.7)-.5;
                q.x+=.14*sin(cell.y+hash(cell));
                float mark=0;
                float fade=1-smoothstep(.09,.38,length(fwidth(p)));
                if(bank<0.)
                {
                    float wave=abs(q.y-.13*sin(p.x*3+_Time.y*.6));
                    float ink=(1-smoothstep(.015,.055,wave))*(1-smoothstep(.16,.33,abs(q.x)));
                    float current=sin(p.y*3.8+.8*p.x+wash*4.-_Time.y*.65);
                    float shallows = smoothstep(-1.15,-.02,bank);
                    tex.rgb=lerp(float3(.024,.138,.185),float3(.12,.41,.37),.3*wash+.65*shallows);
                    tex.rgb+=float3(.04,.11,.105)*(ink + smoothstep(.84,1.,current)*wash)*fade;
                    float edge=1.-smoothstep(.012,.078,abs(bank+.10+.036*sin(p.y*3.+_Time.y)));
                    tex.rgb+=float3(.25,.28,.19)*edge*.65;
                }
                else if (land==2)
                {
                    float crown=step(abs(q.x),(.30-q.y)*.35)*step(-.22,q.y)*step(q.y,.33);
                    float stem=step(abs(q.x),.025)*step(-.32,q.y)*step(q.y,-.09);
                    mark=max(crown,stem)*.16*smoothstep(.021,.07,fwidth(p.x));
                    tex.rgb+=float3(.04,.065,.018)*crown*step(q.x,0);
                }
                else if(land==4 || land==5)
                {
                    float peak=.27-abs(q.x)*1.65;
                    mark=(1-smoothstep(.015,.065,abs(q.y-peak)))*step(-.19,q.y)*.6;
                }
                else
                {
                    float strand=abs(q.y-.14*sin(cell.y*.31)-q.x*.3);
                    mark=(1-smoothstep(.008,.04,strand))*(1-smoothstep(.04,.22,abs(q.x)))*.18;
                }
                tex.rgb*=1-mark*fade;
                if(bank>=0.)
                {
                    tex.rgb*=.73+.5*wash;
                    tex.rgb=lerp(float3(.48,.46,.31),tex.rgb,smoothstep(0.,.56,bank));
                    float2 village=p-_Capital.xy;
                    float plaza=length(village)*.55;
                    float east=abs(village.y-.16*sin(village.x*2.));
                    float crossroad=abs(abs(village.x*.8)-abs(village.y))+.14*sin(p.x*1.9);
                    float road=min(plaza,min(east,crossroad)) + (wash-.5)*.24;
                    float route=(1.-smoothstep(.16,.42,road))*(1.-smoothstep(3.1,6.8,length(village)));
                    tex.rgb=lerp(tex.rgb,float3(.49,.36,.23),route*.87);
                }
                float shadow=GetMainLight(TransformWorldToShadowCoord(float3(p.x,.01,p.y))).shadowAttenuation;
                tex.rgb*=lerp(float3(.48,.59,.65),float3(1,1,1),shadow);
                return half4(tex.rgb,1);
            }
            ENDHLSL
        }
    }
}
