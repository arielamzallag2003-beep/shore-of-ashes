#ifndef SOA_CELL_PHYSICS_INCLUDED
#define SOA_CELL_PHYSICS_INCLUDED

#include "CellCommon.hlsl"
#include "Hash.hlsl"

#define DENSITY_MARGIN 1.02

bool IsMedium(uint behavior)
{
    return behavior == BEHAVIOR_LIQUID || behavior == BEHAVIOR_GAS || behavior == BEHAVIOR_NONE;
}

#define PORE_WATER_DENSITY 0.40

float Density(uint c, MaterialProps m)
{
    return m.density + (((CellFlags(c) & CELLFLAG_WET) != 0u) ? PORE_WATER_DENSITY : 0.0);
}

bool CanSwap(uint hi, uint lo)
{
    MaterialProps ph = _MaterialTable[CellMat(hi)];
    MaterialProps pl = _MaterialTable[CellMat(lo)];
    if (ph.behavior == BEHAVIOR_STATIC || pl.behavior == BEHAVIOR_STATIC) return false;
    if (!IsMedium(ph.behavior) && !IsMedium(pl.behavior)) return false;
    return Density(hi, ph) > Density(lo, pl) * DENSITY_MARGIN;
}

float SinkChance(uint hi, uint lo)
{
    if (!CanSwap(hi, lo)) return 0.0;
    MaterialProps ph = _MaterialTable[CellMat(hi)];
    MaterialProps pl = _MaterialTable[CellMat(lo)];

    float dh = Density(hi, ph), dl = Density(lo, pl);
    float atwood = (dh - dl) / (dh + dl);
    float drag   = min(IsMedium(ph.behavior) ? ph.drag : 1e6,
                       IsMedium(pl.behavior) ? pl.drag : 1e6);
    return saturate(2.0 * atwood) / (1.0 + drag);
}

void Swap(inout uint a, inout uint b) { uint t = a; a = b; b = t; }

#define SATURATED_FRICTION 0.70

float SlideFriction(uint c, bool submerged)
{
    MaterialProps mp = _MaterialTable[CellMat(c)];
    if (mp.behavior == BEHAVIOR_POWDER)
    {
        if ((CellFlags(c) & CELLFLAG_WET) != 0u)
            return submerged ? mp.friction * SATURATED_FRICTION : 1.0;
        return mp.friction;
    }
    return (mp.behavior == BEHAVIOR_LIQUID || mp.behavior == BEHAVIOR_GAS) ? 0.0 : 1.0;
}

uint WithMaterial(uint cell, uint mat, uint temp)
{
    return PackCell(mat, temp, CellVar(cell), 0u);
}

#define AMBIENT_EXCHANGE_RATE 0.02

#define CONDUCTION_SCALE 0.30

#define LATENT_WIDTH 8.0
#define LATENT_RATE  0.09

bool LatentPasses(float over, int3 p, uint salt)
{
    return Rand(p, salt) < saturate(over / LATENT_WIDTH) * LATENT_RATE;
}

float HeatCapacity(uint mat)
{
    MaterialProps mp = _MaterialTable[mat];
    return max(mp.density * mp.specificHeat, 1e-5);
}

uint ConductHeat(uint cell, float mean, float rate, int3 blockCoord, uint salt)
{
    MaterialProps mp = _MaterialTable[CellMat(cell)];

    int   t    = int(CellTemp(cell));
    float diff = mean - float(t);

    float exact = diff * rate * CONDUCTION_SCALE;
    int   move  = int(exact);
    float frac  = abs(exact) - abs(float(move));
    if (frac > 0.0 && Rand(blockCoord, salt + 911u) < frac) move += (exact > 0.0) ? 1 : -1;
    t += move;

    int ambient = int(_AmbientTemp);
    if (Rand(blockCoord, salt) < AMBIENT_EXCHANGE_RATE)
        t += (t > ambient) ? -1 : ((t < ambient) ? 1 : 0);

    t = max(t, int(mp.heatEmit));

    return PackCell(CellMat(cell), uint(clamp(t, 0, 255)), CellVar(cell), CellFlags(cell));
}

uint ApplyPhase(uint cell, int3 blockCoord, uint salt)
{
    uint mat = CellMat(cell);
    MaterialProps mp = _MaterialTable[mat];
    float temp = float(CellTemp(cell));

    if (temp > mp.ignitePoint)
        return WithMaterial(cell, mp.igniteInto, CellTemp(cell));

    if (temp > mp.boilPoint && LatentPasses(temp - mp.boilPoint, blockCoord, salt + 3u))
        return WithMaterial(cell, mp.boilInto, CellTemp(cell));

    if (temp > mp.meltPoint && LatentPasses(temp - mp.meltPoint, blockCoord, salt + 5u))
        return WithMaterial(cell, mp.meltInto, CellTemp(cell));

    if (temp < mp.freezePoint && LatentPasses(mp.freezePoint - temp, blockCoord, salt + 7u))
        return WithMaterial(cell, mp.freezeInto, CellTemp(cell));

    if (mp.decay > 0.0 && Rand(blockCoord, salt) < mp.decay)
        return WithMaterial(cell, mp.decayInto, CellTemp(cell));

    return cell;
}

