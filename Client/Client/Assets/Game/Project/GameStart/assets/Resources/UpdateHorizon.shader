Shader "Hidden/UpdateHorizon"
{
 SubShader
 {
  Cull Off ZWrite Off ZTest Always
  Pass
  {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   #include "UnityCG.cginc"
   float _Aspect, _Drift;
   float hash(float2 p)
   {
       float3 q=frac(p.xyx*float3(.1031,.103,.0973));
       q+=dot(q,q.yzx+33.33);
       return frac((q.x+q.y)*q.z);
   }
   float noise(float2 p)
   {
       float2 f=frac(p), a=floor(p);
       f=f*f*(3-2*f);
       return lerp(lerp(hash(a),hash(a+float2(1,0)),f.x),
           lerp(hash(a+float2(0,1)),hash(a+1),f.x),f.y);
   }
   float mist(float2 p)
   {
       float s=0;
       for(int i=0;i<6;i++){s+=noise(p)*exp2(-1.-i);p=p*2.07+8.21;}
       return s;
   }
   float4 frag(v2f_img i):SV_Target
   {
       float2 p=float2((i.uv.x-.5)*_Aspect,i.uv.y-.57);
       float t=_Drift;
       float3 col=lerp(float3(.035,.025,.12),float3(.42,.19,.46),saturate(.64-p.y*1.5));
       float cloud=mist(p*float2(3,6)+float2(t*.006,4));
       col+=float3(.4,.17,.38)*cloud*cloud;
       float2 cell=p*154;
       float star=hash(floor(cell));
       col+=smoothstep(.953,1,star)*exp(-length(frac(cell)-.5)*12)*(1+.4*sin(t+star*220));
       // A curtain of light above the eclipse.
       float u=p.x+t*.015;
       float base=.19+.065*sin(5*u)+.035*sin(9*u+1.2)+.055*p.x;
       float v=p.y-base;
       float rays=noise(float2(u*105+v*36,t*.075))*.44+noise(float2(u*19+v*7,1))*.56;
       col+=lerp(float3(.08,.75,.87),float3(.72,.29,.9),smoothstep(-.55,.45,p.x))*
            rays*exp(-abs(v)*6)*smoothstep(-.026,.026,v)*smoothstep(.05,.48,abs(p.x));
       float2 q=p-float2(0,.035);
       float d=length(q)-.146;
       float theta=atan2(q.y,q.x);
       float filament=noise(float2(theta*52,t*.24));
       float3 gold=float3(1,.52,.23);
       col+=gold*(.4*exp(-abs(d)*10)+.44*exp(-abs(d)*(42+88*filament)));
       col=lerp(float3(.067,.038,.132)+.11*cloud*float3(.44,.2,.77),col,smoothstep(-.001,.001,d));
       col+=float3(1,.78,.48)*exp(-abs(d)*490)*1.55;
       float2 flare=q-float2(.113,.093);
       col+=gold*(exp(-length(flare)*35)+.62*exp(-abs(flare.y)*660-abs(flare.x)*9));
       float2 orbit=float2(q.x*.9-q.y*.436,q.x*.436+q.y*.9);
       float arc=abs(length(orbit*float2(.33,1))-.106);
       col+=float3(.75,.49,.35)*exp(-arc*860)*saturate(.6+orbit.x)*(orbit.y<0?1:smoothstep(0,.002,d));
       col+=float3(.95,.32,.16)*exp(-abs(p.y+.148)*12);
       for(int j=0;j<5;j++)
       {
           float x=p.x*(3+j*.6)+17.3*j;
           float ridge=-.18-.052*j+abs(p.x)*(.17+.026*j)+
               .14*(noise(float2(x,13))-.5)+.074*(noise(float2(x*3,1))-.5)+
               .024*(noise(float2(x*11,6))-.5)+.007*noise(float2(x*40,4));
           float3 rock=lerp(float3(.44,.19,.39),float3(.027,.03,.104),j*.25);
           rock+=float3(.18,.08,.18)*exp(-abs(ridge-p.y)*28);
           col=lerp(col,rock,1-smoothstep(-.001,.001,p.y-ridge));
           // Interleave drifting cloud banks with the stationary ridges.
           if (j == 0 || j == 2 || j == 4)
           {
               float depth=j*.25;
               float altitude=p.y+.208+.18*depth-.135*abs(p.x);
               if (abs(altitude)<.135)
               {
                   float wind=t*lerp(.009,.043,depth);
                   float2 uv=float2(p.x-wind,altitude)*float2(5.8,17.0)+j*16.4;
                   float curl=noise(uv*.56+float2(0,t*.034))-.5;
                   float billow=mist(uv+float2(curl,1.8*curl));
                   float density=billow+.18*curl-abs(altitude)*4.1;
                   float opacity=smoothstep(.20,.53,density);
                   float light=1-smoothstep(.27,.56,density);
                   float3 shade=lerp(float3(.21,.085,.26),float3(.026,.021,.09),depth);
                   float3 silver=lerp(float3(.79,.34,.53),float3(.26,.17,.42),depth);
                   float3 fog=lerp(shade,silver,light*saturate(.62+altitude*5));
                   col=lerp(col,fog,opacity*.86);
               }
           }
       }
       col=lerp(float3(.014,.022,.067),col,smoothstep(.02,.39,i.uv.y));
       col*=1-.35*pow(abs(i.uv.x-.5)*2,2);
       col+= (hash(i.uv*1100)-.5)*.018;
       #ifndef UNITY_COLORSPACE_GAMMA
       col=GammaToLinearSpace(max(col,0));
       #endif
       return float4(col,1);
   }
   ENDCG
  }
 }
}