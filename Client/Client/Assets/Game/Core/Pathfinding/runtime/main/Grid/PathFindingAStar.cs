using System;
using System.IO;
using Unity.Mathematics;
using UnityEngine;

[ExecuteInEditMode]
[RequireComponent(typeof(MeshFilter),typeof(MeshRenderer),typeof(BoxCollider))]
public class PathFindingAStar : MonoBehaviour
{
    public PathGridType gridType = PathGridType.Rect;
    public HexParityType hexParityType = HexParityType.Even;
    public HexFacingType hexFacingType = HexFacingType.Up;
    public float3 gridSize = new(1, 0, 1);
    public int2 aStarSize = new int2(10, 10);
    private const string MapDirectory = "Game/Core/Pathfinding/assets/raw/Map";
    private const string PreviousMapDirectory = "Game/Core/Pathfinding/res/Map";
    private const string LegacyMapDirectory = "Res/Config/raw/Map/AStarData";
    private const string MaterialAddress = "Module_Pathfinding_AStarView_Mat";
    public string savePath = MapDirectory;
    public bool view = true;

    internal byte[] data;
    internal int2 dataSize;
    GraphicsBuffer buffer;
    [NonSerialized]
    public AStarData astar;
    int[] cost;
    int[] tempSet = new int[1];
    private Material viewMaterial, originalMaterial;
    private Mesh viewMesh, originalMesh;
    private Material loadedTemplate;
    private SLoader materialLoader;

    private string MapSceneName => string.IsNullOrEmpty(gameObject.scene.name)
        ? UnityEngine.SceneManagement.SceneManager.GetActiveScene().name : gameObject.scene.name;

    private string MapFolder
    {
        get
        {
            if (string.IsNullOrWhiteSpace(savePath)) return null;
            string folder = savePath.Replace('\\', '/');
            if (folder.StartsWith("Assets/", StringComparison.Ordinal)) folder = folder.Substring(7);
            string full = Path.GetFullPath(Path.Combine(Application.dataPath, folder));
            string relative = Path.GetRelativePath(Application.dataPath, full).Replace('\\', '/').TrimEnd('/');
            return relative == LegacyMapDirectory || relative == PreviousMapDirectory ? MapDirectory : relative;
        }
    }

    internal string MapFilePath => MapFolder is string folder
        ? Path.Combine(Application.dataPath, folder, MapSceneName + ".bytes") : null;

    void change()
    {
        if (cost == null || cost.Length != astar.size.x * astar.size.y)
            cost = new int[astar.size.x * astar.size.y];
        if (buffer == null || buffer.count != astar.size.x * astar.size.y)
        {
            buffer?.Dispose();
            buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, astar.size.x * astar.size.y, 4);
        }

        for (int i = 0; i < astar.data.Length; i++)
        {
            var b = astar.data[i];
            cost[i] = data[i];
            cost[i] |= b.Occupation << 8;
            cost[i] |= b.PathOccupation << 16;
        }
        buffer.SetData(cost);
    }
    public void Load()
    {
        string folder = MapFolder;
        if (folder == null)
        {
            Debug.LogError("path is null");
            return;
        }
        byte[] bytes = null;
        if (!Application.isEditor && folder == MapDirectory)
        {
            bytes = Game.Loader?.LoadRaw("Module_Pathfinding_" + MapSceneName);
        }
        else
        {
            string file = MapFilePath;
            if (Application.isEditor && folder == MapDirectory && !File.Exists(file))
                file = Path.Combine(Application.dataPath, LegacyMapDirectory, MapSceneName + ".bytes");
            if (File.Exists(file)) bytes = File.ReadAllBytes(file);
        }
#if UNITY_EDITOR
        UnsubscribeGrid();
#endif
        if (bytes != null)
        {
            using var buffer = new DBuffer(bytes);
            gridType = (PathGridType)buffer.Readint();
            hexParityType = (HexParityType)buffer.Readint();
            hexFacingType = (HexFacingType)buffer.Readint();
            transform.position = buffer.Readfloat3();
            gridSize = buffer.Readfloat3();
            aStarSize = math.max(buffer.Readint2(), 1);
            data = buffer.Readbytes();
            buffer.Seek(0);
            astar = new(buffer);
        }
        else
        {
            data = new byte[aStarSize.x * aStarSize.y];
            astar = new(aStarSize.x, aStarSize.y, data, transform.position, gridSize, gridType, hexParityType, hexFacingType);
        }
        dataSize = aStarSize;
    }
    private void OnEnable()
    {
        Load();
        this.View(view);
    }
    private void OnValidate()
    {
        this.View(view);
    }

#if UNITY_EDITOR
    void gridChange(int2 xy)
    {
        int index = xy.y * astar.size.x + xy.x;
        tempSet[0] = astar.data[index].data | (astar.data[index].Occupation << 8) | (astar.data[index].PathOccupation << 16);
        buffer.SetData(tempSet, 0, index, 1);
    }

    void UnsubscribeGrid()
    {
        if (astar == null) return;
        astar.gridChange -= gridChange;
        astar.change -= change;
    }
