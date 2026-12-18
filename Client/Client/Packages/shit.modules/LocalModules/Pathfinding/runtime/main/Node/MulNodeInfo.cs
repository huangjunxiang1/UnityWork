using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unity.Mathematics;


public class MulNodeInfo
{
    public long id { get; internal set; }
    public float3 position { get; internal set; }
    public MulNode Node { get; internal set; }

    public List<MulNodeLinkInfo> Next { get; } = new();

    private int visitedVersion;

    public bool Visit(int searchVersion)
    {
        if (visitedVersion == searchVersion) return false;
        visitedVersion = searchVersion;
        return true;
    }

    public void AddNext(long id, float distance)
    {
        if (Next.FindIndex(t => t.Node.id == id) != -1)
            return;
        var n = Node.GetNode(id);
        var link = new MulNodeLinkInfo() { Node = n, Distance = distance };
        Next.Add(link);
    }
}
