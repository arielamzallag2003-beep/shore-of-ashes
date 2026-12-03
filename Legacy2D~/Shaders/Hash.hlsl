#ifndef SOA_HASH_INCLUDED
#define SOA_HASH_INCLUDED

uint PcgHash(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word  = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

uint Hash2(int2 p, uint salt)
{
    return PcgHash(uint(p.x) * 73856093u ^ uint(p.y) * 19349663u ^ salt * 83492791u);
}

float Rand(int2 p, uint salt)
{
    return float(Hash2(p, salt)) * (1.0 / 4294967296.0);
}

#endif