#endif
    private void OnDisable() => ReleaseView();

    public void View(bool view)
    {
        this.view = view;
        if (view && this.enabled && this.gameObject.activeSelf)
        {
            Init();
        }
        else
        {
            ReleaseView();
        }
    }

    private void ReleaseMaterial()
    {
        if (viewMaterial)
        {
            var renderer = GetComponent<MeshRenderer>();
            if (renderer && renderer.sharedMaterial == viewMaterial) renderer.sharedMaterial = originalMaterial;
            DestroyViewObject(viewMaterial);
        }
        viewMaterial = null;
        originalMaterial = null;
        if (loadedTemplate && materialLoader != null && !materialLoader.isDisposed)
            materialLoader.Release(loadedTemplate);
        loadedTemplate = null;
        materialLoader = null;
    }

    private static void DestroyViewObject(UnityEngine.Object value)
    {
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }

    private void ReleaseView()
    {
#if UNITY_EDITOR
        UnsubscribeGrid();
#endif
        if (viewMesh)
        {
            var filter = GetComponent<MeshFilter>();
            if (filter && filter.sharedMesh == viewMesh) filter.sharedMesh = originalMesh;
            DestroyViewObject(viewMesh);
        }
        viewMesh = null;
        originalMesh = null;
        ReleaseMaterial();
        buffer?.Dispose();
        buffer = null;
    }

    private Material GetViewMaterial()
    {
        var renderer = GetComponent<MeshRenderer>();
        if (viewMaterial && renderer.sharedMaterial == viewMaterial) return viewMaterial;
        ReleaseMaterial();
        originalMaterial = renderer.sharedMaterial;
        var template = originalMaterial;
        if (!template)
        {
#if UNITY_EDITOR
            template = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Game/Core/Pathfinding/assets/res/AStarView_Mat.mat");
#else
            if (Game.Loader?.HasAsset(MaterialAddress) == true)
            {
                materialLoader = Game.Loader;
                loadedTemplate = materialLoader.Load<Material>(MaterialAddress);
                template = loadedTemplate;
            }
#endif
        }
        if (!template) return null;
        viewMaterial = new Material(template) { hideFlags = HideFlags.DontSave };
        renderer.sharedMaterial = viewMaterial;
        return viewMaterial;
    }
    void Init()
    {
#if UNITY_EDITOR
        UnsubscribeGrid();
#endif
        if (Application.isPlaying && astar == null)
        {
            astar = Game.Data?.Get<AStarData>(false);
            if (astar != null)
            {
                this.gridType = astar.gridType;
                this.hexParityType = astar.hexParityType;
                this.hexFacingType = astar.hexFacingType;
                this.transform.position = astar.start;
                this.gridSize = astar.gridSize;
                this.aStarSize = astar.size;
            }
        }

        if (astar == null) return;

        var filter = GetComponent<MeshFilter>();
        if (!viewMesh) viewMesh = new Mesh { hideFlags = HideFlags.DontSave };
        if (filter.sharedMesh != viewMesh) originalMesh = filter.sharedMesh;
        Mesh mesh = viewMesh;
        float3 size = gridType == PathGridType.Rect ? gridSize : gridSize * new float3((float2)1, 1.1f);
        Vector3[] verts = new Vector3[4]
        {
               size*new float3(-2,0,-2),
               size*new float3(astar.size.x + 2,0,-2),
               size*new float3(-2,0,astar.size.y + 2),
               size*new float3(astar.size.x + 2,0,astar.size.y + 2)
        };
        mesh.vertices = verts;
        mesh.triangles = new int[] { 0, 2, 1, 1, 2, 3 };
        mesh.uv = new Vector2[4]
        {
               new Vector2(0,0),
               new Vector2(1,0),
               new Vector2(0,1),
               new Vector2(1,1),
        };

#if UNITY_EDITOR
        if (astar != null)
        {
            astar.gridChange += gridChange;
            astar.change += change;
        }
#endif
        change();

        // 应用 Mesh
        filter.sharedMesh = mesh;
        var mat = GetViewMaterial();
        if (mat)
        {
            mat.SetVector("_StartPos", new float4(astar.start.xz, 0, 0));
            mat.SetVector("_GridSize", new float4(gridSize.xz, 0, 0));
            mat.SetVector("_Size", new float4(astar.size.xy, 0, 0));
            mat.SetBuffer("_Data", buffer);
            if (this.gridType == PathGridType.Rect)
                mat.EnableKeyword("GridType_Rect");
            else
            {
                mat.DisableKeyword("GridType_Rect");
                mat.SetFloat("_hexParityType", (int)hexParityType);
                mat.SetFloat("_hexFacingType", (int)hexFacingType);
            }
        }
        var box = this.gameObject.GetComponent<BoxCollider>();
        box.center = mesh.bounds.center;
        box.size = new Vector3(mesh.bounds.size.x * 2, 0.001f, mesh.bounds.size.z * 2);
    }
}
