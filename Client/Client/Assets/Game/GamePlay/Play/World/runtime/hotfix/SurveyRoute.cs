using System;
using UnityEngine;

internal sealed class SurveyRoute : IDisposable
{
    static readonly Vector3[] Sites = { new(4.5f, 0, 3), new(-10, 0, 11), new(15, 0, 21) };
    static readonly string[] Names = { "林口", "西岭", "北望台" };
    const float LampHeight = 3.4f;
    const float Reach = 3f;
    readonly Transform[] lanterns = new Transform[Sites.Length];
    readonly LineRenderer[] crowns = new LineRenderer[Sites.Length];
    readonly LineRenderer[] trails = new LineRenderer[Sites.Length - 1];
    readonly Transform[] meridians = new Transform[Sites.Length];
    readonly Material stone, amber, teal, brass, ivory;
    int lit;
    float messageUntil;
    string message;
    Transform bridge;

    internal SurveyRoute(Transform parent, Material surface)
    {
        var litSurface = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.defaultMaterial;
        if (!litSurface) litSurface = surface;
        stone = Ink(litSurface, new Color(.36f, .23f, .16f));
        teal = Ink(litSurface, new Color(.21f, .51f, .49f));
        amber = Ink(surface, new Color(1.95f, .95f, .25f));
        brass = Ink(litSurface, new Color(.84f, .56f, .28f));
        ivory = Ink(litSurface, new Color(.94f, .87f, .66f));
        BuildFootbridge(parent);

        for (int i = 0; i < Sites.Length; i++)
        {
            var station = new GameObject(Names[i]).transform;
            station.SetParent(parent, false);
            station.localPosition = Sites[i];
            Solid(station, PrimitiveType.Cylinder, Vector3.up * .14f, new Vector3(2.1f, .14f, 2.1f), stone);
            Solid(station, PrimitiveType.Cylinder, Vector3.up * .32f, new Vector3(1.48f, .1f, 1.48f), teal);
            // The chip at the north end and every fourth brass tick read like a compass rose.
            for (int tick = 0; tick < 16; tick++)
            {
                Quaternion orientation = Quaternion.Euler(0, tick * 22.5f, 0);
                Vector3 radial = orientation * Vector3.forward;
                var inlay = Solid(station, PrimitiveType.Cube, radial*.88f + Vector3.up*.297f,
                    new Vector3(.038f,.025f,tick%4==0 ? .25f : .11f),tick==0 ? ivory : brass);
                inlay.localRotation = orientation;
            }
            for (int j = 0; j < 3; j++)
            {
                Vector3 spoke = Quaternion.Euler(0, 120 * j, 0) * Vector3.forward * .68f;
                Solid(station, PrimitiveType.Cube, spoke + Vector3.up * 1.47f, new Vector3(.14f, 2.4f, .14f), teal);
            }

            lanterns[i] = Solid(station, PrimitiveType.Cube, Vector3.up * LampHeight, Vector3.one * .78f, i == 0 ? amber : teal);
            crowns[i] = Orbit(station, brass, 1.16f, .052f);
            meridians[i] = Orbit(station, i == 0 ? amber : teal, .94f, .038f).transform;
            var equator = Orbit(station, ivory, .75f, .027f);
            equator.transform.localRotation = Quaternion.Euler(12, 0, -12);

            if (i == 0) continue;
            var trail = trails[i - 1] = Line(parent, amber, .088f);
            trail.positionCount = 32;
            for (int j = 0; j < trail.positionCount; j++)
            {
                float t = j / (trail.positionCount - 1f);
                trail.SetPosition(j, Vector3.Lerp(Sites[i - 1], Sites[i], t)
                    + Vector3.up * (LampHeight + Mathf.Sin(Mathf.PI * t) * 2.3f));
            }
            trail.enabled = false;
        }
    }

    static Material Ink(Material source, Color color) => new Material(source) { color = color };

    internal static bool IsClearing(float x, float z)
    {
        if (x*x + z*z < 8f) return true;
        foreach (var site in Sites)
            if ((x-site.x)*(x-site.x)+(z-site.z)*(z-site.z) < 7f) return true;
        return false;
    }

    void BuildFootbridge(Transform parent)
    {
        const float z = 1.2f;
        float x = -5.7f+2.6f*Mathf.Sin(z*.22f)+.9f*Mathf.Sin(z*.59f);
        bridge = new GameObject("Cedar footbridge").transform;
        bridge.SetParent(parent,false);
        bridge.localPosition = new Vector3(x,0,z);
        bridge.localRotation = Quaternion.Euler(0,18,0);
        const int boards=19;
        for (int i=0; i<boards; i++)
        {
            float t = i/(boards-1f);
            float arch = Mathf.Sin(t*Mathf.PI);
            var board = Solid(bridge, PrimitiveType.Cube,
                new Vector3((t-.5f)*5.6f,.075f+arch*.38f,0),
                new Vector3(.302f,.13f,1.09f+.04f*Mathf.Sin(i*3f)), i%4==0 ? brass : stone);
            board.localRotation = Quaternion.Euler(0,0,Mathf.Cos(t*Mathf.PI)*12f);
        }
        for (int side=-1;side<=1;side+=2)
        {
            var handrail=Line(bridge,ivory,.043f);
            handrail.positionCount=41;
            for (int i=0;i<41;i++)
            {
                float t=i/40f;
                float y=.91f+.38f*Mathf.Sin(Mathf.PI*t)-.12f*Mathf.Abs(Mathf.Sin(t*4*Mathf.PI));
                handrail.SetPosition(i,new Vector3((t-.5f)*5.6f,y,side*.52f));
            }
            for (int i=0;i<=4;i++)
            {
                float t=i*.25f;
                var post=Solid(bridge,PrimitiveType.Cylinder,new Vector3((t-.5f)*5.6f,.47f+.38f*Mathf.Sin(Mathf.PI*t),side*.52f),
                    new Vector3(.095f,.49f,.095f),teal);
                Solid(post,PrimitiveType.Sphere,Vector3.up, new Vector3(1.3f,.24f,1.3f),brass);
            }
        }
    }

