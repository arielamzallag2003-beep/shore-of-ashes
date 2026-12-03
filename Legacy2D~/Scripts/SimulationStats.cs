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

        private bool censusPending;
        private bool argsPending;
        private bool disposed;

        public void Request(GpuResources res)
        {
            if (disposed || res == null) return;
            TotalChunks = res.TotalChunks;

            if (!censusPending)
            {
                censusPending = true;
                AsyncGPUReadback.Request(res.Stats, OnCensus);
            }
            if (!argsPending)
            {
                argsPending = true;
                AsyncGPUReadback.Request(res.IndirectArgs, sizeof(uint), 0, OnArgs);
            }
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

        public void Pump()
        {
        }

        public void Dispose()
        {
            disposed = true;
            AsyncGPUReadback.WaitAllRequests();
        }
    }
}
