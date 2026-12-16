Shader "UnityWork/Virus/Culture Field"
{
    Properties
    {
        _Focus ("Focus XY, dash, stasis", Vector) = (0,0,0,0)
        _Burst ("Burst XY, radius, energy", Vector) = (0,0,0,0)
        _Injury ("Damage vignette", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Cull Off ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Focus;
                float4 _Burst;
                float _Injury;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float2 world : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 w = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(w); o.uv = v.uv; o.world = w.xy;
                return o;
            }
            float2 seed(float2 p) { return frac(sin(float2(dot(p,float2(127.1,311.7)),dot(p,float2(269.5,183.3))))*43758.54); }
            // Silica frustules on a slide beneath the play plane. Each elliptical shell
            // has paired walls, a central seam and transverse pores.
            float3 diatoms(float2 world, float time)
            {
                float2 tile = world / 8.4;
                float2 id = floor(tile);
                float2 h = seed(id+3.7);
                float2 form = seed(id+float2(15.6,9.2));
                float2 pos = frac(tile)-.5 - .49*(h-.5);
                float a = h.x*6.28 + time*.017 + .12*sin(time*.27+h.y*5);
                float2 drift = .031*sin(time*.14 + h*6.28);
                pos -= drift;
                float2 axis = float2(cos(a),sin(a));
                float2 p = float2(dot(pos,axis), dot(pos,float2(-axis.y,axis.x)));
                p /= float2(.10+.12*h.y, .035+.049*h.x);
                if (form.x > .66) p.y *= .38;
                else p.y *= 1+.38*p.x*p.x;
                float hull = length(p);
                float aa = clamp(fwidth(hull),.015,.22);
                float wall = 1-smoothstep(.025,.045+aa,abs(hull-.94));
                float inner = 1-smoothstep(.015,.035+aa,abs(hull-.77));
                float mask = 1-smoothstep(.75,1.0,hull);
                float seam = 1-smoothstep(.035,.09+aa,abs(p.y+.14*sin(3*p.x)));
                float pores = .5+.5*cos(43*p.x+1.9*abs(p.y));
                if (form.x > .66)
                {
                    pores = (.5+.5*cos(atan2(p.y,p.x+.00001)*19)) * smoothstep(.14,.69,hull);
                    seam = 1-smoothstep(.028,.07+aa,abs(hull-.24));
                }
                float3 tint = lerp(float3(.13,.51,.55),float3(.63,.29,.20),h.y*h.y);
                return tint*(.24*wall+.12*inner+mask*(.042+.08*pores+.102*seam)) * smoothstep(.08,.54,form.y);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.world * .21;
                p += .065*sin(p.yx*1.8 + _Time.y*.13);
                float2 cell=floor(p), f=frac(p);
                float a=8, b=8;
                [unroll] for(int y=-1;y<=1;y++) [unroll] for(int x=-1;x<=1;x++)
                {
                    float2 k=float2(x,y), h=seed(cell+k);
                    float2 d=k+.5-f+.31*sin(h*6.283+_Time.y*.16);
                    float r=dot(d,d);
                    b=min(b,max(a,r)); a=min(a,r);
                }
                float edge=1-smoothstep(.008,.095,b-a);
                float ridge=1-smoothstep(.01,.05,abs(b-a-.12));
                float nucleus=exp(-28*a);
                float2 beamUV = (i.uv-float2(.48,.53))*float2(1.44,1);
                float lens = exp(-5*dot(beamUV,beamUV));
                float3 col=lerp(float3(.004,.009,.027),float3(.012,.074,.091),lens);
                float eddy = .5+.5*sin(i.world.y*.43 + i.world.x*.19 + sin(i.world.x*.23+_Time.y*.09)*1.9);
                col+=float3(.018,.058,.065)*(edge+.23*ridge) + float3(.012,.044,.046)*nucleus;
                col+=float3(.009,.021,.037)*eddy*eddy;
                col+=diatoms(i.world, _Time.y)*(.43+.47*(1-lens));

                float2 dustUV = i.world*.87 + _Time.y*.025;
                float2 mote = frac(dustUV) - .21 - .58*seed(floor(dustUV));
                float grain = exp(-270*dot(mote,mote));
                col+=float3(.047,.093,.085)*grain;
                float distanceToPlayer = distance(i.world, _Focus.xy);
                col+=float3(.015,.074,.067)*exp(-distanceToPlayer*distanceToPlayer*.16)*(1+_Focus.z);
                col = lerp(col, col*float3(.70,1.12,1.46), _Focus.w);
                float shock = abs(distance(i.world,_Burst.xy) - _Burst.z);
                float wave = exp(-shock*6.5) + .25*exp(-shock*1.45);
                col+=float3(1.05,.62,.24)*wave*sqrt(saturate(_Burst.w));
                col+=float3(.25,.018,.015)*_Injury*smoothstep(.28,.85,length((i.uv-.5)*1.64));
                return half4(col,1);
            }
            ENDHLSL
        }
    }
}
