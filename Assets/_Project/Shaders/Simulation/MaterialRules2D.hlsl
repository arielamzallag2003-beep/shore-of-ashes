#ifndef SOA_MATERIAL_RULES_2D_INCLUDED
#define SOA_MATERIAL_RULES_2D_INCLUDED

#include "CellPhysics.hlsl"

#define L0 0u
#define L1 1u
#define U0 2u
#define U1 3u

#define RUN_REVERSE 0.08

uint WithFlow(uint c, bool running, bool right)
{
    uint f = CellFlags(c) & ~(CELLFLAG_FLOWDIR | CELLFLAG_MOVING);
    if (running) f |= CELLFLAG_MOVING;
    if (right)   f |= CELLFLAG_FLOWDIR;
    return PackCell(CellMat(c), CellTemp(c), CellVar(c), f);
}

static const uint2 kEdges2D[4] = { uint2(0u, 1u), uint2(2u, 3u), uint2(0u, 2u), uint2(1u, 3u) };

void Splash2D(inout uint cells[4], uint lowerIdx, int3 bc, uint salt)
{
    if (Rand(bc, salt) > 0.45) return;

    bool hot = (_MaterialTable[CellMat(cells[lowerIdx])].flags & MATFLAG_BURNING) != 0u;

    bool left   = (Hash3(bc, salt + 1u) & 1u) == 0u;
    uint pick   = left ? U0 : U1;
    uint other  = left ? U1 : U0;

    if (CellMat(cells[pick]) != MAT_AIR) return;
    Swap(cells[lowerIdx], cells[pick]);

    if (hot && CellMat(cells[other]) == MAT_AIR)
        cells[other] = PackCell(MAT_SPARK, uint(_MaterialTable[MAT_SPARK].spawnTemp),
                                CellVar(cells[other]), 0u);
}

void UpdateFallAndImpact2D(inout uint cells[4], uint before[4], int3 bc, uint salt)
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
            cells[i] = SetFallCount(c, i < 2u ? n + 1u : 0u);
        }
        else if (n >= FALL_IMPACT)
        {
            cells[i] = SetFallCount(c, 0u);
            if (i < 2u) Splash2D(cells, i, bc, salt + i * 37u);
        }
        else if (n > 0u)
        {
            cells[i] = SetFallCount(c, n - 1u);
        }
    }
}

void FlowBlock2D(inout uint cells[4], int3 bc, uint salt, float lateralBias, float pressureBias,
                 float flatSlope, inout bool potential)
{
    float airDensity = _MaterialTable[MAT_AIR].density;
    uint  flowSeed   = Hash3(bc, salt + 23u) & 1u;

    [unroll]
    for (uint f = 0u; f < 2u; ++f)
    {
        uint  srcCol = (flowSeed + f) & 1u;
        uint  dstCol = 1u - srcCol;
        float dir    = dstCol > srcCol ? 1.0 : -1.0;

        {
            uint s = srcCol + 2u, d = dstCol + 2u, sup = srcCol;
            MaterialProps ps = _MaterialTable[CellMat(cells[s])];
            bool pools = ps.behavior == BEHAVIOR_LIQUID
                      || (ps.behavior == BEHAVIOR_GAS && ps.density > airDensity);
            if (pools && !CanSwap(cells[s], cells[sup]))
            {
                uint  fl      = CellFlags(cells[s]);
                bool  running = (fl & CELLFLAG_MOVING)  != 0u;
                bool  right   = (fl & CELLFLAG_FLOWDIR) != 0u;
                bool  onward  = (dir > 0.0) == right;

                if (CanSwap(cells[s], cells[d]))
                {
                    bool  flat  = ps.behavior == BEHAVIOR_LIQUID && !CanSwap(cells[s], cells[dstCol]);
                    float chance = running
                        ? saturate((onward ? 1.0 : RUN_REVERSE) + lateralBias * dir)
                        : (flat ? FlatFlowChance(flatSlope * dir, ps.dispersion, lateralBias * dir)
                                : saturate(ps.dispersion + (lateralBias + pressureBias) * dir));
                    if (chance > 0.0)
                    {
                        potential = true;
                        if (Rand(bc, salt + 29u + f) < chance)
                        {
                            cells[s] = WithFlow(cells[s], true, dir > 0.0);
                            Swap(cells[s], cells[d]);
                        }
                    }
                }
                else if (running && onward)
                {
                    cells[s] = WithFlow(cells[s], false, right);
                }
            }
        }

        {
            uint s = srcCol, d = dstCol, sup = srcCol + 2u;
            MaterialProps ps = _MaterialTable[CellMat(cells[s])];
            if (ps.behavior == BEHAVIOR_GAS && ps.density <= airDensity && CanSwap(cells[d], cells[s]))
            {
                potential = true;
                bool  pinned = !CanSwap(cells[sup], cells[s]);
                float chance = saturate(ps.dispersion * (pinned ? 1.0 : 0.25) + lateralBias * dir);
                if (Rand(bc, salt + 31u + f) < chance) Swap(cells[s], cells[d]);
            }
        }
    }
}

