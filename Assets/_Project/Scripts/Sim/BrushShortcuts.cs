using ShoreOfAshes.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace ShoreOfAshes.Sim
{
    public static class BrushShortcuts
    {
        public static readonly CellMaterial[] QuickPick =
        {
            CellMaterial.Sand, CellMaterial.Water, CellMaterial.Stone, CellMaterial.Ash,
            CellMaterial.Lava, CellMaterial.Wood, CellMaterial.Oil, CellMaterial.Acid,
            CellMaterial.Ice, CellMaterial.Air,
        };

        private static readonly Key[] Digits =
        {
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0,
        };

        public static void HandleCommon(Keyboard keys, ISimulationHost host)
        {
            if (keys == null || host == null) return;
            var s = host.Settings;

            for (int i = 0; i < QuickPick.Length; i++)
                if (keys[Digits[i]].wasPressedThisFrame) s.brushMaterial = QuickPick[i];

            if (keys.spaceKey.wasPressedThisFrame)  s.paused = !s.paused;
            if (keys.periodKey.wasPressedThisFrame) { s.paused = true; host.Step(); }
            if (keys.oKey.wasPressedThisFrame)      s.showChunkOverlay = !s.showChunkOverlay;
            if (keys.vKey.wasPressedThisFrame)      s.flipPresentation = !s.flipPresentation;

            float dt = Time.unscaledDeltaTime;
            if (keys.leftBracketKey.isPressed)  s.timeScale = Mathf.Clamp(s.timeScale - 1.2f * dt, 0.05f, 3f);
            if (keys.rightBracketKey.isPressed) s.timeScale = Mathf.Clamp(s.timeScale + 1.2f * dt, 0.05f, 3f);
            if (keys.semicolonKey.isPressed)    s.ambientCelsius = Mathf.Clamp(s.ambientCelsius - 60f * dt, -50f, 220f);
            if (keys.quoteKey.isPressed)        s.ambientCelsius = Mathf.Clamp(s.ambientCelsius + 60f * dt, -50f, 220f);

            if (keys.cKey.wasPressedThisFrame) host.ResetGrid();
            if (keys.rKey.wasPressedThisFrame) { host.ResetGrid(); host.SeedScene(); }

            if (keys.tabKey.wasPressedThisFrame) SceneSwitcher.Toggle();
        }
    }

    public static class SceneSwitcher
    {
        public const string Scene3D = "ShoreOfAshes";
        public const string Scene2D = "ShoreOfAshes2D";

        public static bool In2D => SceneManager.GetActiveScene().name == Scene2D;

        public static void Toggle()
        {
            string target = In2D ? Scene3D : Scene2D;
            if (!Application.CanStreamedLevelBeLoaded(target))
            {
                Debug.LogWarning($"[SceneSwitcher] '{target}' is not in the build settings - " +
                                 "run Shore of Ashes > Rebuild Scenes.");
                return;
            }
            SceneManager.LoadScene(target);
        }
    }
}
