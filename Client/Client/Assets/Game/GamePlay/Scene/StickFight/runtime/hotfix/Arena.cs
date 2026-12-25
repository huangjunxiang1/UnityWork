using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static UnityEngine.Mathf;
using static StickFight.Duel;
using V = UnityEngine.Vector2;
using C = UnityEngine.Color32;

namespace StickFight
{
    internal sealed class Arena : VisualElement
    {
        readonly Duel game;
        readonly List<Vertex> vertices = new(18000);
        readonly List<ushort> indices = new(39000);
        static readonly C Ink = new(19,16,32,255), Far = new(143,57,74,255), Near = new(112,51,69,255),
            White = new(255,249,211,255), Blue = new(61,247,245,255), Red = new(255,57,68,255);
        V offset;
        float shake, zoom, burstTime;
        V contact;
        int hitDir;
        bool heavy;
        C spark;
        const float Floor = 544;

        public Arena(Duel game)
        {
            this.game = game;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Burst(Fighter attacker)
        {
            var victim = attacker == game.player ? game.enemy : game.player;
            heavy = attacker.Heavy || victim.hp == 0;
            hitDir = attacker.face;
            contact = new V(victim.x - hitDir * 9, Floor - (attacker.Heavy ? 106 : 135));
            spark = attacker == game.player ? Blue : Red;
            burstTime = game.clock;
            shake = heavy ? 13 : 6;
            zoom = heavy ? .057f : .023f;
        }

        public void Animate(float dt)
        {
            shake *= Exp(-18 * dt);
            zoom *= Exp(-8 * dt);
            MarkDirtyRepaint();
        }

        void Add(V p, C c)
        {
            p += (p-contact)*zoom + offset;
            vertices.Add(new Vertex { position = new Vector3(p.x,p.y,Vertex.nearZ), tint = c });
        }

        void Tri(int a,int b,int c)
        {
            indices.Add((ushort)a); indices.Add((ushort)b); indices.Add((ushort)c);
        }

        void Quad(V a,V b,V c,V d,C top,C bottom)
        {
            int n=vertices.Count;
            Add(a,top); Add(b,top); Add(c,bottom); Add(d,bottom);
            Tri(n,n+1,n+2); Tri(n,n+2,n+3);
        }

        void Box(float x,float y,float w,float h,C c) =>
            Quad(new(x,y),new(x+w,y),new(x+w,y+h),new(x,y+h),c,c);

        void Oval(V p,float x,float y,C c,int count=16)
        {
            int n=vertices.Count;
            Add(p,c);
            for(int i=0;i<=count;i++)
            {
                float t=2*PI*i/count;
                Add(p+new V(Cos(t)*x,Sin(t)*y),c);
                if(i>0) Tri(n,n+i,n+i+1);
            }
        }

        void Stroke(V a,V b,float width,C c,float end=-1)
        {
            var dir=(b-a).normalized;
            V normal=new(-dir.y,dir.x);
            V u=normal*(width*.5f),v=normal*((end<0?width:end)*.5f);
            Quad(a-u,b-v,b+v,a+u,c,c);
        }

        void City()
        {
            float t=game.clock;
            Quad(new(-100,-80),new(1380,-80),new(1380,520),new(-100,520),new(57,24,68,255),new(255,108,64,255));
            var sun=new V(640,310);
            for(int j=4;j>0;j--) Oval(sun,137+j*22,137+j*22,new(255,171,69,16),80);
            Oval(sun,137,137,new(255,206,123,255),96);
            for(int i=0;i<7;i++) Box(496,312+i*18,288,2+i,new(242,104,69,174));
            for(int i=0;i<16;i++)
            {
                float x=Repeat(i*347-t*(5+i%5),1700)-290;
                Stroke(new(x,140+i*13),new(x+90+i*11,133+i*13),3+i%5,new(255,173,127,49),0);
            }
            float pan=(game.player.x+game.enemy.x-1280)*.055f;
            for(int layer=0;layer<2;layer++)
            {
                C col=layer==0?Far:Near;
                for(int i=-3;i<28;i++)
                {
                    float x=i*57-pan*(layer+1);
                    float y=386+layer*56+Sin(i*24+layer)*51-Abs(x-640)*.135f;
                    Box(x,y,59,560-y,col);
                    Box(x+10,y-12,25,13,col);
                    if(i%3==0) Box(x+21,y-62,3,64,col);
                    for(int k=0;k<5;k++)
                        if((i+k)%3!=0) Box(x+8+(k%2)*15,y+15+k*14,9,4,new(255,156,89,120));
                }
            }
            for(int j=0;j<2;j++)
            {
                float x=j==0?84:1178;
                Box(x,144,10,400,Ink);
                Box(x-33,162,80,6,Ink);
                Box(x-24,186,60,5,Ink);
                for(int k=0;k<3;k++)
                {
                    V prev=new(x,166+k*10);
                    for(int i=1;i<=32;i++)
                    {
                        float u=i/32f;
                        V next=new(x+(j==0?1:-1)*560*u,166+k*10+u*(329+k*12)+Sin(PI*u)*(54+k*16));
                        Stroke(prev,next,2,Near); prev=next;
                    }
                }
            }
            Quad(new(-80,345),new(1360,345),new(1360,544),new(-80,544),new(255,122,66,0),new(255,122,66,156));
            for(int i=0;i<22;i++) Box(64*i,460,5,84,Near);
            Box(-80,458,1440,7,Near); Box(-80,493,1440,3,Near);
            Box(-80,Floor,1440,280,Ink);
            Box(-80,Floor,1440,4,new(255,153,84,255));
            for(int i=-10;i<11;i++)
                Stroke(new(640+i*83,548),new(640+i*137,720),2,new(54,35,57,255));
            Box(-80,582,1440,2,Near);
            for(int i=0;i<66;i++)
            {
                float x=Repeat(373*i+t*(22+i%15),1400)-50, y=520-Repeat(i*83+t*21,360);
                Stroke(new(x,y),new(x+6,y-3),2,new(255,219,128,164),0);
            }
        }

        void Limb(V a,V b,float length,float bend,float width,C c)
        {
            V d=b-a;
            V mid=(a+b)*.5f+new V(-d.y,d.x).normalized*(bend*Sqrt(Max(0,length*length-d.sqrMagnitude*.25f)));
            Stroke(a,mid,width,c);
            Oval(mid,width*.5f,width*.5f,c,10);
            Stroke(mid,b,width,c,width*.78f);
            Oval(b,width*.4f,width*.4f,c,10);
        }

        void DrawFighter(Fighter f)
        {
            bool hero=f==game.player, dash=f.move==Move.Dash, dead=f.hp<=0;
            C trim=hero?Blue:Red, body=f.flash>0 && !dead?White:Ink;
            float side=f.face, t=game.clock, walk=Clamp01(Abs(f.speed)/380);
            float step=Sin(f.stride)*walk;
            float hurt=Clamp01(f.stun*5);
            bool attack=f.move!=Move.Idle && !dash;
            float prep=attack?Clamp01(f.elapsed/f.wind):0;
            float strike=attack?SmoothStep(0,1,InverseLerp(f.wind-.066f,f.wind,f.elapsed))*
                (1-SmoothStep(0,1,InverseLerp(f.wind+.046f,f.wind+f.recovery,f.elapsed))):0;
            float load=Sin(PI*prep)*((hero?1:1.45f));
            float kick=f.Heavy?strike:0;
            float reach=Clamp(Abs(game.player.x-game.enemy.x)-13,63,141);
            float crouch=dash?37:load*15+Abs(step)*6+Sin(t*4)*2;
            V origin=new(f.x,Floor);
            V P(float x,float y) => origin+new V(x*side,-y);
            Oval(origin,83,8,new(0,0,0,158));
            if(dead)
            {
                float fall=Clamp01((1.18f-game.delay)*3);
                origin+=new V(-side*Min(48,Min(f.x-24,1256-f.x))*fall,-80*Sin(fall*PI));
                Stroke(P(-55,11),P(45,11),18,Ink);
                Oval(P(-57,17),17,17,Ink); Stroke(P(-30,22),P(12,16),6,trim);
                return;
            }
            float lean=walk*16*Sign(f.speed*side)+strike*34-load*22-hurt*38+(dash?48:0)-kick*42;
            V hip=P(8*strike,76-crouch*.6f), neck=P(lean,134-crouch-hurt*12);
            V head=neck+new V(6*side,-19);
            if(dash)
                for(int i=1;i<=5;i++)
                {
                    V delta=new(-side*i*23,0);
                    Stroke(hip+delta,neck+delta,18,new(trim.r,trim.g,trim.b,(byte)(110-i*19)));
                    Stroke(neck+delta,neck+delta*2,4,trim,0);
                }
            V back=P(-45-step*32-strike*17,7+Max(0,step)*32);
            V front=P(43+step*32+kick*(reach-43),7+Max(0,-step)*32+kick*101);
            Limb(hip,back,49,-side,15,body); Limb(hip,front,50,-side,16,body);
            Stroke(back,back+new V(14*side,0),12,body);
            Stroke(front,front+new V(16*side,-kick*8),13,body);
            if(kick>.1f) Stroke(front,front+new V(14*side,-kick*8),7,trim);
            Stroke(hip,neck,20,body,24);
            Oval(hip,11,11,body);
            Oval(head,21,22,body,28);
            Stroke(head+new V(2*side,2),head+new V(21*side,-1),4,trim,2);
            V tail=neck+new V(-side*(46+walk*20),-10+Sin(t*8)*7);
            Stroke(neck,tail,9,trim,6);
            Stroke(tail,tail+new V(-side*43,Sin(t*9)*9+3),6,trim,0);
            Stroke(neck-new V(12,0),neck+new V(12,0),8,trim);
            V guard=neck+new V(33*side,-3+step*10);
            V fist=neck+new V(side*(45-40*load+(reach-79)*(strike-kick)),12+load*12-strike*16);
            if(f.move==Move.Hook) fist.y-=Sin(strike*PI)*35;
            Limb(neck,guard,33,side,12,body);
            Limb(neck,fist,42,side,14,body);
            Oval(guard,10,10,body);
            Oval(fist,12,12,body);
            Stroke(fist+new V(-6*side,-8),fist+new V(-6*side,8),5,trim);
            if(attack && !hero && f.elapsed<f.wind)
            {
                Oval(head+new V(0,-43),6+prep*6,6+prep*6,Red);
                Box(head.x-2,head.y-50,4,9,White); Box(head.x-2,head.y-39,4,3,White);
            }
            if(strike>.4f)
            {
                var tip=f.Heavy?front:fist;
                for(int i=0;i<3;i++)
                    Stroke(tip+new V(-side*(100-i*14),i*12-7+kick*33),tip+new V(8*side,i*6-6),1,trim,5-i);
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            vertices.Clear(); indices.Clear();
            float time=Time.unscaledTime;
            offset=new V(Sin(time*142)*shake,Cos(time*111)*shake*.55f);
            City();
            DrawFighter(game.enemy);
            DrawFighter(game.player);
            float age=game.clock-burstTime;
            if(hitDir!=0 && age>=0 && age<.29f)
            {
                float k=age/.29f, size=heavy?1.45f:1;
                for(int i=0;i<26;i++)
                {
                    float a=i*2.4f, len=(53+i%6*18)*size;
                    V v=new V(Cos(a)+.32f*hitDir,Sin(a)*.78f)*len;
                    Stroke(contact+v*k,contact+v*(k+.52f*(1-k)),(1-k)*(i%3+3),i%3==0?spark:White,0);
                }
                if(k<.32f)
                {
                    float r=(1-k*3)*size;
                    Oval(contact,51*r,51*r,new(spark.r,spark.g,spark.b,69));
                    Oval(contact,21*r,21*r,White);
                    Stroke(contact-new V(103*r,0),contact+new V(103*r,0),7*r,White,0);
                }
            }
            var mesh=ctx.Allocate(vertices.Count,indices.Count);
            foreach(var v in vertices) mesh.SetNextVertex(v);
            foreach(var i in indices) mesh.SetNextIndex(i);
        }
    }
}
