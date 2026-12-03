#ifndef SOA_MATERIAL_RULES_INCLUDED
#define SOA_MATERIAL_RULES_INCLUDED

#include "CellCommon.hlsl"
#include "Hash.hlsl"

#define DENSITY_EPS 0.001

static const uint4 kGravityPermute[4] =
{
    uint4(0u, 1u, 2u, 3u),
    uint4(2u, 3u, 0u, 1u),
    uint4(0u, 2u, 1u, 3u),
    uint4(1u, 3u, 0u, 2u),
};

uint GravityQuadrant(float2 g)
{
    bool vertical = abs(g.y) >= abs(g.x);
    return vertical ? (g.y < 0.0 ? 0u : 1u) : (g.x < 0.0 ? 2u : 3u);
}

bool CanSwap(uint hi, uint lo)
{
    MaterialProps ph = _MaterialTable[CellMat(hi)];
    MaterialProps pl = _MaterialTable[CellMat(lo)];
    if (ph.behavior == BEHAVIOR_STATIC || pl.behavior == BEHAVIOR_STATIC) return false;
    return ph.density > pl.density + DENSITY_EPS;
}

void Swap(inout uint a, inout uint b) { uint t = a; a = b; b = t; }

bool SlidePasses(uint c, int2 p, uint salt)
{
    MaterialProps mp = _MaterialTable[CellMat(c)];
    if (mp.behavior == BEHAVIOR_POWDER) return Rand(p, salt) > mp.friction;
    return mp.behavior == BEHAVIOR_LIQUID || mp.behavior == BEHAVIOR_GAS;
}

void LateralFlow(inout uint cells[4], uint ai, uint bi, uint aSup, uint bSup,
                 uint behavior, int2 p, uint salt, float bias)
{
    bool aIsHi;
    if      (CanSwap(cells[ai], cells[bi])) aIsHi = true;
    else if (CanSwap(cells[bi], cells[ai])) aIsHi = false;
    else return;

    uint moverIdx = aIsHi ? ai : bi;
    uint supIdx   = aIsHi ? aSup : bSup;

    MaterialProps ps = _MaterialTable[CellMat(cells[moverIdx])];
    if (ps.behavior != behavior) return;

    if (CanSwap(cells[moverIdx], cells[supIdx])) return;

    float chance = saturate(ps.dispersion + (aIsHi ? bias : -bias));
    if (Rand(p, salt) < chance) Swap(cells[ai], cells[bi]);
}

uint DecayTarget(uint mat)
{
    if (mat == MAT_EMBER) return MAT_ASHSAND;
    if (mat == MAT_STEAM) return MAT_WATER;
    return MAT_EMPTY;
}

void Splash(inout uint cells[4], uint i, int2 blockCoord, uint salt)
{
    if (i >= 2u) return;
    if (Rand(blockCoord, salt) > 0.45) return;

    bool hot = (_MaterialTable[CellMat(cells[i])].flags & MATFLAG_HOT) != 0u;

    uint pick  = (Rand(blockCoord, salt + 1u) < 0.5) ? 2u : 3u;
    uint other = (pick == 2u) ? 3u : 2u;

    if (CellMat(cells[pick]) != MAT_EMPTY) return;
    Swap(cells[i], cells[pick]);

    if (hot && CellMat(cells[other]) == MAT_EMPTY)
        cells[other] = PackCell(MAT_SPARK, 220u, CellVar(cells[other]), 0u);
}

void UpdateFallAndImpact(inout uint cells[4], uint before[4], int2 blockCoord, uint salt)
{
    [unroll]
    for (uint i = 0u; i < 4u; ++i)
    {
        uint c = cells[i];
        uint behavior = _MaterialTable[CellMat(c)].behavior;
        if (behavior != BEHAVIOR_POWDER && behavior != BEHAVIOR_LIQUID) continue;

        uint n = FallCount(c);

        if (cells[i] != before[i])
        {
            cells[i] = SetFallCount(c, n + 1u);
        }
        else if (n >= FALL_IMPACT)
        {
            cells[i] = SetFallCount(c, 0u);
            Splash(cells, i, blockCoord, salt + i * 37u);
        }
        else if (n > 0u)
        {
            cells[i] = SetFallCount(c, n - 1u);
        }
    }
}

