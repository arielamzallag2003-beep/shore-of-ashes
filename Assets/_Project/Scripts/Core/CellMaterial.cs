namespace ShoreOfAshes.Core
{
    public enum CellMaterial : byte
    {
        Air         = 0,

        Stone       = 1,
        Obsidian    = 2,
        Glass       = 3,
        Ice         = 4,
        Wood        = 5,
        Steel       = 6,

        Sand        = 7,
        Ash         = 8,
        Snow        = 9,
        Salt        = 10,
        Coal        = 11,
        Ember       = 12,
        Rust        = 13,

        Water       = 14,
        Brine       = 15,
        Oil         = 16,
        Petrol      = 17,
        Acid        = 18,
        Lava        = 19,
        MoltenGlass = 20,
        MoltenIron  = 21,
        Mercury     = 22,

        Steam       = 23,
        Smoke       = 24,
        Fire        = 25,
        CarbonDioxide = 26,
        Hydrogen    = 27,
        Spark       = 28,
    }

    public enum CellBehavior : uint
    {
        None   = 0,
        Static = 1,
        Powder = 2,
        Liquid = 3,
        Gas    = 4,
    }

    public static class CellFlags
    {
        public const uint None  = 0u;
        public const uint Wet   = 1u << 0;
    }

    public static class MaterialFlags
    {
        public const uint None         = 0u;
        public const uint Porous       = 1u << 0;
        public const uint Extinguishes = 1u << 1;
        public const uint Burning      = 1u << 2;
    }

    public static class CellFormat
    {
        public const int MaterialShift    = 0;
        public const int TemperatureShift = 8;
        public const int VariationShift   = 16;
        public const int FlagsShift       = 24;

        public const uint ByteMask = 0xFFu;

        public const float DegreesPerLevel = 8f;
        public const float ZeroLevelC      = -50f;

        public static float LevelToCelsius(int level) => ZeroLevelC + level * DegreesPerLevel;

        public static int CelsiusToLevel(float celsius)
        {
            int l = UnityEngine.Mathf.RoundToInt((celsius - ZeroLevelC) / DegreesPerLevel);
            return UnityEngine.Mathf.Clamp(l, 0, 255);
        }

        public static int Ambient => CelsiusToLevel(20f);
    }
}
