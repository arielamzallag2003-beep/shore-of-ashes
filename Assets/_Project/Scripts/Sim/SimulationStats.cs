using System;
using ShoreOfAshes.Core;
using ShoreOfAshes.Utils;
using UnityEngine;
using UnityEngine.Rendering;

namespace ShoreOfAshes.Sim
{
    public sealed class SimulationStats : IDisposable
    {
        public readonly uint[] Counts = new uint[MaterialTable.Count];

        public int ActiveChunks { get; private set; }
        public int TotalChunks  { get; private set; }

        public float ActiveFraction => TotalChunks > 0 ? (float)ActiveChunks / TotalChunks : 0f;

        public uint TotalCells
        {
            get
            {
                uint sum = 0;
                for (int i = 1; i < Counts.Length; i++) sum += Counts[i];
                return sum;
            }
        }

        public Vector3Int PickFree { get; private set; }
        public Vector3Int PickSolid { get; private set; }
        public bool PickHit { get; private set; }
        public bool PickOnSurface { get; private set; }

        private readonly Action<AsyncGPUReadbackRequest> onCensus, onArgs, onPick;

        public SimulationStats()
        {
            onCensus = OnCensus;
            onArgs   = OnArgs;
            onPick   = OnPick;
        }

        private bool censusPending;
        private bool argsPending;
        private bool pickPending;
        private bool disposed;

        public void Request(GpuResources res)
        {
            if (res != null) Request(res.Stats, res.IndirectArgs, res.TotalChunks);
        }

        public void Request(ComputeBuffer statsBuffer, ComputeBuffer indirectArgs, int totalChunks)
        {
            if (disposed || statsBuffer == null || indirectArgs == null) return;
            TotalChunks = totalChunks;

            if (!censusPending)
            {
                censusPending = true;
                AsyncGPUReadback.Request(statsBuffer, onCensus);
            }
            if (!argsPending)
            {
                argsPending = true;
                AsyncGPUReadback.Request(indirectArgs, sizeof(uint), 0, onArgs);
            }
        }

        public void RequestPick(GpuResources res)
        {
            if (disposed || res == null || pickPending) return;
            pickPending = true;
            AsyncGPUReadback.Request(res.PickResult, onPick);
        }

        private void OnPick(AsyncGPUReadbackRequest req)
        {
            pickPending = false;
            if (disposed || req.hasError) return;

            var d = req.GetData<int>();
            if (d.Length < 7) return;

            PickHit       = d[3] != 0;
            PickOnSurface = d[3] == 1;
            if (!PickHit) return;

            PickFree  = new Vector3Int(d[0], d[1], d[2]);
            PickSolid = new Vector3Int(d[4], d[5], d[6]);
        }

        private void OnCensus(AsyncGPUReadbackRequest req)
        {
            censusPending = false;
            if (disposed || req.hasError) return;

            var data = req.GetData<uint>();
            int n = Mathf.Min(data.Length, Counts.Length);
            for (int i = 0; i < n; i++) Counts[i] = data[i];
        }

        private void OnArgs(AsyncGPUReadbackRequest req)
        {
            argsPending = false;
            if (disposed || req.hasError) return;

            var data = req.GetData<uint>();
            if (data.Length > 0) ActiveChunks = (int)data[0];
        }

        public void ResetCounts()
        {
            Array.Clear(Counts, 0, Counts.Length);
            ActiveChunks = 0;
        }

        public void Dispose()
        {
            disposed = true;
            AsyncGPUReadback.WaitAllRequests();
        }
    }
}
