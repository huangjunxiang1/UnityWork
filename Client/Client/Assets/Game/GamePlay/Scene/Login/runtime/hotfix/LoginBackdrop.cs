using UnityEngine;
using UnityEngine.UIElements;

internal sealed class LoginBackdrop : VisualElement
{
    readonly Image model;
    readonly SLoader loader = Game.Loader;
    readonly Transform[] rotors = new Transform[3];
    readonly Quaternion[] rest = new Quaternion[3];
    GameObject rig;
    Transform nucleus, iris, dust, sweep;
    Camera lens;
    Material template, composite;
    readonly RenderTexture[] glow = new RenderTexture[6];
    RenderTexture cameraTarget, output;
    IVisualElementScheduledItem animation;
    int pointer = -1;
    Vector2 last, velocity;
    float lastMove, travel;
    Quaternion spin = Quaternion.identity;

    void Grab(PointerDownEvent e)
    {
        if (!lens || pointer >= 0 || e.button != 0 ||
            Vector2.Distance(e.localPosition, model.contentRect.center) > model.contentRect.width * .45f) return;
        pointer = e.pointerId;
        last = e.position;
        lastMove = Time.unscaledTime;
        travel = 0;
        velocity = Vector2.zero;
        model.CapturePointer(pointer);
        e.StopPropagation();
    }

    void Drag(PointerMoveEvent e)
    {
        if (pointer != e.pointerId) return;
        Vector2 delta = (Vector2)e.position - last;
        if (delta.sqrMagnitude == 0) return;
        last = e.position;
        travel += delta.magnitude;
        Vector2 degrees = delta * (200f / Mathf.Max(1, model.contentRect.width));
        Rotate(degrees);
        float now = Time.unscaledTime;
        velocity = Vector2.ClampMagnitude(degrees / Mathf.Max(.008f, now - lastMove), 520);
        lastMove = now;
    }

    void Rotate(Vector2 delta)
    {
        spin = Quaternion.AngleAxis(delta.magnitude, new Vector3(-delta.y, -delta.x, 0)) * spin;
    }

    void Drop(bool cancel)
    {
        if (pointer < 0) return;
        int id = pointer;
        pointer = -1;
        if (cancel || Time.unscaledTime - lastMove > .12f) velocity = Vector2.zero;
        else if (travel < 5) velocity = new Vector2(340, -90);
        if (model.HasPointerCapture(id)) model.ReleasePointer(id);
    }

    void LayoutModel()
    {
        float w = contentRect.width, h = contentRect.height;
        bool visible = h > 0 && w > h * 1.37f;
        model.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (!visible)
        {
            DetachModel();
            return;
        }
        float size = Mathf.Min(.80f*h, .52f*w);
        model.style.width = model.style.height = size;
        model.style.left = .255f*w - size/2;
        model.style.top = .48f*h - size/2;
        if (panel != null && !rig) AttachModel();
    }

