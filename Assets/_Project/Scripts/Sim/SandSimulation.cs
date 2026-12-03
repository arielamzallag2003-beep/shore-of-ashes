using System.Collections.Generic;
using ShoreOfAshes.Core;
using ShoreOfAshes.Utils;
using UnityEngine;
using UnityEngine.Serialization;

namespace ShoreOfAshes.Sim
{
    [DisallowMultipleComponent]
    public sealed class SandSimulation : MonoBehaviour, ISimulationHost
    {
        [Header("Compute")]
        [SerializeField] private ComputeShader sandSimShader;

        [Header("Settings")]
        [FormerlySerializedAs("settings")]
        [SerializeField] private SimulationSettings settingsAsset;
        private SimulationSettings settings;

        public struct Emitter
        {
            public Vector3      Cell;
            public float        Radius;
            public CellMaterial Material;
            public float        Density;
        }

        public SimulationSettings Settings   => settings;
        public GpuResources       Resources  => resources;
        public ComputeShader      Shader     => sandSimShader;
        public SimulationStats    Stats      => stats;
        public readonly List<Emitter> Emitters = new List<Emitter>();

        public const int MaxEmitters = 32;

        public void AddEmitter(Emitter e)
        {
            if (Emitters.Count >= MaxEmitters) Emitters.RemoveAt(0);
            Emitters.Add(e);
        }

        public event System.Action GridCleared;

        public bool       Is2D        => false;
        public Vector3Int GridSize    => resources != null ? resources.GridSize : Vector3Int.zero;
        public int        CellCount   => resources != null ? resources.CellCount : 0;
        public int        TotalChunks => resources != null ? resources.TotalChunks : 0;
        public Vector3Int ResolutionOf(GridPreset preset) => SimulationSettings.Resolution(preset);
        public void       ClearEmitters() => Emitters.Clear();
        void ISimulationHost.ResetGrid() => ResetGrid();

        public string HintText =>
            "LMB paint   RMB erase   MMB / Alt+LMB orbit   wheel zoom   Shift+wheel size   1-0 quick material   " +
            "E emitter   B boulder   Space pause   . step   R reseed   C clear   O chunks   F recentre   V flip   " +
            "[ ] time   ; ' ambient   Tab 2D view";

        public string[] HiddenControls => System.Array.Empty<string>();

        public event System.Action Reallocated;

        private const int ChunkKernelGroupSize = 64;
        private const int CellKernelGroupSize  = 4;

        private GpuResources    resources;
        private SimulationStats stats;

        private int kClear, kPaint, kSimulate, kOccupancy, kPressure, kPressureSync, kClearPressure, kClearActivity,
                    kMark, kCompact, kCensus, kResetStats, kPick, kWakeSolids, kResetSolidForces;

        public static float SlopeThreshold = 0.005f;

        public static float SlopeNoise = 0.1f;

        private int  phase;
        private uint frame;
        private readonly uint seed = 0x9E3779B9;
        private GridPreset activePreset;
        private int   censusSlab;
        private float stepAccumulator;
        private int   emitterCountdown;
        private uint  paintSerial;
        private int[] blockOffsets;
        private GravityAxis blockOffsetsGravity;

        private void OnEnable()  => Initialize();
        private void OnDisable() => Shutdown();

        public void Initialize()
        {
            if (resources != null) Shutdown();

            if (settingsAsset == null)        settings = SimulationSettings.CreateDefault();
            else if (Application.isPlaying)   settings = Instantiate(settingsAsset);
            else                              settings = settingsAsset;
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
            SeedScene();
        }

