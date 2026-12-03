#ifndef SOA_HASH_INCLUDED
#define SOA_HASH_INCLUDED

uint PcgHash(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word  = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

uint Hash3(int3 p, uint salt)
{
    return PcgHash(uint(p.x) * 73856093u ^ uint(p.y) * 19349663u
                 ^ uint(p.z) * 83492791u ^ salt * 2654435761u);
}

float Rand(int3 p, uint salt)
{
    return float(Hash3(p, salt)) * (1.0 / 4294967296.0);
}

#endif
