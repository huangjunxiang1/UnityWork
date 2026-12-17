#if UNITY_6000_7_OR_NEWER || Native
#define PATHFINDING_NATIVE
#endif
using Core;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

#if PATHFINDING_NATIVE
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
#endif

#if PATHFINDING_NATIVE && (UNITY_6000_6_OR_NEWER || Burst)
[Unity.Burst.BurstCompile]
#endif
public struct AStarFinderJob
#if PATHFINDING_NATIVE
    : Unity.Jobs.IJob
#endif
{
    internal struct AData
    {
        public int2 xy;
        public int link;

        public int cost;
        public int next;
        public int step;
    }

#if PATHFINDING_NATIVE
    public UnsafeList<AStarGrid> data;
#else
    public AStarGrid[] data;
#endif

    public int2 size;

#if PATHFINDING_NATIVE
    internal NativeList<int> groups;
    internal NativeList<AData> nodes;
    internal NativeHashSet<int2> targets;
#else
    internal FastList<int> groups;
    internal FastList<AData> nodes;
    internal HashSet<int2> targets;
#endif
    public int minStep;

    internal int3 targetMin;
    internal int3 targetMax;
    internal bool trackBudget;
    public int power;
    public PathFindingRound round;
    public byte vs;
    public PathGridType gridType;
    public HexParityType hexParityType;
    public HexFacingType hexFacingType;

#if PATHFINDING_NATIVE && (UNITY_6000_6_OR_NEWER || Burst)
    [Unity.Burst.BurstCompile]
#endif
    public void Execute()
    {
        for (int i = 0; i < groups.Length;)
        {
            int index = groups[i];
            if (index == -1)
            {
                i++;
                continue;
            }

            var n = nodes.ElementAt(index);
            groups[i] = n.next;
            ref var grid = ref data.ElementAt(n.xy.y * size.x + n.xy.x);
            // 同一格的启发值固定，因此出队的路线按步数递增。
            if (grid.vs == vs && (!trackBudget || n.cost >= grid.bestCost))
                continue;
            grid.vs = vs;
            grid.bestCost = n.cost;

            if (targets.Contains(n.xy))
            {
                // 保留目标及其前驱，使调用方仍可从末尾回溯。
                nodes.Length = index + 1;
                return;
            }

            if (gridType == PathGridType.Rect)
            {
                if (round == PathFindingRound.R8)
                {
                    //先循环斜向的
                    if (n.xy.x > 0 && n.xy.y > 0)
                    {
                        EnqueueNeighbor(new int2(n.xy.x - 1, n.xy.y - 1), index);
                    }
                    if (n.xy.x > 0 && n.xy.y < size.y - 1)
                    {
                        EnqueueNeighbor(new int2(n.xy.x - 1, n.xy.y + 1), index);
                    }
                    if (n.xy.x < size.x - 1 && n.xy.y > 0)
                    {
                        EnqueueNeighbor(new int2(n.xy.x + 1, n.xy.y - 1), index);
                    }
                    if (n.xy.x < size.x - 1 && n.xy.y < size.y - 1)
                    {
                        EnqueueNeighbor(new int2(n.xy.x + 1, n.xy.y + 1), index);
                    }
                }

                //再循环直线的
                if (n.xy.x > 0)
                {
                    EnqueueNeighbor(new int2(n.xy.x - 1, n.xy.y), index);
                }
                if (n.xy.y > 0)
                {
                    EnqueueNeighbor(new int2(n.xy.x, n.xy.y - 1), index);
                }
                if (n.xy.x < size.x - 1)
                {
                    EnqueueNeighbor(new int2(n.xy.x + 1, n.xy.y), index);
                }
                if (n.xy.y < size.y - 1)
                {
                    EnqueueNeighbor(new int2(n.xy.x, n.xy.y + 1), index);
                }
            }
            else
            {
                if (hexFacingType == HexFacingType.Up)
                {
                    if (n.xy.x > 0)
                    {
                        EnqueueNeighbor(new int2(n.xy.x - 1, n.xy.y), index);
                    }
                    if (n.xy.x < size.x - 1)
                    {
                        EnqueueNeighbor(new int2(n.xy.x + 1, n.xy.y), index);
                    }
                    int mask = (n.xy.y & 1);
                    int offset = (mask & (1 - (int)hexParityType)) + ((1 - mask) & (int)hexParityType);
                    for (int x = 0; x < 2; x++)
                    {
                        for (int y = 0; y < 3; y += 2)
                        {
                            int2 xy = new int2(n.xy.x + x - offset, n.xy.y - 1 + y);
                            if (xy.x >= 0 && xy.x < size.x && xy.y >= 0 && xy.y < size.y)
                                EnqueueNeighbor(xy, index);
                        }
                    }
                }
                else
                {
                    if (n.xy.y > 0)
                    {
                        EnqueueNeighbor(new int2(n.xy.x, n.xy.y - 1), index);
                    }
                    if (n.xy.y < size.y - 1)
                    {
                        EnqueueNeighbor(new int2(n.xy.x, n.xy.y + 1), index);
                    }
                    int mask = (n.xy.x & 1);
                    int offset = (mask & (1 - (int)hexParityType)) + ((1 - mask) & (int)hexParityType);
                    for (int x = 0; x < 3; x += 2)
                    {
                        for (int y = 0; y < 2; y++)
                        {
                            int2 xy = new int2(n.xy.x - 1 + x, n.xy.y + y - offset);
                            if (xy.x >= 0 && xy.x < size.x && xy.y >= 0 && xy.y < size.y)
                                EnqueueNeighbor(xy, index);
                        }
                    }
                }
            }
        }
        nodes.Clear();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int3 HeuristicCoordinates(int2 xy)
    {
        if (gridType == PathGridType.Rect)
            return new int3(xy.x, xy.y, 0);

        if (hexFacingType == HexFacingType.Right)
            xy = xy.yx;
        int q = xy.x - ((xy.y + 1 - (int)hexParityType) >> 1);
        return new int3(q, xy.y, q + xy.y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int EstimateSteps(int2 xy)
    {
        int3 p = HeuristicCoordinates(xy);
        int3 delta = math.max(math.max(targetMin - p, p - targetMax), 0);
        return gridType == PathGridType.Rect && round == PathFindingRound.R4
            ? delta.x + delta.y
            : math.cmax(delta);
    }

#if PATHFINDING_NATIVE && (UNITY_6000_6_OR_NEWER || Burst)
    [Unity.Burst.BurstCompile]
#endif
    void EnqueueNeighbor(int2 xy, int nowIdx)
    {
        ref var node = ref nodes.ElementAt(nowIdx);
        ref var grid = ref data.ElementAt(xy.y * size.x + xy.x);
        long cost = (long)node.cost + (grid.data >> 1);
        if (cost > power || (grid.data & 1) == 0 || grid.Occupation != 0)
            return;
        if (grid.vs == vs && (!trackBudget || cost >= grid.bestCost))
            return;

        int step = node.step + 1;
        int group = step + EstimateSteps(xy) - minStep;
        for (int j = groups.Length; j <= group; j++)
            groups.Add(-1);

        nodes.Add(new()
        {
            xy = xy,
            link = nowIdx,
            cost = (int)cost,
            next = groups[group],
            step = step
        });
        groups[group] = nodes.Length - 1;
    }
}
