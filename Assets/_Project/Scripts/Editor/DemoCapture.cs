using System.IO;
using System.Reflection;
using ShoreOfAshes.Core;
using ShoreOfAshes.Render;
using ShoreOfAshes.Sim;
using UnityEditor;
using UnityEngine;

namespace ShoreOfAshes.EditorTools
{
    public static class DemoCapture
    {
        private const string SimPath      = "Assets/_Project/Shaders/Simulation/SandSim.compute";
        private const string VoxelPath    = "Assets/_Project/Shaders/Render/VoxelRender.compute";
        private const string BloomPath    = "Assets/_Project/Shaders/Render/Bloom.compute";
        private const string Sand2DPath   = "Assets/_Project/Shaders/Simulation/Sand2D.compute";
        private const string Render2DPath = "Assets/_Project/Shaders/Render/Render2D.compute";

        private const int   Width  = 1920, Height = 1080;
        private const float Fps    = 30f;

        private static string Root  => Path.Combine(Directory.GetCurrentDirectory(), "Presentation");
        private static string Media => Path.Combine(Root, "media");

        [MenuItem("Shore of Ashes/Capture Presentation Media", priority = 40)]
        public static void RunAll()
        {
            Directory.CreateDirectory(Media);
            try
            {
                Shore3D();
                Sandfall3D();
                Stills3D();
                Shore2D();
                Chemistry2D();
                Stills2D();
            }
            finally { RenderClock.Override = -1f; }
            Debug.Log("[DemoCapture] done: " + Root);
        }

        public static void RunStills()
        {
            Directory.CreateDirectory(Media);
            try { Stills3D(); Stills2D(); }
            finally { RenderClock.Override = -1f; }
            Debug.Log("[DemoCapture] stills done: " + Media);
        }

        public static void Run2DClips()
        {
            Directory.CreateDirectory(Media);
            try { Shore2D(); Chemistry2D(); }
            finally { RenderClock.Override = -1f; }
            Debug.Log("[DemoCapture] 2D clips done: " + Root);
        }

        private static void Stop2D(SandSimulation2D sim, CellMaterial m) => sim.Emitters.RemoveAll(e => e.Material == m);

