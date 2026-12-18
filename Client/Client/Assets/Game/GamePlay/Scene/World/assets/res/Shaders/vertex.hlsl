#include "Packages/shit.modules/LocalModules/maths/assets/res/math.hlsl"
#include "WorldGrid.hlsl"

int offsetIndex;

static float vertex_sqrt_3 = sqrt(3.0);

void Vertex_Grid_float(float3 worldPos,float stepv, out float sv)
{
    int2 gridxy = Hex_GetGridxy(worldPos.xz, HexWidth, 0, 0);
    float2 abs_xy = abs(worldPos.xz - Hex_GetPositon(gridxy, HexWidth, 0, 0).xz);
    float rv = rcp(vertex_sqrt_3);
    float2 p1 = HexWidth * float2(0, rv);
    float2 p2 = HexWidth * 0.5 * float2(1, rv);
    float m = distancePAB(abs_xy, p1, p2);
    m = min(HexWidth / 2 - abs_xy.x, m);
    float2 p = worldPos.xz;
    float ridge = sin(p.x * 0.18 + cos(p.y * 0.27)) + 0.7 * sin(p.y * 0.32 + p.x * 0.09);
    float meadow = smoothstep(-1.5, 1.5, ridge);
    float trail = 1.0 - smoothstep(0.6, 1.45, abs(p.x - 3.8 * sin(p.y * 0.18)));
    float contour = 1.0 - smoothstep(0.01, 0.06, abs(frac(ridge * 2.2) - 0.5));
    float2 stalk = frac(p * float2(3.1, 4.7) + 0.11 * sin(p.yx)) - 0.5;
    float blades = 1.0 - smoothstep(0.02, 0.10, abs(stalk.x + 0.28 * stalk.y));
    blades *= smoothstep(0.42, 0.1 + 0.42, 0.62 - abs(stalk.y));
    float edge = 1.0 - smoothstep(stepv * 0.35, stepv * 1.75, m / (HexWidth * 0.5));
    sv = saturate(0.12 + 0.45 * meadow + 0.39 * trail + 0.09 * contour + 0.065 * blades + 0.18 * edge);
}

#if INSTANCE_ON
StructuredBuffer<float2> wall_datas;
#endif
void Vertex_Wall_float(int instanceid, float3 objPos, out float3 pos)
{
#if INSTANCE_ON
    float2 dt = wall_datas[offsetIndex + instanceid];
    pos = objPos + float3(dt.x, 0.0, dt.y);
#else
    pos = objPos;
#endif
}

#if INSTANCE_ON
StructuredBuffer<float2> tree_datas;
#endif
void Vertex_Tree_float(int instanceid, float3 objPos,float3 normal, out float3 pos,out float3 out_normal)
{
#if INSTANCE_ON
    float2 dt = tree_datas[offsetIndex + instanceid];
    objPos *= lerp(.095,.153,random_uint2Tofloat(asuint(dt.yx)+17u));
    float angle = random_uint2Tofloat(asuint(dt)) * Define_2PI;
    objPos.xz = rotate(objPos.xz, angle);
    float2 n = rotate(normal.xz, angle);
    out_normal = float3(n.x, normal.y,n.y);
    pos = objPos + float3(dt.x, 0.0, dt.y);
#else
    pos = objPos;
    out_normal = normal;
#endif
}