    void AttachModel()
    {
        try
        {
            rig = loader.LoadGameObject("Module_Login_OrbitRig", ReleaseMode.Destroy);
            template = loader.Load<Material>("Module_Login_OrbitComposite");
            composite = new Material(template);
            var root = rig.transform;
            for (int i = 0; i < rotors.Length; i++)
            {
                rotors[i] = root.Find("Rotor" + i);
                rest[i] = rotors[i].localRotation;
            }
            nucleus = root.Find("Nucleus");
            iris = nucleus.Find("Iris");
            dust = root.Find("Dust");
            sweep = root.Find("Sweep");
            lens = rig.GetComponentInChildren<Camera>(true);
            int size = Mathf.Clamp(Mathf.CeilToInt(Screen.height * 1.28f), 768, 1792);
            cameraTarget = new RenderTexture(size, size, 24, RenderTextureFormat.DefaultHDR);
            var descriptor = cameraTarget.descriptor;
            descriptor.msaaSamples = 4;
            cameraTarget.antiAliasing = SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor);
            for (int i = 0; i < glow.Length; i++)
            {
                int edge = size >> (i+1);
                glow[i] = new RenderTexture(edge, edge, 0, RenderTextureFormat.DefaultHDR)
                    { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            }
            composite.SetTexture("_NearGlow", glow[1]);
            composite.SetTexture("_MidGlow", glow[3]);
            composite.SetTexture("_FarGlow", glow[5]);
            output = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32);
            lens.targetTexture = cameraTarget;
            lens.enabled = true;
            animation = schedule.Execute(RenderModel).Every(16);
        }
        catch (System.Exception error)
        {
            DetachModel();
            Debug.LogException(error);
        }
    }

    void RenderModel()
    {
        if (!lens) return;
        float t = Time.unscaledTime;
        if (pointer < 0)
        {
            float dt = Mathf.Min(.05f, Time.unscaledDeltaTime);
            if (velocity.sqrMagnitude > 1)
            {
                Rotate(velocity * dt);
                velocity *= Mathf.Exp(-2.5f * dt);
            }
            if (velocity.sqrMagnitude < 2500)
                spin = Quaternion.Slerp(spin, Quaternion.identity, 1 - Mathf.Exp(-2 * dt));
        }
        for (int i = 0; i < rotors.Length; i++)
        {
            float tilt = 17 * Mathf.Sin(t * (.29f + i * .08f) + i);
            rotors[i].localRotation = spin * Quaternion.AngleAxis(tilt, Vector3.right) * rest[i]
                * Quaternion.AngleAxis(t * (i == 1 ? -21 : 12 + 11*i), Vector3.forward);
        }
        nucleus.localRotation = spin * Quaternion.Euler(16 * Mathf.Cos(t * .43f), 22 * Mathf.Sin(t * .57f), t * 17);
        if (iris) iris.localRotation = Quaternion.AngleAxis(-t * 51, Vector3.forward);
        dust.localRotation = Quaternion.Euler(0, t * 4, t * 6);
        sweep.localPosition = new Vector3(1.55f*Mathf.Cos(t*.62f), 1.55f*Mathf.Sin(t*.62f), -.88f);
        if (!cameraTarget.IsCreated()) return;
        var previous = RenderTexture.active;
        try
        {
            Graphics.Blit(cameraTarget, glow[0], composite, 0);
            for (int i = 1; i < glow.Length; i++)
                Graphics.Blit(glow[i-1], glow[i], composite, 1);
            Graphics.Blit(cameraTarget, output, composite, 2);
        }
        finally { RenderTexture.active = previous; }
        if (model.image != output) model.image = output;
        model.MarkDirtyRepaint();
    }

    void DetachModel()
    {
        Drop(true);
        spin = Quaternion.identity;
        velocity = Vector2.zero;
        animation?.Pause();
        animation = null;
        model.image = null;
        if (lens) { lens.enabled = false; lens.targetTexture = null; }
        if (rig) loader.Release(rig);
        if (composite) Object.Destroy(composite);
        if (template) loader.Release(template);
        template = null;
        for (int i = 0; i < glow.Length; i++)
        {
            if (glow[i]) Object.Destroy(glow[i]);
            glow[i] = null;
        }
        if (cameraTarget) { cameraTarget.Release(); Object.Destroy(cameraTarget); }
        if (output) { output.Release(); Object.Destroy(output); }
        rig = null;
        composite = null;
        cameraTarget = output = null;
        lens = null;
    }

    public LoginBackdrop()
    {
        model = new Image { pickingMode = PickingMode.Position };
        model.RegisterCallback<PointerDownEvent>(Grab);
        model.RegisterCallback<PointerMoveEvent>(Drag);
        model.RegisterCallback<PointerUpEvent>(e => { if (pointer == e.pointerId) Drop(false); });
        model.RegisterCallback<PointerCancelEvent>(e => { if (pointer == e.pointerId) Drop(true); });
        model.RegisterCallback<PointerCaptureOutEvent>(e => { if (pointer == e.pointerId) Drop(true); });
        model.style.position = Position.Absolute;
        Add(model);
        RegisterCallback<AttachToPanelEvent>(_ => LayoutModel());
        RegisterCallback<DetachFromPanelEvent>(_ => DetachModel());
        RegisterCallback<GeometryChangedEvent>(_ => LayoutModel());
        pickingMode = PickingMode.Ignore;
        this.StretchToParentSize();
        style.overflow = Overflow.Hidden;
        style.backgroundColor = (Color)new Color32(4, 10, 25, 255);
        generateVisualContent += context => DrawSky(context, contentRect.width, contentRect.height, Time.unscaledTime*.32f);
        schedule.Execute(MarkDirtyRepaint).Every(33);
    }

    static Vertex Point(float x, float y, Color color) =>
        new Vertex { position = new Vector3(x, y, Vertex.nearZ), tint = color };

    static void Join(MeshWriteData mesh, int k)
    {
        mesh.SetNextIndex((ushort)(k-2)); mesh.SetNextIndex((ushort)k); mesh.SetNextIndex((ushort)(k-1));
        mesh.SetNextIndex((ushort)k); mesh.SetNextIndex((ushort)(k+1)); mesh.SetNextIndex((ushort)(k-1));
    }

    static void DrawSky(MeshGenerationContext context, float w, float h, float t)
    {
        float cx = w * (w > 1.37f*h ? .255f : .5f), cy = h*.48f;
        float scale = Mathf.Min(.76f*h,.51f*w);
        const int n = 160;
        void Halo(float x, float y, float rx, float ry, Color tint)
        {
            var m = context.Allocate(n+2,n*3);
            m.SetNextVertex(Point(x,y,tint));
            tint.a = 0;
            for(int i=0;i<=n;i++)
            {
                float a = 2*Mathf.PI*i/n;
                m.SetNextVertex(Point(x+rx*Mathf.Cos(a),y+ry*Mathf.Sin(a),tint));
                if(i==0) continue;
                m.SetNextIndex(0); m.SetNextIndex((ushort)i); m.SetNextIndex((ushort)(i+1));
            }
        }
        Halo(cx,cy,scale*.86f,scale*.83f,new Color32(10,67,120,111));
        Halo(w*.58f,0,w*.55f,h*.7f,new Color32(74,55,150,84));
        if (w > h * 1.37f)
        {
            float lift = .435f + .006f * Mathf.Sin(t * 1.3f);
            Halo(cx,cy+scale*lift,scale*.40f,scale*.062f,new Color32(16,111,170,33));
            Halo(cx,cy+scale*lift,scale*.22f,scale*.015f,new Color32(30,175,224,57));
            Halo(cx,cy+scale*lift,scale*.095f,scale*.004f,new Color32(89,214,255,90));
        }
        const int count = 480;
        var stars = context.Allocate(count*4,count*6);
        var random = new System.Random(709);
        for(int i=0;i<count;i++)
        {
            float x = (float)random.NextDouble()*w, y = (float)random.NextDouble()*h;
            float s = (.45f + Mathf.Pow((float)random.NextDouble(),6)*2.1f)*h/900;
            Color c = new Color(.72f,.88f,1,.55f+.32f*Mathf.Sin(t*3+i));
            stars.SetNextVertex(Point(x-s,y,c));
            stars.SetNextVertex(Point(x,y+s,c));
            stars.SetNextVertex(Point(x,y-s,c));
            stars.SetNextVertex(Point(x+s,y,c));
            Join(stars,i*4+2);
        }
    }
}
