#ifndef SOA_VOXEL_TRACE_INCLUDED
#define SOA_VOXEL_TRACE_INCLUDED

#define TRACE_MAX_STEPS 384

float StepPast(float t) { return t + max(1e-3, abs(t) * 1e-5); }

float BoxExitT(float3 ro, float3 rd, float3 bmin, float3 bmax)
{
    float3 inv  = 1.0 / rd;
    float3 t1   = (bmin - ro) * inv;
    float3 t2   = (bmax - ro) * inv;
    float3 tmax = max(t1, t2);
    return min(min(tmax.x, tmax.y), tmax.z);
}

bool BoxRange(float3 ro, float3 rd, float3 bmin, float3 bmax, out float tNear, out float tFar)
{
    float3 inv = 1.0 / rd;
    float3 t1  = (bmin - ro) * inv;
    float3 t2  = (bmax - ro) * inv;
    float3 lo  = min(t1, t2);
    float3 hi  = max(t1, t2);
    tNear = max(max(lo.x, lo.y), lo.z);
    tFar  = min(min(hi.x, hi.y), hi.z);
    return tFar >= max(tNear, 0.0);
}

float3 EntryNormal(float3 ro, float3 rd, int3 cell)
{
    float3 inv = 1.0 / rd;
    float3 t1  = (float3(cell)       - ro) * inv;
    float3 t2  = (float3(cell) + 1.0 - ro) * inv;
    float3 lo  = min(t1, t2);

    float3 axis = (lo.x >= lo.y && lo.x >= lo.z) ? float3(1, 0, 0)
                : (lo.y >= lo.z)                 ? float3(0, 1, 0)
                :                                  float3(0, 0, 1);
    float3 s = float3(rd.x < 0.0 ? 1.0 : -1.0, rd.y < 0.0 ? 1.0 : -1.0, rd.z < 0.0 ? 1.0 : -1.0);
    return s * axis;
}

bool TraceVoxelsLimited(float3 ro, float3 rd, int maxSteps, bool skipGas, out int3 hitCell,
                        out float3 hitNormal, out float hitT, out uint hitValue)
{
    hitCell   = int3(0, 0, 0);
    hitNormal = float3(0, 1, 0);
    hitT      = 0.0;
    hitValue  = 0u;

    float3 gridMax = float3(_GridSize);
    float tNear, tFar;
    if (!BoxRange(ro, rd, float3(0.0, 0.0, 0.0), gridMax, tNear, tFar)) return false;

    float t    = StepPast(max(tNear, 0.0));
    float tEnd = tFar;

    [loop]
    for (int i = 0; i < maxSteps; ++i)
    {
        if (t >= tEnd) break;

        float3 p    = ro + rd * t;
        int3   cell = int3(floor(p));
        if (any(cell < 0) || any(cell >= _GridSize)) break;

        int3 chunk = ChunkOf(cell);
        if (_ChunkOccupancy[ChunkIndexOf(chunk)] == 0u)
        {
            float3 bmin = float3(chunk << CHUNK_SHIFT);
            t = StepPast(BoxExitT(ro, rd, bmin, bmin + float(CHUNK_SIZE)));
            continue;
        }

        uint c = _Cells[CellIndex(cell)];
        if (CellMat(c) != MAT_AIR && !(skipGas && IsGas(c)))
        {
            hitCell   = cell;
            hitValue  = c;
            hitT      = t;
            hitNormal = EntryNormal(ro, rd, cell);
            return true;
        }

        t = StepPast(BoxExitT(ro, rd, float3(cell), float3(cell) + 1.0));
    }

    return false;
}

bool TraceVoxels(float3 ro, float3 rd, out int3 hitCell, out float3 hitNormal,
                 out float hitT, out uint hitValue)
{
    return TraceVoxelsLimited(ro, rd, TRACE_MAX_STEPS, false, hitCell, hitNormal, hitT, hitValue);
}

#endif
