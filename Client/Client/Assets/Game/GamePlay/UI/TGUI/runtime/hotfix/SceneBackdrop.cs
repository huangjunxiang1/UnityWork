using UnityEngine;
using UnityEngine.UIElements;

internal sealed class SceneBackdrop : VisualElement
{
    public SceneBackdrop()
    {
        pickingMode = PickingMode.Ignore;
        this.StretchToParentSize();
        style.overflow = Overflow.Hidden;
        style.backgroundColor = (Color)new Color32(15, 24, 56, 255);
        generateVisualContent += Draw;
        schedule.Execute(MarkDirtyRepaint).Every(33);
    }

    static Vertex Point(float x, float y, Color color) =>
        new Vertex { position = new Vector3(x, y, Vertex.nearZ), tint = color };

    static void Join(MeshWriteData mesh, int k)
    {
        mesh.SetNextIndex((ushort)(k-2)); mesh.SetNextIndex((ushort)k); mesh.SetNextIndex((ushort)(k-1));
        mesh.SetNextIndex((ushort)k); mesh.SetNextIndex((ushort)(k+1)); mesh.SetNextIndex((ushort)(k-1));
    }

    void Draw(MeshGenerationContext context)
    {
        float w = contentRect.width, h = contentRect.height;
        if (w <= 1 || h <= 1) return;
        float t = Time.unscaledTime * .32f;
        float size = Mathf.Min(h, w * .82f);
        float cx = w * .5f;
        float cy = h * .405f;
        Color blue = new Color32(87, 147, 255, 255), violet = new Color32(164, 120, 255, 255);
        Color ice = new Color32(118, 239, 255, 255);
        const int slices = 96;
        var field = context.Allocate(4, 6);
        field.SetNextVertex(Point(0, 0, new Color32(16, 29, 64, 255)));
        field.SetNextVertex(Point(0, h, new Color32(30, 76, 125, 255)));
        field.SetNextVertex(Point(w, 0, new Color32(48, 39, 96, 255)));
        field.SetNextVertex(Point(w, h, new Color32(10, 17, 44, 255)));
        Join(field, 2);

        // Soft light under the folded mark.
        var glow = context.Allocate(slices+2, slices*3);
        glow.SetNextVertex(Point(cx, cy, new Color32(87, 146, 255, 173)));
        for (int i = 0; i <= slices; i++)
        {
            float angle = i * 2*Mathf.PI/slices;
            glow.SetNextVertex(Point(cx + Mathf.Cos(angle)*size*.65f, cy + Mathf.Sin(angle)*size*.62f,
                new Color32(74, 118, 255, 0)));
            if (i == 0) continue;
            glow.SetNextIndex(0); glow.SetNextIndex((ushort)i); glow.SetNextIndex((ushort)(i+1));
        }
        for (int layer = 0; layer < 3; layer++)
        {
            for (int line = 0; line < 10; line++)
            {
                var mesh = context.Allocate((slices+1)*2, slices*6);
                for (int i = 0; i <= slices; i++)
                {
                    float x = i/(float)slices, phase = t + layer*1.8f;
                    float y = h*(.71f + layer*.051f - .22f*x +
                        .13f*Mathf.Sin(x*5.6f + layer*.9f + .45f*Mathf.Sin(phase)) +
                        .039f*Mathf.Cos(x*9-phase) + line*.009f*Mathf.Sin(x*7+phase));
                    var tint = Color.Lerp(layer==0 ? ice : blue, violet, x);
                    tint.a = (line==0 ? .43f : .15f-line*.011f) * (.8f+.2f*Mathf.Cos(x*8+phase));
                    mesh.SetNextVertex(Point(x*w, y, tint));
                    if (line==0) tint.a = 0;
                    mesh.SetNextVertex(Point(x*w, y+(line==0 ? h*.23f : 1.25f), tint));
                    if (i>0) Join(mesh, i*2);
                }
            }
        }
        var shade = context.Allocate(4,6);
        Color clear = new Color32(9, 16, 47, 0), dark = new Color32(9, 16, 47, 234);
        shade.SetNextVertex(Point(0,h*.38f,clear));
        shade.SetNextVertex(Point(0,h*.83f,dark));
        shade.SetNextVertex(Point(w,h*.38f,clear));
        shade.SetNextVertex(Point(w,h*.83f,dark));
        Join(shade,2);
        var baseShade = context.Allocate(4,6);
        baseShade.SetNextVertex(Point(0,h*.83f,dark));
        baseShade.SetNextVertex(Point(0,h,dark));
        baseShade.SetNextVertex(Point(w,h*.83f,dark));
        baseShade.SetNextVertex(Point(w,h,dark));
        Join(baseShade,2);
        float r = size*.072f;
        cy += Mathf.Sin(t*2.4f)*size*.007f;
        void Facet(float ax,float ay,float bx,float by,float dx,float dy,Color a,Color b,Color d)
        {
            var face = context.Allocate(3,3);
            face.SetNextVertex(Point(cx+ax*r, cy+ay*r, a));
            face.SetNextVertex(Point(cx+bx*r, cy+by*r, b));
            face.SetNextVertex(Point(cx+dx*r, cy+dy*r, d));
            face.SetNextIndex(0); face.SetNextIndex(1); face.SetNextIndex(2);
        }
        Color white = Color.white;
        Facet(-1,0, 0,-1, 0,-.32f, ice,white,white);
        Facet(0,-1, 1,0, 0,-.32f, white,blue,ice);
        Facet(-1,0, 0,-.32f, -.35f,.33f, ice,white,blue);
        Facet(0,-.32f, 1,0, -.35f,.33f, blue,violet,ice);
        float gap = .12f+.04f*Mathf.Sin(t*3);
        Facet(-.35f,.33f+gap, 1,gap, 0,1+gap, ice,white,violet);
    }
}