        public void SeedScene()
        {
            if (resources == null) return;
            Vector3 g = (Vector3)resources.GridSize;

            for (int i = 0; i < 3; i++)
            {
                float u = 0.22f + i * 0.28f;
                Paint(new Vector3(g.x * 0.26f, g.y * 0.34f, g.z * u),
                      g.x * 0.10f, CellMaterial.Sand, 1f);
                Paint(new Vector3(g.x * 0.30f, g.y * 0.46f, g.z * u),
                      g.x * 0.07f, CellMaterial.Ash, 1f);
            }

            Paint(new Vector3(g.x * 0.72f, g.y * 0.45f, g.z * 0.55f),
                  g.x * 0.18f, CellMaterial.Water, 1f);

            Paint(new Vector3(g.x * 0.20f, g.y * 0.10f, g.z * 0.86f),
                  g.x * 0.055f, CellMaterial.Lava, 1f);

            Paint(new Vector3(g.x * 0.38f, g.y * 0.12f, g.z * 0.80f),
                  g.x * 0.05f, CellMaterial.Wood, 1f);
            Paint(new Vector3(g.x * 0.38f, g.y * 0.05f, g.z * 0.72f),
                  g.x * 0.03f, CellMaterial.Ember, 1f);
            Paint(new Vector3(g.x * 0.85f, g.y * 0.30f, g.z * 0.18f),
                  g.x * 0.06f, CellMaterial.Ice, 1f);
        }

        public void Shutdown()
        {
            stats?.Dispose();
            stats = null;
            resources?.Dispose();
            resources = null;
            Emitters.Clear();

            if (settings != null && settings != settingsAsset && Application.isPlaying) Destroy(settings);
            settings = null;
        }

        private void CacheKernels()
        {
            kClear            = sandSimShader.FindKernel("KClear");
            kPaint            = sandSimShader.FindKernel("KPaint");
            kSimulate         = sandSimShader.FindKernel("KSimulate");
            kOccupancy        = sandSimShader.FindKernel("KOccupancy");
            kPressure         = sandSimShader.FindKernel("KPressureJacobi");
            kPressureSync     = sandSimShader.FindKernel("KPressureSync");
            kClearPressure    = sandSimShader.FindKernel("KClearPressure");
            kClearActivity    = sandSimShader.FindKernel("KClearChunkActivity");
            kMark             = sandSimShader.FindKernel("KMarkChunks");
            kCompact          = sandSimShader.FindKernel("KCompactChunks");
            kCensus           = sandSimShader.FindKernel("KCensus");
            kResetStats       = sandSimShader.FindKernel("KResetStats");
            kPick             = sandSimShader.FindKernel("KPickRay");
            kWakeSolids       = sandSimShader.FindKernel("KWakeSolids");
            kResetSolidForces = sandSimShader.FindKernel("KResetSolidForces");
        }

        private int[] AllKernels => new[]
        {
            kClear, kPaint, kSimulate, kOccupancy, kPressure, kPressureSync, kClearPressure, kClearActivity,
            kMark, kCompact, kCensus, kResetStats, kPick, kWakeSolids, kResetSolidForces,
        };

        private void Allocate(Vector3Int gridSize)
        {
            resources?.Dispose();
            resources    = new GpuResources(gridSize);
            activePreset = settings.preset;

            resources.SetGridConstants(sandSimShader);
            sandSimShader.SetInt(ShaderIDs.WakeFrames, SimulationSettings.WakeFrames);
            sandSimShader.SetInt(ShaderIDs.Seed, unchecked((int)seed));
            sandSimShader.SetFloat(ShaderIDs.SlopeThreshold, -1f);
            ApplyEnvironment();

            sandSimShader.SetInt(ShaderIDs.SolidCount, 0);
            censusSlab = 0;

            foreach (int k in AllKernels) resources.Bind(sandSimShader, k);

            foreach (int k in AllKernels) sandSimShader.DispatchIndirect(k, resources.IndirectArgs, 0);

            Reallocated?.Invoke();
        }

        public void ResetGrid(CellMaterial fill = CellMaterial.Air)
        {
            var g = resources.GridSize;
            sandSimShader.SetInt(ShaderIDs.ClearMaterial, (int)fill);
            sandSimShader.SetInt(ShaderIDs.FloorThickness, settings.floorThickness);
            sandSimShader.Dispatch(kClear,
                ComputeUtils.Groups(g.x, CellKernelGroupSize),
                ComputeUtils.Groups(g.y, CellKernelGroupSize),
                ComputeUtils.Groups(g.z, CellKernelGroupSize));

            ClearPressure();
            sandSimShader.Dispatch(kResetStats, 1, 1, 1);
            censusSlab = 0;
            stats?.ResetCounts();

            Emitters.Clear();
            frame = 0;
            phase = 0;
            GridCleared?.Invoke();
        }

