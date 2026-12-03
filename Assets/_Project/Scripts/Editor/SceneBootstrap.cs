using System.IO;
using ShoreOfAshes.Core;
using ShoreOfAshes.Render;
using ShoreOfAshes.Sim;
using ShoreOfAshes.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace ShoreOfAshes.EditorTools
{
    public static class SceneBootstrap
    {
        private const string ScenePath    = "Assets/_Project/Scenes/ShoreOfAshes.unity";
        private const string Scene2DPath  = "Assets/_Project/Scenes/ShoreOfAshes2D.unity";
        private const string SettingsPath = "Assets/_Project/Settings/DefaultSimulation.asset";
        private const string Settings2DPath = "Assets/_Project/Settings/DefaultSimulation2D.asset";
        private const string PanelPath    = "Assets/_Project/Settings/HudPanelSettings.asset";
        private const string ThemePath    = "Assets/UI Toolkit/UnityThemes/UnityDefaultRuntimeTheme.tss";
        private const string UrpAssetPath = "Assets/_Project/Settings/ShoreOfAshesURP.asset";
        private const string RendererPath = "Assets/_Project/Settings/ShoreOfAshesRenderer.asset";

        private const string SandSimPath    = "Assets/_Project/Shaders/Simulation/SandSim.compute";
        private const string VoxelRenderPath = "Assets/_Project/Shaders/Render/VoxelRender.compute";
        private const string BloomPath      = "Assets/_Project/Shaders/Render/Bloom.compute";
        private const string Sand2DPath     = "Assets/_Project/Shaders/Simulation/Sand2D.compute";
        private const string Render2DPath   = "Assets/_Project/Shaders/Render/Render2D.compute";

        private const string UxmlPath      = "Assets/_Project/UI/Hud.uxml";
        private const string ThemeUssPath  = "Assets/_Project/UI/Theme.uss";
        private const string HudUssPath    = "Assets/_Project/UI/Hud.uss";

        [MenuItem("Shore of Ashes/Rebuild Scenes", priority = 0)]
        public static void RebuildScene()
        {
            BuildAll();
            EditorSceneManager.OpenScene(ScenePath);
        }

        public static void BuildFromCLI()
        {
            BuildAll();
            Debug.Log("[SceneBootstrap] Scenes and assets built.");
        }

        private static void BuildAll()
        {
            EnsureFolders();
            EnsureSettings();
            EnsureSettings2D();
            EnsurePanelSettings();
            EnsureRenderPipeline();

            Build();
            Build2D();

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true),
                new EditorBuildSettingsScene(Scene2DPath, true),
            };
            AssetDatabase.SaveAssets();
        }

        private static void Build()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var settings    = Load<SimulationSettings>(SettingsPath);
            var panel       = Load<PanelSettings>(PanelPath);
            var sandSim     = Load<ComputeShader>(SandSimPath);
            var voxelRender = Load<ComputeShader>(VoxelRenderPath);
            var bloom       = Load<ComputeShader>(BloomPath);
            var uxml        = Load<VisualTreeAsset>(UxmlPath);
            var themeUss    = Load<StyleSheet>(ThemeUssPath);
            var hudUss      = Load<StyleSheet>(HudUssPath);

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.orthographic     = false;
            camera.clearFlags       = CameraClearFlags.SolidColor;
            camera.backgroundColor  = Color.black;
            camera.fieldOfView      = 55f;
            camera.nearClipPlane    = 0.05f;
            camera.farClipPlane     = 2000f;
            camera.allowHDR         = true;
            camera.allowMSAA        = false;

            var camData = camera.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = false;
            camData.antialiasing         = AntialiasingMode.None;
            camData.renderShadows        = false;
            camData.requiresDepthOption  = CameraOverrideOption.Off;
            camData.requiresColorOption  = CameraOverrideOption.Off;
            cameraGo.transform.position = new Vector3(-140f, 180f, -140f);
            cameraGo.transform.rotation = Quaternion.Euler(28f, 45f, 0f);

            var simGo = new GameObject("Simulation");
            var sim   = simGo.AddComponent<SandSimulation>();
            var brush  = simGo.AddComponent<BrushController>();
            var solids = simGo.AddComponent<SolidField>();

            var simSo = new SerializedObject(sim);
            simSo.FindProperty("sandSimShader").objectReferenceValue = sandSim;
            simSo.FindProperty("settingsAsset").objectReferenceValue = settings;
            simSo.ApplyModifiedPropertiesWithoutUndo();

            var renderer = cameraGo.AddComponent<SimRenderer>();
            var rendererSo = new SerializedObject(renderer);
            rendererSo.FindProperty("voxelRenderShader").objectReferenceValue = voxelRender;
            rendererSo.FindProperty("bloomShader").objectReferenceValue      = bloom;
            rendererSo.FindProperty("simulation").objectReferenceValue       = sim;
            rendererSo.FindProperty("solidField").objectReferenceValue        = solids;
            rendererSo.ApplyModifiedPropertiesWithoutUndo();

            var solidsSo = new SerializedObject(solids);
            solidsSo.FindProperty("simulation").objectReferenceValue = sim;
            solidsSo.ApplyModifiedPropertiesWithoutUndo();

            var brushSo = new SerializedObject(brush);
            brushSo.FindProperty("viewRenderer").objectReferenceValue = renderer;
            brushSo.ApplyModifiedPropertiesWithoutUndo();

            var hudGo = new GameObject("HUD");
            var document = hudGo.AddComponent<UIDocument>();

            var docSo = new SerializedObject(document);
            docSo.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            docSo.FindProperty("sourceAsset").objectReferenceValue     = uxml;
            docSo.ApplyModifiedPropertiesWithoutUndo();

            var hud   = hudGo.AddComponent<HudController>();
            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("simulation").objectReferenceValue  = sim;
            hudSo.FindProperty("brush").objectReferenceValue       = brush;
            hudSo.FindProperty("themeSheet").objectReferenceValue  = themeUss;
            hudSo.FindProperty("hudSheet").objectReferenceValue    = hudUss;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            Validate("simulation shader", sandSim);
            Validate("voxel render shader", voxelRender);
            Validate("bloom shader", bloom);
            Validate("simulation settings", settings);
            Validate("HUD panel settings", panel);
            Validate("HUD UXML", uxml);
            Validate("theme stylesheet", themeUss);
            Validate("HUD stylesheet", hudUss);
            Validate("UIDocument.panelSettings", document.panelSettings);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void Build2D()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var settings = Load<SimulationSettings>(Settings2DPath);
            var panel    = Load<PanelSettings>(PanelPath);
            var sand2D   = Load<ComputeShader>(Sand2DPath);
            var render2D = Load<ComputeShader>(Render2DPath);
            var bloom    = Load<ComputeShader>(BloomPath);
            var uxml     = Load<VisualTreeAsset>(UxmlPath);
            var themeUss = Load<StyleSheet>(ThemeUssPath);
            var hudUss   = Load<StyleSheet>(HudUssPath);

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.orthographic    = true;
            camera.clearFlags      = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.allowHDR        = true;
            camera.allowMSAA       = false;
            var camData = camera.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = false;
            camData.antialiasing         = AntialiasingMode.None;
            camData.renderShadows        = false;
            camData.requiresDepthOption  = CameraOverrideOption.Off;
            camData.requiresColorOption  = CameraOverrideOption.Off;

            var simGo = new GameObject("Simulation2D");
            var sim   = simGo.AddComponent<SandSimulation2D>();
            var brush = simGo.AddComponent<BrushController2D>();

            var simSo = new SerializedObject(sim);
            simSo.FindProperty("sand2DShader").objectReferenceValue = sand2D;
            simSo.FindProperty("settingsAsset").objectReferenceValue = settings;
            simSo.ApplyModifiedPropertiesWithoutUndo();

            var renderer   = cameraGo.AddComponent<SimRenderer2D>();
            var rendererSo = new SerializedObject(renderer);
            rendererSo.FindProperty("render2DShader").objectReferenceValue = render2D;
            rendererSo.FindProperty("bloomShader").objectReferenceValue    = bloom;
            rendererSo.FindProperty("simulation").objectReferenceValue     = sim;
            rendererSo.ApplyModifiedPropertiesWithoutUndo();

            var brushSo = new SerializedObject(brush);
            brushSo.FindProperty("view").objectReferenceValue = renderer;
            brushSo.ApplyModifiedPropertiesWithoutUndo();

            var hudGo    = new GameObject("HUD");
            var document = hudGo.AddComponent<UIDocument>();
            var docSo    = new SerializedObject(document);
            docSo.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            docSo.FindProperty("sourceAsset").objectReferenceValue     = uxml;
            docSo.ApplyModifiedPropertiesWithoutUndo();

            var hud   = hudGo.AddComponent<HudController>();
            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("simulation").objectReferenceValue = sim;
            hudSo.FindProperty("brush").objectReferenceValue      = brush;
            hudSo.FindProperty("themeSheet").objectReferenceValue = themeUss;
            hudSo.FindProperty("hudSheet").objectReferenceValue   = hudUss;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            Validate("2D simulation shader", sand2D);
            Validate("2D render shader", render2D);
            Validate("bloom shader", bloom);
            Validate("2D simulation settings", settings);
            Validate("HUD panel settings", panel);
            Validate("HUD UXML", uxml);
            Validate("UIDocument.panelSettings", document.panelSettings);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, Scene2DPath);
            AssetDatabase.SaveAssets();
        }

        private static void EnsureRenderPipeline()
        {
            var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (rendererData == null)
            {
                rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(rendererData, RendererPath);
            }

            bool hasFeature = false;
            foreach (var f in rendererData.rendererFeatures)
                if (f is SimPresentFeature) { hasFeature = true; break; }

            if (!hasFeature)
            {
                var feature = ScriptableObject.CreateInstance<SimPresentFeature>();
                feature.name = "Shore of Ashes Present";
                rendererData.rendererFeatures.Add(feature);
                AssetDatabase.AddObjectToAsset(feature, rendererData);
                EditorUtility.SetDirty(rendererData);
            }

            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (urp == null)
            {
                urp = UniversalRenderPipelineAsset.Create(rendererData);
                AssetDatabase.CreateAsset(urp, UrpAssetPath);
            }

            urp.supportsHDR = true;
            EditorUtility.SetDirty(urp);

            SyncRendererFeatureMap(rendererData);

            GraphicsSettings.defaultRenderPipeline = urp;

            AssetDatabase.SaveAssets();
        }

        private static void SyncRendererFeatureMap(UniversalRendererData rendererData)
        {
            var so  = new SerializedObject(rendererData);
            var map = so.FindProperty("m_RendererFeatureMap");
            if (map == null) return;

            map.arraySize = rendererData.rendererFeatures.Count;
            for (int i = 0; i < rendererData.rendererFeatures.Count; i++)
            {
                var feature = rendererData.rendererFeatures[i];
                if (feature == null) continue;
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId))
                    map.GetArrayElementAtIndex(i).longValue = localId;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        private static void Validate(string what, Object value)
        {
            if (value == null)
                Debug.LogError($"[SceneBootstrap] {what} is null - the scene will be broken.");
        }

        private static void EnsureFolders()
        {
            foreach (string dir in new[]
                     {
                         "Assets/_Project/Scenes",
                         "Assets/_Project/Settings",
                     })
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            AssetDatabase.Refresh();
        }

        private static void EnsureSettings()
        {
            var existing = AssetDatabase.LoadAssetAtPath<SimulationSettings>(SettingsPath);
            if (existing != null) return;

            var created = ScriptableObject.CreateInstance<SimulationSettings>();
            AssetDatabase.CreateAsset(created, SettingsPath);
        }

        private static void EnsureSettings2D()
        {
            if (AssetDatabase.LoadAssetAtPath<SimulationSettings>(Settings2DPath) != null) return;

            var created = ScriptableObject.CreateInstance<SimulationSettings>();
            created.renderScale = 1f;
            created.brushRadius = 4;
            created.brushMaterial = CellMaterial.Sand;
            var settings3D = AssetDatabase.LoadAssetAtPath<SimulationSettings>(SettingsPath);
            if (settings3D != null) created.flipPresentation = settings3D.flipPresentation;
            AssetDatabase.CreateAsset(created, Settings2DPath);
        }

        private static void EnsurePanelSettings()
        {
            var existing = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if (existing == null)
            {
                existing = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(existing, PanelPath);
            }

            existing.themeStyleSheet     = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            existing.scaleMode           = PanelScaleMode.ScaleWithScreenSize;
            existing.referenceResolution = new Vector2Int(1920, 1080);
            existing.screenMatchMode     = PanelScreenMatchMode.MatchWidthOrHeight;
            existing.match               = 0.5f;
            existing.clearColor          = false;
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
        }

        private static T Load<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) Debug.LogError($"[SceneBootstrap] Missing asset at {path}");
            return asset;
        }
    }
}
