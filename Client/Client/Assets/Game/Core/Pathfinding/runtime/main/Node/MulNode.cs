using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unity.Mathematics;


public class MulNode
{
    public Dictionary<long, MulNodeInfo> Nodes = new();

    private bool isFinding;
    private int searchVersion;

    public bool TryBeginSearch(out int version)
    {
        version = searchVersion;
        if (isFinding) return false;
        if (searchVersion == int.MaxValue)
        {
            foreach (var node in Nodes.Values) node.Visit(0);
            searchVersion = 0;
        }
        version = ++searchVersion;
        isFinding = true;
        return true;
    }

    public void EndSearch() => isFinding = false;

    public MulNodeInfo CreateNode(long id, float3 pos)
    {
        if (!Nodes.TryGetValue(id, out var node))
            Nodes[id] = node = new MulNodeInfo() { id = id, position = pos, Node = this };
        return node;
    }
    public MulNodeInfo GetNode(long id)
    {
        Nodes.TryGetValue(id, out var node);
        return node;
    }
}
