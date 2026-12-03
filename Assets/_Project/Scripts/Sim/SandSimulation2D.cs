using System.Collections.Generic;
using ShoreOfAshes.Core;
using ShoreOfAshes.Utils;
using UnityEngine;
using UnityEngine.Serialization;

namespace ShoreOfAshes.Sim
{
    [DisallowMultipleComponent]
    public sealed class SandSimulation2D : MonoBehaviour, ISimulationHost
    {
        [Header("Compute")]
        [SerializeField] private ComputeShader sand2DShader;

        [Header("Settings")]
        [FormerlySerializedAs("settings")]
        [SerializeField] private SimulationSettings settingsAsset;
        private SimulationSettings settings;

        public struct Emitter
        {
            public Vector2      Cell;
            public float        Radius;
            public CellMaterial Material;
            public float        Density;
        }

        public SimulationSettings Settings  => settings;
        public GpuResources2D     Resources => resources;
        public ComputeShader      Shader    => sand2DShader;
        public SimulationStats    Stats     => stats;
        public readonly List<Emitter> Emitters = new List<Emitter>();

        public const int MaxEmitters = SandSimulation.MaxEmitters;

        public void AddEmitter(Emitter e)
        {
            if (Emitters.Count >= MaxEmitters) Emitters.RemoveAt(0);
            Emitters.Add(e);
        }

        public event System.Action Reallocated;

        public bool       Is2D        => true;
        public Vector3Int GridSize    => resources != null ? new Vector3Int(resources.GridSize.x, resources.GridSize.y, 1) : Vector3Int.zero;
        public int        CellCount   => resources != null ? resources.CellCount : 0;
        public int        TotalChunks => resources != null ? resources.TotalChunks : 0;
        public Vector3Int ResolutionOf(GridPreset preset) { var r = Resolution(preset); return new Vector3Int(r.x, r.y, 1); }
        public void       ClearEmitters() => Emitters.Clear();
        void ISimulationHost.ResetGrid() => ResetGrid();

        public string HintText =>
            "LMB paint   RMB erase   wheel zoom   MMB / Alt+LMB pan   Shift+wheel size   1-0 quick material   " +
            "E emitter   Space pause   . step   R reseed   C clear   O chunks   F fit view   V flip   " +
            "[ ] time   ; ' ambient   Tab 3D view";

        private static readonly string[] Hidden = { "gravity", "wind-z", "shadows-toggle" };
        public string[] HiddenControls => Hidden;

        public static Vector2Int Resolution(GridPreset p) => p switch
        {
            GridPreset.Small => new Vector2Int(256, 144),
            GridPreset.Large => new Vector2Int(1024, 576),
            _                => new Vector2Int(512, 288),
        };

        private const int ChunkKernelGroupSize = 64;
        private const int CellGroup            = 8;

        private static readonly Vector2Int[] Phases =
        {
            new Vector2Int(0, 0), new Vector2Int(1, 1), new Vector2Int(1, 0), new Vector2Int(0, 1),
        };

        private GpuResources2D  resources;
        private SimulationStats stats;

        private int kClear, kPaint, kSimulate, kFlow, kPressure, kPressureSync, kClearPressure, kClearActivity,
                    kMark, kCompact, kCensus, kResetStats;

        public static float SlopeThreshold = 0.005f;

        public static float SlopeNoise = 0.1f;

        private int   phase;
        private uint  frame;
        private readonly uint seed = 0x2545F491;
        private GridPreset activePreset;
        private float stepAccumulator;
        private int   emitterCountdown;
        private int   censusCountdown;
        private uint  paintSerial;

        private void OnEnable()  => Initialize();
        private void OnDisable() => Shutdown();

        public void Initialize()
        {
            if (resources != null) Shutdown();

            if (settingsAsset == null)        settings = SimulationSettings.CreateDefault();
            else if (Application.isPlaying)   settings = Instantiate(settingsAsset);
            else                              settings = settingsAsset;
            if (sand2DShader == null)
            {
                Debug.LogError("[SandSimulation2D] Sand2D.compute is not assigned.", this);
                enabled = false;
                return;
            }

            CacheKernels();
            Allocate(Resolution(settings.preset));
            stats = new SimulationStats();
            ResetGrid();
            SeedScene();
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
            kClear         = sand2DShader.FindKernel("KClear2D");
            kPaint         = sand2DShader.FindKernel("KPaint2D");
            kSimulate      = sand2DShader.FindKernel("KSimulate2D");
            kFlow          = sand2DShader.FindKernel("KFlow2D");
            kPressure      = sand2DShader.FindKernel("KPressure2D");
            kPressureSync  = sand2DShader.FindKernel("KPressureSync2D");
            kClearPressure = sand2DShader.FindKernel("KClearPressure2D");
            kClearActivity = sand2DShader.FindKernel("KClearActivity2D");
            kMark          = sand2DShader.FindKernel("KMark2D");
            kCompact       = sand2DShader.FindKernel("KCompact2D");
            kCensus        = sand2DShader.FindKernel("KCensus2D");
            kResetStats    = sand2DShader.FindKernel("KResetStats2D");
        }

