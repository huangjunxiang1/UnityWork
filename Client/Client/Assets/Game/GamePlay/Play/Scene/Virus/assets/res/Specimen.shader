Shader "UnityWork/Virus/Specimen"
{
    Properties
    {
        _Tint ("Membrane", Color) = (0.25, 0.85, 0.95, 1)
        _Hit ("Hit", Range(0,1)) = 0
        _Sides ("Chromosome arms", Float) = 3
        _Mineral ("Crystal inclusion", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Pass
        {
            Cull Back
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float _Hit;
                float _Sides;
                float _Mineral;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 cell : TEXCOORD0; float radius : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float extent = _Mineral > .5 ? 1 : 1.95;
                o.positionCS = TransformObjectToHClip(float3(v.positionOS.xy*extent,v.positionOS.z));
                o.cell = (v.uv * 2 - 1)*extent;
                o.radius = length(o.cell);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.cell;
                float r = i.radius;
                float angle = atan2(p.y, p.x + .00001);
                if (_Mineral > .5)
                {
                    float sector = floor(frac((angle+1.5708)/6.2832)*_Sides);
                    float shade = .28+.53*frac(sector*.618);
                    float cleave = abs(frac(r*3.3+.16*sin(angle*2))-.5);
                    float edge = smoothstep(.90,.99,r);
                    float3 stone = _Tint.rgb*(shade+.62*edge+.19*(1-smoothstep(.015,.075,cleave)));
                    return half4(stone, .97);
                }
                float bodyRadius = length(p);
                // Bright polygonal chromosomes sit within an almost transparent cell wall.
                float slice = 6.283185/max(3,_Sides);
                float localAngle = (frac((angle-1.570796)/slice)-.5)*slice;
                r = bodyRadius * cos(localAngle) / cos(slice*.5);
                float aa = max(fwidth(r), .012);
                float rim = smoothstep(.84 - aa, .91 + aa, r);
                float inner = 1 - smoothstep(.012, .026 + aa, abs(r - .70));
                float ribs = .5 + .5*cos(angle*18 + sin(angle*3)*1.8 + r*6);
                float3 tint = _Tint.rgb;
                float3 color = tint * (.24 + .25*(1-r) + .22*ribs*smoothstep(.58,.85,r));
                color += tint * (.54*inner + .64*rim);
                color += float3(.78,.94,.79) * rim * (.12 + .40*saturate(-p.x+p.y));
                float2 nucleusPos = float2(-.06,.055) + .026*sin(_Time.y*1.4 + float2(.2,2.3));
                float nr = length((p-nucleusPos)*float2(1,1.24));
                color = lerp(color, tint*.12, 1-smoothstep(.20,.25+aa,nr));
                color += tint*.67*(1-smoothstep(.014,.028+aa,abs(nr-.215)));
                color += float3(1,.93,.70)*.87*(1-smoothstep(.025,.074+aa,length(p-nucleusPos-float2(-.037,.022))));
                float phase = _Time.y*1.8 + _Sides;
                float wallRadius = 1.02 + .065*sin(angle*3+phase) + .035*cos(angle*5-phase*.7);
                float shell = abs(bodyRadius-wallRadius);
                float wall = 1-smoothstep(.017,.052+fwidth(bodyRadius),shell);
                float radialFringe = saturate((bodyRadius-wallRadius)*3.3);
                float hairs = pow(saturate(.5+.5*cos(angle*(12+_Sides)+2.4*radialFringe+sin(phase+angle*2))),9);
                float tips = 1.53 + .16*sin(angle*5+phase*.8);
                float cilia = hairs*radialFringe*(1-smoothstep(tips-.24,tips,bodyRadius));
                float envelope = saturate(1-bodyRadius/1.85);
                float plasma = .25*envelope + .55*wall + .72*cilia;
                float3 membrane = lerp(tint,float3(.74,1,.91), .26+.25*wall) * (.62+wall*.63);
                float core = 1-smoothstep(1-aa,1+aa,r);
                color = lerp(membrane,color,core);
                return half4(lerp(color,float3(1.6,1.34,1.13),_Hit*.85),max(core,plasma));
            }
            ENDHLSL
        }
    }
}