    internal float DeckHeight(Vector3 worldPosition)
    {
        Vector3 p = bridge.InverseTransformPoint(worldPosition);
        if (Mathf.Abs(p.z) > .60f || Mathf.Abs(p.x) > 2.93f) return 0f;
        return .14f + .38f*Mathf.Cos(p.x/2.93f*Mathf.PI*.5f);
    }

    static LineRenderer Orbit(Transform station, Material material, float radius, float width)
    {
        var orbit = Line(station, material, width);
        orbit.loop = true;
        orbit.positionCount = 72;
        orbit.transform.localPosition = Vector3.up * LampHeight;
        for (int n = 0; n < orbit.positionCount; n++)
            orbit.SetPosition(n, Quaternion.Euler(0, n * 360f / orbit.positionCount, 0) * Vector3.forward * radius);
        return orbit;
    }

    static Transform Solid(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
    {
        var obj = GameObject.CreatePrimitive(type);
        UnityEngine.Object.Destroy(obj.GetComponent<Collider>());
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = position;
        obj.transform.localScale = scale;
        obj.GetComponent<Renderer>().sharedMaterial = material;
        return obj.transform;
    }

    static LineRenderer Line(Transform parent, Material material, float width)
    {
        var go = new GameObject("Survey line");
        go.transform.SetParent(parent, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.widthMultiplier = width;
        line.sharedMaterial = material;
        return line;
    }

    internal void Tick()
    {
        for (int i = 0; i < lanterns.Length; i++)
        {
            float phase = Time.time * (i <= lit ? 1.7f : .5f) + i;
            lanterns[i].localPosition = Vector3.up * (LampHeight + .18f * Mathf.Sin(phase));
            lanterns[i].localRotation = Quaternion.Euler(35, phase * 34, 45);
            crowns[i].transform.localRotation = Quaternion.Euler(54, phase * 14, -18);
            meridians[i].localRotation = Quaternion.Euler(78, 80 - phase * 25, 32);
        }
    }

    float Distance(Vector3 position) => Vector2.Distance(new Vector2(position.x, position.z), new Vector2(Sites[lit].x, Sites[lit].z));

    internal bool TryGetBearing(Vector3 position, out float bearing)
    {
        bearing = 0f;
        if (lit == Sites.Length) return false;
        Vector3 direction = Sites[lit] - position;
        bearing = Mathf.Atan2(direction.x,direction.z) * Mathf.Rad2Deg;
        return true;
    }

    internal string Status(Vector3 position)
    {
        if (Time.time < messageUntil) return message;
        if (lit == Sites.Length) return "三站已连通   ·   林海航线完成";
        Vector3 delta = Sites[lit] - position;
        string eastWest = Mathf.Abs(delta.x) <= 2 ? "" : delta.x > 0 ? "东" : "西";
        string northSouth = Mathf.Abs(delta.z) <= 2 ? "" : delta.z > 0 ? "北" : "南";
        float distance = Distance(position);
        return distance < Reach ? $"按 E 点亮{Names[lit]}   ·   需要 1 份木材"
            : $"{lit + 1}/{Sites.Length}   前往{Names[lit]}   ·   {eastWest}{northSouth} {distance:0} 米";
    }

    internal bool Light(Vector3 position)
    {
        if (lit == Sites.Length || Distance(position) >= Reach) return false;
        WorldData.Inst.Res.TryGetValue((int)ResID.Wood, out long wood);
        messageUntil = Time.time + 2.5f;
        if (wood < 1)
        {
            message = "先去有树的格子按 L 采集木材";
            return false;
        }

        WorldData.Inst.Res[(int)ResID.Wood] = wood - 1;
        message = Names[lit] + "已点亮";
        if (lit > 0) trails[lit - 1].enabled = true;
        lit++;
        if (lit < lanterns.Length)
        {
            lanterns[lit].GetComponent<Renderer>().sharedMaterial = amber;
            meridians[lit].GetComponent<LineRenderer>().sharedMaterial = amber;
        }
        return true;
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(stone);
        UnityEngine.Object.Destroy(amber);
        UnityEngine.Object.Destroy(teal);
        UnityEngine.Object.Destroy(brass);
        UnityEngine.Object.Destroy(ivory);
    }
}