        private int[] AllKernels => new[]
        {
            kClear, kPaint, kSimulate, kFlow, kPressure, kPressureSync, kClearPressure, kClearActivity,
            kMark, kCompact, kCensus, kResetStats,
        };

        private void Allocate(Vector2Int size)
        {
            resources?.Dispose();
            resources    = new GpuResources2D(size);
            activePreset = settings.preset;

            resources.SetGridConstants(sand2DShader);
            sand2DShader.SetInt(ShaderIDs.WakeFrames, SimulationSettings.WakeFrames);
            sand2DShader.SetInt(ShaderIDs.Seed, unchecked((int)seed));
            sand2DShader.SetFloat(ShaderIDs.SlopeThreshold, -1f);
            ApplyEnvironment();

            foreach (int k in AllKernels) resources.Bind(sand2DShader, k);

            foreach (int k in AllKernels) sand2DShader.DispatchIndirect(k, resources.IndirectArgs, 0);

            Reallocated?.Invoke();
        }

        public void ResetGrid(CellMaterial fill = CellMaterial.Air)
        {
            var g = resources.GridSize;
            sand2DShader.SetInt(ShaderIDs.ClearMaterial, (int)fill);
            sand2DShader.SetInt(ShaderIDs.FloorThickness, settings.floorThickness);
            sand2DShader.Dispatch(kClear, ComputeUtils.Groups(g.x, CellGroup), ComputeUtils.Groups(g.y, CellGroup), 1);

            int groups = ComputeUtils.Groups(resources.CellCount, 256);
            resources.BindPressure(sand2DShader, kClearPressure, resources.PressureB, resources.PressureA);
            sand2DShader.Dispatch(kClearPressure, groups, 1, 1);
            resources.BindPressure(sand2DShader, kClearPressure, resources.PressureA, resources.PressureB);
            sand2DShader.Dispatch(kClearPressure, groups, 1, 1);
            sand2DShader.Dispatch(kResetStats, 1, 1, 1);
            censusCountdown = 0;
            stats?.ResetCounts();

            Emitters.Clear();
            frame = 0;
            phase = 0;
        }

        public void SeedScene()
        {
            if (resources == null) return;
            float W = resources.GridSize.x, H = resources.GridSize.y;

            float baseR = W * 0.17f, height = H * 0.42f;
            const int layers = 8;
            for (int i = 0; i < layers; i++)
            {
                float t = i / (float)layers;
                Paint(new Vector2(W * 0.13f, height * t), baseR * (1f - t) + 2f, CellMaterial.Stone, 1f);
            }
            Vector2 crater = new Vector2(W * 0.13f, height * 0.92f);
            Paint(crater, W * 0.045f, CellMaterial.Air, 1f);
            Paint(crater + new Vector2(0f, -2f), W * 0.042f, CellMaterial.Lava, 1f);

            AddEmitter(new Emitter
            {
                Cell = crater + new Vector2(0f, -4f), Radius = 3f,
                Material = CellMaterial.Lava, Density = 0.35f,
            });
            Paint(new Vector2(W * 0.22f, height * 0.45f), W * 0.025f, CellMaterial.Ash, 1f);

            Paint(new Vector2(W * 0.33f, -H * 0.02f), W * 0.12f, CellMaterial.Sand, 1f);
            Paint(new Vector2(W * 0.45f, -H * 0.06f), W * 0.10f, CellMaterial.Sand, 1f);
            Paint(new Vector2(W * 0.56f, -H * 0.10f), W * 0.09f, CellMaterial.Sand, 1f);

            float postX = W * 0.36f, beach = W * 0.12f - H * 0.02f;
            Paint(new Vector2(postX, beach), new Vector2(postX, beach + H * 0.16f), 2f, CellMaterial.Wood, 1f);
            Paint(new Vector2(postX + 4f, beach + 3f), 2.5f, CellMaterial.Ember, 1f);

            Paint(new Vector2(W * 0.62f, H * 0.16f), new Vector2(W * 0.98f, H * 0.16f), H * 0.13f, CellMaterial.Water, 1f);
            Paint(new Vector2(W * 0.82f, H * 0.55f), W * 0.025f, CellMaterial.Ice, 1f);
        }

        private void Update() => AdvanceFrame(Time.unscaledDeltaTime);

