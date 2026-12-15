using Unity.Mathematics;

static class WorldGrid
{
    const float CellWidth = 1.5f;
    public static readonly int2 HalfSize = new int2(10, 10);
    public static readonly int2 Size = HalfSize * 2 + 1;
    public static readonly int CellCount = Size.x * Size.y;

    public static int2 GetCell(float2 position) => Hex.GetGridxy(position, CellWidth);
    public static float3 GetPosition(int2 cell) => Hex.GetPositon(cell, CellWidth);

    public static int2 GetQuadCenterGrid(int2 xy)
    {
        xy += HalfSize;
        return xy - (xy % Size + Size) % Size;
    }

    public static int2 GetQuadLocalxy(int2 xy)
    {
        xy += HalfSize;
        xy %= Size;
        return (xy + Size) % Size;
    }
}
