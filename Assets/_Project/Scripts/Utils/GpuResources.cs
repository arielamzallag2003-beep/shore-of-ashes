using System;
using ShoreOfAshes.Core;
using UnityEngine;

namespace ShoreOfAshes.Utils
{
    public sealed class GpuResources : IDisposable
    {
        public Vector3Int GridSize    { get; private set; }
        public Vector3Int ChunkCounts { get; private set; }
        public int        TotalChunks { get; private set; }
        public int        CellCount   { get; private set; }

        public ComputeBuffer Cells;
        public ComputeBuffer ChunkWake;
        public ComputeBuffer ChunkActivity;
        public ComputeBuffer ChunkOccupancy;
        public ComputeBuffer ActiveChunks;
        public ComputeBuffer IndirectArgs;
        public ComputeBuffer MaterialTable;
        public ComputeBuffer ReactionTable;
        public ComputeBuffer Stats;
        public ComputeBuffer PickResult;
        public ComputeBuffer PressureA;
        public ComputeBuffer PressureB;
        public ComputeBuffer Solids;
        public ComputeBuffer SolidForces;

        public const int MaxSolids = 32;

        public const int SolidFloats = 5;
        public const int SolidStride = SolidFloats * sizeof(float);

        public GpuResources(Vector3Int gridSize)
        {
            Allocate(gridSize);
        }

        private void Allocate(Vector3Int gridSize)
        {
            int cs = SimulationSettings.ChunkSize;
            gridSize.x = Mathf.Max(cs, (gridSize.x / cs) * cs);
            gridSize.y = Mathf.Max(cs, (gridSize.y / cs) * cs);
            gridSize.z = Mathf.Max(cs, (gridSize.z / cs) * cs);

            GridSize    = gridSize;
            ChunkCounts = new Vector3Int(gridSize.x / cs, gridSize.y / cs, gridSize.z / cs);
            TotalChunks = ChunkCounts.x * ChunkCounts.y * ChunkCounts.z;
            CellCount   = gridSize.x * gridSize.y * gridSize.z;

            Cells          = new ComputeBuffer(CellCount, sizeof(uint), ComputeBufferType.Structured);
            ChunkWake      = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Structured);
            ChunkActivity  = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Structured);
            ChunkOccupancy = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Structured);
            ActiveChunks   = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Append);
            IndirectArgs   = new ComputeBuffer(3, sizeof(uint), ComputeBufferType.IndirectArguments);
            Stats          = new ComputeBuffer(Core.MaterialTable.Count, sizeof(uint), ComputeBufferType.Structured);
            PickResult     = new ComputeBuffer(8, sizeof(int), ComputeBufferType.Structured);
            PressureA      = new ComputeBuffer(CellCount, sizeof(float), ComputeBufferType.Structured);
            PressureB      = new ComputeBuffer(CellCount, sizeof(float), ComputeBufferType.Structured);

            var zeros = new float[CellCount];
            PressureA.SetData(zeros);
            PressureB.SetData(zeros);
            ChunkActivity.SetData(new uint[TotalChunks]);
            ChunkWake.SetData(new uint[TotalChunks]);
            ChunkOccupancy.SetData(new uint[TotalChunks]);
            Stats.SetData(new uint[Core.MaterialTable.Count]);

            Solids      = new ComputeBuffer(MaxSolids, SolidStride, ComputeBufferType.Structured);
            SolidForces = new ComputeBuffer(MaxSolids * 4, sizeof(int), ComputeBufferType.Structured);
            Solids.SetData(new float[MaxSolids * SolidFloats]);
            SolidForces.SetData(new int[MaxSolids * 4]);

            IndirectArgs.SetData(new uint[] { 0u, 1u, 1u });
            PickResult.SetData(new int[8]);

            MaterialTable = new ComputeBuffer(Core.MaterialTable.Count, MaterialProps.Stride,
                                              ComputeBufferType.Structured);
            MaterialTable.SetData(Core.MaterialTable.Build());

            int n = Core.MaterialTable.Count;
            ReactionTable = new ComputeBuffer(n * n, ReactionEntry.Stride, ComputeBufferType.Structured);
            ReactionTable.SetData(Core.MaterialTable.BuildReactions());
        }

        public long ByteSize =>
            (long)CellCount * (sizeof(uint) + 2 * sizeof(float)) +
            (long)TotalChunks * 4 * sizeof(uint);

        public void Bind(ComputeShader cs, int kernel)
        {
            cs.SetBuffer(kernel, ShaderIDs.Cells,          Cells);
            cs.SetBuffer(kernel, ShaderIDs.ChunkWake,      ChunkWake);
            cs.SetBuffer(kernel, ShaderIDs.ChunkActivity,  ChunkActivity);
            cs.SetBuffer(kernel, ShaderIDs.ChunkOccupancy, ChunkOccupancy);
            cs.SetBuffer(kernel, ShaderIDs.ActiveChunks,   ActiveChunks);
            cs.SetBuffer(kernel, ShaderIDs.ActiveChunksRO, ActiveChunks);
            cs.SetBuffer(kernel, ShaderIDs.MaterialTable,  MaterialTable);
            cs.SetBuffer(kernel, ShaderIDs.ReactionTable,  ReactionTable);
            cs.SetBuffer(kernel, ShaderIDs.Stats,          Stats);
            cs.SetBuffer(kernel, ShaderIDs.PickResult,     PickResult);
            cs.SetBuffer(kernel, ShaderIDs.Solids,         Solids);
            cs.SetBuffer(kernel, ShaderIDs.SolidForces,    SolidForces);
            BindPressure(cs, kernel, PressureA, PressureB);
        }

        public void BindPressure(ComputeShader cs, int kernel, ComputeBuffer read, ComputeBuffer write)
        {
            cs.SetBuffer(kernel, ShaderIDs.PressureIn,  read);
            cs.SetBuffer(kernel, ShaderIDs.PressureOut, write);
        }

        public void SetGridConstants(ComputeShader cs)
        {
            cs.SetInts(ShaderIDs.GridSize,    GridSize.x,    GridSize.y,    GridSize.z);
            cs.SetInts(ShaderIDs.ChunkCounts, ChunkCounts.x, ChunkCounts.y, ChunkCounts.z);
        }

        public void Dispose()
        {
            ComputeUtils.Release(ref Cells);
            ComputeUtils.Release(ref ChunkWake);
            ComputeUtils.Release(ref ChunkActivity);
            ComputeUtils.Release(ref ChunkOccupancy);
            ComputeUtils.Release(ref ActiveChunks);
            ComputeUtils.Release(ref IndirectArgs);
            ComputeUtils.Release(ref MaterialTable);
            ComputeUtils.Release(ref ReactionTable);
            ComputeUtils.Release(ref Stats);
            ComputeUtils.Release(ref PickResult);
            ComputeUtils.Release(ref PressureA);
            ComputeUtils.Release(ref PressureB);
            ComputeUtils.Release(ref Solids);
            ComputeUtils.Release(ref SolidForces);
        }
    }
}