        public void AdvanceFrame(float deltaTime)
        {
            if (settings.preset != activePreset)
            {
                Allocate(Resolution(settings.preset));
                ResetGrid();
                SeedScene();
            }

            ApplyEnvironment();

            if (!settings.paused)
            {
                float rate = settings.StepsPerSecond;
                stepAccumulator += Mathf.Clamp(deltaTime, 0f, SandSimulation.MaxCatchUpSeconds) * rate;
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
                            foreach (var e in Emitters) Paint(e.Cell, e.Radius, e.Material, e.Density);
                        }
                        Step();
                    }
                }
            }

            if (--censusCountdown <= 0)
            {
                censusCountdown = 10;
                RequestCensus();
            }
        }

        public void ApplyEnvironment()
        {
            if (sand2DShader == null || settings == null) return;
            sand2DShader.SetInt(ShaderIDs.AmbientTemp, settings.AmbientLevel);
        }

        public void Step()
        {
            var cs = sand2DShader;
            int chunkGroups = ComputeUtils.Groups(resources.TotalChunks, ChunkKernelGroupSize);

            cs.Dispatch(kClearActivity, chunkGroups, 1, 1);
            BuildActiveChunkList();

            Vector2Int off = Phases[phase];
            ComputeUtils.SetInts(cs, ShaderIDs.PhaseOffset, off.x, off.y, 0);
            cs.SetInt(ShaderIDs.Frame, unchecked((int)frame));
            cs.SetVector(ShaderIDs.Wind, new Vector4(settings.windX * 0.25f, 0f, 0f, 0f));

            cs.DispatchIndirect(kSimulate, resources.IndirectArgs, 0);

            for (int pass = 0; pass < Phases.Length; pass++)
            {
                Vector2Int fo = Phases[(phase + 1 + pass) & 3];
                ComputeUtils.SetInts(cs, ShaderIDs.PhaseOffset, fo.x, fo.y, 0);
                cs.SetInt(ShaderIDs.FlowSalt, pass + 1);
                cs.DispatchIndirect(kFlow, resources.IndirectArgs, 0);
            }

            cs.Dispatch(kMark, chunkGroups, 1, 1);

            phase = (phase + 1) & 3;
            frame++;
        }

        public void RelaxPressure()
        {
            int iterations = settings.pressureIterations;
            sand2DShader.SetFloat(ShaderIDs.SlopeThreshold, iterations > 0 ? SlopeThreshold : -1f);
            sand2DShader.SetFloat(ShaderIDs.SlopeNoise, SlopeNoise);
            sand2DShader.SetFloat(ShaderIDs.PressureStrength, iterations > 0 ? settings.pressureStrength : 0f);
            if (iterations <= 0) return;

            var read  = resources.PressureA;
            var write = resources.PressureB;
            for (int i = 0; i < iterations; i++)
            {
                resources.BindPressure(sand2DShader, kPressure, read, write);
                sand2DShader.DispatchIndirect(kPressure, resources.IndirectArgs, 0);
                (read, write) = (write, read);
            }

            if (read != resources.PressureA)
                (resources.PressureA, resources.PressureB) = (resources.PressureB, resources.PressureA);

            resources.BindPressure(sand2DShader, kPressureSync, resources.PressureA, resources.PressureB);
            sand2DShader.DispatchIndirect(kPressureSync, resources.IndirectArgs, 0);
            resources.BindPressure(sand2DShader, kSimulate, resources.PressureA, resources.PressureB);
            resources.BindPressure(sand2DShader, kFlow,     resources.PressureA, resources.PressureB);
        }

        public void BuildActiveChunkList()
        {
            resources.ActiveChunks.SetCounterValue(0);
            sand2DShader.Dispatch(kCompact, ComputeUtils.Groups(resources.TotalChunks, ChunkKernelGroupSize), 1, 1);
            ComputeBuffer.CopyCount(resources.ActiveChunks, resources.IndirectArgs, 0);
        }

        public void Paint(Vector2 cell, float radius, CellMaterial material, float density)
            => Paint(cell, cell, radius, material, density);

        public void Paint(Vector2 from, Vector2 to, float radius, CellMaterial material, float density)
        {
            if (resources == null) return;
            Vector2Int g = resources.GridSize;
            int r = Mathf.CeilToInt(radius) + 1;

            Vector2Int min = Vector2Int.Max(Vector2Int.zero, Vector2Int.FloorToInt(Vector2.Min(from, to)) - new Vector2Int(r, r));
            Vector2Int max = Vector2Int.Min(g - Vector2Int.one, Vector2Int.CeilToInt(Vector2.Max(from, to)) + new Vector2Int(r, r));
            Vector2Int size = max - min + Vector2Int.one;
            if (size.x <= 0 || size.y <= 0) return;

            var cs = sand2DShader;
            ComputeUtils.SetInts(cs, ShaderIDs.BrushOrigin, min.x, min.y, 0);
            cs.SetVector(ShaderIDs.BrushFrom, from);
            cs.SetVector(ShaderIDs.BrushTo, to);
            cs.SetFloat(ShaderIDs.BrushRadius, Mathf.Max(0.5f, radius));
            cs.SetInt(ShaderIDs.BrushMaterial, (int)material);
            cs.SetFloat(ShaderIDs.BrushDensity, Mathf.Clamp01(density));
            cs.SetInt(ShaderIDs.Frame, unchecked((int)++paintSerial));

            cs.Dispatch(kPaint, ComputeUtils.Groups(size.x, CellGroup), ComputeUtils.Groups(size.y, CellGroup), 1);
        }

        private void RequestCensus()
        {
            var g = resources.GridSize;
            sand2DShader.Dispatch(kResetStats, 1, 1, 1);
            sand2DShader.Dispatch(kCensus, ComputeUtils.Groups(g.x, CellGroup), ComputeUtils.Groups(g.y, CellGroup), 1);
            stats.Request(resources.Stats, resources.IndirectArgs, resources.TotalChunks);
        }
    }
}
