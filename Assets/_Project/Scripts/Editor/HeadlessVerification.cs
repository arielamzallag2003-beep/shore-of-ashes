using System.Collections.Generic;
using System.IO;
using System.Text;
using ShoreOfAshes.Core;
using ShoreOfAshes.Render;
using ShoreOfAshes.Sim;
using ShoreOfAshes.Utils;
using ShoreOfAshes.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ShoreOfAshes.EditorTools
{
    public static class HeadlessVerification
    {
        private static readonly StringBuilder Report = new StringBuilder();
        private static int failures;

        private const string SimPath   = "Assets/_Project/Shaders/Simulation/SandSim.compute";
        private const string VoxelPath = "Assets/_Project/Shaders/Render/VoxelRender.compute";
        private const string BloomPath = "Assets/_Project/Shaders/Render/Bloom.compute";
        private const string Sand2DPath   = "Assets/_Project/Shaders/Simulation/Sand2D.compute";
        private const string Render2DPath = "Assets/_Project/Shaders/Render/Render2D.compute";

        [MenuItem("Shore of Ashes/Run Verification", priority = 20)]
        public static void RunAll()
        {
            Report.Clear();
            failures = 0;

            Line("=== The Shore of Ashes - headless verification (3D) ===");
            Line($"Graphics device : {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");
            Line($"Compute support : {SystemInfo.supportsComputeShaders}");
            Line("");

            VerifyKernels();
            VerifySimulation();
            VerifyBrushStroke();
            VerifyBookkeeping();
            VerifyOccupancy();
            VerifyPhysics();
            VerifySolids();
            VerifyChemistry();
            PreviewSeededScene();
            Verify2D();
            VerifyEveryMaterial();
            VerifyEveryReaction();
            VerifyClearing();
            VerifyHud();
            VerifyStillPool();
            Benchmark();

            Line("");
            Line(failures == 0 ? "RESULT: all checks passed" : $"RESULT: {failures} check(s) FAILED");

            string log = Report.ToString();
            Debug.Log(log);
            File.WriteAllText("verification_report.txt", log);
        }

        public static void RunBenchmarkOnly()
        {
            Report.Clear();
            failures = 0;
            Benchmark();
            BusyFrameBenchmark();
            BusyFrameBenchmark2D();
            string log = Report.ToString();
            Debug.Log(log);
            File.WriteAllText("benchmark_report.txt", log);
        }

        private static void VerifyKernels()
        {
            Line("--- kernel compilation ---");
            CheckKernels(SimPath,
                "KClear", "KPaint", "KSimulate", "KOccupancy", "KPressureJacobi", "KPressureSync", "KClearPressure",
                "KClearChunkActivity", "KMarkChunks", "KCompactChunks", "KCensus", "KResetStats",
                "KPickRay", "KResetSolidForces", "KWakeSolids");
            CheckKernels(VoxelPath, "KRaymarch");
            CheckKernels(BloomPath, "KBrightPass", "KDownsample", "KUpsample", "KComposite");
        }

        private static void CheckKernels(string path, params string[] kernels)
        {
            var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
            if (cs == null) { Fail($"could not load {path}"); return; }

            foreach (string k in kernels)
            {
                if (cs.HasKernel(k)) Pass($"{Path.GetFileName(path)} :: {k}");
                else                 Fail($"{Path.GetFileName(path)} :: {k} MISSING");
            }
        }

        private static SandSimulation MakeSim(GameObject go, GridPreset preset,
                                              out SimulationSettings settings)
        {
            var sim = go.AddComponent<SandSimulation>();
            settings = ScriptableObject.CreateInstance<SimulationSettings>();
            settings.preset           = preset;
            settings.subStepsPerFrame = 4;

            var so = new SerializedObject(sim);
            so.FindProperty("sandSimShader").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<ComputeShader>(SimPath);
            so.FindProperty("settingsAsset").objectReferenceValue = settings;
            so.ApplyModifiedPropertiesWithoutUndo();

            sim.Initialize();
            return sim;
        }

        private static void VerifySimulation()
        {
            Line("");
            Line("--- simulation ---");

            var simGo = new GameObject("VerificationSim");
            var camGo = new GameObject("VerificationRenderer");
            RenderTexture frame = null;
            Texture2D readback = null;

            try
            {
                var sim = MakeSim(simGo, GridPreset.Small, out var settings);
                var res = sim.Resources;
                if (res == null) { Fail("simulation did not allocate its resources"); return; }

                Pass($"allocated {res.GridSize.x}^3 = {res.CellCount:N0} cells, " +
                     $"{res.TotalChunks} chunks, {res.ByteSize / (1024 * 1024)} MB");

                Vector3 mid = (Vector3)res.GridSize * 0.5f;
                float   s   = res.GridSize.x;

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.35f, s * 0.70f, s * 0.50f), 13f, CellMaterial.Sand, 1f);
                sim.Paint(new Vector3(s * 0.68f, s * 0.75f, s * 0.50f), 11f, CellMaterial.Water, 1f);

                uint[] before = Census(sim);
                uint ash0 = before[(int)CellMaterial.Sand];
                uint wat0 = before[(int)CellMaterial.Water];
                Line($"painted: sand {ash0:N0}, water {wat0:N0}");
                if (ash0 == 0 || wat0 == 0) Fail("brush produced no cells");
                else                        Pass("3D brush wrote cells");

                for (int i = 0; i < 300; i++) sim.Step();

                uint[] after = Census(sim);
                uint ash1 = after[(int)CellMaterial.Sand];
                uint wat1 = after[(int)CellMaterial.Water];
                Line($"after 300 steps: sand {ash1:N0}, water {wat1:N0} ({CountWet(sim):N0} grains wet)");

                if (ash1 == ash0) Pass("sand conserved exactly");
                else              Fail($"sand drifted by {(long)ash1 - ash0}");

                float meanY = MeanHeight(sim);
                Line($"mean height of matter: {meanY:F1} of {res.GridSize.y}");
                if (meanY < res.GridSize.y * 0.45f) Pass("matter fell towards the floor");
                else                                Fail("matter did not settle downward");

                sim.ResetGrid();
                sim.Paint(new Vector3(mid.x, s * 0.7f, mid.z), 16f, CellMaterial.Sand, 1f);
                int stepped = 0, awake = 0;
                foreach (int target in new[] { 500, 2000, 6000, 15000 })
                {
                    while (stepped < target) { sim.Step(); stepped++; }
                    awake = ActiveChunks(sim);
                    Line($"    sand only, {stepped,6} steps: {awake} of {res.TotalChunks} chunks awake");
                    if (awake == 0) break;
                }
                if (awake == 0) Pass("a settled dune costs zero dispatched groups");
                else
                {
                    Fail($"{awake} chunks still awake with only settled sand");
                    Line(DiagnoseMotion(sim));
                }

                sim.ResetGrid();
                sim.Paint(new Vector3(mid.x, s * 0.7f, mid.z), 14f, CellMaterial.Water, 1f);
                foreach (int target in new[] { 500, 2000, 6000 })
                {
                    int done = 0;
                    while (done < target) { sim.Step(); done++; }
                    Line($"    water after {target,5} steps: {WaterShape(sim)}");
                }

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.35f, s * 0.55f, s * 0.45f), 15f, CellMaterial.Sand, 1f);
                sim.Paint(new Vector3(s * 0.65f, s * 0.60f, s * 0.60f), 12f, CellMaterial.Water, 1f);
                for (int i = 0; i < 900; i++) sim.Step();
                sim.Paint(new Vector3(s * 0.50f, s * 0.30f, s * 0.50f), 6f, CellMaterial.Lava, 1f);
                sim.Paint(new Vector3(s * 0.25f, s * 0.28f, s * 0.35f), 4f, CellMaterial.Ember, 1f);
                for (int i = 0; i < 30; i++) sim.Step();

                frame = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
                frame.Create();

                var renderer   = camGo.AddComponent<SimRenderer>();
                var rendererSo = new SerializedObject(renderer);
                rendererSo.FindProperty("voxelRenderShader").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<ComputeShader>(VoxelPath);
                rendererSo.FindProperty("bloomShader").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<ComputeShader>(BloomPath);
                rendererSo.FindProperty("simulation").objectReferenceValue = sim;
                rendererSo.ApplyModifiedPropertiesWithoutUndo();
                renderer.Initialize();

                var cam = camGo.GetComponent<Camera>();
                cam.fieldOfView   = 55f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane  = 4000f;
                Vector3 eye = mid + new Vector3(1.05f, 0.75f, 1.05f) * s;
                camGo.transform.position = eye;
                camGo.transform.rotation = Quaternion.LookRotation(mid - eye, Vector3.up);

                if (renderer.RenderFrame(frame)) Pass("ray march ran");
                else                             Fail("render path bailed out");

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = frame;
                readback = new Texture2D(frame.width, frame.height, TextureFormat.RGB24, false);
                readback.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
                readback.Apply();
                RenderTexture.active = prev;

                File.WriteAllBytes("verification_frame.png", readback.EncodeToPNG());
                float lit = NonBlack(readback);
                Line($"rendered frame: {lit * 100f:F1}% of pixels above the background");
                if (lit > 0.02f) Pass("rendered frame shows the volume");
                else             Fail("rendered frame looks empty");
            }
            finally
            {
                if (readback != null) Object.DestroyImmediate(readback);
                ReleaseRT(ref frame);
                Teardown(camGo);
                Teardown(simGo);
            }
        }

        private static void PreviewSeededScene()
        {
            Line("");
            Line("--- first-frame preview ---");

            var simGo = new GameObject("PreviewSim");
            var camGo = new GameObject("PreviewCam");
            RenderTexture frame = null;
            Texture2D readback = null;

            try
            {
                var sim = MakeSim(simGo, GridPreset.Medium, out _);
                for (int i = 0; i < 900; i++) sim.Step();

                frame = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
                frame.Create();

                var renderer   = camGo.AddComponent<SimRenderer>();
                var rendererSo = new SerializedObject(renderer);
                rendererSo.FindProperty("voxelRenderShader").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<ComputeShader>(VoxelPath);
                rendererSo.FindProperty("bloomShader").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<ComputeShader>(BloomPath);
                rendererSo.FindProperty("simulation").objectReferenceValue = sim;
                rendererSo.ApplyModifiedPropertiesWithoutUndo();
                renderer.Initialize();

                Vector3 g      = (Vector3)sim.Resources.GridSize;
                Vector3 pivot  = new Vector3(g.x * 0.5f, g.y * 0.22f, g.z * 0.5f);
                float   radius = g.magnitude * 0.52f;
                Quaternion rot = Quaternion.Euler(22f, 35f, 0f);

                var cam = camGo.GetComponent<Camera>();
                cam.fieldOfView   = 55f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane  = radius + g.magnitude * 2f;
                camGo.transform.position = pivot + rot * new Vector3(0f, 0f, -radius);
                camGo.transform.rotation = rot;

                renderer.RenderFrame(frame);

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = frame;
                readback = new Texture2D(frame.width, frame.height, TextureFormat.RGB24, false);
                readback.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
                readback.Apply();
                RenderTexture.active = prev;

                File.WriteAllBytes("verification_seed.png", readback.EncodeToPNG());

                uint[] c = Census(sim);
                Line($"seeded: ash {c[(int)CellMaterial.Ash]:N0}, water {c[(int)CellMaterial.Water]:N0}, " +
                     $"sand {c[(int)CellMaterial.Sand]:N0}, lava {c[(int)CellMaterial.Lava]:N0}, " +
                     $"steam {c[(int)CellMaterial.Steam]:N0}");
                Pass("first frame written to verification_seed.png");
            }
            finally
            {
                if (readback != null) Object.DestroyImmediate(readback);
                ReleaseRT(ref frame);
                Teardown(camGo);
                Teardown(simGo);
            }
        }

        private static void VerifyChemistry()
        {
            Line("");
            Line("--- chemistry ---");

            var go = new GameObject("ChemTest");
            try
            {
                var sim = MakeSim(go, GridPreset.Small, out _);
                float s = sim.Resources.GridSize.x;

                CheckSurvives(sim, CellMaterial.Lava,  60);
                CheckSurvives(sim, CellMaterial.Ice,   60);
                CheckSurvives(sim, CellMaterial.Water, 60);
                CheckSurvives(sim, CellMaterial.Steam, 30);
                CheckSurvives(sim, CellMaterial.MoltenIron, 60);
                CheckSurvives(sim, CellMaterial.Snow,  60);

                CheckAmbient(sim, -30f, CellMaterial.Ice,   1800);
                CheckAmbient(sim, 160f, CellMaterial.Steam, 2600);
                CheckAmbient(sim,  20f, CellMaterial.Water, 600);

                CheckReaction(sim, "lava + water",  CellMaterial.Lava, CellMaterial.Water,
                              CellMaterial.Stone, 400);
                CheckReaction(sim, "salt + ice",    CellMaterial.Salt, CellMaterial.Ice,
                              CellMaterial.Brine, 400);
                CheckReaction(sim, "acid + steel",  CellMaterial.Acid, CellMaterial.Steel,
                              CellMaterial.Hydrogen, 400);
                CheckReaction(sim, "fire + water",  CellMaterial.Fire, CellMaterial.Water,
                              CellMaterial.Steam, 200);
                CheckReaction(sim, "salt + water",  CellMaterial.Salt, CellMaterial.Water,
                              CellMaterial.Brine, 300);
                CheckReaction(sim, "lava + sand",   CellMaterial.Lava, CellMaterial.Sand,
                              CellMaterial.Stone, 300);
                CheckReaction(sim, "iron + sand",   CellMaterial.MoltenIron, CellMaterial.Sand,
                              CellMaterial.Glass, 300);

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.5f, s * 0.5f), 8f, CellMaterial.Ice, 1f);
                for (int i = 0; i < 900; i++) sim.Step();
                uint[] c = Census(sim);
                Line($"ice left in a 20 C room for 900 steps: ice {c[(int)CellMaterial.Ice]:N0}, " +
                     $"water {c[(int)CellMaterial.Water]:N0}");
                if (c[(int)CellMaterial.Water] > 0) Pass("ice melts at ambient temperature");
                else                                Fail("ice did not melt");
            }
            finally { Teardown(go); }
        }

        private static void CheckSurvives(SandSimulation sim, CellMaterial material, int steps)
        {
            float s = sim.Resources.GridSize.x;
            sim.ResetGrid();
            sim.Paint(new Vector3(s * 0.5f, s * 0.55f, s * 0.5f), 10f, material, 1f);

            uint[] before = Census(sim);
            uint painted = before[(int)material];

            for (int i = 0; i < steps; i++) sim.Step();

            uint[] after = Census(sim);
            uint left = after[(int)material];
            float kept = painted > 0 ? (float)left / painted : 0f;

            Line($"    {MaterialTable.DisplayName(material),-12} {painted,6:N0} painted -> " +
                 $"{left,6:N0} after {steps} steps  ({kept * 100f:F0}% still itself)");

            if (kept > 0.6f) Pass($"{MaterialTable.DisplayName(material)} keeps its state");
            else             Fail($"{MaterialTable.DisplayName(material)} changed state immediately");
        }

        private static void CheckAmbient(SandSimulation sim, float celsius,
                                         CellMaterial expect, int steps)
        {
            float s = sim.Resources.GridSize.x;

            sim.Settings.ambientCelsius = celsius;
            sim.ApplyEnvironment();

            sim.ResetGrid();
            sim.Paint(new Vector3(s * 0.5f, s * 0.5f, s * 0.5f), 10f, CellMaterial.Water, 1f);
            for (int i = 0; i < steps; i++) sim.Step();

            uint[] c = Census(sim);
            uint got = c[(int)expect];
            Line($"    water in a {celsius,4:0} C room -> {MaterialTable.DisplayName(expect)}: {got:N0} cells");

            if (got > 0) Pass($"ambient {celsius:0} C turns water into {MaterialTable.DisplayName(expect)}");
            else         Fail($"ambient {celsius:0} C did not produce {MaterialTable.DisplayName(expect)}");

            sim.Settings.ambientCelsius = 20f;
            sim.ApplyEnvironment();
        }

        private static void CheckReaction(SandSimulation sim, string label,
                                          CellMaterial a, CellMaterial b,
                                          CellMaterial expect, int steps)
        {
            float s = sim.Resources.GridSize.x;
            sim.ResetGrid();

            sim.Paint(new Vector3(s * 0.46f, s * 0.5f, s * 0.5f), 9f, a, 1f);
            sim.Paint(new Vector3(s * 0.56f, s * 0.5f, s * 0.5f), 9f, b, 1f);

            for (int i = 0; i < steps; i++) sim.Step();

            uint[] c = Census(sim);
            uint produced = c[(int)expect];
            Line($"    {label,-14} -> {MaterialTable.DisplayName(expect)}: {produced:N0} cells");

            if (produced > 0) Pass($"{label} produces {MaterialTable.DisplayName(expect)}");
            else              Fail($"{label} produced no {MaterialTable.DisplayName(expect)}");
        }

        private static void VerifyBrushStroke()
        {
            Line("");
            Line("--- held brush (pillar regression) ---");

            var go = new GameObject("BrushTest");
            try
            {
                var sim = MakeSim(go, GridPreset.Small, out var settings);
                var res = sim.Resources;
                float s = res.GridSize.x;

                var origin = new Vector3(s * 0.5f, s * 0.55f, -s * 0.45f);
                var aim    = new Vector3(s * 0.5f, settings.floorThickness, s * 0.5f);
                var ray    = new Ray(origin, (aim - origin).normalized);
                const float radius = 4f;
                const int frames = 90;

                float oldWalk = HeldStroke(sim, ray, radius, frames, useStroke: false);
                float newWalk = HeldStroke(sim, ray, radius, frames, useStroke: true);

                Line($"stamp moved towards the camera over {frames} frames: " +
                     $"raw pick {oldWalk:F1} cells, latched stroke {newWalk:F1} cells");

                if (oldWalk > radius * 3f)
                    Pass($"bug reproduced with the raw pick ({oldWalk:F0} cells)");
                else
                    Line("  (note) raw pick did not climb in this setup");

                if (newWalk <= 1.5f) Pass("a held stroke stays at its depth");
                else                 Fail($"a held stroke still climbs towards the camera ({newWalk:F1} cells)");
            }
            finally { Teardown(go); }
        }

        private static float HeldStroke(SandSimulation sim, Ray ray, float radius, int frames, bool useStroke)
        {
            sim.ResetGrid();
            var stroke = new BrushStroke();
            var pick   = new int[8];
            float firstDepth = float.NaN, lastDepth = float.NaN;
            Vector3 half = Vector3.one * 0.5f;

            for (int f = 0; f < frames; f++)
            {
                sim.RequestPick(ray.origin, ray.direction, radius);
                sim.Resources.PickResult.GetData(pick);

                bool    hit       = pick[3] != 0;
                bool    onSurface = pick[3] == 1;
                Vector3 free      = new Vector3(pick[0], pick[1], pick[2]) + half;

                Vector3 target;
                if (useStroke)
                {
                    if (!stroke.Next(ray, hit, free, onSurface, false, false, radius, out target)) continue;
                }
                else
                {
                    if (!hit) continue;
                    target = free;
                }

                float depth = Vector3.Dot(target - ray.origin, ray.direction);
                if (float.IsNaN(firstDepth)) firstDepth = depth;
                lastDepth = depth;

                sim.Paint(target, radius, CellMaterial.Stone, 1f);
                sim.Step();
            }

            return float.IsNaN(firstDepth) ? 0f : firstDepth - lastDepth;
        }

        private static void VerifyBookkeeping()
        {
            Line("");
            Line("--- bookkeeping ---");

            var go = new GameObject("BookkeepingTest");
            var bodies = new List<GameObject>();
            try
            {
                var sim = MakeSim(go, GridPreset.Small, out var settings);
                var res = sim.Resources;
                float s = res.GridSize.x;

                sim.ResetGrid();
                uint[] empty = Census(sim);
                uint matter = 0;
                for (int i = 1; i < empty.Length; i++) matter += empty[i];
                if (matter == 0) Pass("census of an empty world is zero (floor excluded)");
                else             Fail($"census of an empty world counts {matter} cells");

                sim.Paint(new Vector3(s * 0.5f, s * 0.2f, s * 0.5f), 12f, CellMaterial.Water, 1f);
                settings.pressureIterations = 5;
                for (int f = 0; f < 30; f++)
                {
                    sim.BuildActiveChunkList();
                    sim.RelaxPressure();
                    for (int k = 0; k < 4; k++) sim.Step();
                }
                var pa = new float[res.CellCount];
                var pb = new float[res.CellCount];
                sim.BuildActiveChunkList();
                sim.RelaxPressure();
                res.PressureA.GetData(pa);
                res.PressureB.GetData(pb);

                int mismatched = 0, nonFinite = 0;
                float peak = 0f;
                for (int i = 0; i < pa.Length; i++)
                {
                    if (float.IsNaN(pa[i]) || float.IsInfinity(pa[i])) nonFinite++;
                    if (pa[i] != pb[i]) mismatched++;
                    peak = Mathf.Max(peak, pa[i]);
                }
                Line($"pressure after the solve: peak {peak:F2}, {mismatched} cells differ between buffers, {nonFinite} non-finite");
                if (nonFinite == 0) Pass("pressure field is finite everywhere");
                else                Fail($"{nonFinite} pressure cells are NaN or infinite");
                if (mismatched == 0) Pass("both pressure buffers agree after a solve");
                else                 Fail($"pressure buffers disagree on {mismatched} cells");
                if (peak > 0f) Pass("water builds hydrostatic pressure");
                else           Fail("no pressure built up under the water");

                var a = MakeBody(bodies, "SlotA");
                var b = MakeBody(bodies, "SlotB");
                var c = MakeBody(bodies, "SlotC");
                SolidField.Register(a); SolidField.Register(b); SolidField.Register(c);
                int slotA = SolidField.SlotOf(a), slotC = SolidField.SlotOf(c), slotB = SolidField.SlotOf(b);

                SolidField.Unregister(b);
                var d = MakeBody(bodies, "SlotD");
                SolidField.Register(d);

                bool kept   = SolidField.SlotOf(a) == slotA && SolidField.SlotOf(c) == slotC;
                bool cooled = SolidField.SlotOf(d) != slotB;
                Line($"slots: A {slotA}, B {slotB} (freed), C {slotC}; new body D -> {SolidField.SlotOf(d)}");
                if (kept)   Pass("bodies keep their slot when another is removed");
                else        Fail("removing a body moved the others to new slots");
                if (cooled) Pass("a freed slot is not handed straight to a new body");
                else        Fail("a freed slot was reused while its forces were still in flight");

                foreach (var body in new[] { a, c, d }) SolidField.Unregister(body);
            }
            finally
            {
                foreach (var body in bodies) Object.DestroyImmediate(body);
                Teardown(go);
            }
        }

        private static void VerifyOccupancy()
        {
            Line("");
            Line("--- chunk occupancy ---");

            var go = new GameObject("OccupancyTest");
            try
            {
                var sim = MakeSim(go, GridPreset.Small, out _);
                var res = sim.Resources;
                int cs  = SimulationSettings.ChunkSize;

                var chunk = new Vector3Int(2, 2, 2);
                Vector3Int o = chunk * cs;
                var cells = new[]
                {
                    o + new Vector3Int(0, 4, 4),
                    o + new Vector3Int(4, 0, 4),
                    o + new Vector3Int(4, 4, 0),
                };

                int missed = 0;
                foreach (var cell in cells)
                {
                    sim.ResetGrid();
                    sim.Paint((Vector3)cell + Vector3.one * 0.5f, 0.5f, CellMaterial.Stone, 1f);

                    for (int i = 0; i < 24; i++) sim.Step();
                    if (ActiveChunks(sim) != 0) Line("  (note) volume did not fall asleep");

                    var occ = new uint[res.TotalChunks];
                    res.ChunkOccupancy.GetData(occ);
                    var counts = res.ChunkCounts;
                    uint flag = occ[chunk.x + counts.x * (chunk.y + counts.y * chunk.z)];
                    if (flag == 0) missed++;
                    Line($"    cell {cell} -> chunk {chunk} occupancy {flag}");
                }

                if (missed == 0) Pass("every chunk holding matter is flagged occupied");
                else             Fail($"{missed} of 3 face cells left their chunk flagged EMPTY (invisible to the renderer)");

                sim.ResetGrid();
                float s = res.GridSize.x;
                sim.Paint(new Vector3(s * 0.5f, 6f, s * 0.5f), 6f, CellMaterial.Acid, 1f);
                for (int i = 0; i < 400; i++) sim.Step();

                var all = ReadCells(sim);
                int floorCells = 0, floorStone = 0;
                var g = res.GridSize;
                for (int z = 0; z < g.z; z++)
                for (int y = 0; y < sim.Settings.floorThickness; y++)
                for (int x = 0; x < g.x; x++)
                {
                    floorCells++;
                    if ((all[x + g.x * (y + g.y * z)] & 0xFFu) == (uint)CellMaterial.Stone) floorStone++;
                }
                Line($"floor after 400 steps under acid: {floorStone:N0} of {floorCells:N0} cells still stone");
                if (floorStone == floorCells) Pass("the floor is inert");
                else                          Fail($"{floorCells - floorStone} floor cells were eaten");
            }
            finally { Teardown(go); }
        }

        private static void VerifyPhysics()
        {
            Line("");
            Line("--- physics ---");

            var go = new GameObject("PhysicsTest");
            try
            {
                var sim = MakeSim(go, GridPreset.Small, out var settings);
                float s = sim.Resources.GridSize.x;
                var mid = new Vector3(s * 0.5f, s * 0.3f, s * 0.5f);

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.6f, s * 0.5f), 11f, CellMaterial.Water, 1f);
                uint w0 = Census(sim)[(int)CellMaterial.Water];
                for (int i = 0; i < 300; i++) sim.Step();
                uint w1 = Census(sim)[(int)CellMaterial.Water];
                if (w1 == w0) Pass($"water on its own conserved exactly ({w0:N0} cells)");
                else          Fail($"water drifted by {(long)w1 - w0}");

                const int settle = 24;
                sim.ResetGrid();
                sim.Paint(mid, 4f, CellMaterial.Sand, 1f);
                float airDrop = MeanY(sim, CellMaterial.Sand, out _);
                for (int i = 0; i < settle; i++) sim.Step();
                airDrop -= MeanY(sim, CellMaterial.Sand, out _);

                sim.ResetGrid();
                sim.Paint(mid, 4f, CellMaterial.Sand, 1f);
                sim.Paint(new Vector3(s * 0.5f, s * 0.25f, s * 0.5f), s * 0.3f, CellMaterial.Water, 1f);
                float waterDrop = MeanY(sim, CellMaterial.Sand, out _);
                for (int i = 0; i < settle; i++) sim.Step();
                waterDrop -= MeanY(sim, CellMaterial.Sand, out _);

                float ratio = airDrop / Mathf.Max(waterDrop, 0.05f);
                Line($"sand over {settle} steps: falls {airDrop:F1} cells in air, sinks {waterDrop:F1} in water (x{ratio:F1} slower)");
                if (ratio >= 3f) Pass("sand settles several times slower through water than through air");
                else             Fail("sand still sinks through water about as fast as through air");

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.08f, s * 0.5f), s * 0.22f, CellMaterial.Sand, 1f);
                for (int i = 0; i < 400; i++) sim.Step();
                float bed = SurfaceHeight(sim, new Vector2(s * 0.5f, s * 0.5f), 6f);
                sim.Paint(new Vector3(s * 0.5f, bed + 9f, s * 0.5f), 7f, CellMaterial.Water, 1f);
                uint poured = Census(sim)[(int)CellMaterial.Water];
                for (int i = 0; i < 600; i++) sim.Step();
                uint left = Census(sim)[(int)CellMaterial.Water];
                int  wet  = CountWet(sim);
                Line($"water poured on dry sand: {poured:N0} cells -> {left:N0} still liquid, {wet:N0} grains wet");
                if (wet > 0 && left < poured) Pass("water soaks into dry sand and darkens it");
                else                          Fail("water did not soak into the sand");

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.2f, s * 0.5f), 6f, CellMaterial.Steam, 1f);
                float y0 = MeanY(sim, CellMaterial.Steam, out int st0);
                for (int i = 0; i < 80; i++) sim.Step();
                float y1 = MeanY(sim, CellMaterial.Steam, out int st1);
                uint rain = Census(sim)[(int)CellMaterial.Water];
                Line($"steam over 80 steps: mean height {y0:F1} -> {y1:F1}, {st0:N0} -> {st1:N0} cells, {rain} cells of water formed");
                if (y1 - y0 > 6f) Pass("steam rises");
                else              Fail("steam does not rise");
                if (rain == 0)    Pass("steam in open air fades rather than raining back down");
                else              Fail("steam condensed into water in open air");

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.3f, s * 0.5f), 6f, CellMaterial.CarbonDioxide, 1f);
                int cols0 = Footprint(sim, CellMaterial.CarbonDioxide);
                for (int i = 0; i < 300; i++) sim.Step();
                float cy  = MeanY(sim, CellMaterial.CarbonDioxide, out _);
                int cols1 = Footprint(sim, CellMaterial.CarbonDioxide);
                Line($"CO2 over 300 steps: mean height {cy:F1}, footprint {cols0} -> {cols1} columns");
                if (cy < s * 0.2f && cols1 > cols0 * 2) Pass("CO2 sinks and spreads along the ground");
                else                                    Fail("CO2 does not pool and spread on the floor");

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.12f, s * 0.5f), s * 0.22f, CellMaterial.Water, 1f);
                for (int i = 0; i < 300; i++) sim.Step();
                float surface = SurfaceHeight(sim, new Vector2(s * 0.5f, s * 0.5f), 4f);
                sim.Paint(new Vector3(s * 0.5f, surface + 6f, s * 0.5f), 3f, CellMaterial.Ash, 1f);
                for (int i = 0; i < 60; i++) sim.Step();
                float ashEarly = MeanY(sim, CellMaterial.Ash, out _);
                for (int i = 0; i < 2000; i++) sim.Step();
                float ashLate = MeanY(sim, CellMaterial.Ash, out _);
                Line($"ash on water (surface y {surface:F0}): mean height {ashEarly:F1} after 60 steps, {ashLate:F1} after 2060");
                if (ashEarly >= surface - 4f && ashLate < ashEarly - 2f) Pass("dry ash floats, then sinks once waterlogged");
                else                                                    Fail("ash does not float-then-sink");

                settings.ambientCelsius = -2f;
                sim.ApplyEnvironment();
                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, settings.floorThickness + 3.5f, s * 0.5f), 3f, CellMaterial.Ice, 1f);
                sim.Paint(new Vector3(s * 0.5f, s * 0.15f, s * 0.5f), s * 0.2f, CellMaterial.Water, 1f);
                float iceStart = MeanY(sim, CellMaterial.Ice, out int iceCells);
                for (int i = 0; i < 400; i++) sim.Step();
                float iceEnd = MeanY(sim, CellMaterial.Ice, out _);
                Line($"ice under water: mean height {iceStart:F1} -> {iceEnd:F1} ({iceCells} cells)");
                if (iceEnd > iceStart + 2f) Pass("ice floats up through water");
                else                        Fail("ice stayed at the bottom of the water");
                settings.ambientCelsius = 20f;
                sim.ApplyEnvironment();
            }
            finally { Teardown(go); }
        }

        private static float MeanY(SandSimulation sim, CellMaterial m, out int count)
        {
            var g = sim.Resources.GridSize;
            var cells = ReadCells(sim);
            long sum = 0;
            count = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if ((cells[i] & 0xFFu) != (uint)m) continue;
                sum += (i / g.x) % g.y;
                count++;
            }
            return count > 0 ? (float)sum / count : 0f;
        }

        private static int Footprint(SandSimulation sim, CellMaterial m)
        {
            var g = sim.Resources.GridSize;
            var cells = ReadCells(sim);
            var cols = new HashSet<int>();
            for (int i = 0; i < cells.Length; i++)
                if ((cells[i] & 0xFFu) == (uint)m) cols.Add(i % g.x + g.x * (i / (g.x * g.y)));
            return cols.Count;
        }

        private static int CountWet(SandSimulation sim)
        {
            var cells = ReadCells(sim);
            int n = 0;
            foreach (uint c in cells) if (((c >> 24) & 1u) != 0u) n++;
            return n;
        }

        private static SandSimulation2D MakeSim2D(GameObject go, GridPreset preset, out SimulationSettings settings)
        {
            var sim = go.AddComponent<SandSimulation2D>();
            settings = ScriptableObject.CreateInstance<SimulationSettings>();
            settings.preset           = preset;
            settings.subStepsPerFrame = 4;

            var so = new SerializedObject(sim);
            so.FindProperty("sand2DShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(Sand2DPath);
            so.FindProperty("settingsAsset").objectReferenceValue = settings;
            so.ApplyModifiedPropertiesWithoutUndo();

            sim.Initialize();
            return sim;
        }

        private static SimRenderer2D MakeRenderer2D(GameObject camGo, SandSimulation2D sim)
        {
            var r  = camGo.AddComponent<SimRenderer2D>();
            var so = new SerializedObject(r);
            so.FindProperty("render2DShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(Render2DPath);
            so.FindProperty("bloomShader").objectReferenceValue    = AssetDatabase.LoadAssetAtPath<ComputeShader>(BloomPath);
            so.FindProperty("simulation").objectReferenceValue     = sim;
            so.ApplyModifiedPropertiesWithoutUndo();
            r.Initialize();
            return r;
        }

        private static uint[] Census2D(SandSimulation2D sim)
        {
            var cs = sim.Shader;
            var g  = sim.Resources.GridSize;
            cs.Dispatch(cs.FindKernel("KResetStats2D"), 1, 1, 1);
            cs.Dispatch(cs.FindKernel("KCensus2D"), (g.x + 7) / 8, (g.y + 7) / 8, 1);
            var counts = new uint[MaterialTable.Count];
            sim.Resources.Stats.GetData(counts);
            return counts;
        }

        private static uint[] ReadCells2D(SandSimulation2D sim)
        {
            var cells = new uint[sim.Resources.CellCount];
            sim.Resources.Cells.GetData(cells);
            return cells;
        }

        private static float MeanY2D(SandSimulation2D sim, CellMaterial m, out int count)
        {
            int w = sim.Resources.GridSize.x;
            var cells = ReadCells2D(sim);
            long sum = 0; count = 0;
            for (int i = 0; i < cells.Length; i++)
                if ((cells[i] & 0xFFu) == (uint)m) { sum += i / w; count++; }
            return count > 0 ? (float)sum / count : 0f;
        }

        private static int Columns2D(SandSimulation2D sim, CellMaterial m)
        {
            int w = sim.Resources.GridSize.x;
            var cells = ReadCells2D(sim);
            var cols = new HashSet<int>();
            for (int i = 0; i < cells.Length; i++)
                if ((cells[i] & 0xFFu) == (uint)m) cols.Add(i % w);
            return cols.Count;
        }

        private static int Wet2D(SandSimulation2D sim)
        {
            int n = 0;
            foreach (uint c in ReadCells2D(sim)) if (((c >> 24) & 1u) != 0u) n++;
            return n;
        }

        private static int Awake2D(SandSimulation2D sim)
        {
            sim.BuildActiveChunkList();
            var args = new uint[3];
            sim.Resources.IndirectArgs.GetData(args);
            return (int)args[0];
        }

        private static int Top2D(uint[] cells, int w, int h, int x, CellMaterial only)
        {
            for (int y = h - 1; y >= 0; y--)
                if ((cells[x + w * y] & 0xFFu) == (uint)only) return y;
            return -1;
        }

        private static void Step2D(SandSimulation2D sim, int n)
        {
            for (int i = 0; i < n; i++) sim.Step();
        }

        private static void Verify2D()
        {
            Line("");
            Line("--- 2D world ---");
            CheckKernels(Sand2DPath, "KClear2D", "KPaint2D", "KSimulate2D", "KFlow2D", "KPressure2D", "KPressureSync2D", "KClearPressure2D",
                         "KClearActivity2D", "KMark2D", "KCompact2D", "KCensus2D", "KResetStats2D");
            CheckKernels(Render2DPath, "KRender2D");

            var go    = new GameObject("Sim2DTest");
            var camGo = new GameObject("Sim2DCam");
            RenderTexture frame = null;
            Texture2D readback = null;
            try
            {
                var sim = MakeSim2D(go, GridPreset.Small, out var settings);
                if (sim.Resources == null) { Fail("2D simulation did not allocate"); return; }
                var g = sim.Resources.GridSize;
                float W = g.x, H = g.y;
                Pass($"2D grid {g.x}x{g.y} = {sim.Resources.CellCount:N0} cells, {sim.Resources.TotalChunks} chunks");

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.3f, H * 0.7f), 12f, CellMaterial.Sand, 1f);
                uint s0 = Census2D(sim)[(int)CellMaterial.Sand];
                float y0 = MeanY2D(sim, CellMaterial.Sand, out _);
                Step2D(sim, 300);
                uint s1 = Census2D(sim)[(int)CellMaterial.Sand];
                float y1 = MeanY2D(sim, CellMaterial.Sand, out _);
                if (s0 > 0 && s1 == s0) Pass($"2D sand conserved exactly ({s0:N0} cells)");
                else                    Fail($"2D sand drifted {s0} -> {s1}");
                if (y1 < y0 - 20f) Pass($"2D sand fell ({y0:F0} -> {y1:F0})");
                else               Fail($"2D sand did not fall ({y0:F0} -> {y1:F0})");

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, H * 0.6f), 14f, CellMaterial.Water, 1f);
                uint w0 = Census2D(sim)[(int)CellMaterial.Water];
                Step2D(sim, 300);
                uint w1 = Census2D(sim)[(int)CellMaterial.Water];
                if (w1 == w0) Pass($"2D water conserved exactly ({w0:N0} cells)");
                else          Fail($"2D water drifted {w0} -> {w1}");

                for (int i = 0; i < 600; i++) sim.AdvanceFrame(1f / 60f);
                var cells = ReadCells2D(sim);
                int lo = int.MaxValue, hi = int.MinValue;
                for (int x = 0; x < g.x; x++)
                {
                    int t = Top2D(cells, g.x, g.y, x, CellMaterial.Water);
                    if (t < 0) continue;
                    lo = Mathf.Min(lo, t); hi = Mathf.Max(hi, t);
                }
                Line($"    2D water surface after 600 frames: tops between y={lo} and y={hi}");
                var prof = new System.Text.StringBuilder();
                for (int x = 0; x < g.x; x += 8) { int t = Top2D(cells, g.x, g.y, x, CellMaterial.Water); prof.Append(t < 0 ? "-" : t.ToString()).Append(' '); }
                Line("    surface profile (every 8th column): " + prof);
                if (hi - lo <= 2) Pass("2D water levels out flat");
                else              Fail($"2D water surface is uneven by {hi - lo} cells");

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, H * 0.6f), 16f, CellMaterial.Sand, 1f);
                Step2D(sim, 2500);
                int awake = Awake2D(sim);
                Line($"    2D sand pile after 2500 steps: {awake} of {sim.Resources.TotalChunks} chunks awake");
                if (awake == 0) Pass("2D settled pile goes to sleep");
                else            Fail("2D settled pile keeps chunks awake");

                var mid = new Vector2(W * 0.5f, H * 0.5f);
                sim.ResetGrid();
                sim.Paint(mid, 3f, CellMaterial.Sand, 1f);
                float a0 = MeanY2D(sim, CellMaterial.Sand, out _);
                Step2D(sim, 24);
                float airDrop = a0 - MeanY2D(sim, CellMaterial.Sand, out _);
                sim.ResetGrid();
                sim.Paint(mid, 3f, CellMaterial.Sand, 1f);
                sim.Paint(new Vector2(W * 0.5f, H * 0.4f), H * 0.4f, CellMaterial.Water, 1f);
                float b0 = MeanY2D(sim, CellMaterial.Sand, out _);
                Step2D(sim, 24);
                float waterDrop = b0 - MeanY2D(sim, CellMaterial.Sand, out _);
                float ratio = airDrop / Mathf.Max(waterDrop, 0.05f);
                Line($"    2D sand over 24 steps: {airDrop:F1} cells in air, {waterDrop:F1} in water (x{ratio:F1})");
                if (ratio >= 3f) Pass("2D sand settles slower through water");
                else             Fail("2D sand sinks through water as fast as through air");

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, 6f), W * 0.25f, CellMaterial.Sand, 1f);
                Step2D(sim, 400);
                sim.Paint(new Vector2(W * 0.5f, H * 0.55f), 8f, CellMaterial.Water, 1f);
                uint poured = Census2D(sim)[(int)CellMaterial.Water];
                Step2D(sim, 600);
                uint left = Census2D(sim)[(int)CellMaterial.Water];
                int wet = Wet2D(sim);
                Line($"    2D water on dry sand: {poured} -> {left} liquid, {wet} grains wet");
                if (wet > 0 && left < poured) Pass("2D water soaks into sand");
                else                          Fail("2D water did not soak in");

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, H * 0.2f), 6f, CellMaterial.Steam, 1f);
                float st0 = MeanY2D(sim, CellMaterial.Steam, out _);
                Step2D(sim, 60);
                float st1 = MeanY2D(sim, CellMaterial.Steam, out int steamLeft);
                uint rain = Census2D(sim)[(int)CellMaterial.Water];
                Line($"    2D steam over 60 steps: height {st0:F1} -> {st1:F1}, {steamLeft} cells, {rain} water");
                if (st1 > st0 + 6f && rain == 0) Pass("2D steam rises and fades without raining");
                else                             Fail("2D steam does not rise cleanly");

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, H * 0.5f), 6f, CellMaterial.CarbonDioxide, 1f);
                int cols0 = Columns2D(sim, CellMaterial.CarbonDioxide);
                MeanY2D(sim, CellMaterial.CarbonDioxide, out int co0);
                Step2D(sim, 400);
                float cy = MeanY2D(sim, CellMaterial.CarbonDioxide, out int co1);
                int cols1 = Columns2D(sim, CellMaterial.CarbonDioxide);
                float thick0 = co0 / Mathf.Max(1f, cols0), thick1 = co1 / Mathf.Max(1f, cols1);
                Line($"    2D CO2: mean height {cy:F1}, {co0} -> {co1} cells, thickness {thick0:F1} -> {thick1:F1} cells");
                if (cy < H * 0.2f && co1 > co0 / 2 && thick1 < thick0 / 2f) Pass("2D CO2 sinks, lingers and spreads into a layer");
                else                                                       Fail("2D CO2 does not pool");

                settings.ambientCelsius = -2f;
                sim.ApplyEnvironment();
                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, settings.floorThickness + 3f), 2.5f, CellMaterial.Ice, 1f);
                sim.Paint(new Vector2(W * 0.5f, H * 0.2f), H * 0.2f, CellMaterial.Water, 1f);
                float i0 = MeanY2D(sim, CellMaterial.Ice, out _);
                Step2D(sim, 500);
                float i1 = MeanY2D(sim, CellMaterial.Ice, out _);
                Line($"    2D ice under water: height {i0:F1} -> {i1:F1}");
                if (i1 > i0 + 2f) Pass("2D ice floats");
                else              Fail("2D ice stayed at the bottom");
                settings.ambientCelsius = 20f;
                sim.ApplyEnvironment();

                sim.ResetGrid();
                sim.Paint(new Vector2(W * 0.5f, H * 0.15f), W * 0.3f, CellMaterial.Water, 1f);
                Step2D(sim, 400);
                var wc = ReadCells2D(sim);
                int surf = Top2D(wc, g.x, g.y, g.x / 2, CellMaterial.Water);
                sim.Paint(new Vector2(W * 0.5f, surf + 5f), 2.5f, CellMaterial.Ash, 1f);
                Step2D(sim, 60);
                float ashEarly = MeanY2D(sim, CellMaterial.Ash, out _);
                Step2D(sim, 2000);
                float ashLate = MeanY2D(sim, CellMaterial.Ash, out _);
                Line($"    2D ash on water (surface {surf}): {ashEarly:F1} after 60 steps, {ashLate:F1} after 2060");
                if (ashEarly >= surf - 4 && ashLate < ashEarly - 2f) Pass("2D ash floats, then sinks once waterlogged");
                else                                                 Fail("2D ash does not float-then-sink");

                CheckReaction2D(sim, "lava + water", CellMaterial.Lava, CellMaterial.Water, CellMaterial.Stone, 400);
                CheckReaction2D(sim, "salt + water", CellMaterial.Salt, CellMaterial.Water, CellMaterial.Brine, 300);
                CheckReaction2D(sim, "acid + steel", CellMaterial.Acid, CellMaterial.Steel, CellMaterial.Hydrogen, 400);

                sim.ResetGrid();
                settings.paused = true;
                sim.Paint(new Vector2(20f, H * 0.6f), new Vector2(W - 20f, H * 0.6f), 1.5f, CellMaterial.Stone, 1f);
                var sc = ReadCells2D(sim);
                int gaps = 0, row = Mathf.FloorToInt(H * 0.6f);
                for (int x = 20; x < g.x - 20; x++)
                    if ((sc[x + g.x * row] & 0xFFu) != (uint)CellMaterial.Stone) gaps++;
                if (gaps == 0) Pass($"2D stroke from x=20 to x={g.x - 20} is continuous");
                else           Fail($"2D stroke has {gaps} gaps");
                settings.paused = false;

                var renderer = MakeRenderer2D(camGo, sim);
                var camPx = new Vector2(camGo.GetComponent<Camera>().pixelWidth, camGo.GetComponent<Camera>().pixelHeight);
                Vector2 centreCell = renderer.ScreenToCell(camPx * 0.5f);
                if ((centreCell - renderer.ViewCenter).magnitude < 0.01f) Pass("2D screen centre maps to the view centre");
                else Fail($"2D screen centre maps to {centreCell}, view centre is {renderer.ViewCenter}");
                Vector2 probe = camPx * 0.3f;
                Vector2 under = renderer.ScreenToCell(probe);
                renderer.ZoomAt(probe, 2.5f);
                if ((renderer.ScreenToCell(probe) - under).magnitude < 0.05f) Pass("2D zoom keeps the cell under the cursor fixed");
                else Fail("2D zoom drifts the cell under the cursor");
                renderer.ResetView();

                sim.ResetGrid();
                sim.SeedScene();
                for (int i = 0; i < 300; i++) sim.AdvanceFrame(1f / 60f);
                frame = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32);
                frame.Create();
                renderer.RenderFrame(frame);

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = frame;
                readback = new Texture2D(frame.width, frame.height, TextureFormat.RGB24, false);
                readback.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
                readback.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes("verification_seed_2d.png", readback.EncodeToPNG());

                float lit = NonBlack(readback);
                Line($"    2D frame: {lit * 100f:F1}% of pixels above black");
                if (lit > 0.5f) Pass("2D frame rendered (verification_seed_2d.png)");
                else            Fail("2D frame is mostly black");
            }
            finally
            {
                ReleaseRT(ref frame);
                if (readback != null) Object.DestroyImmediate(readback);
                Teardown(camGo);
                Teardown(go);
            }
        }

        private static readonly CellMaterial[] Transient =
        {
            CellMaterial.Air, CellMaterial.Fire, CellMaterial.Spark, CellMaterial.Smoke,
            CellMaterial.Steam, CellMaterial.Ember,
        };

        private static float RoomFor(CellMaterial m) =>
            m == CellMaterial.Ice || m == CellMaterial.Snow ? -10f : 20f;

        private static void VerifyEveryMaterial()
        {
            Line("");
            Line("--- every material keeps its state in its own room (2D and 3D) ---");

            var go2 = new GameObject("Every2D");
            var go3 = new GameObject("Every3D");
            try
            {
                var s2 = MakeSim2D(go2, GridPreset.Small, out _);
                var s3 = MakeSim(go3, GridPreset.Small, out _);
                float W = s2.Resources.GridSize.x, H = s2.Resources.GridSize.y;
                float S = s3.Resources.GridSize.x;
                var failures = new List<string>();

                for (int m = 0; m < MaterialTable.Count; m++)
                {
                    var mat = (CellMaterial)m;
                    if (System.Array.IndexOf(Transient, mat) >= 0) continue;

                    s2.Settings.ambientCelsius = s3.Settings.ambientCelsius = RoomFor(mat);
                    s2.ApplyEnvironment();
                    s3.ApplyEnvironment();

                    s2.ResetGrid();
                    s2.Paint(new Vector2(W * 0.5f, H * 0.4f), 6f, mat, 1f);
                    uint a0 = Census2D(s2)[m];
                    Step2D(s2, 120);
                    uint a1 = Census2D(s2)[m];

                    s3.ResetGrid();
                    s3.Paint(new Vector3(S * 0.5f, S * 0.4f, S * 0.5f), 5f, mat, 1f);
                    uint b0 = Census(s3)[m];
                    for (int i = 0; i < 120; i++) s3.Step();
                    uint b1 = Census(s3)[m];

                    float k2 = a0 > 0 ? (float)a1 / a0 : 0f, k3 = b0 > 0 ? (float)b1 / b0 : 0f;
                    if (k2 < 0.7f) failures.Add($"{MaterialTable.DisplayName(mat)} 2D {k2 * 100f:F0}%");
                    if (k3 < 0.7f) failures.Add($"{MaterialTable.DisplayName(mat)} 3D {k3 * 100f:F0}%");
                }

                if (failures.Count == 0) Pass($"all {MaterialTable.Count - Transient.Length} stable materials keep their state in both worlds");
                else Fail("changed state on their own: " + string.Join(", ", failures));
            }
            finally { Teardown(go2); Teardown(go3); }
        }

        private static void VerifyEveryReaction()
        {
            Line("");
            Line("--- every reaction in the table happens (2D world, shared chemistry) ---");

            var go = new GameObject("EveryReaction");
            try
            {
                var sim = MakeSim2D(go, GridPreset.Small, out _);
                var table = MaterialTable.BuildReactions();
                int n = MaterialTable.Count;
                int tested = 0;
                var failures = new List<string>();

                for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    var e = table[a * n + b];
                    if (e.ChancePerMille == 0) continue;

                    var ma = (CellMaterial)a;
                    var mb = (CellMaterial)b;
                    var pa = (CellMaterial)e.ProductA;
                    var pb = (CellMaterial)e.ProductB;
                    string label = $"{MaterialTable.DisplayName(ma)} + {MaterialTable.DisplayName(mb)}";
                    tested++;

                    bool cold = ma == CellMaterial.Ice || ma == CellMaterial.Snow || mb == CellMaterial.Ice || mb == CellMaterial.Snow;
                    sim.Settings.ambientCelsius = cold ? -10f : 20f;
                    sim.ApplyEnvironment();

                    double[] mixed, controls;
                    if (ma == CellMaterial.Air || mb == CellMaterial.Air)
                    {
                        var solo = ma == CellMaterial.Air ? mb : ma;
                        mixed    = RunMaterials2D(sim, solo, solo);
                        controls = new double[n];
                    }
                    else
                    {
                        mixed = RunMaterials2D(sim, ma, mb);
                        var ca = RunMaterials2D(sim, ma, ma);
                        var cb = RunMaterials2D(sim, mb, mb);
                        controls = new double[n];
                        for (int i = 0; i < n; i++) controls[i] = ca[i] + cb[i];
                    }

                    bool Made(CellMaterial p)     => mixed[(int)p] > controls[(int)p] * 1.05 + 2.0;
                    bool UsedUp(CellMaterial r)   => r != CellMaterial.Air && mixed[(int)r] < controls[(int)r] * 0.95;
                    bool sideA = pa != ma && (pa == CellMaterial.Air ? UsedUp(ma) : Made(pa) || UsedUp(ma));
                    bool sideB = pb != mb && (pb == CellMaterial.Air ? UsedUp(mb) : Made(pb) || UsedUp(mb));
                    if (!sideA && !sideB)
                        failures.Add($"{label} -> {MaterialTable.DisplayName(pa)} + {MaterialTable.DisplayName(pb)}");
                }

                Line($"    {tested} reactions tested");
                if (failures.Count == 0) Pass($"all {tested} reactions produce what the table says");
                else Fail($"{failures.Count} reactions did not fire: " + string.Join("; ", failures));
            }
            finally { Teardown(go); }
        }

        private static double[] RunMaterials2D(SandSimulation2D sim, CellMaterial a, CellMaterial b)
        {
            float W = sim.Resources.GridSize.x;
            float y = sim.Settings.floorThickness + 6f;
            var   pa = new Vector2(W * 0.5f - 4f, y);
            var   pb = new Vector2(W * 0.5f + 4f, y);

            sim.ResetGrid();
            var sum = new double[MaterialTable.Count];
            for (int round = 0; round < 30; round++)
            {
                if (round % 5 == 0)
                {
                    sim.Paint(pa, 6f, a, 1f);
                    if (b != a) sim.Paint(pb, 6f, b, 1f);
                }
                Step2D(sim, 10);
                var c = Census2D(sim);
                for (int i = 0; i < sum.Length; i++) sum[i] += c[i];
            }
            return sum;
        }

        private static void VerifyClearing()
        {
            Line("");
            Line("--- Clear resets every buffer (2D and 3D) ---");

            var go2 = new GameObject("Clear2D");
            var go3 = new GameObject("Clear3D");
            try
            {
                var s2 = MakeSim2D(go2, GridPreset.Small, out _);
                var s3 = MakeSim(go3, GridPreset.Small, out _);

                float W = s2.Resources.GridSize.x, H = s2.Resources.GridSize.y, S = s3.Resources.GridSize.x;
                s2.Paint(new Vector2(W * 0.5f, H * 0.3f), H * 0.25f, CellMaterial.Water, 1f);
                s2.Paint(new Vector2(W * 0.3f, H * 0.5f), 8f, CellMaterial.Sand, 1f);
                s3.Paint(new Vector3(S * 0.5f, S * 0.3f, S * 0.5f), S * 0.2f, CellMaterial.Water, 1f);
                s3.Paint(new Vector3(S * 0.3f, S * 0.6f, S * 0.5f), 6f, CellMaterial.Steam, 1f);
                for (int i = 0; i < 120; i++) { s2.AdvanceFrame(1f / 60f); s3.AdvanceFrame(1f / 60f); }

                s2.ResetGrid();
                s3.ResetGrid();

                var problems = new List<string>();

                {
                    var r = s2.Resources;
                    var cells = ReadCells2D(s2);
                    int stray = 0;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        int y = i / r.GridSize.x;
                        uint want = y < s2.Settings.floorThickness ? (uint)CellMaterial.Stone : (uint)CellMaterial.Air;
                        if ((cells[i] & 0xFFu) != want || (cells[i] >> 24) != 0u) stray++;
                    }
                    if (stray > 0) problems.Add($"2D cells not wiped ({stray})");
                    CheckZero(problems, "2D pressure A", r.PressureA, r.CellCount);
                    CheckZero(problems, "2D pressure B", r.PressureB, r.CellCount);
                    CheckAll(problems, "2D wake", r.ChunkWake, r.TotalChunks, SimulationSettings.WakeFrames);
                    CheckAll(problems, "2D census", r.Stats, MaterialTable.Count, 0u);
                    if (s2.Stats.TotalCells != 0) problems.Add("2D HUD counts kept the old world");
                }

                {
                    var r = s3.Resources;
                    var cells = ReadCells(s3);
                    int stray = 0, plane = r.GridSize.x;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        int y = (i / plane) % r.GridSize.y;
                        uint want = y < s3.Settings.floorThickness ? (uint)CellMaterial.Stone : (uint)CellMaterial.Air;
                        if ((cells[i] & 0xFFu) != want || (cells[i] >> 24) != 0u) stray++;
                    }
                    if (stray > 0) problems.Add($"3D cells not wiped ({stray})");
                    CheckZero(problems, "3D pressure A", r.PressureA, r.CellCount);
                    CheckZero(problems, "3D pressure B", r.PressureB, r.CellCount);
                    CheckAll(problems, "3D wake", r.ChunkWake, r.TotalChunks, SimulationSettings.WakeFrames);
                    CheckAll(problems, "3D occupancy", r.ChunkOccupancy, r.TotalChunks, 1u);
                    CheckAll(problems, "3D census", r.Stats, MaterialTable.Count, 0u);
                    if (s3.Stats.TotalCells != 0) problems.Add("3D HUD counts kept the old world");
                }

                if (problems.Count == 0) Pass("Clear leaves cells, pressure, wake, occupancy and census all reset, in both worlds");
                else Fail("Clear left stale state: " + string.Join("; ", problems));
            }
            finally { Teardown(go2); Teardown(go3); }
        }

        private static void VerifyHud()
        {
            Line("");
            Line("--- HUD binds regardless of start-up order ---");

            var simGo = new GameObject("HudSim");
            var hudGo = new GameObject("HudTest");
            try
            {
                var sim = simGo.AddComponent<SandSimulation2D>();
                var settings = ScriptableObject.CreateInstance<SimulationSettings>();
                var so = new SerializedObject(sim);
                so.FindProperty("sand2DShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(Sand2DPath);
                so.FindProperty("settingsAsset").objectReferenceValue = settings;
                so.ApplyModifiedPropertiesWithoutUndo();

                var hud = hudGo.AddComponent<HudController>();
                var hso = new SerializedObject(hud);
                hso.FindProperty("simulation").objectReferenceValue = sim;
                hso.ApplyModifiedPropertiesWithoutUndo();

                var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/_Project/UI/Hud.uxml");
                var tree = uxml.Instantiate();

                bool early;
                try { early = hud.BindTree(tree); }
                catch (System.Exception e) { Fail($"HUD threw while the simulation was not up: {e.GetType().Name}"); return; }
                if (!early) Pass("HUD waits for an uninitialised simulation instead of throwing");
                else        Fail("HUD bound to a simulation that was not initialised");

                sim.Initialize();
                bool bound = hud.BindTree(tree);
                var problems = new List<string>();
                if (!bound) problems.Add("did not bind once the simulation was up");

                string name = tree.Q<Label>("info-name")?.text;
                if (name != MaterialTable.DisplayName(sim.Settings.brushMaterial)) problems.Add($"info card shows '{name}'");
                string time = tree.Q<Label>("time-value")?.text ?? "";
                if (!time.Contains("steps/s")) problems.Add($"time dial shows '{time}'");
                var preset = tree.Q<DropdownField>("preset");
                if (preset == null || preset.choices.Count != System.Enum.GetValues(typeof(GridPreset)).Length) problems.Add("grid dropdown has no choices");
                var cap = tree.Q<DropdownField>("frame-cap");
                if (cap == null || cap.choices.Count == 0) problems.Add("frame-cap dropdown has no choices");
                var groups = tree.Q<VisualElement>("material-groups");
                int chipCount = groups == null ? 0 : groups.Query<VisualElement>(className: "chip").ToList().Count;
                int paletteCount = 0;
                foreach (var g in MaterialTable.Palette) paletteCount += g.Items.Length;
                if (chipCount != paletteCount) problems.Add($"{chipCount} material chips for {paletteCount} materials");
                var gravity = tree.Q<VisualElement>("gravity");
                if (gravity == null || gravity.style.display.value != DisplayStyle.None) problems.Add("2D still shows the gravity control");

                hud.BindTree(tree);
                int chipsAgain = groups == null ? 0 : groups.Query<VisualElement>(className: "chip").ToList().Count;
                if (chipsAgain != chipCount) problems.Add($"rebinding changed the chips {chipCount} -> {chipsAgain}");

                if (problems.Count == 0) Pass($"HUD bound: info card, dials, dropdowns, {chipCount} material chips, 2D layout");
                else Fail("HUD: " + string.Join("; ", problems));
            }
            finally { Teardown(hudGo); Teardown(simGo); }
        }

        private static void VerifyStillPool()
        {
            Line("");
            Line("--- a settled pool is still (2D and 3D) ---");

            var go2 = new GameObject("Pool2D");
            var go3 = new GameObject("Pool3D");
            try
            {
                var s2 = MakeSim2D(go2, GridPreset.Small, out _);
                var s3 = MakeSim(go3, GridPreset.Small, out _);
                float W = s2.Resources.GridSize.x, H = s2.Resources.GridSize.y, S = s3.Resources.GridSize.x;

                s2.ResetGrid();
                s2.Paint(new Vector2(W * 0.5f, H * 0.25f), H * 0.28f, CellMaterial.Water, 1f);
                s3.ResetGrid();
                s3.Paint(new Vector3(S * 0.5f, S * 0.25f, S * 0.5f), S * 0.30f, CellMaterial.Water, 1f);
                for (int i = 0; i < 2400; i++) { s2.AdvanceFrame(1f / 60f); s3.AdvanceFrame(1f / 60f); }

                var problems = new List<string>();
                StillStats("2D", ReadCells2D(s2), () => { s2.AdvanceFrame(1f / 60f); return ReadCells2D(s2); },
                           s2.Resources.GridSize.x, s2.Resources.GridSize.y, 1, problems);
                StillStats("3D", ReadCells(s3), () => { s3.AdvanceFrame(1f / 60f); return ReadCells(s3); },
                           s3.Resources.GridSize.x, s3.Resources.GridSize.y, s3.Resources.GridSize.z, problems);

                if (problems.Count == 0) Pass("settled pools are still: no splashing, almost nothing changing, level");
                else Fail("settled pools are not still and level: " + string.Join("; ", problems));
            }
            finally { Teardown(go2); Teardown(go3); }

            go2 = new GameObject("Pour2D");
            go3 = new GameObject("Pour3D");
            try
            {
                var s2 = MakeSim2D(go2, GridPreset.Small, out _);
                var s3 = MakeSim(go3, GridPreset.Small, out _);
                Vector2 g2 = new Vector2(s2.Resources.GridSize.x, s2.Resources.GridSize.y);
                Vector3 g3 = (Vector3)s3.Resources.GridSize;
                s2.ResetGrid(); s2.ClearEmitters();
                s3.ResetGrid(); s3.ClearEmitters();
                s2.AddEmitter(new SandSimulation2D.Emitter { Cell = new Vector2(g2.x * 0.15f, g2.y * 0.8f), Radius = 3f, Material = CellMaterial.Water, Density = 1f });
                s3.AddEmitter(new SandSimulation.Emitter { Cell = new Vector3(g3.x * 0.2f, g3.y * 0.8f, g3.z * 0.2f), Radius = 3f, Material = CellMaterial.Water, Density = 1f });
                for (int i = 0; i < 600; i++) { s2.AdvanceFrame(1f / 60f); s3.AdvanceFrame(1f / 60f); }
                s2.ClearEmitters(); s3.ClearEmitters();
                for (int i = 0; i < 3000; i++) { s2.AdvanceFrame(1f / 60f); s3.AdvanceFrame(1f / 60f); }

                var problems = new List<string>();
                Level("2D pour", ReadCells2D(s2), s2.Resources.GridSize.x, s2.Resources.GridSize.y, 1, problems);
                Level("3D pour", ReadCells(s3), s3.Resources.GridSize.x, s3.Resources.GridSize.y, s3.Resources.GridSize.z, problems);
                if (problems.Count == 0) Pass("water poured in one spot spreads out level");
                else Fail("poured water does not level: " + string.Join("; ", problems));
            }
            finally { Teardown(go2); Teardown(go3); }
        }

        private static float Level(string world, uint[] cells, int gx, int gy, int gz, List<string> problems)
        {
            var hist = new int[gy];
            int columns = 0;
            for (int z = 0; z < gz; z++)
                for (int x = 0; x < gx; x++)
                    for (int y = gy - 1; y >= 0; y--)
                    {
                        uint m = cells[x + gx * (y + gy * z)] & 0xFFu;
                        if (m == (uint)CellMaterial.Water) { hist[y]++; columns++; break; }
                        if (m != (uint)CellMaterial.Air) break;
                    }
            int mode = 0;
            for (int y = 0; y < gy; y++) if (hist[y] > hist[mode]) mode = y;
            int near = hist[mode] + (mode > 0 ? hist[mode - 1] : 0) + (mode + 1 < gy ? hist[mode + 1] : 0);
            int lo = gy, hi = -1;
            for (int y = 0; y < gy; y++) if (hist[y] > 0) { lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
            float share = columns > 0 ? (float)near / columns : 0f;
            Line($"    {world}: surface at y {lo}..{hi}, {share * 100f:F1}% of {columns:N0} columns within one cell of y {mode}");
            if (share < 0.95f) problems.Add($"{world} only {share * 100f:F0}% of the surface within one cell of level");
            return share;
        }

        private static void StillStats(string world, uint[] before, System.Func<uint[]> frame,
                                       int gx, int gy, int gz, List<string> problems)
        {
            uint[] after = before;
            for (int f = 0; f < 10; f++) after = frame();

            int water = 0, airborne = 0, changed = 0;
            int plane = gx * gy;
            for (int i = 0; i < after.Length; i++)
            {
                if ((after[i] & 0xFFu) != (uint)CellMaterial.Water) { if ((after[i] & 0xFFu) != (before[i] & 0xFFu)) changed++; continue; }
                water++;
                if ((after[i] & 0xFFu) != (before[i] & 0xFFu)) changed++;
                int y = (i % plane) / gx;
                if (y > 0 && (after[i - gx] & 0xFFu) == (uint)CellMaterial.Air) airborne++;
            }
            float churn = water > 0 ? (float)changed / water : 0f;
            Line($"    {world}: {water:N0} water cells, {airborne} in the air, {changed} cells changed material over 10 frames ({churn * 100f:F2}% of the pool)");
            if (airborne > water / 500 + 2) problems.Add($"{world} {airborne} water cells airborne");
            if (churn > 0.01f) problems.Add($"{world} {churn * 100f:F1}% of the pool changing");
            Level(world, after, gx, gy, gz, problems);
        }

        private static void CheckZero(List<string> problems, string what, ComputeBuffer buffer, int count)
        {
            var data = new float[count];
            buffer.GetData(data);
            int bad = 0;
            foreach (float v in data) if (v != 0f) bad++;
            if (bad > 0) problems.Add($"{what}: {bad} non-zero");
        }

        private static void CheckAll(List<string> problems, string what, ComputeBuffer buffer, int count, uint expected)
        {
            var data = new uint[count];
            buffer.GetData(data);
            int bad = 0;
            foreach (uint v in data) if (v != expected) bad++;
            if (bad > 0) problems.Add($"{what}: {bad} of {count} not {expected}");
        }

        private static void CheckReaction2D(SandSimulation2D sim, string label, CellMaterial a, CellMaterial b,
                                            CellMaterial expect, int steps)
        {
            float W = sim.Resources.GridSize.x, H = sim.Resources.GridSize.y;
            sim.ResetGrid();
            sim.Paint(new Vector2(W * 0.5f - 5f, H * 0.4f), 8f, a, 1f);
            sim.Paint(new Vector2(W * 0.5f + 5f, H * 0.4f), 8f, b, 1f);
            Step2D(sim, steps);
            uint produced = Census2D(sim)[(int)expect];
            if (produced > 0) Pass($"2D {label} produces {MaterialTable.DisplayName(expect)} ({produced})");
            else              Fail($"2D {label} produced no {MaterialTable.DisplayName(expect)}");
        }

        private static void BusyFrameBenchmark2D()
        {
            Line("");
            Line("--- busy frame, 2D (Medium grid, 1440x810) ---");

            var go    = new GameObject("Busy2D");
            var camGo = new GameObject("Busy2DCam");
            RenderTexture frame = null;
            try
            {
                var sim = MakeSim2D(go, GridPreset.Medium, out _);
                var res = sim.Resources;
                float W = res.GridSize.x, H = res.GridSize.y;
                sim.Paint(new Vector2(W * 0.65f, H * 0.3f), W * 0.2f, CellMaterial.Water, 1f);
                sim.Paint(new Vector2(W * 0.3f, H * 0.7f), W * 0.12f, CellMaterial.Sand, 1f);
                sim.Paint(new Vector2(W * 0.5f, H * 0.4f), W * 0.06f, CellMaterial.Steam, 1f);
                for (int i = 0; i < 30; i++) sim.AdvanceFrame(1f / 60f);

                frame = new RenderTexture(1440, 810, 0, RenderTextureFormat.ARGB32);
                frame.Create();
                var renderer = MakeRenderer2D(camGo, sim);
                for (int i = 0; i < 3; i++) { sim.AdvanceFrame(1f / 60f); renderer.RenderFrame(frame); }

                const int paced = 240;
                var times = new double[paced];
                var fence = new uint[3];
                var sw = new System.Diagnostics.Stopwatch();
                long garbage = 0;
                for (int f = 0; f < paced; f++)
                {
                    long before = System.GC.GetTotalMemory(false);
                    int  gcs    = System.GC.CollectionCount(0);
                    res.IndirectArgs.GetData(fence);
                    sw.Restart();

                    float x = W * (0.2f + 0.6f * (f % 60) / 60f);
                    sim.Paint(new Vector2(x - 3f, H * 0.8f), new Vector2(x, H * 0.8f), 3f, CellMaterial.Sand, 1f);
                    sim.AdvanceFrame(1f / 60f);
                    renderer.RenderFrame(frame);

                    res.IndirectArgs.GetData(fence);
                    sw.Stop();
                    times[f] = sw.Elapsed.TotalMilliseconds;
                    if (System.GC.CollectionCount(0) == gcs)
                        garbage += System.Math.Max(0, System.GC.GetTotalMemory(false) - before);
                }
                var order = new int[paced];
                for (int i = 0; i < paced; i++) order[i] = i;
                System.Array.Sort((double[])times.Clone(), order);
                var slow = new System.Text.StringBuilder();
                for (int i = paced - 1; i >= paced - 6; i--) slow.Append($" #{order[i]}={times[order[i]]:F1}");
                Line($"  slowest frames:{slow}");
                System.Array.Sort(times);
                Line($"  awake chunks {Awake2D(sim)} of {res.TotalChunks}");
                Line($"  pacing over {paced} frames: median {times[paced / 2]:F2} ms, p95 {times[paced * 95 / 100]:F2} ms, " +
                     $"worst {times[paced - 1]:F2} ms; {garbage / paced:N0} bytes of garbage per frame");
            }
            finally
            {
                ReleaseRT(ref frame);
                Teardown(camGo);
                Teardown(go);
            }
        }

        private static SolidBody MakeBody(List<GameObject> owned, string name)
        {
            var go = new GameObject(name);
            owned.Add(go);
            go.AddComponent<Rigidbody>();
            return go.AddComponent<SolidBody>();
        }

        private static void VerifySolids()
        {
            Line("");
            Line("--- rigid bodies ---");

            var go = new GameObject("SolidTest");
            try
            {
                var sim = MakeSim(go, GridPreset.Small, out var settings);
                var res = sim.Resources;
                float s = res.GridSize.x;

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.5f, s * 0.35f, s * 0.5f), 24f, CellMaterial.Sand, 1f);
                for (int i = 0; i < 2500; i++) sim.Step();

                float surface = SurfaceHeight(sim, new Vector2(s * 0.5f, s * 0.5f), 12f);
                var  center   = new Vector3(s * 0.5f, surface, s * 0.5f);
                const float radius = 8f;
                Line($"sand surface at y = {surface:F0}; body centred there, radius {radius}");

                int occupiedBefore = CountInSphere(sim, center, radius);

                var solid = new float[GpuResources.MaxSolids * GpuResources.SolidFloats];
                solid[0] = center.x; solid[1] = center.y; solid[2] = center.z;
                solid[3] = radius;
                solid[4] = 1f;
                res.Solids.SetData(solid);
                sim.Shader.SetInt(ShaderIDs.SolidCount, 1);

                int kReset = sim.Shader.FindKernel("KResetSolidForces");
                res.Bind(sim.Shader, kReset);
                sim.Shader.Dispatch(kReset, 1, 1, 1);

                for (int i = 0; i < 120; i++) sim.Step();

                int occupiedAfter = CountInSphere(sim, center, radius);
                Line($"cells inside the body: {occupiedBefore} -> {occupiedAfter}");

                if (occupiedBefore > 0 && occupiedAfter < occupiedBefore)
                    Pass($"the body displaced {occupiedBefore - occupiedAfter} cells out of its volume");
                else
                    Fail("the body did not clear matter out of its volume");

                var forces = new int[GpuResources.MaxSolids * 4];
                res.SolidForces.GetData(forces);
                var f = new Vector3(forces[0], forces[1], forces[2]) / 1024f;
                Line($"reaction force: ({f.x:F1}, {f.y:F1}, {f.z:F1}), {forces[3]} cell-pushes accumulated");

                if (forces[3] > 0) Pass("granular reaction force reported back");
                else               Fail("no reaction force accumulated");

                sim.Shader.SetInt(ShaderIDs.SolidCount, 0);
            }
            finally { Teardown(go); }
        }

        private static float SurfaceHeight(SandSimulation sim, Vector2 xz, float radius)
        {
            var res = sim.Resources;
            var cells = ReadCells(sim);
            int best = 0;

            int x0 = Mathf.Max(0, Mathf.FloorToInt(xz.x - radius));
            int x1 = Mathf.Min(res.GridSize.x - 1, Mathf.CeilToInt(xz.x + radius));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(xz.y - radius));
            int z1 = Mathf.Min(res.GridSize.z - 1, Mathf.CeilToInt(xz.y + radius));

            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            for (int y = res.GridSize.y - 1; y > best; y--)
            {
                uint mat = cells[x + res.GridSize.x * (y + res.GridSize.y * z)] & 0xFFu;
                if (mat == (uint)CellMaterial.Air || mat == (uint)CellMaterial.Stone) continue;
                best = y;
                break;
            }
            return best;
        }

        private static string DiagnoseMotion(SandSimulation sim)
        {
            var res = sim.Resources;
            var a = new uint[res.CellCount];
            var b = new uint[res.CellCount];

            res.Cells.GetData(a);
            sim.Step();
            res.Cells.GetData(b);

            var sb = new StringBuilder();
            var samples = new StringBuilder();
            int diffs = 0, matChanged = 0, tempChanged = 0, flagChanged = 0;

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == b[i]) continue;
                diffs++;
                if ((a[i] & 0xFF) != (b[i] & 0xFF)) matChanged++;
                if (((a[i] >> 8) & 0xFF) != ((b[i] >> 8) & 0xFF)) tempChanged++;
                if (((a[i] >> 24) & 0xFF) != ((b[i] >> 24) & 0xFF)) flagChanged++;

                if (diffs <= 8)
                {
                    int x = i % res.GridSize.x;
                    int y = (i / res.GridSize.x) % res.GridSize.y;
                    int z = i / (res.GridSize.x * res.GridSize.y);
                    samples.AppendLine(
                        $"      ({x},{y},{z}) mat {(CellMaterial)(a[i] & 0xFF)}->{(CellMaterial)(b[i] & 0xFF)}" +
                        $"  temp {(a[i] >> 8) & 0xFF}->{(b[i] >> 8) & 0xFF}" +
                        $"  flags {(a[i] >> 24) & 0xFF}->{(b[i] >> 24) & 0xFF}");
                }
            }

            sb.AppendLine($"    diagnosis: {diffs} cells changed in one step at rest " +
                          $"(material {matChanged}, temperature {tempChanged}, flags {flagChanged})");
            sb.Append(samples);
            return sb.ToString();
        }

        private static int CountInSphere(SandSimulation sim, Vector3 center, float radius)
        {
            var res = sim.Resources;
            var cells = ReadCells(sim);
            int n = 0;

            int x0 = Mathf.Max(0, Mathf.FloorToInt(center.x - radius));
            int x1 = Mathf.Min(res.GridSize.x - 1, Mathf.CeilToInt(center.x + radius));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(center.y - radius));
            int y1 = Mathf.Min(res.GridSize.y - 1, Mathf.CeilToInt(center.y + radius));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(center.z - radius));
            int z1 = Mathf.Min(res.GridSize.z - 1, Mathf.CeilToInt(center.z + radius));

            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if ((new Vector3(x, y, z) + Vector3.one * 0.5f - center).sqrMagnitude > radius * radius) continue;
                uint mat = cells[x + res.GridSize.x * (y + res.GridSize.y * z)] & 0xFFu;
                if (mat != (uint)CellMaterial.Air && mat != (uint)CellMaterial.Stone) n++;
            }
            return n;
        }

        private static void Benchmark()
        {
            Line("");
            Line("--- benchmark (ms per simulation step) ---");

            foreach (GridPreset preset in System.Enum.GetValues(typeof(GridPreset)))
            {
                var go = new GameObject("Bench");
                try
                {
                    var sim = MakeSim(go, preset, out _);
                    var res = sim.Resources;
                    float s = res.GridSize.x;

                    sim.ResetGrid(CellMaterial.Sand);
                    sim.Paint(new Vector3(s * 0.5f, 0f, s * 0.5f), s * 0.55f, CellMaterial.Air, 1f);
                    double busy = TimeSteps(sim, 40);
                    int busyChunks = ActiveChunks(sim);

                    sim.ResetGrid();
                    double idle = TimeSteps(sim, 40);
                    int idleChunks = ActiveChunks(sim);

                    Line($"  {preset,-6} {res.GridSize.x}^3 ({res.CellCount / 1000}k cells, " +
                         $"{res.TotalChunks} chunks, {res.ByteSize / (1024 * 1024)} MB)");
                    Line($"      ash in free fall : {busy:F3} ms/step  ({busyChunks} of {res.TotalChunks} chunks)");
                    Line($"      settled / asleep : {idle:F3} ms/step  ({idleChunks} of {res.TotalChunks} chunks)");
                }
                finally { Teardown(go); }
            }
        }

        private static void BusyFrameBenchmark()
        {
            Line("");
            Line("--- busy frame (Medium grid, default settings) ---");

            var simGo = new GameObject("BusySim");
            var camGo = new GameObject("BusyCam");
            RenderTexture frame = null;
            try
            {
                var sim = MakeSim(simGo, GridPreset.Medium, out var settings);
                var res = sim.Resources;
                float s = res.GridSize.x;

                sim.ResetGrid();
                sim.Paint(new Vector3(s * 0.62f, s * 0.18f, s * 0.55f), s * 0.30f, CellMaterial.Water, 1f);
                sim.Paint(new Vector3(s * 0.40f, s * 0.55f, s * 0.45f), s * 0.20f, CellMaterial.Sand,  1f);
                sim.Paint(new Vector3(s * 0.25f, s * 0.30f, s * 0.75f), s * 0.12f, CellMaterial.Ash,   1f);
                sim.Paint(new Vector3(s * 0.70f, s * 0.60f, s * 0.30f), s * 0.12f, CellMaterial.Steam, 1f);
                sim.Paint(new Vector3(s * 0.20f, s * 0.10f, s * 0.20f), s * 0.06f, CellMaterial.Wood,  1f);
                sim.Paint(new Vector3(s * 0.20f, s * 0.20f, s * 0.20f), s * 0.05f, CellMaterial.Fire,  1f);
                for (int i = 0; i < 30; i++) BusyFrameSim(sim);

                frame = new RenderTexture(1440, 810, 0, RenderTextureFormat.ARGB32);
                frame.Create();
                var renderer = MakeRenderer(camGo, sim);
                Vector3 g      = (Vector3)res.GridSize;
                Vector3 pivot  = new Vector3(g.x * 0.5f, g.y * 0.22f, g.z * 0.5f);
                Quaternion rot = Quaternion.Euler(22f, 35f, 0f);
                camGo.transform.position = pivot + rot * new Vector3(0f, 0f, -g.magnitude * 0.52f);
                camGo.transform.rotation = rot;

                const int frames = 40;
                var fence = new uint[3];
                var sw = new System.Diagnostics.Stopwatch();

                double Measure(System.Action a)
                {
                    res.IndirectArgs.GetData(fence);
                    sw.Restart();
                    for (int i = 0; i < frames; i++) a();
                    res.IndirectArgs.GetData(fence);
                    sw.Stop();
                    return sw.Elapsed.TotalMilliseconds / frames;
                }

                double steps    = Measure(() => { sim.Step(); sim.Step(); });
                double pressure = Measure(() => { sim.BuildActiveChunkList(); sim.RelaxPressure(); });
                double render   = Measure(() => renderer.RenderFrame(frame));
                double whole    = Measure(() => { BusyFrameSim(sim); renderer.RenderFrame(frame); });

                Line($"  awake chunks          : {ActiveChunks(sim)} of {res.TotalChunks}");
                Line($"  2 simulation steps    : {steps:F2} ms");
                Line($"  pressure solve        : {pressure:F2} ms");
                Line($"  ray march + post      : {render:F2} ms");
                Line($"  whole frame           : {whole:F2} ms  (~{1000.0 / whole:F0} fps GPU-bound)");

                const int paced = 240;
                var times = new double[paced];
                long allocated = 0;
                var ray = new Ray(camGo.transform.position, camGo.transform.forward);
                for (int f = 0; f < paced; f++)
                {
                    long before = System.GC.GetTotalMemory(false);
                    int  gcs    = System.GC.CollectionCount(0);
                    res.IndirectArgs.GetData(fence);
                    sw.Restart();

                    sim.Paint(new Vector3(s * (0.3f + 0.4f * (f % 60) / 60f), s * 0.7f, s * 0.5f), 4f, CellMaterial.Sand, 1f);
                    sim.RequestPick(ray.origin, ray.direction, 4f);
                    sim.AdvanceFrame(1f / 60f);
                    renderer.RenderFrame(frame);

                    res.IndirectArgs.GetData(fence);
                    sw.Stop();
                    times[f] = sw.Elapsed.TotalMilliseconds;
                    if (System.GC.CollectionCount(0) == gcs)
                        allocated += System.Math.Max(0, System.GC.GetTotalMemory(false) - before);
                }

                var order = new int[paced];
                for (int i = 0; i < paced; i++) order[i] = i;
                System.Array.Sort((double[])times.Clone(), order);
                var slow = new System.Text.StringBuilder();
                for (int i = paced - 1; i >= paced - 8; i--) slow.Append($" #{order[i]}={times[order[i]]:F1}");
                Line($"  slowest frames:{slow}");
                System.Array.Sort(times);
                Line($"  pacing over {paced} frames: median {times[paced / 2]:F2} ms, p95 {times[paced * 95 / 100]:F2} ms, " +
                     $"worst {times[paced - 1]:F2} ms; {allocated / paced:N0} bytes of garbage per frame");
            }
            finally
            {
                ReleaseRT(ref frame);
                Teardown(camGo);
                Teardown(simGo);
            }
        }

        private static void BusyFrameSim(SandSimulation sim)
        {
            sim.BuildActiveChunkList();
            sim.RelaxPressure();
            sim.Step();
            sim.Step();
        }

        private static SimRenderer MakeRenderer(GameObject camGo, SandSimulation sim)
        {
            var renderer   = camGo.AddComponent<SimRenderer>();
            var rendererSo = new SerializedObject(renderer);
            rendererSo.FindProperty("voxelRenderShader").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<ComputeShader>(VoxelPath);
            rendererSo.FindProperty("bloomShader").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<ComputeShader>(BloomPath);
            rendererSo.FindProperty("simulation").objectReferenceValue = sim;
            rendererSo.ApplyModifiedPropertiesWithoutUndo();
            renderer.Initialize();

            var cam = camGo.GetComponent<Camera>();
            cam.fieldOfView   = 55f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane  = 2000f;
            return renderer;
        }

        private static double TimeSteps(SandSimulation sim, int steps)
        {
            var fence = new uint[3];
            for (int i = 0; i < 8; i++) sim.Step();
            sim.Resources.IndirectArgs.GetData(fence);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < steps; i++) sim.Step();
            sim.Resources.IndirectArgs.GetData(fence);
            sw.Stop();

            return sw.Elapsed.TotalMilliseconds / steps;
        }

        private static uint[] Census(SandSimulation sim)
        {
            var cs  = sim.Shader;
            var res = sim.Resources;
            var g   = res.GridSize;

            int kReset  = cs.FindKernel("KResetStats");
            int kCensus = cs.FindKernel("KCensus");
            res.Bind(cs, kReset);
            res.Bind(cs, kCensus);

            cs.Dispatch(kReset, 1, 1, 1);
            cs.SetInt(ShaderIDs.CensusZ, 0);
            cs.Dispatch(kCensus, (g.x + 3) / 4, (g.y + 3) / 4, (g.z + 3) / 4);

            var counts = new uint[MaterialTable.Count];
            res.Stats.GetData(counts);
            return counts;
        }

        private static int ActiveChunks(SandSimulation sim)
        {
            sim.BuildActiveChunkList();
            var args = new uint[3];
            sim.Resources.IndirectArgs.GetData(args);
            return (int)args[0];
        }

        private static uint[] ReadCells(SandSimulation sim)
        {
            var cells = new uint[sim.Resources.CellCount];
            sim.Resources.Cells.GetData(cells);
            return cells;
        }

        private static float MeanHeight(SandSimulation sim)
        {
            var res = sim.Resources;
            var cells = ReadCells(sim);
            long n = 0, sum = 0;

            for (int z = 0; z < res.GridSize.z; z++)
            for (int y = 0; y < res.GridSize.y; y++)
            for (int x = 0; x < res.GridSize.x; x++)
            {
                uint mat = cells[x + res.GridSize.x * (y + res.GridSize.y * z)] & 0xFFu;
                if (mat == (uint)CellMaterial.Air || mat == (uint)CellMaterial.Stone) continue;
                n++; sum += y;
            }
            return n == 0 ? 0f : (float)sum / n;
        }

        private static string WaterShape(SandSimulation sim)
        {
            var res = sim.Resources;
            var cells = ReadCells(sim);

            int minX = int.MaxValue, maxX = int.MinValue;
            int minY = int.MaxValue, maxY = int.MinValue;
            int minZ = int.MaxValue, maxZ = int.MinValue;
            int count = 0;

            for (int z = 0; z < res.GridSize.z; z++)
            for (int y = 0; y < res.GridSize.y; y++)
            for (int x = 0; x < res.GridSize.x; x++)
            {
                if ((cells[x + res.GridSize.x * (y + res.GridSize.y * z)] & 0xFFu)
                    != (uint)CellMaterial.Water) continue;
                count++;
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
                minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
            }
            if (count == 0) return "no water";

            int w = maxX - minX + 1, hgt = maxY - minY + 1, d = maxZ - minZ + 1;
            return $"{count} cells, footprint {w}x{d}, depth {hgt}, flatness {(w + d) * 0.5f / hgt:F1}";
        }

        private static float NonBlack(Texture2D tex)
        {
            var px = tex.GetPixels32();
            int lit = 0;
            for (int i = 0; i < px.Length; i++)
                if (px[i].r > 24 || px[i].g > 24 || px[i].b > 24) lit++;
            return (float)lit / px.Length;
        }

        private static void Teardown(GameObject go)
        {
            if (go == null) return;
            foreach (var s3 in go.GetComponents<SandSimulation>())   { var st = s3.Settings; s3.Shutdown(); DestroyIfTemporary(st); }
            foreach (var s2 in go.GetComponents<SandSimulation2D>()) { var st = s2.Settings; s2.Shutdown(); DestroyIfTemporary(st); }
            foreach (var r3 in go.GetComponents<SimRenderer>())      r3.Shutdown();
            foreach (var r2 in go.GetComponents<SimRenderer2D>())    r2.Shutdown();
            Object.DestroyImmediate(go);
        }

        private static void DestroyIfTemporary(Object o)
        {
            if (o != null && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
        }

        private static void ReleaseRT(ref RenderTexture rt)
        {
            if (rt == null) return;
            if (RenderTexture.active == rt) RenderTexture.active = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            rt = null;
        }

        private static void Line(string s) => Report.AppendLine(s);
        private static void Pass(string s) => Report.AppendLine("  [PASS] " + s);

        private static void Fail(string s)
        {
            failures++;
            Report.AppendLine("  [FAIL] " + s);
        }
    }
}
