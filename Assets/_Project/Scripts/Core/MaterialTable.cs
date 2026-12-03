using System.Runtime.InteropServices;
using UnityEngine;

namespace ShoreOfAshes.Core
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MaterialProps
    {
        public Vector4 ColorA;
        public Vector4 ColorB;

        public float Density;
        public uint  Behavior;
        public float Dispersion;
        public float Emission;
        public float Friction;
        public uint  Flags;
        public float HeatEmit;
        public float Decay;

        public uint  DecayInto;
        public float MeltPoint;
        public uint  MeltInto;
        public float FreezePoint;
        public uint  FreezeInto;
        public float BoilPoint;
        public uint  BoilInto;
        public float IgnitePoint;

        public uint  IgniteInto;
        public float Pad0;
        public float Conductivity;

        public float SpawnTemp;
        public float SpecificHeat;
        public float Drag;
        public float Pad3;
        public float Pad4;

        public const int Stride = 128;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ReactionEntry
    {
        public uint ProductA;
        public uint ProductB;
        public uint ChancePerMille;
        public int  HeatDelta;
        public uint MaxTempA;
        public uint MaxTempB;
        public uint SetTempA;
        public uint SetTempB;

        public const int Stride = 32;
    }

    public static class MaterialTable
    {
        public const int Count = 29;

        private static Vector4 Srgb(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            Color l = c.linear;
            return new Vector4(l.r, l.g, l.b, 1f);
        }

        private static float T(float celsius) => CellFormat.CelsiusToLevel(celsius);

        private static MaterialProps Make(
            string colorA, string colorB, float density, CellBehavior behavior,
            float dispersion = 0f, float emission = 0f, float friction = 0f,
            uint flags = 0u, float heatEmit = 0f, float decay = 0f,
            CellMaterial decayInto = CellMaterial.Air,
            float meltC = 1e9f, CellMaterial meltInto = CellMaterial.Air,
            float freezeC = -1e9f, CellMaterial freezeInto = CellMaterial.Air,
            float boilC = 1e9f, CellMaterial boilInto = CellMaterial.Air,
            float igniteC = 1e9f, CellMaterial igniteInto = CellMaterial.Air,
            float conductivity = 0.25f, float spawnC = -999f,
            float specificHeat = 1f, float drag = 0f)
        {
            return new MaterialProps
            {
                ColorA = Srgb(colorA), ColorB = Srgb(colorB),
                Density = density, Behavior = (uint)behavior,
                Dispersion = dispersion, Emission = emission, Friction = friction,
                Flags = flags, HeatEmit = heatEmit, Decay = decay,
                DecayInto = (uint)decayInto,
                MeltPoint   = meltC   >= 1e8f  ? 1e9f  : T(meltC),   MeltInto   = (uint)meltInto,
                FreezePoint = freezeC <= -1e8f ? -1e9f : T(freezeC),  FreezeInto = (uint)freezeInto,
                BoilPoint   = boilC   >= 1e8f  ? 1e9f  : T(boilC),   BoilInto   = (uint)boilInto,
                IgnitePoint = igniteC >= 1e8f  ? 1e9f  : T(igniteC), IgniteInto = (uint)igniteInto,
                Conductivity = conductivity,
                SpawnTemp = spawnC > -900f ? T(spawnC) : 0f,
                SpecificHeat = specificHeat,
                Drag = drag,
            };
        }

        private static MaterialProps[] cached;
        public static MaterialProps[] Cached => cached ??= Build();

        public static MaterialProps[] Build()
        {
            var t = new MaterialProps[Count];

            t[(int)CellMaterial.Air] = Make("#05050700", "#05050700", 0.0012f, CellBehavior.None,
                conductivity: 0.02f, specificHeat: 1.005f);

            t[(int)CellMaterial.Stone] = Make("#3A3A40", "#55555E", 2.65f, CellBehavior.Static,
                friction: 1f, meltC: 1200f, meltInto: CellMaterial.Lava, conductivity: 0.35f,
                specificHeat: 0.84f);

            t[(int)CellMaterial.Obsidian] = Make("#141419", "#2A2A34", 2.40f, CellBehavior.Static,
                friction: 1f, meltC: 1000f, meltInto: CellMaterial.Lava, conductivity: 0.30f,
                specificHeat: 0.84f);

            t[(int)CellMaterial.Glass] = Make("#7FA6AE", "#A8CBD2", 2.50f, CellBehavior.Static,
                friction: 1f, meltC: 1400f, meltInto: CellMaterial.MoltenGlass, conductivity: 0.25f,
                specificHeat: 0.84f);

            t[(int)CellMaterial.Ice] = Make("#9FC7DA", "#D3E9F2", 0.917f, CellBehavior.Powder,
                friction: 1f, meltC: 0f, meltInto: CellMaterial.Water, conductivity: 0.5f,
                spawnC: -12f, specificHeat: 2.09f);

            t[(int)CellMaterial.Wood] = Make("#5A4026", "#7E5C38", 0.65f, CellBehavior.Static,
                friction: 1f,
                igniteC: 300f, igniteInto: CellMaterial.Ember, conductivity: 0.12f,
                specificHeat: 1.7f);

            t[(int)CellMaterial.Steel] = Make("#6E747C", "#9AA2AC", 7.87f, CellBehavior.Static,
                friction: 1f,
                meltC: 1538f, meltInto: CellMaterial.MoltenIron, conductivity: 0.9f,
                specificHeat: 0.49f);

            t[(int)CellMaterial.Sand] = Make("#B2965F", "#D8C08A", 1.60f, CellBehavior.Powder,
                friction: 0.42f, flags: MaterialFlags.Porous,
                meltC: 1700f, meltInto: CellMaterial.MoltenGlass, conductivity: 0.2f,
                specificHeat: 0.83f);

            t[(int)CellMaterial.Ash] = Make("#38342F", "#625A4E", 0.70f, CellBehavior.Powder,
                friction: 0.30f, flags: MaterialFlags.Porous, conductivity: 0.1f,
                specificHeat: 0.9f);

            t[(int)CellMaterial.Snow] = Make("#CFE2EC", "#F2FAFF", 0.30f, CellBehavior.Powder,
                friction: 0.55f, meltC: 0f, meltInto: CellMaterial.Water, conductivity: 0.15f,
                spawnC: -8f, specificHeat: 2.09f);

            t[(int)CellMaterial.Salt] = Make("#C9C6BE", "#EFEDE6", 2.16f, CellBehavior.Powder,
                friction: 0.45f, conductivity: 0.2f, specificHeat: 0.88f);

            t[(int)CellMaterial.Coal] = Make("#1A1A1C", "#333336", 1.30f, CellBehavior.Powder,
                friction: 0.40f,
                igniteC: 400f, igniteInto: CellMaterial.Ember, conductivity: 0.15f,
                specificHeat: 1.26f);

            t[(int)CellMaterial.Ember] = Make("#FF5A18", "#FFB13C", 1.40f, CellBehavior.Powder,
                emission: 1.8f, friction: 0.42f,
                flags: MaterialFlags.Burning, heatEmit: T(800f), spawnC: 800f, decay: 0.004f,
                decayInto: CellMaterial.Ash, conductivity: 0.2f, specificHeat: 1.0f);

            t[(int)CellMaterial.Rust] = Make("#7A3B1E", "#A9572C", 5.20f, CellBehavior.Powder,
                friction: 0.5f, conductivity: 0.3f, specificHeat: 0.65f);

            t[(int)CellMaterial.Water] = Make("#124552", "#1F7C90", 1.000f, CellBehavior.Liquid,
                dispersion: 0.92f, flags: MaterialFlags.Extinguishes,
                freezeC: 0f, freezeInto: CellMaterial.Ice,
                boilC: 100f, boilInto: CellMaterial.Steam, conductivity: 0.6f,
                specificHeat: 4.18f, drag: 6.0f);

            t[(int)CellMaterial.Brine] = Make("#123F4A", "#1E6F7E", 1.030f, CellBehavior.Liquid,
                dispersion: 0.90f, flags: MaterialFlags.Extinguishes,
                freezeC: -21f, freezeInto: CellMaterial.Ice,
                boilC: 103f, boilInto: CellMaterial.Salt, conductivity: 0.6f,
                specificHeat: 3.9f, drag: 6.5f);

            t[(int)CellMaterial.Oil] = Make("#14100C", "#2A2114", 0.880f, CellBehavior.Liquid,
                dispersion: 0.35f,
                igniteC: 250f, igniteInto: CellMaterial.Fire, conductivity: 0.15f,
                specificHeat: 1.9f, drag: 24f);

            t[(int)CellMaterial.Petrol] = Make("#3A3320", "#5E5330", 0.750f, CellBehavior.Liquid,
                dispersion: 0.92f,
                igniteC: 280f, igniteInto: CellMaterial.Fire, conductivity: 0.15f,
                specificHeat: 2.2f, drag: 4.0f);

            t[(int)CellMaterial.Acid] = Make("#3E6B12", "#7CC22A", 1.200f, CellBehavior.Liquid,
                dispersion: 0.85f, emission: 0.12f,
                conductivity: 0.4f, specificHeat: 3.0f, drag: 7.0f);

            t[(int)CellMaterial.Lava] = Make("#FF3B08", "#FFD24A", 2.70f, CellBehavior.Liquid,
                dispersion: 0.08f, emission: 2.4f,
                flags: MaterialFlags.Burning, heatEmit: 0f, spawnC: 1300f,
                freezeC: 1080f, freezeInto: CellMaterial.Stone, conductivity: 0.5f,
                specificHeat: 1.2f, drag: 120f);

            t[(int)CellMaterial.MoltenGlass] = Make("#FF8A2A", "#FFD79A", 2.40f, CellBehavior.Liquid,
                dispersion: 0.05f, emission: 2.0f,
                flags: MaterialFlags.Burning, heatEmit: 0f, spawnC: 1550f,
                freezeC: 1400f, freezeInto: CellMaterial.Glass, conductivity: 0.3f,
                specificHeat: 1.0f, drag: 240f);

            t[(int)CellMaterial.MoltenIron] = Make("#FFB347", "#FFF0C0", 7.00f, CellBehavior.Liquid,
                dispersion: 0.85f, emission: 2.8f,
                flags: MaterialFlags.Burning, heatEmit: 0f, spawnC: 1650f,
                freezeC: 1538f, freezeInto: CellMaterial.Steel, conductivity: 0.9f,
                specificHeat: 0.82f, drag: 9.0f);

            t[(int)CellMaterial.Mercury] = Make("#8A8F96", "#C7CDD4", 13.53f, CellBehavior.Liquid,
                dispersion: 0.75f,
                boilC: 357f, boilInto: CellMaterial.Smoke, conductivity: 0.8f,
                specificHeat: 0.14f, drag: 7.0f);

            t[(int)CellMaterial.Steam] = Make("#8E9BA0", "#D8E2E6", 0.00059f, CellBehavior.Gas,
                dispersion: 0.8f, flags: MaterialFlags.Extinguishes,
                decay: 0.003f, decayInto: CellMaterial.Air, spawnC: 220f,
                freezeC: 99f, freezeInto: CellMaterial.Air, conductivity: 0.02f,
                specificHeat: 2.03f);

            t[(int)CellMaterial.Smoke] = Make("#171719", "#3C3C42", 0.00100f, CellBehavior.Gas,
                dispersion: 0.7f, decay: 0.014f, decayInto: CellMaterial.Air, conductivity: 0.02f,
                specificHeat: 1.0f);

            t[(int)CellMaterial.Fire] = Make("#FF6A10", "#FFC24A", 0.00030f, CellBehavior.Gas,
                dispersion: 0.75f, emission: 3.0f,
                flags: MaterialFlags.Burning, heatEmit: T(900f), spawnC: 900f,
                decay: 0.06f, decayInto: CellMaterial.Smoke, conductivity: 0.5f,
                specificHeat: 1.1f);

            t[(int)CellMaterial.CarbonDioxide] = Make("#2A3038", "#48525E", 0.00180f, CellBehavior.Gas,
                dispersion: 0.8f, flags: MaterialFlags.Extinguishes,
                decay: 0.0005f, decayInto: CellMaterial.Air, conductivity: 0.02f,
                specificHeat: 0.84f);

            t[(int)CellMaterial.Hydrogen] = Make("#2B3E63", "#4E6DA8", 0.00009f, CellBehavior.Gas,
                dispersion: 0.95f,
                igniteC: 500f, igniteInto: CellMaterial.Fire, conductivity: 0.12f,
                specificHeat: 14.3f);

            t[(int)CellMaterial.Spark] = Make("#FFD98A", "#FFFFFF", 7.0f, CellBehavior.Powder,
                emission: 4.0f, friction: 0f,
                flags: MaterialFlags.Burning, heatEmit: T(1000f), spawnC: 1000f,
                decay: 0.06f, decayInto: CellMaterial.Air, conductivity: 0.4f,
                specificHeat: 0.5f);

            return t;
        }

        public static ReactionEntry[] BuildReactions()
        {
            var r = new ReactionEntry[Count * Count];

            for (int a = 0; a < Count; a++)
            for (int b = 0; b < Count; b++)
                r[a * Count + b] = new ReactionEntry
                {
                    ProductA = (uint)a, ProductB = (uint)b, ChancePerMille = 0, HeatDelta = 0,
                    MaxTempA = 255u, MaxTempB = 255u,
                };

            void React(CellMaterial a, CellMaterial b, CellMaterial pa, CellMaterial pb,
                       float chance, int heat = 0, float maxCA = 9999f, float maxCB = 9999f,
                       float setCA = float.NaN, float setCB = float.NaN)
            {
                uint capA = maxCA > 9000f ? 255u : (uint)T(maxCA);
                uint capB = maxCB > 9000f ? 255u : (uint)T(maxCB);
                uint setA = float.IsNaN(setCA) ? 0u : (uint)Mathf.Max(1f, T(setCA));
                uint setB = float.IsNaN(setCB) ? 0u : (uint)Mathf.Max(1f, T(setCB));
                var e = new ReactionEntry
                {
                    ProductA = (uint)pa, ProductB = (uint)pb,
                    ChancePerMille = (uint)Mathf.RoundToInt(Mathf.Clamp01(chance) * 1000f),
                    HeatDelta = heat, MaxTempA = capA, MaxTempB = capB,
                    SetTempA = setA, SetTempB = setB,
                };
                r[(int)a * Count + (int)b] = e;

                r[(int)b * Count + (int)a] = new ReactionEntry
                {
                    ProductA = e.ProductB, ProductB = e.ProductA,
                    ChancePerMille = e.ChancePerMille, HeatDelta = e.HeatDelta,
                    MaxTempA = e.MaxTempB, MaxTempB = e.MaxTempA,
                    SetTempA = e.SetTempB, SetTempB = e.SetTempA,
                };
            }

            React(CellMaterial.Lava, CellMaterial.Water, CellMaterial.Stone, CellMaterial.Steam, 0.70f, -60);
            React(CellMaterial.Lava, CellMaterial.Brine, CellMaterial.Stone, CellMaterial.Steam, 0.70f, -60);
            React(CellMaterial.Lava, CellMaterial.Ice,   CellMaterial.Lava, CellMaterial.Water, 0.20f, -20, setCB: 6f);
            React(CellMaterial.Lava, CellMaterial.Snow,  CellMaterial.Lava, CellMaterial.Water, 0.30f, -15, setCB: 6f);
            React(CellMaterial.MoltenIron, CellMaterial.Water, CellMaterial.Steel, CellMaterial.Steam, 0.55f, -45);
            React(CellMaterial.MoltenGlass, CellMaterial.Water, CellMaterial.Glass, CellMaterial.Steam, 0.55f, -55);

            React(CellMaterial.Steam, CellMaterial.Ice,      CellMaterial.Water, CellMaterial.Ice,      0.30f, 4, setCA: 6f);
            React(CellMaterial.Steam, CellMaterial.Snow,     CellMaterial.Water, CellMaterial.Water,    0.30f, 4, setCA: 6f, setCB: 6f);
            React(CellMaterial.Steam, CellMaterial.Water,    CellMaterial.Water, CellMaterial.Water,    0.15f, 2, maxCB: 60f, setCA: 50f);
            React(CellMaterial.Steam, CellMaterial.Brine,    CellMaterial.Water, CellMaterial.Brine,    0.15f, 2, maxCB: 60f, setCA: 50f);
            React(CellMaterial.Steam, CellMaterial.Stone,    CellMaterial.Water, CellMaterial.Stone,    0.05f, 3, maxCB: 60f, setCA: 40f);
            React(CellMaterial.Steam, CellMaterial.Obsidian, CellMaterial.Water, CellMaterial.Obsidian, 0.05f, 3, maxCB: 60f, setCA: 40f);
            React(CellMaterial.Steam, CellMaterial.Glass,    CellMaterial.Water, CellMaterial.Glass,    0.08f, 3, maxCB: 60f, setCA: 40f);
            React(CellMaterial.Steam, CellMaterial.Steel,    CellMaterial.Water, CellMaterial.Steel,    0.10f, 3, maxCB: 60f, setCA: 40f);

            React(CellMaterial.Fire, CellMaterial.Water, CellMaterial.Steam, CellMaterial.Steam, 0.85f);
            React(CellMaterial.Fire, CellMaterial.Brine, CellMaterial.Steam, CellMaterial.Steam, 0.85f);
            React(CellMaterial.Fire, CellMaterial.CarbonDioxide, CellMaterial.Smoke, CellMaterial.CarbonDioxide, 0.6f);
            React(CellMaterial.Fire, CellMaterial.Snow, CellMaterial.Steam, CellMaterial.Water, 0.8f, setCB: 6f);
            React(CellMaterial.Ember, CellMaterial.Water, CellMaterial.Ash, CellMaterial.Steam, 0.8f);
            React(CellMaterial.Ember, CellMaterial.CarbonDioxide, CellMaterial.Ash, CellMaterial.CarbonDioxide, 0.25f);

            React(CellMaterial.Fire, CellMaterial.Oil,    CellMaterial.Fire, CellMaterial.Fire, 0.55f, 30);
            React(CellMaterial.Fire, CellMaterial.Petrol, CellMaterial.Fire, CellMaterial.Fire, 0.80f, 40);
            React(CellMaterial.Fire, CellMaterial.Wood,   CellMaterial.Fire, CellMaterial.Ember, 0.10f, 20);
            React(CellMaterial.Fire, CellMaterial.Coal,   CellMaterial.Fire, CellMaterial.Ember, 0.16f, 25);
            React(CellMaterial.Ember, CellMaterial.Wood,  CellMaterial.Ember, CellMaterial.Ember, 0.05f, 10);
            React(CellMaterial.Ember, CellMaterial.Coal,  CellMaterial.Ember, CellMaterial.Ember, 0.08f, 12);
            React(CellMaterial.Ember, CellMaterial.Petrol, CellMaterial.Ember, CellMaterial.Fire, 0.9f, 40);
            React(CellMaterial.Ember, CellMaterial.Oil,   CellMaterial.Ember, CellMaterial.Fire, 0.6f, 30);
            React(CellMaterial.Spark, CellMaterial.Petrol, CellMaterial.Fire, CellMaterial.Fire, 0.9f, 40);
            React(CellMaterial.Spark, CellMaterial.Oil,    CellMaterial.Spark, CellMaterial.Fire, 0.3f, 20);

            React(CellMaterial.Hydrogen, CellMaterial.Fire,  CellMaterial.Fire, CellMaterial.Steam, 0.95f, 90);
            React(CellMaterial.Hydrogen, CellMaterial.Ember, CellMaterial.Fire, CellMaterial.Steam, 0.85f, 90);
            React(CellMaterial.Hydrogen, CellMaterial.Spark, CellMaterial.Fire, CellMaterial.Steam, 0.95f, 90);
            React(CellMaterial.Hydrogen, CellMaterial.Lava,  CellMaterial.Fire, CellMaterial.Lava,  0.9f, 90);

            React(CellMaterial.Ember, CellMaterial.Air, CellMaterial.Ember, CellMaterial.CarbonDioxide, 0.006f);
            React(CellMaterial.Fire,  CellMaterial.Air, CellMaterial.Fire,  CellMaterial.CarbonDioxide, 0.010f);

            React(CellMaterial.Salt, CellMaterial.Water, CellMaterial.Brine, CellMaterial.Brine, 0.5f);
            React(CellMaterial.Salt, CellMaterial.Brine, CellMaterial.Brine, CellMaterial.Brine, 0.05f);

            React(CellMaterial.Salt, CellMaterial.Ice,  CellMaterial.Brine, CellMaterial.Brine, 0.35f, -2);
            React(CellMaterial.Salt, CellMaterial.Snow, CellMaterial.Brine, CellMaterial.Brine, 0.45f, -2);

            React(CellMaterial.Acid, CellMaterial.Steel, CellMaterial.Brine, CellMaterial.Hydrogen, 0.20f, 5);
            React(CellMaterial.Acid, CellMaterial.Rust,  CellMaterial.Brine, CellMaterial.Water, 0.30f);
            React(CellMaterial.Acid, CellMaterial.Wood,  CellMaterial.Water, CellMaterial.Coal, 0.10f, 3);
            React(CellMaterial.Acid, CellMaterial.Ash,   CellMaterial.Water, CellMaterial.CarbonDioxide, 0.15f);
            React(CellMaterial.Acid, CellMaterial.Water, CellMaterial.Water, CellMaterial.Water, 0.02f);

            React(CellMaterial.Water, CellMaterial.Steel, CellMaterial.Water, CellMaterial.Rust, 0.0015f);
            React(CellMaterial.Brine, CellMaterial.Steel, CellMaterial.Brine, CellMaterial.Rust, 0.006f);

            React(CellMaterial.Lava, CellMaterial.Sand, CellMaterial.Lava, CellMaterial.Stone, 0.20f);
            React(CellMaterial.MoltenIron, CellMaterial.Sand, CellMaterial.MoltenIron, CellMaterial.MoltenGlass, 0.25f);
            React(CellMaterial.Lava, CellMaterial.Steel, CellMaterial.Lava, CellMaterial.MoltenIron, 0.15f);
            React(CellMaterial.Lava, CellMaterial.Wood,  CellMaterial.Lava, CellMaterial.Fire, 0.75f);
            React(CellMaterial.Lava, CellMaterial.Coal,  CellMaterial.Lava, CellMaterial.Ember, 0.6f);

            return r;
        }

        public static readonly (string Group, CellMaterial[] Items)[] Palette =
        {
            ("Powders", new[]
            {
                CellMaterial.Sand, CellMaterial.Ash, CellMaterial.Snow,
                CellMaterial.Salt, CellMaterial.Coal, CellMaterial.Ember, CellMaterial.Rust,
                CellMaterial.Spark,
            }),
            ("Liquids", new[]
            {
                CellMaterial.Water, CellMaterial.Brine, CellMaterial.Oil, CellMaterial.Petrol,
                CellMaterial.Acid, CellMaterial.Lava, CellMaterial.MoltenGlass,
                CellMaterial.MoltenIron, CellMaterial.Mercury,
            }),
            ("Solids", new[]
            {
                CellMaterial.Stone, CellMaterial.Obsidian, CellMaterial.Glass,
                CellMaterial.Ice, CellMaterial.Wood, CellMaterial.Steel,
            }),
            ("Gases", new[]
            {
                CellMaterial.Steam, CellMaterial.Smoke, CellMaterial.Fire,
                CellMaterial.CarbonDioxide, CellMaterial.Hydrogen,
                CellMaterial.Air,
            }),
        };

        public static Color SwatchColor(CellMaterial m)
        {
            if (m == CellMaterial.Air) return new Color(0.10f, 0.10f, 0.12f);
            Vector4 c = Cached[(int)m].ColorB;
            return new Color(c.x, c.y, c.z, 1f).gamma;
        }

        public static string DisplayName(CellMaterial m) => m switch
        {
            CellMaterial.Air           => "Air",
            CellMaterial.CarbonDioxide => "CO2",
            CellMaterial.MoltenGlass   => "Molten glass",
            CellMaterial.MoltenIron    => "Molten iron",
            _ => m.ToString(),
        };

        public static string Formula(CellMaterial m) => m switch
        {
            CellMaterial.Air           => "N2 / O2",
            CellMaterial.Water         => "H2O",
            CellMaterial.Brine         => "H2O + NaCl",
            CellMaterial.Steam         => "H2O (g)",
            CellMaterial.Ice           => "H2O (s)",
            CellMaterial.Snow          => "H2O (s)",
            CellMaterial.Salt          => "NaCl",
            CellMaterial.Sand          => "SiO2",
            CellMaterial.Glass         => "SiO2 (amorphous)",
            CellMaterial.MoltenGlass   => "SiO2 (l)",
            CellMaterial.Obsidian      => "volcanic glass",
            CellMaterial.Steel         => "Fe + C",
            CellMaterial.MoltenIron    => "Fe (l)",
            CellMaterial.Rust          => "Fe2O3",
            CellMaterial.Coal          => "C",
            CellMaterial.Ember         => "C (burning)",
            CellMaterial.Ash           => "mineral residue",
            CellMaterial.CarbonDioxide => "CO2",
            CellMaterial.Hydrogen      => "H2",
            CellMaterial.Mercury       => "Hg",
            CellMaterial.Acid          => "strong acid",
            CellMaterial.Oil           => "hydrocarbon",
            CellMaterial.Petrol        => "hydrocarbon",
            CellMaterial.Stone         => "silicate rock (basalt)",
            CellMaterial.Wood          => "cellulose",
            CellMaterial.Lava          => "molten silicate",
            _ => "",
        };

        public static string Transitions(CellMaterial m)
        {
            var p = Cached[(int)m];
            var sb = new System.Text.StringBuilder();

            void Add(string label, float level, uint into)
            {
                if (level >= 1e8f || level <= -1e8f) return;
                if (sb.Length > 0) sb.Append("   ");
                sb.Append($"{label} {CellFormat.LevelToCelsius((int)level):F0}°C → {DisplayName((CellMaterial)into)}");
            }

            Add("melts", p.MeltPoint, p.MeltInto);
            Add("freezes", p.FreezePoint, p.FreezeInto);
            Add("boils", p.BoilPoint, p.BoilInto);
            Add("ignites", p.IgnitePoint, p.IgniteInto);
            return sb.ToString();
        }
    }
}
