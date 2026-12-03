#ifndef SOA_MATERIAL_RULES_INCLUDED
#define SOA_MATERIAL_RULES_INCLUDED

#include "CellPhysics.hlsl"

#define LOWER_0 0u
#define LOWER_1 1u
#define LOWER_2 4u
#define LOWER_3 5u
#define UPPER_0 2u
#define UPPER_1 3u
#define UPPER_2 6u
#define UPPER_3 7u

static const uint kLower[4] = { LOWER_0, LOWER_1, LOWER_2, LOWER_3 };
static const uint kUpper[4] = { UPPER_0, UPPER_1, UPPER_2, UPPER_3 };

void Splash(inout uint cells[8], uint lowerIdx, int3 blockCoord, uint salt)
{
    if (Rand(blockCoord, salt) > 0.45) return;

    bool hot = (_MaterialTable[CellMat(cells[lowerIdx])].flags & MATFLAG_BURNING) != 0u;

    uint pick  = kUpper[Hash3(blockCoord, salt + 1u) & 3u];
    uint other = kUpper[Hash3(blockCoord, salt + 2u) & 3u];

    if (CellMat(cells[pick]) != MAT_AIR) return;
    Swap(cells[lowerIdx], cells[pick]);

    if (hot && other != pick && CellMat(cells[other]) == MAT_AIR)
        cells[other] = PackCell(MAT_SPARK, uint(_MaterialTable[MAT_SPARK].spawnTemp),
                                CellVar(cells[other]), 0u);
}

void UpdateFallAndImpact(inout uint cells[8], uint before[8], int3 blockCoord, uint salt)
{
    [unroll]
    for (uint i = 0u; i < 8u; ++i)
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
            if ((i & 2u) == 0u) Splash(cells, i, blockCoord, salt + i * 37u);
        }
        else if (n > 0u)
        {
            cells[i] = SetFallCount(c, n - 1u);
        }
    }
}