        private void Update() => AdvanceFrame(Time.unscaledDeltaTime);

        public const float MaxCatchUpSeconds = 0.1f;

        public void AdvanceFrame(float deltaTime)
        {
            if (settings.preset != activePreset)
            {
                Allocate(settings.Resolution());
                ResetGrid();
                SeedScene();
            }

            ApplyEnvironment();

            if (!settings.paused)
            {
                float rate = settings.StepsPerSecond;
                stepAccumulator += Mathf.Clamp(deltaTime, 0f, MaxCatchUpSeconds) * rate;
                int maxSteps = Mathf.Clamp(Mathf.CeilToInt(rate / 20f), 2, 48);
                int steps = Mathf.Min(Mathf.FloorToInt(stepAccumulator), maxSteps);
                stepAccumulator = Mathf.Min(stepAccumulator - steps, 1f);

                if (steps > 0)
                {
                    BuildActiveChunkList();
                    RelaxPressure();

                    for (int i = 0; i < steps; i++)
                    {
                        if (--emitterCountdown <= 0)
                        {
                            emitterCountdown = Mathf.Max(1, settings.subStepsPerFrame);
                            foreach (var e in Emitters)
                                Paint(e.Cell, e.Radius, e.Material, e.Density);
                        }
                        Step();
                    }
                }
            }

            CensusSlab();
        }

        public void ApplyEnvironment()
        {
            if (sandSimShader == null || settings == null) return;
            sandSimShader.SetInt(ShaderIDs.AmbientTemp, settings.AmbientLevel);
        }

        public void Step()
        {
            var cs = sandSimShader;
            int chunkGroups = ComputeUtils.Groups(resources.TotalChunks, ChunkKernelGroupSize);

            cs.Dispatch(kClearActivity, chunkGroups, 1, 1);

            cs.Dispatch(kWakeSolids, chunkGroups, 1, 1);

            BuildActiveChunkList();

            ComputeUtils.SetInts(cs, ShaderIDs.PhaseOffset, phase & 1, (phase >> 1) & 1, (phase >> 2) & 1);
            cs.SetInt(ShaderIDs.Frame, unchecked((int)frame));
            Vector3Int up = settings.UpAxis();
            ComputeUtils.SetInts(cs, ShaderIDs.UpAxis, up.x, up.y, up.z);
            if (blockOffsets == null || blockOffsetsGravity != settings.gravity)
            {
                blockOffsets        = settings.BlockOffsets();
                blockOffsetsGravity = settings.gravity;
            }
            cs.SetInts(ShaderIDs.BlockOffsets, blockOffsets);
            cs.SetVector(ShaderIDs.Wind,
                new Vector4(settings.windX * 0.25f, settings.windZ * 0.25f, 0f, 0f));

            cs.DispatchIndirect(kSimulate, resources.IndirectArgs, 0);

            cs.Dispatch(kMark, chunkGroups, 1, 1);

            BuildActiveChunkList();
            cs.DispatchIndirect(kOccupancy, resources.IndirectArgs, 0);

            phase = (phase + 1) & 7;
            frame++;
        }

        private void ClearPressure()
        {
            int groups = ComputeUtils.Groups(resources.CellCount, 256);
            resources.BindPressure(sandSimShader, kClearPressure, resources.PressureB, resources.PressureA);
            sandSimShader.Dispatch(kClearPressure, groups, 1, 1);
            resources.BindPressure(sandSimShader, kClearPressure, resources.PressureA, resources.PressureB);
            sandSimShader.Dispatch(kClearPressure, groups, 1, 1);
        }

