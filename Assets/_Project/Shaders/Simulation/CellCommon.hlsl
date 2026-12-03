#ifndef SOA_CELL_COMMON_INCLUDED
#define SOA_CELL_COMMON_INCLUDED

#define CHUNK_SIZE            8
#define BLOCKS_PER_CHUNK_EDGE 4

#define CHUNK_SHIFT           3
#define CHUNK_MASK            7

#define MAT_AIR          0u
#define MAT_STONE        1u
#define MAT_OBSIDIAN     2u
#define MAT_GLASS        3u
#define MAT_ICE          4u
#define MAT_WOOD         5u
#define MAT_STEEL        6u
#define MAT_SAND         7u
#define MAT_ASH          8u
#define MAT_SNOW         9u
#define MAT_SALT        10u
#define MAT_COAL        11u
#define MAT_EMBER       12u
#define MAT_RUST        13u
#define MAT_WATER       14u
#define MAT_BRINE       15u
#define MAT_OIL         16u
#define MAT_PETROL      17u
#define MAT_ACID        18u
#define MAT_LAVA        19u
#define MAT_MOLTENGLASS 20u
#define MAT_MOLTENIRON  21u
#define MAT_MERCURY     22u
#define MAT_STEAM       23u
#define MAT_SMOKE       24u
#define MAT_FIRE        25u
#define MAT_CO2         26u
#define MAT_HYDROGEN    27u
#define MAT_SPARK       28u
#define MAT_COUNT       29u

#define BEHAVIOR_NONE   0u
#define BEHAVIOR_STATIC 1u
#define BEHAVIOR_POWDER 2u
#define BEHAVIOR_LIQUID 3u
#define BEHAVIOR_GAS    4u

#define MATFLAG_POROUS       1u
#define MATFLAG_EXTINGUISHES 2u
#define MATFLAG_BURNING      4u

#define CELLFLAG_WET     1u
#define CELLFLAG_FLOWDIR 2u
#define CELLFLAG_MOVING  32u
#define CELLFLAG_BOUNDARY 64u
#define FALL_SHIFT     2u
#define FALL_MASK      7u
#define FALL_IMPACT    4u

struct MaterialProps
{
    float4 colorA;
    float4 colorB;

    float density;
    uint  behavior;
    float dispersion;
    float emission;
    float friction;
    uint  flags;
    float heatEmit;
    float decay;

    uint  decayInto;
    float meltPoint;
    uint  meltInto;
    float freezePoint;
    uint  freezeInto;
    float boilPoint;
    uint  boilInto;
    float ignitePoint;

    uint  igniteInto;
    float pad0;
    float conductivity;
    float spawnTemp;
    float specificHeat;
    float drag;
    float pad3;
    float pad4;
};

struct ReactionEntry
{
    uint productA;
    uint productB;
    uint chancePerMille;
    int  heatDelta;
    uint maxTempA;
    uint maxTempB;
    uint setTempA;
    uint setTempB;
};

StructuredBuffer<MaterialProps> _MaterialTable;
StructuredBuffer<ReactionEntry>  _ReactionTable;

uint _AmbientTemp;

int3 _GridSize;
int3 _ChunkCounts;

int4 _BlockOffsets[8];

int3 BlockCellPos(int3 blockOrigin, uint i) { return blockOrigin + _BlockOffsets[i].xyz; }

uint CellMat  (uint c) { return  c        & 0xFFu; }
uint CellTemp (uint c) { return (c >>  8) & 0xFFu; }
uint CellVar  (uint c) { return (c >> 16) & 0xFFu; }
uint CellFlags(uint c) { return (c >> 24) & 0xFFu; }

uint PackCell(uint mat, uint temp, uint variation, uint flags)
{
    return (mat & 0xFFu)
         | ((temp      & 0xFFu) <<  8)
         | ((variation & 0xFFu) << 16)
         | ((flags     & 0xFFu) << 24);
}

uint FallCount(uint c) { return (CellFlags(c) >> FALL_SHIFT) & FALL_MASK; }

uint SetFallCount(uint c, uint n)
{
    uint flags = CellFlags(c) & ~(FALL_MASK << FALL_SHIFT);
    flags |= (min(n, FALL_MASK) << FALL_SHIFT);
    return PackCell(CellMat(c), CellTemp(c), CellVar(c), flags);
}

bool IsLiquid(uint c) { return _MaterialTable[CellMat(c)].behavior == BEHAVIOR_LIQUID; }
bool IsGas   (uint c) { return _MaterialTable[CellMat(c)].behavior == BEHAVIOR_GAS; }

struct Solid
{
    float3 center;
    float  radius;
    float  strength;
};

bool InGrid(int3 p)
{
    return all(p >= 0) && all(p < _GridSize);
}

uint CellIndex(int3 p)
{
    return uint(p.x + _GridSize.x * (p.y + _GridSize.y * p.z));
}

uint ChunkIndexOf(int3 c)
{
    return uint(c.x + _ChunkCounts.x * (c.y + _ChunkCounts.y * c.z));
}

int3 ChunkOf(int3 p) { return p >> CHUNK_SHIFT; }

int3 InChunk(int3 p) { return p & CHUNK_MASK; }

int3 ChunkCoordOf(uint chunkIndex)
{
    uint cx = uint(_ChunkCounts.x);
    uint cy = uint(_ChunkCounts.y);
    uint x = chunkIndex % cx;
    uint y = (chunkIndex / cx) % cy;
    uint z = chunkIndex / (cx * cy);
    return int3(int(x), int(y), int(z));
}

uint TotalChunkCount() { return uint(_ChunkCounts.x * _ChunkCounts.y * _ChunkCounts.z); }

#define OUT_OF_BOUNDS_CELL (PackCell(MAT_STONE, _AmbientTemp, 0u, CELLFLAG_BOUNDARY))

bool IsBoundary(uint c) { return (CellFlags(c) & CELLFLAG_BOUNDARY) != 0u; }

#endif
