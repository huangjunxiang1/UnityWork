using NUnit.Framework;
using Unity.Mathematics;

public class PathFindingNodeTests
{
    [Test]
    public void NodeSearchCanReuseTheSameGraphAfterAnUnreachableTarget()
    {
        var graph = new MulNode();
        var start = graph.CreateNode(1, new float3(0, 0, 0));
        var middle = graph.CreateNode(2, new float3(1, 0, 0));
        var end = graph.CreateNode(3, new float3(2, 0, 0));
        var isolated = graph.CreateNode(4, new float3(3, 0, 0));
        start.AddNext(end.id, 8);
        start.AddNext(middle.id, 1);
        middle.AddNext(end.id, 1);

        var finder = new PathFindingNodeComponent { Root = graph };
        Assert.That(finder.Finding(start.id, isolated.id), Is.False);
        Assert.That(finder.Finding(start.id, end.id), Is.True);
        CollectionAssert.AreEqual(new[] { start.position, middle.position, end.position }, finder.GetFindingPoints());
    }
}
