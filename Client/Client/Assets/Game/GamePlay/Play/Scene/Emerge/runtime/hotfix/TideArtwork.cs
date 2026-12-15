using UnityEngine;
using UnityEngine.UI;

namespace Emerge.Tide
{
    // One cached mesh for the woodcut pond and one changing mesh for its inhabitants.
    internal sealed class TideArtwork
    {
        readonly TideSchool school;
        readonly bool scenery;
        readonly RuntimeMeshGraphic graphic;
        internal bool lit;
        internal Vector2 lightPosition;
        internal float bellTime = -10;
        internal Vector2 bellPosition;
        VertexHelper mesh;
        const float Tau = Mathf.PI * 2;
        static readonly Color Ink = Rgb(0x102c36), Jade = Rgb(0x74c3ad), Gold = Rgb(0xf3c174);
        static readonly Color Ivory = Rgb(0xf4e5bd), Green = Rgb(0x386e63);
        static readonly Vector2[] Rim = new Vector2[48];
        static TideArtwork()
        {
            for (int i = 0; i < Rim.Length; i++) Rim[i] = Dir(i * Tau / Rim.Length);
        }
        internal static Color Rgb(int hex, float alpha = 1) =>
            new Color((hex >> 16) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, alpha);
        static Color Fade(Color c, float alpha) { c.a = alpha; return c; }
        static Vector2 Dir(float a) => new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        static Vector2 Side(Vector2 a) => new Vector2(-a.y, a.x);
        static float Noise(int i, int salt = 0)
        {
            uint h = unchecked((uint)(i * 374761393 + salt * 668265263));
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            return (h & 65535) / 65535f;
        }

        internal TideArtwork(TideSchool school, bool scenery, RuntimeMeshGraphic graphic)
        {
            this.school = school;
            this.scenery = scenery;
            this.graphic = graphic;
            graphic.Populate = Populate;
        }

        internal void Refresh() => graphic.SetVerticesDirty();