void MoveBlock(inout uint cells[8], uint before[8], int3 blockCoord, uint salt,
               float2 lateralBias, float2 pressureBias, float2 flatSlope, inout bool potential)
{
    bool submerged = false;
    [unroll]
    for (uint w = 0u; w < 8u; ++w) submerged = submerged || IsLiquid(cells[w]);

    [unroll]
    for (uint col = 0u; col < 4u; ++col)
    {
        uint lo = kLower[col], hi = kUpper[col];
        float p = SinkChance(cells[hi], cells[lo]);
        potential = potential || p > 0.0;
        if (Rand(blockCoord, salt + 41u + col) < p) Swap(cells[hi], cells[lo]);
    }

    uint order = Hash3(blockCoord, salt + 11u);
    [unroll]
    for (uint k = 0u; k < 4u; ++k)
    {
        uint src = kUpper[(k + (order & 3u)) & 3u];
        float friction = SlideFriction(cells[src], submerged);
        if (friction >= 1.0) continue;

        uint pickSeed = Hash3(blockCoord, salt + 17u + k * 7u);
        bool powder = _MaterialTable[CellMat(cells[src])].behavior == BEHAVIOR_POWDER;

        [unroll]
        for (uint t = 0u; t < 4u; ++t)
        {
            uint col = (t + (pickSeed & 3u)) & 3u;
            uint dst = kLower[col];

            if (kUpper[col] == src) continue;

            if (!CanSwap(cells[src], cells[dst])) continue;
            if (powder && !CanSwap(cells[src], cells[kUpper[col]])) continue;

            potential = true;
            if (Rand(blockCoord, salt + 13u + k) > friction
                && Rand(blockCoord, salt + 47u + k) < SinkChance(cells[src], cells[dst]))
                Swap(cells[src], cells[dst]);
            break;
        }
    }

    float airDensity = _MaterialTable[MAT_AIR].density;
    uint flowSeed = Hash3(blockCoord, salt + 23u);
    [unroll]
    for (uint f = 0u; f < 4u; ++f)
    {
        uint srcCol = (f + (flowSeed & 3u)) & 3u;
        uint dstCol = (srcCol + 1u + ((flowSeed >> (2u + f * 2u)) & 1u)) & 3u;

        {
            uint s = kUpper[srcCol], d = kUpper[dstCol], sup = kLower[srcCol];
            MaterialProps ps = _MaterialTable[CellMat(cells[s])];
            bool pools = ps.behavior == BEHAVIOR_LIQUID
                      || (ps.behavior == BEHAVIOR_GAS && ps.density > airDensity);
            if (pools
                && CanSwap(cells[s], cells[d])
                && !CanSwap(cells[s], cells[sup]))
            {
                float2 dir = float2(int(dstCol & 1u) - int(srcCol & 1u),
                                    int((dstCol >> 1u) & 1u) - int((srcCol >> 1u) & 1u));
                bool  flat   = ps.behavior == BEHAVIOR_LIQUID && !CanSwap(cells[s], cells[kLower[dstCol]]);
                float chance = flat
                    ? FlatFlowChance(dot(flatSlope, dir), ps.dispersion, dot(lateralBias, dir))
                    : saturate(ps.dispersion + dot(lateralBias + pressureBias, dir));
                if (chance > 0.0)
                {
                    potential = true;
                    if (Rand(blockCoord, salt + 29u + f) < chance) Swap(cells[s], cells[d]);
                }
            }
        }

        {
            uint s = kLower[srcCol], d = kLower[dstCol], sup = kUpper[srcCol];
            MaterialProps ps = _MaterialTable[CellMat(cells[s])];
            if (ps.behavior == BEHAVIOR_GAS && ps.density <= airDensity
                && CanSwap(cells[d], cells[s]))
            {
                potential = true;
                bool pinned = !CanSwap(cells[sup], cells[s]);
                float2 dir = float2(int(dstCol & 1u) - int(srcCol & 1u),
                                    int((dstCol >> 1u) & 1u) - int((srcCol >> 1u) & 1u));
                float chance = saturate(ps.dispersion * (pinned ? 1.0 : 0.25) + dot(lateralBias, dir));
                if (Rand(blockCoord, salt + 31u + f) < chance) Swap(cells[s], cells[d]);
            }
        }
    }

    UpdateFallAndImpact(cells, before, blockCoord, salt + 37u);
}

StructuredBuffer<Solid> _Solids;
RWStructuredBuffer<int> _SolidForces;
uint                    _SolidCount;

#define FORCE_FIXED_POINT 1024.0

void DisplaceSolids(inout uint cells[8], int3 blockOrigin, uint insideMask)
{
    [loop]
    for (uint s = 0u; s < _SolidCount; ++s)
    {
        Solid so = _Solids[s];

        float3 bc = float3(blockOrigin) + 1.0;
        if (distance(bc, so.center) > so.radius + 2.5) continue;

        int    displaced = 0;
        float3 pushSum   = float3(0.0, 0.0, 0.0);

        [unroll]
        for (uint i = 0u; i < 8u; ++i)
        {
            if ((insideMask & (1u << i)) == 0u) continue;

            float3 cp   = float3(BlockCellPos(blockOrigin, i)) + 0.5;
            float3 d    = cp - so.center;
            float  dist = length(d);
            if (dist > so.radius) continue;

            uint behavior = _MaterialTable[CellMat(cells[i])].behavior;
            if (behavior == BEHAVIOR_NONE || behavior == BEHAVIOR_STATIC) continue;

            uint  best     = 8u;
            float bestDist = dist;

            [unroll]
            for (uint j = 0u; j < 8u; ++j)
            {
                if (j == i || (insideMask & (1u << j)) == 0u) continue;
                float dj = distance(float3(BlockCellPos(blockOrigin, j)) + 0.5, so.center);
                if (dj <= bestDist) continue;
                if (!CanSwap(cells[i], cells[j])) continue;
                best     = j;
                bestDist = dj;
            }

            if (best < 8u)
            {
                Swap(cells[i], cells[best]);
                displaced++;
                pushSum += d / max(dist, 1e-4);
            }
        }

        if (displaced > 0)
        {
            int3 f = int3(pushSum * so.strength * FORCE_FIXED_POINT);
            InterlockedAdd(_SolidForces[s * 4u + 0u], f.x);
            InterlockedAdd(_SolidForces[s * 4u + 1u], f.y);
            InterlockedAdd(_SolidForces[s * 4u + 2u], f.z);
            InterlockedAdd(_SolidForces[s * 4u + 3u], displaced);
        }
    }
}

