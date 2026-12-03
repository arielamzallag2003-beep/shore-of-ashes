using ShoreOfAshes.Core;
using ShoreOfAshes.Render;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ShoreOfAshes.Sim
{
    [RequireComponent(typeof(SandSimulation2D))]
    public sealed class BrushController2D : MonoBehaviour, IBrushInput
    {
        [SerializeField] private SimRenderer2D view;

        [Tooltip("Zoom factor per wheel notch.")]
        [SerializeField] private float zoomStep = 1.15f;

        private SandSimulation2D sim;
        private SimulationSettings Settings => sim.Settings;

        public bool PointerOverUI { get; set; }

        private bool    armed;
        private bool    hasLast;
        private Vector2 lastCell;

        private void Awake() => sim = GetComponent<SandSimulation2D>();

        private void Start()
        {
            if (view == null) view = FindAnyObjectByType<SimRenderer2D>();
        }

        private void Update()
        {
            var mouse = Mouse.current;
            var keys  = Keyboard.current;
            if (mouse == null || sim.Resources == null || view == null) return;

            BrushShortcuts.HandleCommon(keys, sim);
            if (keys != null && keys.fKey.wasPressedThisFrame) view.ResetView();

            Vector2 screen = mouse.position.ReadValue();
            bool alt     = keys != null && (keys.leftAltKey.isPressed || keys.rightAltKey.isPressed);
            bool shift   = keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed);
            bool panning = mouse.middleButton.isPressed || (alt && mouse.leftButton.isPressed);

            if (!PointerOverUI)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    if (shift)
                        Settings.brushRadius = Mathf.Clamp(Settings.brushRadius + (int)Mathf.Sign(wheel), 1, 48);
                    else
                        view.ZoomAt(screen, wheel > 0f ? zoomStep : 1f / zoomStep);
                }
            }
            if (panning) view.Pan(mouse.delta.ReadValue());

            bool held    = mouse.leftButton.isPressed || mouse.rightButton.isPressed;
            bool pressed = mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame;
            if (!held)                          armed = false;
            else if (pressed && !PointerOverUI) armed = true;

            Vector2 cell = view.ScreenToCell(screen);
            bool erase = armed && !panning && mouse.rightButton.isPressed;
            bool paint = armed && !panning && mouse.leftButton.isPressed;

            Color tint = erase ? new Color(1f, 0.35f, 0.3f) : MaterialTable.SwatchColor(Settings.brushMaterial);
            view.SetCursor(!PointerOverUI && !panning, cell, Settings.brushRadius, tint);

            if ((paint || erase) && !PointerOverUI)
            {
                Vector2 from = hasLast ? lastCell : cell;
                sim.Paint(from, cell, Settings.brushRadius,
                          erase ? CellMaterial.Air : Settings.brushMaterial,
                          erase ? 1f : Settings.brushDensity);
                lastCell = cell;
                hasLast  = true;
            }
            else
            {
                hasLast = false;
            }

            if (keys != null && keys.eKey.wasPressedThisFrame && !PointerOverUI)
            {
                if (shift) sim.Emitters.Clear();
                else sim.AddEmitter(new SandSimulation2D.Emitter
                {
                    Cell     = cell,
                    Radius   = Mathf.Max(1.5f, Settings.brushRadius * 0.5f),
                    Material = Settings.brushMaterial,
                    Density  = 0.35f,
                });
            }
        }
    }
}