        private static SandSimulation MakeSim(GameObject go, GridPreset preset, out SimulationSettings s)
        {
            var sim = go.AddComponent<SandSimulation>();
            s = ScriptableObject.CreateInstance<SimulationSettings>();
            s.preset = preset;
            s.subStepsPerFrame = 4;
            s.adaptiveResolution = false;
            s.renderScale = 1f;
            var so = new SerializedObject(sim);
            so.FindProperty("sandSimShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(SimPath);
            so.FindProperty("settingsAsset").objectReferenceValue = s;
            so.ApplyModifiedPropertiesWithoutUndo();
            sim.Initialize();
            return sim;
        }

        private static SimRenderer MakeRenderer(GameObject camGo, SandSimulation sim)
        {
            var r  = camGo.AddComponent<SimRenderer>();
            var so = new SerializedObject(r);
            so.FindProperty("voxelRenderShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(VoxelPath);
            so.FindProperty("bloomShader").objectReferenceValue       = AssetDatabase.LoadAssetAtPath<ComputeShader>(BloomPath);
            so.FindProperty("simulation").objectReferenceValue        = sim;
            so.ApplyModifiedPropertiesWithoutUndo();
            r.Initialize();
            var cam = camGo.GetComponent<Camera>();
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 4000f;
            return r;
        }

        private static void Orbit(Transform t, Vector3Int grid, float yaw, float pitch, float distance = 0.52f,
                                  float pivotHeight = 0.22f)
        {
            Vector3 g     = grid;
            Vector3 pivot = new Vector3(g.x * 0.5f, g.y * pivotHeight, g.z * 0.5f);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            t.position = pivot + rot * new Vector3(0f, 0f, -g.magnitude * distance);
            t.rotation = rot;
        }

        private static void Shore3D()
        {
            var simGo = new GameObject("CapSim"); var camGo = new GameObject("CapCam");
            var clip = new Clip("3d_shore");
            try
            {
                var sim = MakeSim(simGo, GridPreset.Medium, out _);
                var r   = MakeRenderer(camGo, sim);
                Vector3 g = (Vector3)sim.Resources.GridSize;
                for (int i = 0; i < 240; i++) sim.AdvanceFrame(1f / 60f);

                int frames = (int)(14f * Fps);
                for (int f = 0; f < frames; f++)
                {
                    float t = f / Fps;
                    if (f == (int)(1.0f * Fps))
                        sim.AddEmitter(new SandSimulation.Emitter { Cell = new Vector3(g.x * 0.64f, g.y * 0.55f, g.z * 0.52f), Radius = 3f, Material = CellMaterial.Lava, Density = 0.6f });
                    if (f == (int)(4.0f * Fps))
                        sim.AddEmitter(new SandSimulation.Emitter { Cell = new Vector3(g.x * 0.80f, g.y * 0.65f, g.z * 0.30f), Radius = 3.5f, Material = CellMaterial.Sand, Density = 0.7f });
                    if (f == (int)(9.0f * Fps)) sim.ClearEmitters();

                    Orbit(camGo.transform, sim.Resources.GridSize, 20f + t * 6.5f, 24f - t * 0.4f);
                    sim.AdvanceFrame(1f / Fps);
                    clip.Shoot(r, t, 30f);
                }
            }
            finally { clip.Dispose(); Teardown(camGo); Teardown(simGo); }
        }

        private static void Sandfall3D()
        {
            var simGo = new GameObject("CapSim"); var camGo = new GameObject("CapCam");
            var clip = new Clip("3d_sandfall");
            try
            {
                var sim = MakeSim(simGo, GridPreset.Small, out _);
                var r   = MakeRenderer(camGo, sim);
                sim.ResetGrid();
                Vector3 g = (Vector3)sim.Resources.GridSize;
                sim.AddEmitter(new SandSimulation.Emitter { Cell = new Vector3(g.x * 0.34f, g.y * 0.85f, g.z * 0.5f), Radius = 2.5f, Material = CellMaterial.Sand, Density = 1f });
                sim.AddEmitter(new SandSimulation.Emitter { Cell = new Vector3(g.x * 0.72f, g.y * 0.85f, g.z * 0.5f), Radius = 2.5f, Material = CellMaterial.Water, Density = 1f });

                int frames = (int)(12f * Fps);
                for (int f = 0; f < frames; f++)
                {
                    float t = f / Fps;
                    if (f == (int)(8.5f * Fps)) sim.ClearEmitters();
                    Orbit(camGo.transform, sim.Resources.GridSize, 10f + t * 4f, 20f, 0.62f, 0.25f);
                    sim.AdvanceFrame(1f / Fps);
                    clip.Shoot(r, t, 60f);
                }
            }
            finally { clip.Dispose(); Teardown(camGo); Teardown(simGo); }
        }

        private static void Stills3D()
        {
            var simGo = new GameObject("CapSim"); var camGo = new GameObject("CapCam");
            try
            {
                var sim = MakeSim(simGo, GridPreset.Large, out var s);
                var r   = MakeRenderer(camGo, sim);
                for (int i = 0; i < 2400; i++) sim.AdvanceFrame(1f / 60f);
                RenderClock.Override = 12f;

                Orbit(camGo.transform, sim.Resources.GridSize, 35f, 22f);
                Still(r, "3d_hero");
                Orbit(camGo.transform, sim.Resources.GridSize, 150f, 30f, 0.46f);
                Still(r, "3d_hero_b");
                Orbit(camGo.transform, sim.Resources.GridSize, 255f, 16f, 0.40f, 0.15f);
                Still(r, "3d_low");

                Vector3 g = (Vector3)sim.Resources.GridSize;
                sim.Paint(new Vector3(g.x * 0.5f, g.y * 0.7f, g.z * 0.5f), g.x * 0.08f, CellMaterial.Sand, 1f);
                sim.Paint(new Vector3(g.x * 0.75f, g.y * 0.6f, g.z * 0.3f), g.x * 0.05f, CellMaterial.Water, 1f);
                for (int i = 0; i < 20; i++) sim.AdvanceFrame(1f / 60f);
                s.showChunkOverlay = true;
                Orbit(camGo.transform, sim.Resources.GridSize, 35f, 28f, 0.55f);
                Still(r, "3d_chunks");
                s.showChunkOverlay = false;
            }
            finally { Teardown(camGo); Teardown(simGo); }
        }

        private static SandSimulation2D MakeSim2D(GameObject go, out SimulationSettings s)
        {
            var sim = go.AddComponent<SandSimulation2D>();
            s = ScriptableObject.CreateInstance<SimulationSettings>();
            s.preset = GridPreset.Medium;
            s.subStepsPerFrame = 4;
            s.adaptiveResolution = false;
            s.renderScale = 1f;
            var so = new SerializedObject(sim);
            so.FindProperty("sand2DShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(Sand2DPath);
            so.FindProperty("settingsAsset").objectReferenceValue = s;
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

        private static readonly PropertyInfo ViewCenterProp = typeof(SimRenderer2D).GetProperty("ViewCenter");
        private static readonly PropertyInfo ZoomProp       = typeof(SimRenderer2D).GetProperty("Zoom");

        private static void View(SimRenderer2D r, Vector2 center, float zoom)
        {
            ViewCenterProp.SetValue(r, center);
            ZoomProp.SetValue(r, zoom);
        }

        private static void Shore2D()
        {
            var simGo = new GameObject("CapSim2D"); var camGo = new GameObject("CapCam2D");
            var clip = new Clip("2d_shore");
            try
            {
                var sim = MakeSim2D(simGo, out _);
                var r   = MakeRenderer2D(camGo, sim);
                Vector2 g = new Vector2(sim.Resources.GridSize.x, sim.Resources.GridSize.y);
                for (int i = 0; i < 90; i++) sim.AdvanceFrame(1f / 60f);

                int frames = (int)(16f * Fps);
                for (int f = 0; f < frames; f++)
                {
                    float t = f / Fps;
                    if (f == (int)(1.5f * Fps))
                        sim.AddEmitter(new SandSimulation2D.Emitter { Cell = new Vector2(g.x * 0.70f, g.y * 0.62f), Radius = 3f, Material = CellMaterial.Lava, Density = 0.3f });
                    if (f == (int)(4.0f * Fps))
                        sim.AddEmitter(new SandSimulation2D.Emitter { Cell = new Vector2(g.x * 0.86f, g.y * 0.70f), Radius = 2.5f, Material = CellMaterial.Sand, Density = 0.4f });
                    if (f == (int)(6.5f * Fps)) Stop2D(sim, CellMaterial.Lava);
                    if (f == (int)(7.5f * Fps)) Stop2D(sim, CellMaterial.Sand);
                    float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 12f, t));
                    View(r, Vector2.Lerp(g * 0.5f, new Vector2(g.x * 0.74f, g.y * 0.28f), k), Mathf.Lerp(1.04f, 2.4f, k));
                    sim.AdvanceFrame(1f / Fps);
                    clip.Shoot(r, t, 90f);
                }
            }
            finally { clip.Dispose(); Teardown(camGo); Teardown(simGo); }
        }

        private static void Chemistry2D()
        {
            var simGo = new GameObject("CapSim2D"); var camGo = new GameObject("CapCam2D");
            var clip = new Clip("2d_chemistry");
            try
            {
                var sim = MakeSim2D(simGo, out _);
                var r   = MakeRenderer2D(camGo, sim);
                sim.ClearEmitters();
                sim.ResetGrid();
                float W = sim.Resources.GridSize.x, H = sim.Resources.GridSize.y;

                float floorY = H * 0.08f;
                for (int i = 0; i <= 4; i++)
                {
                    float x = W * (0.06f + i * 0.22f);
                    sim.Paint(new Vector2(x, 0f), new Vector2(x, floorY + H * 0.16f), 2f, CellMaterial.Stone, 1f);
                }
                float[] cx = { W * 0.17f, W * 0.39f, W * 0.61f, W * 0.83f };
                float half = W * 0.095f;
                sim.Paint(new Vector2(cx[0] - half, floorY + 6f), new Vector2(cx[0] + half, floorY + 6f), 9f, CellMaterial.Water, 1f);
                sim.Paint(new Vector2(cx[1] - half, floorY + 6f), new Vector2(cx[1] + half, floorY + 6f), 9f, CellMaterial.Water, 1f);
                sim.Paint(new Vector2(cx[2] - half * 0.8f, floorY + 5f), new Vector2(cx[2] + half * 0.8f, floorY + 5f), 6f, CellMaterial.Wood, 1f);
                sim.Paint(new Vector2(cx[3] - half * 0.8f, floorY + 4f), new Vector2(cx[3] + half * 0.8f, floorY + 4f), 5f, CellMaterial.Steel, 1f);
                for (int i = 0; i < 120; i++) sim.AdvanceFrame(1f / 60f);

                float pourY = H * 0.36f;
                float camX = cx[0];
                int frames = (int)(20f * Fps);
                for (int f = 0; f < frames; f++)
                {
                    float t = f / Fps;
                    int station = t < 5f ? 0 : t < 9f ? 1 : t < 13.5f ? 2 : 3;
                    camX += (cx[station] - camX) * 0.06f;
                    View(r, new Vector2(camX, 58f), 2.4f);
                    if (f == (int)(0.5f * Fps)) sim.AddEmitter(new SandSimulation2D.Emitter { Cell = new Vector2(cx[0], pourY), Radius = 2f, Material = CellMaterial.Lava, Density = 0.35f });
                    if (f == (int)(3.5f * Fps)) Stop2D(sim, CellMaterial.Lava);
                    if (f == (int)(5.5f * Fps)) sim.AddEmitter(new SandSimulation2D.Emitter { Cell = new Vector2(cx[1], pourY), Radius = 2f, Material = CellMaterial.Salt, Density = 0.5f });
                    if (f == (int)(8.0f * Fps)) Stop2D(sim, CellMaterial.Salt);
                    if (f == (int)(9.5f * Fps))
                    {
                        sim.Paint(new Vector2(cx[2] - half * 0.5f, floorY + 11f), 3f, CellMaterial.Ember, 1f);
                        sim.Paint(new Vector2(cx[2] + half * 0.3f, floorY + 11f), 3f, CellMaterial.Ember, 1f);
                    }
                    if (f == (int)(14.0f * Fps)) sim.AddEmitter(new SandSimulation2D.Emitter { Cell = new Vector2(cx[3], pourY), Radius = 2f, Material = CellMaterial.Acid, Density = 0.4f });
                    if (f == (int)(17.0f * Fps)) Stop2D(sim, CellMaterial.Acid);
                    sim.AdvanceFrame(1f / Fps);
                    clip.Shoot(r, t, 140f);
                }
            }
            finally { clip.Dispose(); Teardown(camGo); Teardown(simGo); }
        }

        private static void Stills2D()
        {
            var simGo = new GameObject("CapSim2D"); var camGo = new GameObject("CapCam2D");
            try
            {
                var sim = MakeSim2D(simGo, out var s);
                var r   = MakeRenderer2D(camGo, sim);
                Vector2 g = new Vector2(sim.Resources.GridSize.x, sim.Resources.GridSize.y);
                for (int i = 0; i < 420; i++) sim.AdvanceFrame(1f / 60f);
                RenderClock.Override = 20f;

                View(r, g * 0.5f, 1f);
                Still(r, "2d_hero");
                View(r, new Vector2(g.x * 0.16f, g.y * 0.40f), 3.2f);
                Still(r, "2d_crater");
                View(r, new Vector2(g.x * 0.40f, g.y * 0.20f), 3.0f);
                Still(r, "2d_post");

                sim.Paint(new Vector2(g.x * 0.70f, g.y * 0.75f), 14f, CellMaterial.Sand, 1f);
                for (int i = 0; i < 12; i++) sim.AdvanceFrame(1f / 60f);
                s.showChunkOverlay = true;
                View(r, g * 0.5f, 1f);
                Still(r, "2d_chunks");
                s.showChunkOverlay = false;
            }
            finally { Teardown(camGo); Teardown(simGo); }
        }

        private sealed class Clip : System.IDisposable
        {
            private readonly string dir;
            private int index;
            private RenderTexture rt;
            private Texture2D readback;

            public Clip(string name)
            {
                dir = Path.Combine(Root, "capture", name);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            }

            public void Shoot(MonoBehaviour renderer, float t, float clockOffset)
            {
                RenderClock.Override = clockOffset + t;
                Render(renderer, rt);
                Read(rt, readback);
                File.WriteAllBytes(Path.Combine(dir, $"f_{index++:D4}.jpg"), readback.EncodeToJPG(94));
            }

            public void Dispose()
            {
                if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); rt = null; }
                if (readback != null) { Object.DestroyImmediate(readback); readback = null; }
                Debug.Log($"[DemoCapture] {dir}: {index} frames");
            }
        }

