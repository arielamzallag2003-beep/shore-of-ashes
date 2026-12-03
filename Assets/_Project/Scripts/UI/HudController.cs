using System.Collections.Generic;
using System.Text;
using ShoreOfAshes.Core;
using ShoreOfAshes.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace ShoreOfAshes.UI
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class HudController : MonoBehaviour
    {
        [SerializeField] private MonoBehaviour   simulation;
        [SerializeField] private MonoBehaviour   brush;
        [SerializeField] private StyleSheet      themeSheet;
        [SerializeField] private StyleSheet      hudSheet;

        private ISimulationHost host;
        private IBrushInput     brushInput;
        private ShoreOfAshes.Render.IPacedView view;

        private SimulationSettings Settings => host.Settings;

        private VisualElement root;
        private VisualElement meterFill;
        private Button        pauseButton;
        private Label         statFps, statChunks, statCells, statMaterials;
        private Label         timeValue, ambientValue;

        private readonly List<(CellMaterial Material, VisualElement Chip)> chips =
            new List<(CellMaterial, VisualElement)>();
        private CellMaterial lastShown = (CellMaterial)255;
        private readonly StringBuilder sb = new StringBuilder(256);

        private readonly List<System.Action> syncs = new List<System.Action>();
        private float shownTimeScale = float.NaN, shownAmbient = float.NaN;
        private int   shownSubSteps  = -1;

        private bool  built;
        private VisualElement boundRoot;
        private int   hoverDepth;
        private float smoothedFps = 60f;
        private float statTimer;

        private void OnEnable()
        {
            ResolveReferences();
            TryBuild();
        }

        private void ResolveReferences()
        {
            if (simulation == null || brush == null || view == null)
            {
                foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
                {
                    if (simulation == null && mb is ISimulationHost) simulation = mb;
                    if (brush == null && mb is IBrushInput)          brush = mb;
                    if (view == null && mb is ShoreOfAshes.Render.IPacedView pv) view = pv;
                }
            }
            host       = simulation as ISimulationHost;
            brushInput = brush as IBrushInput;
        }

        private bool TryBuild()
        {
            if (built) return true;
            var doc = GetComponent<UIDocument>();
            return BindTree(doc != null ? doc.rootVisualElement : null);
        }

        public bool BindTree(VisualElement tree)
        {
            if (host == null) ResolveReferences();

            if (tree == null || host == null || host.Settings == null) return false;

            if (tree == boundRoot) { built = true; return true; }
            root = tree;
            syncs.Clear();
            chips.Clear();

            if (themeSheet != null && !root.styleSheets.Contains(themeSheet)) root.styleSheets.Add(themeSheet);
            if (hudSheet   != null && !root.styleSheets.Contains(hudSheet))   root.styleSheets.Add(hudSheet);

            BuildPalette();
            BindControls();
            ApplyHostLayout();
            TrackHover();

            root.Query<Button>().ForEach(b => b.focusable = false);
            root.Query<Toggle>().ForEach(t => t.focusable = false);

            boundRoot = tree;
            built = true;
            return true;
        }

        private void BuildPalette()
        {
            var host = root.Q<VisualElement>("material-groups");
            if (host == null) return;

            host.Clear();
            chips.Clear();

            foreach (var (groupName, items) in MaterialTable.Palette)
            {
                var group = new VisualElement();
                group.AddToClassList("group");

                var label = new Label(groupName.ToUpperInvariant());
                label.AddToClassList("group__label");
                group.Add(label);

                var itemHost = new VisualElement();
                itemHost.AddToClassList("group__items");

                foreach (CellMaterial material in items)
                {
                    CellMaterial captured = material;

                    var chip = new VisualElement { name = $"chip-{material}" };
                    chip.AddToClassList("chip");

                    var dot = new VisualElement();
                    dot.AddToClassList("chip__dot");
                    dot.style.backgroundColor = MaterialTable.SwatchColor(material);
                    chip.Add(dot);

                    var text = new Label(MaterialTable.DisplayName(material));
                    text.AddToClassList("chip__label");
                    chip.Add(text);

                    chip.RegisterCallback<PointerDownEvent>(_ =>
                    {
                        Settings.brushMaterial = captured;
                        RefreshPaletteSelection();
                    });

                    itemHost.Add(chip);
                    chips.Add((captured, chip));
                }

                group.Add(itemHost);
                host.Add(group);
            }

            RefreshPaletteSelection();
        }

        private void RefreshPaletteSelection()
        {
            foreach (var (material, chip) in chips)
                chip.EnableInClassList("chip--selected", material == Settings.brushMaterial);

            if (lastShown == Settings.brushMaterial) return;
            lastShown = Settings.brushMaterial;
            RefreshInfoCard(Settings.brushMaterial);
        }

        private void RefreshInfoCard(CellMaterial material)
        {
            var props = MaterialTable.Cached[(int)material];

            var swatch = root.Q<VisualElement>("info-swatch");
            if (swatch != null) swatch.style.backgroundColor = MaterialTable.SwatchColor(material);

            var name = root.Q<Label>("info-name");
            if (name != null) name.text = MaterialTable.DisplayName(material);

            var formula = root.Q<Label>("info-formula");
            if (formula != null) formula.text = MaterialTable.Formula(material);

            var density = root.Q<Label>("info-density");
            if (density != null)
            {
                string phase = ((CellBehavior)props.Behavior) switch
                {
                    CellBehavior.Powder => "powder",
                    CellBehavior.Liquid => "liquid",
                    CellBehavior.Gas    => "gas",
                    CellBehavior.Static => "solid",
                    _ => "medium",
                };
                density.text = $"{phase}   ·   {props.Density:0.####} g/cm³";
            }

            var phaseRow = root.Q<Label>("info-phase");
            if (phaseRow != null)
            {
                string t = MaterialTable.Transitions(material);
                phaseRow.text = string.IsNullOrEmpty(t) ? "no phase change" : t;
            }
        }

        private void BindControls()
        {
            syncs.Clear();
            Bind<SliderInt, int>("brush-radius",  () => Settings.brushRadius,      v => Settings.brushRadius = v);
            Bind<Slider, float>("brush-density",  () => Settings.brushDensity,     v => Settings.brushDensity = v);
            Bind<Slider, float>("time-scale",     () => Settings.timeScale,        v => Settings.timeScale = v);
            Bind<Slider, float>("ambient",        () => Settings.ambientCelsius,   v => Settings.ambientCelsius = v);
            Bind<SliderInt, int>("substeps",      () => Settings.subStepsPerFrame, v => Settings.subStepsPerFrame = v);
            Bind<SliderInt, int>("pressure-iters", () => Settings.pressureIterations, v => Settings.pressureIterations = v);
            Bind<Slider, float>("wind-x",         () => Settings.windX,            v => Settings.windX = v);
            Bind<Slider, float>("wind-z",         () => Settings.windZ,            v => Settings.windZ = v);
            Bind<Toggle, bool>("shadows-toggle",  () => Settings.shadows,          v => Settings.shadows = v);
            Bind<Toggle, bool>("flip-toggle",     () => Settings.flipPresentation, v => Settings.flipPresentation = v);
            Bind<Slider, float>("render-scale",   () => Settings.renderScale,      v => Settings.renderScale = v);
            Bind<Slider, float>("bloom-intensity", () => Settings.bloomIntensity,  v => Settings.bloomIntensity = v);
            Bind<Slider, float>("bloom-threshold", () => Settings.bloomThreshold,  v => Settings.bloomThreshold = v);
            Bind<Slider, float>("heat-haze",      () => Settings.heatHaze,         v => Settings.heatHaze = v);
            Bind<Slider, float>("grain",          () => Settings.grain,            v => Settings.grain = v);
            Bind<Slider, float>("vignette",       () => Settings.vignette,         v => Settings.vignette = v);
            Bind<Toggle, bool>("overlay-toggle",  () => Settings.showChunkOverlay, v => Settings.showChunkOverlay = v);
            Bind<Toggle, bool>("adaptive-toggle", () => Settings.adaptiveResolution, v => Settings.adaptiveResolution = v);

            var frameCap = root.Q<DropdownField>("frame-cap");
            if (frameCap != null)
            {
                frameCap.choices = new List<string> { "VSync", "30 fps", "60 fps", "120 fps", "Unlimited" };
                frameCap.index   = (int)Settings.frameCap;
                frameCap.RegisterValueChangedCallback(_ => Settings.frameCap = (FrameCap)frameCap.index);
            }

            var gravity = root.Q<DropdownField>("gravity");
            if (gravity != null)
            {
                var names = new List<string>(System.Enum.GetNames(typeof(GravityAxis)));
                gravity.choices = names;
                gravity.index   = (int)Settings.gravity;
                gravity.RegisterValueChangedCallback(_ => Settings.gravity = (GravityAxis)gravity.index);
            }

            var preset = root.Q<DropdownField>("preset");
            if (preset != null)
            {
                var choices = new List<string>();
                foreach (GridPreset p in System.Enum.GetValues(typeof(GridPreset)))
                {
                    Vector3Int r = host.ResolutionOf(p);
                    choices.Add(host.Is2D ? $"{p} ({r.x}×{r.y})" : $"{p} ({r.x}^3)");
                }
                preset.choices = choices;
                preset.index   = (int)Settings.preset;
                preset.RegisterValueChangedCallback(_ => Settings.preset = (GridPreset)preset.index);
            }

            pauseButton = root.Q<Button>("pause-button");
            if (pauseButton != null) pauseButton.clicked += () => Settings.paused = !Settings.paused;

            var step = root.Q<Button>("step-button");
            if (step != null) step.clicked += () => { Settings.paused = true; host.Step(); };

            var reseed = root.Q<Button>("reseed-button");
            if (reseed != null) reseed.clicked += () => { host.ResetGrid(); host.SeedScene(); };

            var clear = root.Q<Button>("clear-button");
            if (clear != null) clear.clicked += () => host.ResetGrid();

            var emitters = root.Q<Button>("emitters-button");
            if (emitters != null) emitters.clicked += () => host.ClearEmitters();

            var switcher = root.Q<Button>("switch-button");
            if (switcher != null)
            {
                switcher.text = host.Is2D ? "Switch to 3D  (Tab)" : "Switch to 2D  (Tab)";
                switcher.clicked += SceneSwitcher.Toggle;
            }

            timeValue    = root.Q<Label>("time-value");
            ambientValue = root.Q<Label>("ambient-value");
            RefreshDials();

            meterFill     = root.Q<VisualElement>("meter-fill");
            statFps       = root.Q<Label>("stat-fps");
            statChunks    = root.Q<Label>("stat-chunks");
            statCells     = root.Q<Label>("stat-cells");
            statMaterials = root.Q<Label>("stat-materials");
        }

        private void ApplyHostLayout()
        {
            foreach (string name in host.HiddenControls)
            {
                var e = root.Q<VisualElement>(name);
                if (e != null) e.style.display = DisplayStyle.None;
            }

            var hint = root.Q<Label>("hint");
            if (hint != null) hint.text = host.HintText;
        }

        private void RefreshDials()
        {
            if (Settings.timeScale == shownTimeScale && Settings.ambientCelsius == shownAmbient
                && Settings.subStepsPerFrame == shownSubSteps) return;
            shownTimeScale = Settings.timeScale;
            shownAmbient   = Settings.ambientCelsius;
            shownSubSteps  = Settings.subStepsPerFrame;

            if (timeValue != null)
            {
                timeValue.text = $"Time  ×{Settings.timeScale:0.00}   ({Settings.StepsPerSecond:0} steps/s)";
            }

            if (ambientValue != null)
            {
                float c = Settings.ambientCelsius;
                string note = c < 0f ? "  freezing" : (c > 100f ? "  boiling" : "");
                ambientValue.text = $"Ambient  {c:0} °C{note}";
            }
        }

        private void Bind<TField, TValue>(string name, System.Func<TValue> read, System.Action<TValue> apply)
            where TField : BaseField<TValue>
        {
            var field = root.Q<TField>(name);
            if (field == null) return;
            field.SetValueWithoutNotify(read());
            field.RegisterValueChangedCallback(evt => apply(evt.newValue));

            var cmp = EqualityComparer<TValue>.Default;
            syncs.Add(() =>
            {
                TValue v = read();
                if (!cmp.Equals(field.value, v)) field.SetValueWithoutNotify(v);
            });
        }

        private void TrackHover()
        {
            hoverDepth = 0;
            foreach (var panel in root.Query<VisualElement>(className: "panel").ToList())
            {
                panel.RegisterCallback<PointerEnterEvent>(_ => hoverDepth++);
                panel.RegisterCallback<PointerLeaveEvent>(_ => hoverDepth = Mathf.Max(0, hoverDepth - 1));
            }
        }

        private void OnDisable() => built = false;

        private static bool? softwareRenderer;
        private static bool SoftwareRenderer => softwareRenderer ??=
            SystemInfo.graphicsDeviceName.Contains("Basic Render") ||
            SystemInfo.graphicsDeviceName.Contains("WARP") ||
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        private void Update()
        {
            if (host == null) ResolveReferences();
            if (host == null || host.Settings == null) return;
            if (!TryBuild()) return;

            if (brushInput != null) brushInput.PointerOverUI = hoverDepth > 0;

            if (pauseButton != null)
            {
                pauseButton.text = Settings.paused ? "Resume" : "Pause";
                pauseButton.EnableInClassList("btn--active", Settings.paused);
            }

            RefreshPaletteSelection();
            RefreshDials();
            for (int i = 0; i < syncs.Count; i++) syncs[i]();

            smoothedFps = Mathf.Lerp(smoothedFps, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), 0.06f);

            statTimer += Time.unscaledDeltaTime;
            if (statTimer < 0.25f) return;
            statTimer = 0f;

            RefreshStats();
        }

        private void RefreshStats()
        {
            var stats = host.Stats;
            if (stats == null || host.CellCount == 0) return;

            if (statFps != null)
            {
                float shownScale = Mathf.Clamp(Settings.renderScale * (view != null ? view.DynamicScale : 1f), 0.25f, 1f);
                statFps.text = SoftwareRenderer
                    ? $"{smoothedFps:F0} fps  -  NO GPU: Windows software renderer. Restart to recover."
                    : $"{smoothedFps:F0} fps   ({Time.unscaledDeltaTime * 1000f:F1} ms)   res {shownScale * 100f:F0}%";
                statFps.EnableInClassList("stat--warn", SoftwareRenderer);
            }

            if (statChunks != null)
                statChunks.text = $"{stats.ActiveChunks} / {host.TotalChunks} chunks awake  ({stats.ActiveFraction * 100f:F0}%)";

            if (meterFill != null)
                meterFill.style.width = Length.Percent(Mathf.Clamp01(stats.ActiveFraction) * 100f);

            if (statCells != null)
            {
                var g = host.GridSize;
                string size = host.Is2D ? $"{g.x}×{g.y}" : $"{g.x}^3";
                statCells.text = $"{size} = {host.CellCount / 1000:N0}k cells · {stats.TotalCells:N0} matter";
            }

            if (statMaterials != null)
            {
                sb.Clear();
                for (int i = 1; i < stats.Counts.Length; i++)
                {
                    if (stats.Counts[i] == 0) continue;
                    if (sb.Length > 0) sb.Append("  ");
                    sb.Append(MaterialTable.DisplayName((CellMaterial)i)).Append(' ').Append(stats.Counts[i]);
                }
                statMaterials.text = sb.ToString();
            }
        }
    }
}