static const uint2 kBlockEdges[12] =
{
    uint2(0u, 1u), uint2(2u, 3u), uint2(4u, 5u), uint2(6u, 7u),
    uint2(0u, 2u), uint2(1u, 3u), uint2(4u, 6u), uint2(5u, 7u),
    uint2(0u, 4u), uint2(1u, 5u), uint2(2u, 6u), uint2(3u, 7u),
};

void ReactBlock(inout uint cells[8], int3 blockCoord, uint salt, inout bool potential)
{
    uint  firstKey    = CellMat(cells[0]) | ((CellFlags(cells[0]) & CELLFLAG_WET) << 8);
    bool  homogeneous = true;
    float weighted    = 0.0;
    float weightSum   = 0.0;
    float rateSum     = 0.0;
    float realCount   = 0.0;

    [unroll]
    for (uint i = 0u; i < 8u; ++i)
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
        for (uint e = 0u; e < 12u; ++e)
        {
            uint ia = kBlockEdges[e].x;
            uint ib = kBlockEdges[e].y;
            uint pairMask = (1u << ia) | (1u << ib);
            if ((reacted & pairMask) != 0u) continue;

            uint ca = cells[ia], cb = cells[ib];
            bool changed = MoisturePair(ca, cb, e >= 4u && e < 8u, blockCoord, salt + e * 53u, potential)
                        || ReactPair(ca, cb, blockCoord, salt + e * 37u, potential);
            if (!changed) continue;

            cells[ia] = ca;
            cells[ib] = cb;
            reacted |= pairMask;
        }
    }

    uint airMask = 0u;
    [unroll]
    for (uint a = 0u; a < 8u; ++a)
        if (CellMat(cells[a]) == MAT_AIR) airMask |= 1u << a;

    float boilLevel = _MaterialTable[MAT_WATER].boilPoint;
    uint  steamMask = 0u;

    [unroll]
    for (uint k = 0u; k < 8u; ++k)
    {
        uint c = ConductHeat(cells[k], meanTemp, rate, blockCoord, salt + k * 71u);
        c = ApplyPhase(c, blockCoord, salt + k * 131u);

        if (IsWet(c) && float(CellTemp(c)) > boilLevel && airMask != 0u
            && Rand(blockCoord, salt + k * 17u + 5u) < DRY_RATE)
        {
            uint j = firstbitlow(airMask);
            airMask &= airMask - 1u;
            c = WithWet(c, false);
            c = PackCell(CellMat(c), uint(max(int(CellTemp(c)) - 2, 0)), CellVar(c), CellFlags(c));
            if (Rand(blockCoord, salt + k * 17u + 6u) < PORE_WATER) steamMask |= 1u << j;
        }

        cells[k] = c;
    }

    uint steamTemp = uint(boilLevel) + 2u;
    [unroll]
    for (uint s = 0u; s < 8u; ++s)
        if ((steamMask & (1u << s)) != 0u)
            cells[s] = PackCell(MAT_STEAM, max(CellTemp(cells[s]), steamTemp), CellVar(cells[s]), 0u);
}

#endif
