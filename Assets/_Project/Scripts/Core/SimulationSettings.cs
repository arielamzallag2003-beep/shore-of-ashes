using UnityEngine;

namespace ShoreOfAshes.Core
{
    public enum GridPreset
    {
        Small  = 0,
        Medium = 1,
        Large  = 2,
    }

    public enum FrameCap
    {
        VSync     = 0,
        Fps30     = 1,
        Fps60     = 2,
        Fps120    = 3,
        Unlimited = 4,
    }

    public enum GravityAxis
    {
        DownY = 0, UpY = 1,
        DownX = 2, UpX = 3,
        DownZ = 4, UpZ = 5,
    }

    [CreateAssetMenu(fileName = "SimulationSettings", menuName = "Shore of Ashes/Simulation Settings")]
    public class SimulationSettings : ScriptableObject
    {
        public const int ChunkSize = 8;

        public const int WakeFrames = 3;

        [Header("Grid")]
        public GridPreset preset = GridPreset.Medium;
        [Tooltip("Cells of solid stone at the bottom of the volume.")]
        [Range(1, 16)] public int floorThickness = 2;

        [Header("Stepping")]
        [Tooltip("Margolus steps per sixtieth of a second, at time x1. Each advances the " +
                 "block phase, so this is also how many cells matter can travel in that time.")]
        [Range(1, 8)] public int subStepsPerFrame = 4;

        [Tooltip("How fast the clock runs. The simulation advances in REAL time - steps " +
                 "per second, not per frame - so the frame rate (or a frame-rate cap) " +
                 "never changes how fast the world moves.")]
        [Range(0.05f, 3f)] public float timeScale = 1.5f;

        public float StepsPerSecond => subStepsPerFrame * 60f * timeScale;

        public bool paused;

        [Header("Environment")]
        [Tooltip("Temperature of the surroundings. Everything relaxes towards it, " +
                 "so this alone decides whether the shore is a thaw or a freeze: " +
                 "below 0 C the pools ice over, above 100 C they boil off.")]
        [Range(-50f, 220f)] public float ambientCelsius = 20f;

        public int AmbientLevel => CellFormat.CelsiusToLevel(ambientCelsius);

        [Header("Water pressure")]
        [Tooltip("Jacobi relaxation sweeps per frame. Pressure travels one cell per " +
                 "sweep, so this is how far ahead of the water the field can see.")]
        [Range(0, 24)] public int pressureIterations = 6;
        [Range(0f, 1f)] public float pressureStrength = 0.35f;

        [Header("Forces")]
        public GravityAxis gravity = GravityAxis.DownY;
        [Range(-1f, 1f)] public float windX;
        [Range(-1f, 1f)] public float windZ;

        [Header("Brush")]
        [Range(1, 48)] public int brushRadius = 6;
        public CellMaterial brushMaterial = CellMaterial.Ash;
        [Range(0f, 1f)] public float brushDensity = 1f;

        [Header("Rendering")]

        [Tooltip("Resolution the volume is ray marched at, as a fraction of the " +
                 "window. The march is one ray per pixel, so this is the single " +
                 "biggest lever on frame rate: 0.75 costs about half as much as 1.0.")]
        [Range(0.35f, 1f)] public float renderScale = 0.75f;

        public bool shadows = true;

        [Tooltip("Frame-rate cap. An uncapped frame rate swings with every change in " +
                 "load - 500 fps one moment, 200 the next - and reads as stutter; a cap " +
                 "below what the machine can do leaves headroom, so heavy moments are " +
                 "absorbed instead of showing up as drops.")]
        public FrameCap frameCap = FrameCap.Fps60;

        [Tooltip("Lower the ray-march resolution when frames run over budget, and raise " +
                 "it back when there is headroom, so the frame rate holds at the cap. " +
                 "Never goes above the Resolution setting.")]
        public bool adaptiveResolution = true;

        [Tooltip("Mirror the image vertically on the way to the screen. Which corner " +
                 "the render target's origin sits in depends on what the pipeline " +
                 "chose to render into, so this is a switch rather than a constant. " +
                 "Toggle with V, or from the HUD.")]
        public bool flipPresentation;
        [Range(0f, 4f)] public float bloomIntensity = 1.0f;
        [Range(0.1f, 4f)] public float bloomThreshold = 1.0f;
        [Range(0f, 1f)] public float heatHaze = 0.4f;
        [Range(0f, 1f)] public float grain = 0.15f;
        [Range(0f, 1f)] public float vignette = 0.35f;
        public bool showChunkOverlay;

        public static Vector3Int Resolution(GridPreset p) => p switch
        {
            GridPreset.Small => new Vector3Int(96, 96, 96),
            GridPreset.Large => new Vector3Int(224, 224, 224),
            _                => new Vector3Int(160, 160, 160),
        };

        public Vector3Int Resolution() => Resolution(preset);

        public static Vector3Int FallDirection(GravityAxis g) => g switch
        {
            GravityAxis.DownY => new Vector3Int(0, -1, 0),
            GravityAxis.UpY   => new Vector3Int(0, 1, 0),
            GravityAxis.DownX => new Vector3Int(-1, 0, 0),
            GravityAxis.UpX   => new Vector3Int(1, 0, 0),
            GravityAxis.DownZ => new Vector3Int(0, 0, -1),
            _                 => new Vector3Int(0, 0, 1),
        };

        public Vector3Int FallDirection() => FallDirection(gravity);
        public Vector3Int UpAxis() => -FallDirection();

        public int[] BlockOffsets()
        {
            Vector3Int fall = FallDirection();

            int up = fall.x != 0 ? 0 : (fall.y != 0 ? 1 : 2);
            int right = (up + 1) % 3;
            int fwd   = (up + 2) % 3;
            bool upIsNegative = (fall.x + fall.y + fall.z) > 0;

            var data = new int[8 * 4];
            for (int l = 0; l < 8; l++)
            {
                int a = l & 1;
                int b = (l >> 1) & 1;
                int c = (l >> 2) & 1;

                var o = new int[3];
                o[right] = a;
                o[up]    = upIsNegative ? 1 - b : b;
                o[fwd]   = c;

                data[l * 4 + 0] = o[0];
                data[l * 4 + 1] = o[1];
                data[l * 4 + 2] = o[2];
                data[l * 4 + 3] = 0;
            }
            return data;
        }

        public static SimulationSettings CreateDefault()
        {
            var s = CreateInstance<SimulationSettings>();
            s.name = "DefaultSimulation";
            return s;
        }
    }
}
