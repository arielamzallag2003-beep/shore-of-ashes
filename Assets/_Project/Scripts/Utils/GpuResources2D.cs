using System;
using ShoreOfAshes.Core;
using UnityEngine;

namespace ShoreOfAshes.Utils
{
    public sealed class GpuResources2D : IDisposable
    {
        public const int ChunkSize = 16;

        public Vector2Int GridSize    { get; private set; }
        public Vector2Int ChunkCounts { get; private set; }
        public int        TotalChunks { get; private set; }
        public int        CellCount   { get; private set; }

        public ComputeBuffer Cells;
        public ComputeBuffer ChunkWake;
        public ComputeBuffer ChunkActivity;
        public ComputeBuffer ActiveChunks;
        public ComputeBuffer IndirectArgs;
        public ComputeBuffer MaterialTable;
        public ComputeBuffer ReactionTable;
        public ComputeBuffer Stats;
        public ComputeBuffer PressureA;
        public ComputeBuffer PressureB;

        public GpuResources2D(Vector2Int gridSize)
        {
            gridSize.x = Mathf.Max(ChunkSize, (gridSize.x / ChunkSize) * ChunkSize);
            gridSize.y = Mathf.Max(ChunkSize, (gridSize.y / ChunkSize) * ChunkSize);

            GridSize    = gridSize;
            ChunkCounts = new Vector2Int(gridSize.x / ChunkSize, gridSize.y / ChunkSize);
            TotalChunks = ChunkCounts.x * ChunkCounts.y;
            CellCount   = gridSize.x * gridSize.y;

            Cells         = new ComputeBuffer(CellCount, sizeof(uint), ComputeBufferType.Structured);
            ChunkWake     = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Structured);
            ChunkActivity = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Structured);
            ActiveChunks  = new ComputeBuffer(TotalChunks, sizeof(uint), ComputeBufferType.Append);
            IndirectArgs  = new ComputeBuffer(3, sizeof(uint), ComputeBufferType.IndirectArguments);
            Stats         = new ComputeBuffer(Core.MaterialTable.Count, sizeof(uint), ComputeBufferType.Structured);
            PressureA     = new ComputeBuffer(CellCount, sizeof(float), ComputeBufferType.Structured);
            PressureB     = new ComputeBuffer(CellCount, sizeof(float), ComputeBufferType.Structured);

            var zeros = new float[CellCount];
            PressureA.SetData(zeros);
            PressureB.SetData(zeros);
            ChunkActivity.SetData(new uint[TotalChunks]);
            ChunkWake.SetData(new uint[TotalChunks]);
            Stats.SetData(new uint[Core.MaterialTable.Count]);
            IndirectArgs.SetData(new uint[] { 0u, 1u, 1u });

            MaterialTable = new ComputeBuffer(Core.MaterialTable.Count, MaterialProps.Stride, ComputeBufferType.Structured);
            MaterialTable.SetData(Core.MaterialTable.Build());

            int n = Core.MaterialTable.Count;
            ReactionTable = new ComputeBuffer(n * n, ReactionEntry.Stride, ComputeBufferType.Structured);
            ReactionTable.SetData(Core.MaterialTable.BuildReactions());
        }

        public void Bind(ComputeShader cs, int kernel)
        {
            cs.SetBuffer(kernel, ShaderIDs.Cells,          Cells);
            cs.SetBuffer(kernel, ShaderIDs.ChunkWake,      ChunkWake);
            cs.SetBuffer(kernel, ShaderIDs.ChunkActivity,  ChunkActivity);
            cs.SetBuffer(kernel, ShaderIDs.ActiveChunks,   ActiveChunks);
            cs.SetBuffer(kernel, ShaderIDs.ActiveChunksRO, ActiveChunks);
            cs.SetBuffer(kernel, ShaderIDs.MaterialTable,  MaterialTable);
            cs.SetBuffer(kernel, ShaderIDs.ReactionTable,  ReactionTable);
            cs.SetBuffer(kernel, ShaderIDs.Stats,          Stats);
            BindPressure(cs, kernel, PressureA, PressureB);
        }

        public void BindPressure(ComputeShader cs, int kernel, ComputeBuffer read, ComputeBuffer write)
        {
            cs.SetBuffer(kernel, ShaderIDs.PressureIn,  read);
            cs.SetBuffer(kernel, ShaderIDs.PressureOut, write);
        }

        public void SetGridConstants(ComputeShader cs)
        {
            ComputeUtils.SetInts(cs, ShaderIDs.GridSize,    GridSize.x,    GridSize.y,    1);
            ComputeUtils.SetInts(cs, ShaderIDs.ChunkCounts, ChunkCounts.x, ChunkCounts.y, 1);
        }

        public void Dispose()
        {
            ComputeUtils.Release(ref Cells);
            ComputeUtils.Release(ref ChunkWake);
            ComputeUtils.Release(ref ChunkActivity);
            ComputeUtils.Release(ref ActiveChunks);
            ComputeUtils.Release(ref IndirectArgs);
            ComputeUtils.Release(ref MaterialTable);
            ComputeUtils.Release(ref ReactionTable);
            ComputeUtils.Release(ref Stats);
            ComputeUtils.Release(ref PressureA);
            ComputeUtils.Release(ref PressureB);
        }
    }
}