        public void RelaxPressure()
        {
            int iterations = settings.pressureIterations;
            sandSimShader.SetFloat(ShaderIDs.SlopeThreshold, iterations > 0 ? SlopeThreshold : -1f);
            sandSimShader.SetFloat(ShaderIDs.SlopeNoise, SlopeNoise);
            sandSimShader.SetFloat(ShaderIDs.PressureStrength,
                                   iterations > 0 ? settings.pressureStrength : 0f);
            if (iterations <= 0) return;

            Vector3Int up = settings.UpAxis();
            ComputeUtils.SetInts(sandSimShader, ShaderIDs.UpAxis, up.x, up.y, up.z);

            var read  = resources.PressureA;
            var write = resources.PressureB;

            for (int i = 0; i < iterations; i++)
            {
                resources.BindPressure(sandSimShader, kPressure, read, write);
                sandSimShader.DispatchIndirect(kPressure, resources.IndirectArgs, 0);
                (read, write) = (write, read);
            }

            if (read != resources.PressureA)
                (resources.PressureA, resources.PressureB) = (resources.PressureB, resources.PressureA);

            resources.BindPressure(sandSimShader, kPressureSync, resources.PressureA, resources.PressureB);
            sandSimShader.DispatchIndirect(kPressureSync, resources.IndirectArgs, 0);

            resources.BindPressure(sandSimShader, kSimulate, resources.PressureA, resources.PressureB);
        }

        public void BuildActiveChunkList()
        {
            resources.ActiveChunks.SetCounterValue(0);
            sandSimShader.Dispatch(kCompact,
                ComputeUtils.Groups(resources.TotalChunks, ChunkKernelGroupSize), 1, 1);

            ComputeBuffer.CopyCount(resources.ActiveChunks, resources.IndirectArgs, 0);
        }

        public void Paint(Vector3 cellCenter, float radius, CellMaterial material, float density)
        {
            Vector3Int g = resources.GridSize;
            int r = Mathf.CeilToInt(radius) + 1;

            Vector3Int min = Vector3Int.Max(Vector3Int.zero,
                Vector3Int.FloorToInt(cellCenter) - new Vector3Int(r, r, r));
            Vector3Int max = Vector3Int.Min(g - Vector3Int.one,
                Vector3Int.CeilToInt(cellCenter) + new Vector3Int(r, r, r));

            Vector3Int size = max - min + Vector3Int.one;
            if (size.x <= 0 || size.y <= 0 || size.z <= 0) return;

            var cs = sandSimShader;
            ComputeUtils.SetInts(cs, ShaderIDs.BrushOrigin, min.x, min.y, min.z);
            cs.SetVector(ShaderIDs.BrushCenter, cellCenter);
            cs.SetFloat(ShaderIDs.BrushRadius, radius);
            cs.SetInt(ShaderIDs.BrushMaterial, (int)material);
            cs.SetFloat(ShaderIDs.BrushDensity, Mathf.Clamp01(density));
            cs.SetInt(ShaderIDs.Frame, unchecked((int)++paintSerial));

            cs.Dispatch(kPaint,
                ComputeUtils.Groups(size.x, CellKernelGroupSize),
                ComputeUtils.Groups(size.y, CellKernelGroupSize),
                ComputeUtils.Groups(size.z, CellKernelGroupSize));
        }

        public void RequestPick(Vector3 origin, Vector3 direction, float brushRadius)
        {
            sandSimShader.SetVector(ShaderIDs.RayOrigin, origin);
            sandSimShader.SetVector(ShaderIDs.RayDir, direction.normalized);
            sandSimShader.SetFloat(ShaderIDs.BrushRadius, brushRadius);
            sandSimShader.Dispatch(kPick, 1, 1, 1);
            stats?.RequestPick(resources);
        }

        private void CensusSlab()
        {
            var cs = sandSimShader;
            var g  = resources.GridSize;
            int depth  = SimulationSettings.ChunkSize;
            int slabs  = Mathf.Max(1, g.z / depth);
            if (censusSlab >= slabs) censusSlab = 0;

            if (censusSlab == 0) cs.Dispatch(kResetStats, 1, 1, 1);

            cs.SetInt(ShaderIDs.CensusZ, censusSlab * depth);
            cs.Dispatch(kCensus,
                ComputeUtils.Groups(g.x, CellKernelGroupSize),
                ComputeUtils.Groups(g.y, CellKernelGroupSize),
                ComputeUtils.Groups(depth, CellKernelGroupSize));

            if (++censusSlab >= slabs) stats.Request(resources);
        }
    }
}
