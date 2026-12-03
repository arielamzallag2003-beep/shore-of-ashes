#ifndef SOA_CELL_COMMON_INCLUDED
#define SOA_CELL_COMMON_INCLUDED

#define CHUNK_SIZE            32
#define BLOCKS_PER_CHUNK_EDGE 16

#define MAT_EMPTY   0u
#define MAT_WALL    1u
#define MAT_ASHSAND 2u
#define MAT_WATER   3u
#define MAT_OIL     4u
#define MAT_EMBER   5u
#define MAT_LAVA    6u
#define MAT_STEAM   7u
#define MAT_SMOKE   8u
#define MAT_SPARK   9u
#define MAT_COUNT   10u

#define BEHAVIOR_NONE   0u
#define BEHAVIOR_STATIC 1u
#define BEHAVIOR_POWDER 2u
#define BEHAVIOR_LIQUID 3u
#define BEHAVIOR_GAS    4u

#define MATFLAG_FLAMMABLE    1u
#define MATFLAG_EXTINGUISHES 2u
#define MATFLAG_HOT          4u

#define CELLFLAG_WET   1u
#define CELLFLAG_MOVED 2u
#define FALL_SHIFT     2u
#define FALL_MASK      7u
#define FALL_IMPACT    4u

struct MaterialProps
{
    float4 colorA;
    float4 colorB;
    float  density;
    uint   behavior;
    float  dispersion;
    float  emission;
    float  friction;
    uint   flags;
    float  heatEmit;
    float  decay;
};

StructuredBuffer<MaterialProps> _MaterialTable;

int2 _GridSize;
int2 _ChunkCounts;

uint CellMat  (uint c) { return  c        & 0xFFu; }
uint CellTemp (uint c) { return (c >>  8) & 0xFFu; }
uint CellVar  (uint c) { return (c >> 16) & 0xFFu; }
uint CellFlags(uint c) { return (c >> 24) & 0xFFu; }

uint PackCell(uint mat, uint temp, uint variation, uint flags)
{
    return (mat & 0xFFu)
         | ((temp       & 0xFFu) <<  8)
         | ((variation  & 0xFFu) << 16)
         | ((flags      & 0xFFu) << 24);
}

MaterialProps PropsOf(uint c) { return _MaterialTable[CellMat(c)]; }

uint FallCount(uint c)  { return (CellFlags(c) >> FALL_SHIFT) & FALL_MASK; }

uint SetFallCount(uint c, uint n)
{
    uint flags = CellFlags(c) & ~(FALL_MASK << FALL_SHIFT);
    flags |= (min(n, FALL_MASK) << FALL_SHIFT);
    return PackCell(CellMat(c), CellTemp(c), CellVar(c), flags);
}

bool IsLiquid(uint c) { return _MaterialTable[CellMat(c)].behavior == BEHAVIOR_LIQUID; }

bool InGrid(int2 p)
{
    return p.x >= 0 && p.y >= 0 && p.x < _GridSize.x && p.y < _GridSize.y;
}

uint CellIndex(int2 p) { return uint(p.y * _GridSize.x + p.x); }

uint ChunkIndexOf(int2 chunkCoord) { return uint(chunkCoord.y * _ChunkCounts.x + chunkCoord.x); }

int2 ChunkCoordOf(uint chunkIndex)
{
    return int2(int(chunkIndex) % _ChunkCounts.x, int(chunkIndex) / _ChunkCounts.x);
}

int2 FallDir(float2 g)
{
    bool vertical = abs(g.y) >= abs(g.x);
    if (vertical) return int2(0, g.y < 0.0 ? -1 : 1);
    return int2(g.x < 0.0 ? -1 : 1, 0);
}

#define OUT_OF_BOUNDS_CELL (PackCell(MAT_WALL, 0u, 0u, 0u))

#endif