        void Populate(VertexHelper vh)
        {
            mesh = vh;
            if (scenery) Landscape();
            else WaterLife();
            mesh = null;
        }
        int Vert(Vector2 p, Color c)
        {
            int index = mesh.currentVertCount;
            mesh.AddVert(p, c, Vector2.zero);
            return index;
        }
        void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            int v = Vert(a, color);
            Vert(b, color); Vert(c, color);
            mesh.AddTriangle(v, v + 1, v + 2);
        }
        void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color col)
        {
            int v = Vert(a, col);
            Vert(b, col); Vert(c, col); Vert(d, col);
            mesh.AddTriangle(v, v+1, v+2); mesh.AddTriangle(v, v+2, v+3);
        }
        void Stroke(Vector2 a, Vector2 b, float width, Color color)
        {
            Vector2 n = Side((b-a).normalized) * (width * .5f);
            Quad(a-n, a+n, b+n, b-n, color);
        }
        void Disc(Vector2 p, float rx, float ry, Color center, Color edge, int sides = 24)
        {
            int v = Vert(p, center);
            for (int i = 0; i < sides; i++)
            {
                Vector2 d = Rim[i * Rim.Length / sides];
                Vert(p + new Vector2(d.x * rx, d.y * ry), edge);
            }
            for (int i = 0; i < sides; i++) mesh.AddTriangle(v, v+1+i, v+1+(i+1)%sides);
        }
        void Arc(Vector2 p, float radius, float start, float sweep, float width, Color color, int steps = 48)
        {
            int v = mesh.currentVertCount;
            for (int i = 0; i <= steps; i++)
            {
                Vector2 d = Dir(start + sweep * i / steps);
                Vert(p + d * (radius - width * .5f), color);
                Vert(p + d * (radius + width * .5f), color);
                if (i == 0) continue;
                int k = v + 2*i;
                mesh.AddTriangle(k-2, k-1, k); mesh.AddTriangle(k, k-1, k+1);
            }
        }
        static float Depth(float x, float y)
        {
            float u = x / 1100, v = y / 520;
            return .55f + .19f*Mathf.Sin(6*u + 3*v) + .11f*Mathf.Cos(11*v - 4*u)
                + .07f*Mathf.Sin(16*u + 5*v) - .32f*Mathf.Pow(2*v-1, 4);
        }
        void Landscape()
        {
            const int nx = 88, ny = 42;
            Color deep = Rgb(0x102840), shallow = Rgb(0x47958b);
            for (int y = 0; y <= ny; y++)
            for (int x = 0; x <= nx; x++)
            {
                Vector2 p = new Vector2(1100f*x/nx, 520f*y/ny);
                float depth = Depth(p.x, p.y);
                float band = Mathf.Cos(depth * 150 + Mathf.Sin(p.x*.024f) * .65f);
                Color water = Color.Lerp(deep, shallow, depth);
                float bank = Mathf.Clamp01(Mathf.Abs(2*p.y/520 - 1) - .48f);
                water = Color.Lerp(water, Ink, bank * .77f);
                water = Color.Lerp(water, Jade, .09f*Mathf.Pow(Mathf.Max(band, 0), 5));
                int k = Vert(p, water);
                if (x == 0 || y == 0) continue;
                mesh.AddTriangle(k-nx-2, k-1, k); mesh.AddTriangle(k-nx-2, k, k-nx-1);
            }
            // Short, broken current lines follow the contours of the shallows.
            for (int i = 0; i < 470; i++)
            {
                Vector2 p = new Vector2(18+1064*Noise(i,1), 9+502*Noise(i,2));
                float a = .15f + .45f*Mathf.Sin(p.y*.019f + p.x*.006f);
                Vector2 d = Dir(a);
                Stroke(p, p + d*(2+12*Noise(i,3)), .6f+Noise(i,4)*.6f, Fade(Jade, .07f+.14f*Noise(i,5)));
            }
            foreach (var reef in TideSchool.Reefs) Island(reef.center, reef.radius, (int)reef.radius);
            // The same cut-paper plants frame the banks and crown the interior reefs.
            for (int i = 0; i < 20; i++)
            {
                float x = 24+1052*Noise(i,8);
                Vector2 p = new Vector2(x, i % 2 == 0 ? 21 : 498);
                Reed(p, i%2 == 0 ? 1 : -1, 15 + 20*Noise(i,9), i+300);
            }
            for (int i = 0; i < 50; i++)
            {
                float x = 24+1052*Noise(i,12);
                float y = 16+24*Noise(i,13);
                Lily(new Vector2(x, i%2==0 ? y : 520-y), 4+8*Noise(i,11), i);
            }
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = new Vector2(67 + 47*i, 28 + 12*Mathf.Sin(i*2));
                Lily(p + new Vector2(12,4), 18+i, 80+i);
                Lily(p + new Vector2(-17,8), 13+i, 60+i);
                Lotus(p, 12 + 3*(i%2), i);
            }
            Willow();
        }

        void Willow()
        {
            // A branch enters from the far bank; its hanging leaves are cut in two tones.
            Vector2 crown = new Vector2(1099,515);
            Vector2 branch = crown;
            for (int k = 0; k < 11; k++)
            {
                float along = (k + 1) / 11f;
                Vector2 twig = crown + new Vector2(-205*along, -15*Mathf.Sin(along*2.7f));
                Stroke(branch,twig,3.8f*(1-along)+1.1f,Rgb(0x263f40));
                branch = twig;
                float drop = 32 + 49*Noise(k,177);
                Vector2 prev = twig;
                for (int j = 1; j <= 8; j++)
                {
                    float v = j/8f;
                    Vector2 stem = twig + new Vector2(-16*v + 8*v*v, -drop*v);
                    Stroke(prev,stem,1.1f,Fade(Green,.88f));
                    Vector2 tip = stem + new Vector2(j%2 == 0 ? -9 : 7,-10) * (.55f+.65f*Noise(j,k));
                    Vector2 mid = Vector2.Lerp(stem,tip,.52f);
                    Triangle(stem,mid + Vector2.left*2,tip,Rgb(0x658f7c));
                    Triangle(stem,tip,mid + Vector2.right*2,Green);
                    prev = stem;
                }
            }
        }

        void Lotus(Vector2 p, float size, int seed)
        {
            Disc(p+new Vector2(1,-3),size*1.4f,size*.63f,Fade(Ink,.48f),Fade(Ink,0));
            for (int layer = 0; layer < 2; layer++)
            for (int j = 0; j < 9; j++)
            {
                Vector2 d = Dir(j*Tau/9 + layer*.37f + seed*.41f);
                Vector2 side = Side(d);
                float len = size*(1.07f-layer*.38f);
                Vector2 tip = p + new Vector2(d.x, d.y*.66f)*len + Vector2.up*(3+layer*3);
                Vector2 flank = new Vector2(side.x, side.y*.7f) * (len*.27f);
                Vector2 middle = Vector2.Lerp(p,tip,.56f) + Vector2.up*2;
                Triangle(p,middle+flank,tip,Color.Lerp(Rgb(0xe6a8a0),Ivory,.13f+.37f*layer));
                Triangle(p,tip,middle-flank,Color.Lerp(Rgb(0xca827d),Ivory,.24f+.53f*layer));
            }
            Disc(p+Vector2.up*3,3,1.8f,Gold,Ivory,12);
        }
        void Island(Vector2 p, float r, int seed)
        {
            Disc(p + new Vector2(6,-6), r*1.52f, r*1.27f, Fade(Ink,.86f), Fade(Ink,0), 48);
            // Carved waterlines follow the uneven shore into the downstream eddy.
            for (int shore = 0; shore < 4; shore++)
            {
                Vector2 prev = default;
                for (int j = 0; j <= 42; j++)
                {
                    float a = (j/42f)*Tau;
                    float outline = r*(1 + .07f*Mathf.Sin(3*a + seed) + .04f*Mathf.Cos(5*a));
                    Vector2 d = Dir(a);
                    Vector2 next = p + d*(outline + 3 + shore*4);
                    next.x += shore*shore*1.25f*Mathf.Pow(Mathf.Max(0,d.x),3);
                    if (j > 0 && Mathf.Sin(a*2 + shore*.44f) > -.47f)
                        Stroke(prev,next,1.35f-shore*.18f,Fade(Jade,.42f-shore*.078f));
                    prev = next;
                }
            }
            // Nested irregular shelves and differently lit facets of exposed slate.
            for (int layer = 0; layer < 4; layer++)
            {
                float size = 1.17f - layer*.115f;
                Color baseColor = layer == 0 ? Rgb(0x56897a) : layer == 1 ? Rgb(0x203e41) :
                    layer == 2 ? Rgb(0x45645e) : Rgb(0x738478);
                Vector2 peak = p + new Vector2(-.17f,.22f) * r;
                for (int j = 0; j < 13; j++)
                {
                    Vector2 a = Dir(Tau*j/13) * (r * size * (.81f+.19f*Noise(j,seed)));
                    Vector2 b = Dir(Tau*(j+1)/13) * (r * size * (.81f+.19f*Noise((j+1)%13,seed)));
                    Color face = Color.Lerp(baseColor, Ivory, .13f*Mathf.Max(0, a.normalized.y-a.normalized.x));
                    Triangle(peak, p+a, p+b, face);
                    if (layer == 3 && j % 3 == 0)
                        Stroke(p+a*.89f, Vector2.Lerp(peak,p+b,.38f), 1f, Fade(Ivory,.32f));
                }
            }
            for (int k = 0; k < 4; k++)
            {
                float a = seed*.7f + k*2.4f;
                Vector2 rock = p + Dir(a) * r * (k == 0 ? .15f : .54f);
                float size = r * (k == 0 ? .49f : .26f+.05f*Noise(k,seed));
                Vector2 left = rock + new Vector2(-.9f,-.22f)*size;
                Vector2 peak = rock + new Vector2(-.24f,.72f)*size;
                Vector2 tip = rock + new Vector2(.84f,.32f)*size;
                Vector2 toe = rock + new Vector2(.72f,-.44f)*size;
                Vector2 ridge = rock + new Vector2(-.1f,.18f)*size;
                Disc(rock+Vector2.down*size*.2f,size, size*.48f,Fade(Ink,.52f),Fade(Ink,0));
                Triangle(left,peak,ridge,Rgb(0x84998a));
                Triangle(peak,tip,ridge,Rgb(0x9dafa0));
                Quad(left,ridge,tip,toe,Rgb(0x4c6a64));
                Stroke(peak+Vector2.right*.5f,Vector2.Lerp(peak,tip,.62f),.9f,Fade(Ivory,.56f));
            }
            Reed(p + new Vector2(-r*.3f,r*.1f), 1, r*.58f, seed);
            Reed(p + new Vector2(r*.22f,-r*.2f), 1, r*.36f, seed+10);
            for (int i = 0; i < 13; i++)
            {
                Vector2 q = p + new Vector2(Noise(i,seed+65)-.54f,Noise(i,seed+67)-.55f)*r;
                float size = 1+Noise(i,seed+69)*2.2f;
                Disc(q,size*1.5f,size,Fade(Ivory,.47f),Fade(Jade,.28f),8);
            }
        }
        void Reed(Vector2 p, int up, float size, int seed)
        {
            for (int j = 0; j < 10; j++)
            {
                Vector2 basePoint = p + new Vector2((Noise(j,seed)-.5f)*size*.5f,0);
                Vector2 tip = basePoint + new Vector2((j-4.5f)*size*.14f, up*size*(.32f+.85f*Noise(j,seed+1)));
                Vector2 mid = Vector2.Lerp(basePoint,tip,.5f)+new Vector2(2,up*size*.13f);
                Color c = Color.Lerp(Green,Jade,Noise(j,seed+2)*.63f);
                Triangle(basePoint,mid-new Vector2(1.8f,0),tip,c);
                Triangle(basePoint,tip,mid+new Vector2(1.8f,0),Color.Lerp(c,Ink,.48f));
                if (j%4 == 0) Stroke(tip,tip+(tip-mid).normalized*5,2.7f,Rgb(0xc39b70));
            }
        }
        void Lily(Vector2 p, float r, int seed)
        {
            float angle = Noise(seed,91)*Tau;
            Color c = Color.Lerp(Green,Rgb(0x709781),Noise(seed,90));
            for (int i = 0; i < 12; i++)
            {
                Vector2 a = Dir(angle + i*.47f), b = Dir(angle+(i+1)*.47f);
                Triangle(p,p+new Vector2(a.x,a.y*.7f)*r,p+new Vector2(b.x,b.y*.7f)*r,c);
                if (i % 4 == 0) Stroke(p,p+new Vector2(a.x,a.y*.7f)*r*.8f,.7f,Fade(Ivory,.28f));
            }
        }
        void LanternCurrent(float time)
        {
            for (int i = 1; i < school.LanternCount; i++)
            {
                Vector2 start = school.lanterns[i - 1];
                Vector2 line = school.lanterns[i] - start;
                float length = line.magnitude;
                Vector2 tangent = line.normalized;
                Vector2 normal = Side(tangent);
                int steps = Mathf.CeilToInt(length / 9);
                for (int j = 0; j < steps; j++)
                {
                    float u = Mathf.Repeat(j * 9 + time * 54, length) / length;
                    float envelope = Mathf.Sin(Mathf.PI * u);
                    float wave = Mathf.Sin(u * length * .044f - time * 2.3f);
                    Vector2 center = start + line * u;
                    Vector2 offset = normal * (wave * 9 * envelope);
                    Stroke(center + offset, center + offset + tangent * 6, 1.6f, Fade(Gold, .76f * envelope));
                    Stroke(center - offset, center - offset + tangent * 3, 1, Fade(Jade, .85f * envelope));
                    if (j % 4 == 0)
                        Disc(center + offset, 8, 8, Fade(Ivory, envelope * .46f), Fade(Gold, 0), 10);
                }
            }
        }

        void LanternFlowers(float time)
        {
            for (int i = 0; i < school.LanternCount; i++)
            {
                Vector2 p = school.lanterns[i];
                bool leading = i == school.LanternCount - 1;
                Color glow = leading ? Gold : Jade;
                float pulse = .5f + .5f * Mathf.Sin(time * 3 + i);
                float radius = (leading ? 63 : 38) + pulse * 7;
                Disc(p, radius, radius, Fade(glow, .42f), Fade(glow, 0), 36);
                for (int k = 0; k < 12; k++)
                {
                    float phase = Mathf.Repeat(time * .32f + Noise(k, 86), 1);
                    Vector2 spark = p + Dir(k * 2.4f + time * .36f) * (15 + phase * 27);
                    Disc(spark, 1.5f, 2.5f, Fade(Ivory, Mathf.Sin(phase * Mathf.PI)), Fade(glow, 0), 8);
                }
                Lotus(p, leading ? 17 : 11, i);
                Vector2 flame = p + Vector2.up * 6;
                Disc(flame, 10, 14, Ivory, Fade(glow, 0), 16);
                Disc(flame, 2.2f, 4 + pulse * 2, Ivory, glow, 12);
            }
        }

        void WaterLife()
        {
            float t = school.Clock;
            // Moonlight breaks into thin moving strips on the water.
            Vector2 moon = new Vector2(919,119);
            Disc(moon,81,88,Fade(Jade,.16f),Fade(Jade,0),48);
            for (int i = 0; i < 35; i++)
            {
                float v = (i-17)/17f;
                float width = 37*Mathf.Sqrt(Mathf.Max(0,1-v*v));
                float drift = 5.7f*Mathf.Sin(i*.45f+t*.72f) + 3.9f*Mathf.Sin(i*.76f-t);
                Vector2 ripple = moon + new Vector2(drift, v*35);
                Color glint = Fade(Ivory,.12f+.11f*Noise(i,74));
                float gap = Mathf.Sin(t*.48f+i*.39f)*width*.55f;
                float left = width*(.45f+.65f*Noise(i,73));
                float right = width*(.45f+.65f*Noise(i,77));
                Stroke(ripple-Vector2.right*left,ripple+Vector2.right*(gap-3),.9f,glint);
                Stroke(ripple+Vector2.right*(gap+3),ripple+Vector2.right*right,.9f,glint);
            }
            LanternCurrent(t);
            for (int i = 0; i < TideSchool.Gates.Length; i++) Gate(i,t);
            for (int i = 0; i < TideSchool.Count; i++)
            {
                var fish = school.fish[i];
                Vector2 from = fish.position;
                for (int j = 0; j < TideSchool.WakeSamples; j++)
                {
                    Vector2 to = school.Wake(i,j);
                    float strength = 1f - (float)j / TideSchool.WakeSamples;
                    Color wake = Color.Lerp(fish.golden ? Gold : Jade, Ivory, fish.lanternGlow*.86f);
                    Stroke(from,to,strength*((fish.golden ? 2.2f : 1.4f)+fish.lanternGlow*1.9f),
                        Fade(wake,strength*((fish.golden ? .51f : .32f)+fish.lanternGlow*.37f)));
                    from = to;
                }
            }
            for (int i = 0; i < TideSchool.Count; i++) Koi(school.fish[i],i);
            for (int i = 0; i < 26; i++)
            {
                float x = Mathf.Repeat(Noise(i,51)*1090 + t*(.7f+Noise(i,52)),1084)+8;
                float y = 12+Noise(i,53)*495 + 4*Mathf.Sin(t*.4f+i);
                float glint = Mathf.Pow(.5f+.5f*Mathf.Sin(t*1.1f+i*7.3f),5);
                if (glint > .08f) Disc(new Vector2(x,y),3,.95f,Fade(Ivory,glint*.68f),Fade(Ivory,0),12);
            }
            if (school.EchoAge < 1.1f)
            {
                float r = 5f + school.EchoAge * 195f;
                float fade = Mathf.Sin(Mathf.PI * school.EchoAge / 1.1f);
                for (int i = 0; i < 9; i++)
                {
                    float a = i * Tau / 9 + school.EchoAge * .13f;
                    Arc(school.EchoCenter, r, a, .55f, 2.1f, Fade(Jade, fade * .78f), 12);
                    Arc(school.EchoCenter, Mathf.Max(2, r - 6), a + .09f, .34f, .9f, Fade(Ivory, fade * .49f), 8);
                }
            }
            float age = t - bellTime;
            if (age >= 0 && age < 2.5f)
            {
                for (int j = 0; j < 36; j++)
                {
                    float speed = 22 + Noise(j,64)*64;
                    Vector2 d = Dir(j*2.39996f);
                    Vector2 petal = bellPosition + d * (32 + speed*age) + Vector2.up * (18*age-8*age*age);
                    float fade = Mathf.Clamp01(1-age/2.5f);
                    Vector2 axis = Dir(j + age * 2) * (2 + 3*fade);
                    Quad(petal+axis, petal+Side(axis)*.36f, petal-axis, petal-Side(axis)*.36f, Fade(j%3==0 ? Ivory : Gold,fade));
                }
            }
            if (age >= 0 && age < 1.8f)
                Arc(bellPosition,TideSchool.GateRadius+age*40,0,Tau,2.6f,Fade(Gold,(1-age/1.8f)*.85f));
            LanternFlowers(t);
            if (!lit) return;
            Vector2 p = lightPosition;
            Disc(p,82,82,Fade(Gold,.22f),Fade(Gold,0),48);
            float cycle = Mathf.Repeat(t*.68f,1);
            Arc(p,12+cycle*36,0,Tau,1.2f,Fade(Gold,(1-cycle)*.62f));
            Quad(p+Vector2.up*10,p+Vector2.right*6,p+Vector2.down*9,p+Vector2.left*6,Gold);
            Disc(p,3,5,Ivory,Ivory,12);
        }
        void Gate(int i, float t)
        {
            Vector2 p = TideSchool.Gates[i];
            bool active = i == school.Gate, done = i < school.Gate;
            Color tint = active ? Gold : Jade;
            float r = TideSchool.GateRadius;
            if (!active)
            {
                if (done) Lotus(p,23,i);
                Arc(p,done ? 30 : 14,0,Tau,1.2f,Fade(tint,done ? .48f : .24f));
                Disc(p,4,4,tint,Fade(tint,.15f));
                return;
            }
            Disc(p,r,r,Fade(tint,.04f),Fade(tint,.16f));
            Arc(p,r,0,Tau,1.2f,Fade(tint,.72f));
            for (int j = 0; j < 36; j++)
            {
                Vector2 d = Dir(j*Tau/36);
                Stroke(p+d*(r+3),p+d*(r+(j%3==0 ? 9 : 5)),1.3f,Fade(tint,.68f));
            }
            Arc(p,r-5,Mathf.PI/2,-Tau*school.Charge,3.5f,Ivory);
            float pulse = Mathf.Repeat(t*.36f,1);
            Arc(p,10+32*pulse,0,Tau,1,Fade(tint,.45f*(1-pulse)));
            for (int j = 0; j < 4; j++)
            {
                Vector2 a = Dir(j*Tau/4 + Mathf.PI*.25f), n = Side(a);
                Quad(p+a*2,p+a*9+n*3,p+a*18,p+a*9-n*3,Fade(tint,.86f));
            }
        }
        static readonly float[] KoiLength = { 10, 9.1f, 7.2f, 4, 0, -3.8f, -7.6f, -10 };
        static readonly float[] KoiWidth = { .4f, 1.7f, 2.9f, 3.8f, 3.7f, 2.9f, 1.5f, .62f };

        void Koi(TideSchool.Fish fish, int index)
        {
            Vector2 p = fish.position;
            Vector2 f = fish.velocity.sqrMagnitude > .01f ? fish.velocity.normalized : Vector2.right;
            Vector2 n = Side(f);
            float size = fish.size*(fish.golden ? 1.25f : 1);
            f *= size; n *= size;
            float wiggle = Mathf.Sin(fish.phase);
            Color body = fish.golden ? Rgb(0xffb54c) : (index%4 == 0 ? Rgb(0xf7cab2) : Rgb(0xc6dfd0));
            Color fin = Fade(Color.Lerp(body,Jade,.21f), .80f);
            Vector2 Spine(float x) => p + f*x + n*(wiggle*.025f*Mathf.Min(0,x)*Mathf.Min(0,x));
            Vector2 stem = Spine(-10), tail = stem-f*5+n*(wiggle*1.8f);
            Vector2 shadow = new Vector2(2.2f,-4.5f);
            Quad(Spine(10)+shadow,Spine(2)+n*3+shadow,tail+shadow,Spine(2)-n*3+shadow,Fade(Ink,.42f));
            Quad(stem,tail-f*.2f+n*4.2f,tail-f*2.3f+n*4.9f,tail+f*.7f,fin);
            Quad(stem,tail+f*.7f,tail-f*1.8f-n*4.1f,tail+f*.9f-n*3.1f,fin);
            for (int side = -1; side <= 1; side+=2)
            {
                Vector2 tip = Spine(-4)+n*(side*(6.2f+.6f*wiggle));
                Quad(Spine(4),tip,tip-f*2,Spine(-2)+n*(side*2),fin);
            }
            Color flank = Color.Lerp(body,Green,.24f);
            for (int k = 1; k < KoiLength.Length; k++)
            {
                Vector2 a = Spine(KoiLength[k-1]), b = Spine(KoiLength[k]);
                Vector2 wa = n*KoiWidth[k-1], wb = n*KoiWidth[k];
                Quad(a+wa,b+wb,b,a,body);
                Quad(a,b,b-wb,a-wa,flank);
            }
            Color patch = fish.golden ? Ivory : index%4 == 0 ? Rgb(0xc34d38) : Rgb(0x618f89);
            Quad(Spine(5)+n*2.8f,Spine(1)+n*3.1f,Spine(-1)-n*.8f,Spine(3)-n*(1.2f+.6f*(index%3)),patch);
            Quad(Spine(-4)+n*1.8f,Spine(-6)+n,Spine(-7)-n,Spine(-5)-n*2,patch);
            Stroke(Spine(6)+n*2.15f,Spine(2)+n*2.8f,.66f,Fade(Ivory,.72f));
            Disc(Spine(7.3f)+n*1.7f,.65f,.65f,Ink,Ink,6);
            Disc(Spine(7.3f)-n*1.7f,.65f,.65f,Ink,Ink,6);
        }
    }
}