void MoveBlock(inout uint cells[4], int2 blockCoord, uint salt,
               float lateralBias, float pressureBias)
{
    uint before[4];
    [unroll] for (uint b = 0u; b < 4u; ++b) before[b] = cells[b];

    if (CanSwap(cells[2], cells[0])) Swap(cells[2], cells[0]);
    if (CanSwap(cells[3], cells[1])) Swap(cells[3], cells[1]);

    bool sideA = _MaterialTable[CellMat(cells[2])].behavior != BEHAVIOR_POWDER
              || CanSwap(cells[2], cells[3]);
    bool sideB = _MaterialTable[CellMat(cells[3])].behavior != BEHAVIOR_POWDER
              || CanSwap(cells[3], cells[2]);

    bool okA = CanSwap(cells[2], cells[1]) && sideA && SlidePasses(cells[2], blockCoord, salt + 11u);
    bool okB = CanSwap(cells[3], cells[0]) && sideB && SlidePasses(cells[3], blockCoord, salt + 13u);
    if (okA && okB)
    {
        bool takeA = (Rand(blockCoord, salt + 17u) + lateralBias * 0.5) < 0.5;
        okA = takeA;
        okB = !takeA;
    }
    if (okA) Swap(cells[2], cells[1]);
    if (okB) Swap(cells[3], cells[0]);

    LateralFlow(cells, 2u, 3u, 0u, 1u, BEHAVIOR_LIQUID, blockCoord, salt + 23u,
                lateralBias + pressureBias);
    LateralFlow(cells, 0u, 1u, 2u, 3u, BEHAVIOR_GAS,    blockCoord, salt + 29u, lateralBias);

    UpdateFallAndImpact(cells, before, blockCoord, salt + 31u);
}

void ApplyWetFlags(inout uint cells[4], bool blockHasWater)
{
    [unroll]
    for (uint i = 0u; i < 4u; ++i)
    {
        MaterialProps mp = _MaterialTable[CellMat(cells[i])];
        uint flags = CellFlags(cells[i]) & ~CELLFLAG_WET;
        if (blockHasWater && mp.behavior == BEHAVIOR_POWDER) flags |= CELLFLAG_WET;
        cells[i] = PackCell(CellMat(cells[i]), CellTemp(cells[i]), CellVar(cells[i]), flags);
    }
}

void ReactBlock(inout uint cells[4], int2 blockCoord, uint salt)
{
    uint  blockFlags = 0u;
    uint  maxTemp    = 0u;
    float decaySum   = 0.0;

    [unroll]
    for (uint i = 0u; i < 4u; ++i)
    {
        MaterialProps mp = _MaterialTable[CellMat(cells[i])];
        blockFlags |= mp.flags;
        maxTemp     = max(maxTemp, CellTemp(cells[i]));
        decaySum   += mp.decay;
    }

    bool hasWater = (blockFlags & MATFLAG_EXTINGUISHES) != 0u;
    bool hot      = (blockFlags & MATFLAG_HOT) != 0u || maxTemp > 8u;
    bool flam     = (blockFlags & MATFLAG_FLAMMABLE) != 0u;

    if (!hot && !flam && decaySum <= 0.0)
    {
        ApplyWetFlags(cells, hasWater);
        return;
    }

    [unroll]
    for (uint k = 0u; k < 4u; ++k)
    {
        uint c   = cells[k];
        uint mat = CellMat(c);
        MaterialProps mp = _MaterialTable[mat];
        uint variation = CellVar(c);

        int  t = int(CellTemp(c));
        t += (maxTemp > CellTemp(c)) ? 6 : -1;
        uint temp = uint(clamp(t, 0, 255));
        temp = max(temp, uint(mp.heatEmit * 255.0));

        uint salted = salt + k * 131u;

        if (mat == MAT_WATER && hot && Rand(blockCoord, salted) < 0.35)
        {
            cells[k] = PackCell(MAT_STEAM, 200u, variation, 0u);
            continue;
        }
        if (mat == MAT_LAVA && hasWater && Rand(blockCoord, salted + 1u) < 0.5)
        {
            cells[k] = PackCell(MAT_WALL, 180u, variation, 0u);
            continue;
        }
        if (mat == MAT_EMBER && hasWater)
        {
            cells[k] = PackCell(MAT_ASHSAND, 110u, variation, 0u);
            continue;
        }
        if ((mp.flags & MATFLAG_FLAMMABLE) != 0u && hot && Rand(blockCoord, salted + 2u) < 0.25)
        {
            cells[k] = PackCell(MAT_EMBER, 240u, variation, 0u);
            continue;
        }
        if (mat == MAT_STEAM && temp < 60u && Rand(blockCoord, salted + 3u) < 0.02)
        {
            cells[k] = PackCell(MAT_WATER, temp, variation, 0u);
            continue;
        }
        if (mp.decay > 0.0 && Rand(blockCoord, salted + 4u) < mp.decay)
        {
            cells[k] = PackCell(DecayTarget(mat), temp, variation, 0u);
            continue;
        }

        uint flags = CellFlags(c) & ~CELLFLAG_WET;
        if (hasWater && mp.behavior == BEHAVIOR_POWDER) flags |= CELLFLAG_WET;
        cells[k] = PackCell(mat, temp, variation, flags);
    }
}

#endif