#define ABSORB_RATE 0.10
#define PORE_WATER  0.40
#define DRAIN_RATE  0.05
#define WICK_RATE   0.008
#define DRY_RATE    0.04

bool IsWet(uint c) { return (CellFlags(c) & CELLFLAG_WET) != 0u; }
bool IsPorous(uint c) { return (_MaterialTable[CellMat(c)].flags & MATFLAG_POROUS) != 0u; }

bool IsWaterCell(uint c)
{
    MaterialProps mp = _MaterialTable[CellMat(c)];
    return mp.behavior == BEHAVIOR_LIQUID && (mp.flags & MATFLAG_EXTINGUISHES) != 0u;
}

uint WithWet(uint c, bool wet)
{
    uint f = CellFlags(c) & ~CELLFLAG_WET;
    if (wet) f |= CELLFLAG_WET;
    return PackCell(CellMat(c), CellTemp(c), CellVar(c), f);
}

bool CellSettled(uint c)
{
    if (CellTemp(c) != _AmbientTemp) return false;
    MaterialProps mp = _MaterialTable[CellMat(c)];
    if (mp.decay > 0.0) return false;
    float t = float(CellTemp(c));
    if (t > mp.ignitePoint || t > mp.boilPoint || t > mp.meltPoint || t < mp.freezePoint) return false;
    if ((CellFlags(c) & CELLFLAG_WET) != 0u && t > _MaterialTable[MAT_WATER].boilPoint) return false;
    return true;
}

bool MoisturePair(inout uint a, inout uint b, bool vertical, int3 bc, uint salt, inout bool potential)
{
    bool pa = IsPorous(a), pb = IsPorous(b);
    if (!pa && !pb) return false;

    bool aSoaks = pa && !IsWet(a) && IsWaterCell(b);
    bool bSoaks = pb && !IsWet(b) && IsWaterCell(a);
    if (aSoaks || bSoaks)
    {
        potential = true;
        if (Rand(bc, salt) >= ABSORB_RATE) return false;
        bool consumed = Rand(bc, salt + 1u) < PORE_WATER;
        if (aSoaks)
        {
            a = WithWet(a, true);
            if (consumed) b = PackCell(MAT_AIR, CellTemp(b), CellVar(b), 0u);
        }
        else
        {
            b = WithWet(b, true);
            if (consumed) a = PackCell(MAT_AIR, CellTemp(a), CellVar(a), 0u);
        }
        return true;
    }

    if (!(pa && pb) || IsWet(a) == IsWet(b)) return false;
    if (vertical && !(IsWet(b) && !IsWet(a))) return false;
    if (vertical) potential = true;
    if (Rand(bc, salt + 2u) >= (vertical ? DRAIN_RATE : WICK_RATE)) return false;

    bool wa = IsWet(a);
    a = WithWet(a, !wa);
    b = WithWet(b, wa);
    return true;
}

bool ReactPair(inout uint a, inout uint b, int3 bc, uint salt, inout bool potential)
{
    uint ma = CellMat(a);
    uint mb = CellMat(b);
    if (ma == mb) return false;

    ReactionEntry re = _ReactionTable[ma * MAT_COUNT + mb];
    if (re.chancePerMille == 0u) return false;
    if (CellTemp(a) > re.maxTempA || CellTemp(b) > re.maxTempB) return false;
    potential = true;
    if (Rand(bc, salt) * 1000.0 >= float(re.chancePerMille)) return false;

    int ta = re.setTempA != 0u ? int(re.setTempA) : int(CellTemp(a)) + re.heatDelta;
    int tb = re.setTempB != 0u ? int(re.setTempB) : int(CellTemp(b)) + re.heatDelta;
    a = WithMaterial(a, re.productA, uint(clamp(ta, 0, 255)));
    b = WithMaterial(b, re.productB, uint(clamp(tb, 0, 255)));
    return true;
}

#define FLAT_REACH 32
float _SlopeThreshold;
float _SlopeNoise;

float FlatDrive(float slopeSum, float terms)
{
    if (terms < 1.0) return 0.0;
    float s   = slopeSum / terms;
    float thr = max(_SlopeThreshold, 1e-4) + _SlopeNoise / terms;
    return sign(s) * saturate((abs(s) - thr) / thr);
}

float FlatFlowChance(float drive, float dispersion, float windPush)
{
    if (_SlopeThreshold < 0.0) return saturate(dispersion + windPush);
    return saturate(drive) + max(windPush, 0.0);
}

#endif