        private static void Still(MonoBehaviour renderer, string name)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            try
            {
                Render(renderer, rt);
                Read(rt, tex);
                File.WriteAllBytes(Path.Combine(Media, name + ".png"), tex.EncodeToPNG());
            }
            finally { rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); }
        }

        private static void Render(MonoBehaviour renderer, RenderTexture rt)
        {
            if (renderer is SimRenderer r3) r3.RenderFrame(rt);
            else ((SimRenderer2D)renderer).RenderFrame(rt);
        }

        private static void Read(RenderTexture rt, Texture2D tex)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
        }

        private static void Teardown(GameObject go)
        {
            if (go == null) return;
            if (go.TryGetComponent<SimRenderer>(out var r3)) r3.Shutdown();
            if (go.TryGetComponent<SimRenderer2D>(out var r2)) r2.Shutdown();
            if (go.TryGetComponent<SandSimulation>(out var s3))   { var st = s3.Settings; s3.Shutdown(); DestroyIfTemporary(st); }
            if (go.TryGetComponent<SandSimulation2D>(out var s2)) { var st = s2.Settings; s2.Shutdown(); DestroyIfTemporary(st); }
            Object.DestroyImmediate(go);
        }

        private static void DestroyIfTemporary(Object o)
        {
            if (o != null && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
        }
    }
}
