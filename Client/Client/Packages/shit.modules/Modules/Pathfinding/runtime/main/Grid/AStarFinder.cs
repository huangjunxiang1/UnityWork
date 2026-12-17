#if UNITY_6000_7_OR_NEWER || Native
#define PATHFINDING_NATIVE
#endif
using Core;
using System;
#if PATHFINDING_NATIVE
using Unity.Collections;
#endif
using Unity.Mathematics;

public class AStarFinder
{
    public AStarData astar { get; private set; }
    public bool findResult => job.nodes.Length != 0;

    public AStarFinderJob job;

    public int ExploredCount => job.nodes.Length;

    public (int2 xy, int parent, int depth) GetExploredNode(int index)
    {
        var node = job.nodes[index];
        return (node.xy, node.link, node.step);
    }

    public void Init(AStarData astar)
    {
        this.astar = astar;
        job.data = astar.data;
#if PATHFINDING_NATIVE
        if (!job.groups.IsCreated)
            job.groups = new(10, Unity.Collections.Allocator.Persistent);
        if (!job.nodes.IsCreated)
            job.nodes = new(100, Unity.Collections.Allocator.Persistent);
        if (!job.targets.IsCreated)
            job.targets = new(10, Unity.Collections.Allocator.Persistent);
#else
        job.groups ??= new(10);
        job.nodes ??= new(100);
        job.targets ??= new();
#endif
    }
    public bool Finding(int2 from,
                        int2 to,
                        int power = int.MaxValue,
                        int near = 0,
                        AStarVolume targetVolume = null,
                        PathFindingMethod algorithm = PathFindingMethod.AStar,
                        PathFindingRound round = PathFindingRound.R4)
    {

        if (from.x < 0 || from.y < 0 || from.x >= this.astar.size.x || from.y >= this.astar.size.y)
        {
            Loger.Error(new ArgumentOutOfRangeException());
            return false;
        }
        if (to.x < 0 || to.y < 0 || to.x >= this.astar.size.x || to.y >= this.astar.size.y)
        {
            Loger.Error(new ArgumentOutOfRangeException());
            return false;
        }
        if ((this.astar.data.ElementAt(from.y * this.astar.size.x + from.x).data & 1) == 0 || (this.astar.data.ElementAt(to.y * this.astar.size.x + to.x).data & 1) == 0)
            return false;

        if (astar.isFinding)
        {
            Loger.Error("cannot finding in mul thread");
            return false;
        }
        targetVolume ??= AStarVolume.Empty;
        job.groups.Clear();
        job.nodes.Clear();

        job.targets.Clear();
        job.gridType = astar.gridType;
        job.hexParityType = astar.hexParityType;
        job.hexFacingType = astar.hexFacingType;
        job.targetMin = new int3(int.MaxValue);
        job.targetMax = new int3(int.MinValue);
        foreach (var item in targetVolume.GetAllNearPoints(astar, to, near))
        {
            job.targets.Add(item);
            int3 point = job.HeuristicCoordinates(item);
            job.targetMin = math.min(job.targetMin, point);
            job.targetMax = math.max(job.targetMax, point);
        }

        if (job.targetMin.x == int.MaxValue)
            return false;
        if (algorithm == PathFindingMethod.Breadth)
            return astar.FindTarget(xy => job.targets.Contains(xy), from, out _, round);
        if (power < 0)
            return false;

        astar.CheckVersionValue();
        job.vs = ++astar.vs;
        job.size = astar.size;
        job.power = power;
        job.round = round;
        // 每格最多消耗 127，最短合法路线不需要重复经过同一格。
        job.trackBudget = power < 127L * ((long)job.size.x * job.size.y - 1);
        job.minStep = job.EstimateSteps(from);
        job.nodes.Add(new()
        {
            xy = from,
            link = -1,
            next = -1
        });
        job.groups.Add(0);

        astar.isFinding = true;
        try
        {
#if PATHFINDING_NATIVE
            Unity.Jobs.IJobExtensions.Schedule(job).Complete();
#else
            job.Execute();
#endif
            return findResult;
        }
        finally
        {
            astar.isFinding = false;
        }
    }

    public void GetGrids(FastList<int2> ret)
    {
        if (!findResult) return;
        var t = job.nodes[job.nodes.Length - 1];
        int index = ret.Count;
        while (true)
        {
            ret.Add(t.xy);
            if (t.link == -1)
                break;
            t = job.nodes[t.link];
        }
        ret.Reverse(index, ret.Count - index);
    }

#if PATHFINDING_NATIVE
    /// <summary>Appends the path to a caller-allocated list in start-to-goal order.</summary>
    public void GetGrids(NativeList<int2> ret)
    {
        if (!findResult) return;
        var node = job.nodes[job.nodes.Length - 1];
        int end = ret.Length + node.step;
        ret.Length = end + 1;
        for (int index = end; ; index--)
        {
            ret[index] = node.xy;
            if (node.link == -1)
                break;
            node = job.nodes[node.link];
        }
    }
#endif

    public void Dispose()
    {
        job.groups.Dispose();
        job.nodes.Dispose();
#if PATHFINDING_NATIVE
        job.targets.Dispose();
#endif
    }
}
