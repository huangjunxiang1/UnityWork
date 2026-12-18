
#ifndef UNITYWORK_WORLD_GRID_INCLUDED
#define UNITYWORK_WORLD_GRID_INCLUDED

#include "Packages/shit.modules/LocalModules/maths/assets/res/hex.hlsl"

#define Define_PI 3.14159274
#define Define_2PI 6.28318548

#define Define_Args_Size 5
#define Define_World_Scale 0.02

#define Define_Tree_TypeCount 3
#define Define_Tree_StyleCount 2
#define Define_View_Size 20

#define HexWidth 1.5

static const int2 Hex_QuadHalfSize = int2(10, 10);
static const int2 Hex_QuadSize = Hex_QuadHalfSize * 2 + 1;
static const int Hex_GridCount = Hex_QuadSize.x * Hex_QuadSize.y;

int2 Hex_GetQuadCenterGrid(int2 xy)
{
    xy += Hex_QuadHalfSize;
    return xy - (xy % Hex_QuadSize + Hex_QuadSize) % Hex_QuadSize;
}

#endif