void MoveBlock2D(inout uint cells[4], uint before[4], int3 bc, uint salt,
                 float lateralBias, float pressureBias, float flatSlope, inout bool potential)
{
    bool submerged = IsLiquid(cells[0]) || IsLiquid(cells[1]) || IsLiquid(cells[2]) || IsLiquid(cells[3]);

    [unroll]
    for (uint col = 0u; col < 2u; ++col)
    {
        uint lo = col, hi = col + 2u;
        float p = SinkChance(cells[hi], cells[lo]);
        potential = potential || p > 0.0;
        if (Rand(bc, salt + 41u + col) < p) Swap(cells[hi], cells[lo]);
    }

    uint order = Hash3(bc, salt + 11u) & 1u;
    [unroll]
    for (uint k = 0u; k < 2u; ++k)
    {
        uint col    = (k + order) & 1u;
        uint src    = col + 2u;
        uint dst    = 1u - col;
        uint beside = (1u - col) + 2u;

        float friction = SlideFriction(cells[src], submerged);
        if (friction >= 1.0) continue;
        bool powder = _MaterialTable[CellMat(cells[src])].behavior == BEHAVIOR_POWDER;

        if (!CanSwap(cells[src], cells[dst])) continue;
        if (powder && !CanSwap(cells[src], cells[beside])) continue;

        potential = true;
        if (Rand(bc, salt + 13u + k) > friction
            && Rand(bc, salt + 47u + k) < SinkChance(cells[src], cells[dst]))
            Swap(cells[src], cells[dst]);
    }

    FlowBlock2D(cells, bc, salt, lateralBias, pressureBias, flatSlope, potential);

    UpdateFallAndImpact2D(cells, before, bc, salt + 37u);
}

void ReactBlock2D(inout uint cells[4], int3 bc, uint salt, inout bool potential)
{
    uint  firstKey    = CellMat(cells[0]) | ((CellFlags(cells[0]) & CELLFLAG_WET) << 8);
    bool  homogeneous = true;
    float weighted    = 0.0;
    float weightSum   = 0.0;
    float rateSum     = 0.0;
    float realCount   = 0.0;

    [unroll]
    for (uint i = 0u; i < 4u; ++i)
    {
        uint  m = CellMat(cells[i]);
        bool  real = !IsBoundary(cells[i]);
        float w = real ? HeatCapacity(m) : 0.0;
        weighted  += w * float(CellTemp(cells[i]));
        weightSum += w;
        rateSum   += real ? _MaterialTable[m].conductivity : 0.0;
        realCount += real ? 1.0 : 0.0;
        if ((m | ((CellFlags(cells[i]) & CELLFLAG_WET) << 8)) != firstKey) homogeneous = false;
        potential = potential || !CellSettled(cells[i]);
    }

    float meanTemp = weighted / max(weightSum, 1e-4);
    float rate     = rateSum / max(realCount, 1.0);

    if (!homogeneous)
    {
        uint reacted = 0u;

        [unroll]
        for (uint e = 0u; e < 4u; ++e)
        {
            uint ia = kEdges2D[e].x;
            uint ib = kEdges2D[e].y;
            uint pairMask = (1u << ia) | (1u << ib);
            if ((reacted & pairMask) != 0u) continue;

            uint ca = cells[ia], cb = cells[ib];
            bool changed = MoisturePair(ca, cb, e >= 2u, bc, salt + e * 53u, potential)
                        || ReactPair(ca, cb, bc, salt + e * 37u, potential);
            if (!changed) continue;

            cells[ia] = ca;
            cells[ib] = cb;
            reacted |= pairMask;
        }
    }

    uint airMask = 0u;
    [unroll]
    for (uint a = 0u; a < 4u; ++a)
        if (CellMat(cells[a]) == MAT_AIR) airMask |= 1u << a;

    float boilLevel = _MaterialTable[MAT_WATER].boilPoint;
    uint  steamMask = 0u;

    [unroll]
    for (uint k = 0u; k < 4u; ++k)
    {
        uint c = ConductHeat(cells[k], meanTemp, rate, bc, salt + k * 71u);
        c = ApplyPhase(c, bc, salt + k * 131u);

        if (IsWet(c) && float(CellTemp(c)) > boilLevel && airMask != 0u
            && Rand(bc, salt + k * 17u + 5u) < DRY_RATE)
        {
            uint j = firstbitlow(airMask);
            airMask &= airMask - 1u;
            c = WithWet(c, false);
            c = PackCell(CellMat(c), uint(max(int(CellTemp(c)) - 2, 0)), CellVar(c), CellFlags(c));
            if (Rand(bc, salt + k * 17u + 6u) < PORE_WATER) steamMask |= 1u << j;
        }

        cells[k] = c;
    }

    uint steamTemp = uint(boilLevel) + 2u;
    [unroll]
    for (uint s = 0u; s < 4u; ++s)
        if ((steamMask & (1u << s)) != 0u)
            cells[s] = PackCell(MAT_STEAM, max(CellTemp(cells[s]), steamTemp), CellVar(cells[s]), 0u);
}

bool BlockIsInert2D(uint grid[4])
{
    const uint mask = 0xDD00FFFFu;
    uint key = grid[0] & mask;
    [unroll]
    for (uint i = 1u; i < 4u; ++i)
        if ((grid[i] & mask) != key) return false;

    if (CellTemp(grid[0]) != _AmbientTemp || FallCount(grid[0]) != 0u) return false;

    MaterialProps mp = _MaterialTable[CellMat(grid[0])];
    float t = float(_AmbientTemp);
    return mp.decay <= 0.0
        && t <= mp.ignitePoint && t <= mp.boilPoint && t <= mp.meltPoint
        && t >= mp.freezePoint;
}

#endif
