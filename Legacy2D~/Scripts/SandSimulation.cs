using System.Collections.Generic;
using ShoreOfAshes.Core;
using ShoreOfAshes.Utils;
using UnityEngine;

namespace ShoreOfAshes.Sim
{
    [DisallowMultipleComponent]
    public sealed class SandSimulation : MonoBehaviour
    {
        [Header("Compute")]
        [SerializeField] private ComputeShader sandSimShader;

        [Header("Settings")]
        [SerializeField] private SimulationSettings settings;

        public struct Emitter
        {
            public Vector2      Cell;
            public float        Radius;
            public CellMaterial Material;
            public float        Density;
        }

        public SimulationSettings Settings => settings;
        public GpuResources       Resources => resources;
        public ComputeShader      Shader => sandSimShader;
        public SimulationStats    Stats => stats;
        public int                LastDispatchedGroups => stats.ActiveChunks;
        public uint               FrameIndex => frame;
        public readonly List<Emitter> Emitters = new List<Emitter>();

        public event System.Action Reallocated;

        private const int ChunkKernelGroupSize = 64;
        private const int CellKernelGroupSize  = 8;

        private GpuResources    resources;
        private SimulationStats stats;

        private int kClear, kPaint, kSimulate, kClearActivity, kMark, kCompact, kCensus, kResetStats, kPressure;

        private int  phase;
        private uint frame;
        private uint seed = 0x9E3779B9;
        private GridPreset activePreset;
        private int  censusCountdown;

        private void OnEnable()  => Initialize();
        private void OnDisable() => Shutdown();

        public void Initialize()
        {
            if (resources != null) Shutdown();

            if (settings == null) settings = SimulationSettings.CreateDefault();
            if (sandSimShader == null)
            {
                Debug.LogError("[SandSimulation] SandSim.compute is not assigned.", this);
                enabled = false;
                return;
            }

            CacheKernels();
            Allocate(settings.Resolution());
            stats = new SimulationStats();
            ResetGrid();
        }

        public void Shutdown()
        {
            stats?.Dispose();
            stats = null;
            resources?.Dispose();
            resources = null;
        }

        private void CacheKernels()
        {
            kClear         = sandSimShader.FindKernel("KClear");
            kPaint         = sandSimShader.FindKernel("KPaint");
            kSimulate      = sandSimShader.FindKernel("KSimulate");
            kClearActivity = sandSimShader.FindKernel("KClearChunkActivity");
            kMark          = sandSimShader.FindKernel("KMarkChunks");
            kCompact       = sandSimShader.FindKernel("KCompactChunks");
            kCensus        = sandSimShader.FindKernel("KCensus");
            kResetStats    = sandSimShader.FindKernel("KResetStats");
            kPressure      = sandSimShader.FindKernel("KPressureJacobi");
        }

        private void Allocate(Vector2Int gridSize)
        {
            resources?.Dispose();
            resources    = new GpuResources(gridSize);
            activePreset = settings.preset;

            resources.SetGridConstants(sandSimShader);
            sandSimShader.SetInt(ShaderIDs.WakeFrames, SimulationSettings.WakeFrames);
            sandSimShader.SetInt(ShaderIDs.Seed, unchecked((int)seed));

            foreach (int k in new[] { kClear, kPaint, kSimulate, kClearActivity,
                                      kMark, kCompact, kCensus, kResetStats, kPressure })
            {
                resources.Bind(sandSimShader, k);
            }

            Reallocated?.Invoke();
        }

        public void ResetGrid(CellMaterial fill = CellMaterial.Empty)
        {
            sandSimShader.SetInt(ShaderIDs.ClearMaterial, (int)fill);
            sandSimShader.Dispatch(kClear,
                ComputeUtils.Groups(resources.GridSize.x, CellKernelGroupSize),
                ComputeUtils.Groups(resources.GridSize.y, CellKernelGroupSize), 1);

            Emitters.Clear();
            frame = 0;
            phase = 0;
        }

        private void Update()
        {
            if (settings.preset != activePreset) Allocate(settings.Resolution());

            foreach (var e in Emitters)
                Paint(e.Cell, e.Radius, e.Material, e.Density);

            if (!settings.paused)
            {
                for (int i = 0; i < settings.subStepsPerFrame; i++) Step();
            }

            if (--censusCountdown <= 0)
            {
                censusCountdown = 15;
                RequestCensus();
            }
            stats.Pump();
        }

        public void Step()
        {
            var cs = sandSimShader;
            int chunkGroups = ComputeUtils.Groups(resources.TotalChunks, ChunkKernelGroupSize);

            cs.Dispatch(kClearActivity, chunkGroups, 1, 1);

            BuildActiveChunkList();

            RelaxPressure();

            cs.SetInts(ShaderIDs.PhaseOffset, phase & 1, (phase >> 1) & 1);
            cs.SetInt(ShaderIDs.Frame, unchecked((int)frame));
            Vector2 g = settings.GravityDirection();
            cs.SetVector(ShaderIDs.Gravity, new Vector4(g.x, g.y, 0f, 0f));
            cs.SetFloat(ShaderIDs.Wind, settings.wind * 0.25f);

            cs.DispatchIndirect(kSimulate, resources.IndirectArgs, 0);

            cs.Dispatch(kMark, chunkGroups, 1, 1);

            phase = (phase + 1) & 3;
            frame++;
        }

        private void RelaxPressure()
        {
            int iterations = settings.pressureIterations;
            sandSimShader.SetFloat(ShaderIDs.PressureStrength,
                                   iterations > 0 ? settings.pressureStrength : 0f);
            if (iterations <= 0) return;

            var read  = resources.PressureA;
            var write = resources.PressureB;

            for (int i = 0; i < iterations; i++)
            {
                resources.BindPressure(sandSimShader, kPressure, read, write);
                sandSimShader.DispatchIndirect(kPressure, resources.IndirectArgs, 0);
                (read, write) = (write, read);
            }

            if (read != resources.PressureA)
            {
                (resources.PressureA, resources.PressureB) = (resources.PressureB, resources.PressureA);
            }
            resources.BindPressure(sandSimShader, kSimulate, resources.PressureA, resources.PressureB);
        }

        public void BuildActiveChunkList()
        {
            resources.ActiveChunks.SetCounterValue(0);
            sandSimShader.Dispatch(kCompact,
                ComputeUtils.Groups(resources.TotalChunks, ChunkKernelGroupSize), 1, 1);

            ComputeBuffer.CopyCount(resources.ActiveChunks, resources.IndirectArgs, 0);
        }

        public void Paint(Vector2 cellCenter, float radius, CellMaterial material, float density)
        {
            int r = Mathf.CeilToInt(radius) + 1;
            int minX = Mathf.Clamp(Mathf.FloorToInt(cellCenter.x) - r, 0, resources.GridSize.x - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(cellCenter.y) - r, 0, resources.GridSize.y - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(cellCenter.x) + r, 0, resources.GridSize.x - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt(cellCenter.y) + r, 0, resources.GridSize.y - 1);

            int w = maxX - minX + 1;
            int h = maxY - minY + 1;
            if (w <= 0 || h <= 0) return;

            var cs = sandSimShader;
            cs.SetInts(ShaderIDs.BrushOrigin, minX, minY);
            cs.SetVector(ShaderIDs.BrushCenter, new Vector4(cellCenter.x, cellCenter.y, 0f, 0f));
            cs.SetFloat(ShaderIDs.BrushRadius, radius);
            cs.SetInt(ShaderIDs.BrushMaterial, (int)material);
            cs.SetFloat(ShaderIDs.BrushDensity, Mathf.Clamp01(density));
            cs.SetInt(ShaderIDs.Frame, unchecked((int)frame));

            cs.Dispatch(kPaint,
                ComputeUtils.Groups(w, CellKernelGroupSize),
                ComputeUtils.Groups(h, CellKernelGroupSize), 1);
        }

        private void RequestCensus()
        {
            var cs = sandSimShader;
            cs.Dispatch(kResetStats, 1, 1, 1);
            cs.Dispatch(kCensus,
                ComputeUtils.Groups(resources.GridSize.x, CellKernelGroupSize),
                ComputeUtils.Groups(resources.GridSize.y, CellKernelGroupSize), 1);
            stats.Request(resources);
        }
    }
}
