using ShoreOfAshes.Core;
using ShoreOfAshes.Render;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ShoreOfAshes.Sim
{
    [RequireComponent(typeof(SandSimulation))]
    public sealed class BrushController : MonoBehaviour, IBrushInput
    {
        [SerializeField] private SimRenderer viewRenderer;

        [Header("Camera")]
        [SerializeField] private float orbitSpeed = 0.22f;
        [SerializeField] private float zoomSpeed  = 0.06f;

        private SandSimulation sim;
        private SimulationSettings Settings => sim.Settings;

        private float yaw   = 35f;
        private float pitch = 22f;
        private float distance = 0.52f;
        private Vector3 pivot;

        public bool PointerOverUI { get; set; }

        private readonly BrushStroke stroke = new BrushStroke();

        private bool armed;

        private bool    hasCursor;
        private Vector3 cursor;

        private void Awake() => sim = GetComponent<SandSimulation>();

        private void Start()
        {
            if (viewRenderer == null) viewRenderer = FindAnyObjectByType<SimRenderer>();
            RecenterOnVolume();
        }

        public void RecenterOnVolume()
        {
            if (sim.Resources == null) return;

            Vector3 g = (Vector3)sim.Resources.GridSize;
            pivot = new Vector3(g.x * 0.5f, g.y * 0.22f, g.z * 0.5f);
            ApplyCamera();
        }

        private void Update()
        {
            var mouse = Mouse.current;
            var keys  = Keyboard.current;
            if (mouse == null || sim.Resources == null) return;

            HandleCamera(mouse, keys);
            UpdateBrush(mouse, keys);
            HandleKeys(keys);

            if (viewRenderer != null) viewRenderer.SetCursor(hasCursor, cursor, Settings.brushRadius);
        }

        private void UpdateBrush(Mouse mouse, Keyboard keys)
        {
            hasCursor = false;

            bool held    = mouse.leftButton.isPressed || mouse.rightButton.isPressed;
            bool pressed = mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame;
            if (!held)                         armed = false;
            else if (pressed && !PointerOverUI) armed = true;

            if (PointerOverUI || viewRenderer == null) { stroke.End(); return; }

            Ray ray = viewRenderer.ScreenRay(mouse.position.ReadValue());
            sim.RequestPick(ray.origin, ray.direction, Settings.brushRadius);

            var  stats   = sim.Stats;
            bool hasPick = stats != null && stats.PickHit;
            Vector3 half = Vector3.one * 0.5f;

            if (hasPick)
            {
                float depth = Vector3.Dot(stats.PickFree + half - ray.origin, ray.direction);
                cursor    = ray.origin + ray.direction * depth;
                hasCursor = true;
            }

            bool orbiting = mouse.middleButton.isPressed || AltHeld(keys);
            bool erase    = armed && !orbiting && mouse.rightButton.isPressed;
            bool paint    = armed && !orbiting && mouse.leftButton.isPressed;
            if (!paint && !erase) { stroke.End(); return; }

            Vector3 pick      = hasPick ? (erase ? stats.PickSolid : stats.PickFree) + half : Vector3.zero;
            bool    onSurface = hasPick && stats.PickOnSurface;
            bool    moved     = mouse.delta.ReadValue().sqrMagnitude > 0.25f;

            if (!stroke.Next(ray, hasPick, pick, onSurface, erase, moved,
                             Settings.brushRadius, out Vector3 target))
                return;

            cursor    = target;
            hasCursor = true;

            sim.Paint(target,
                      Settings.brushRadius,
                      erase ? CellMaterial.Air : Settings.brushMaterial,
                      erase ? 1f : Settings.brushDensity);
        }

        private static bool AltHeld(Keyboard keys)
        {
            return keys != null && (keys.leftAltKey.isPressed || keys.rightAltKey.isPressed);
        }

        private void HandleCamera(Mouse mouse, Keyboard keys)
        {
            bool orbiting = mouse.middleButton.isPressed
                         || (AltHeld(keys) && mouse.leftButton.isPressed);

            if (orbiting)
            {
                Vector2 d = mouse.delta.ReadValue();
                yaw   += d.x * orbitSpeed;
                pitch  = Mathf.Clamp(pitch - d.y * orbitSpeed, -85f, 85f);
            }

            float wheel = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                bool sizing = keys != null && keys.leftShiftKey.isPressed;
                if (sizing)
                    Settings.brushRadius = Mathf.Clamp(
                        Settings.brushRadius + (int)Mathf.Sign(wheel), 1, 48);
                else
                    distance = Mathf.Clamp(distance - Mathf.Sign(wheel) * zoomSpeed, 0.18f, 3f);
            }

            ApplyCamera();
        }

        private void ApplyCamera()
        {
            if (viewRenderer == null || viewRenderer.Cam == null || sim.Resources == null) return;

            Vector3 g = (Vector3)sim.Resources.GridSize;
            float radius = g.magnitude * distance;

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            var t = viewRenderer.Cam.transform;
            t.position = pivot + rot * new Vector3(0f, 0f, -radius);
            t.rotation = rot;

            viewRenderer.Cam.nearClipPlane = 0.05f;
            viewRenderer.Cam.farClipPlane  = radius + g.magnitude * 2f;
        }

        private void HandleKeys(Keyboard keys)
        {
            if (keys == null) return;

            BrushShortcuts.HandleCommon(keys, sim);

            if (keys.fKey.wasPressedThisFrame) RecenterOnVolume();

            bool shift = keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed;

            if (keys.eKey.wasPressedThisFrame)
            {
                if (shift) sim.Emitters.Clear();
                else if (hasCursor)
                {
                    sim.AddEmitter(new SandSimulation.Emitter
                    {
                        Cell     = cursor,
                        Radius   = Mathf.Max(2f, Settings.brushRadius * 0.5f),
                        Material = Settings.brushMaterial,
                        Density  = 0.35f,
                    });
                }
            }

            if (keys.bKey.wasPressedThisFrame && hasCursor)
            {
                Vector3 at = cursor + Vector3.up * 14f;
                SolidBody.Spawn(at, Mathf.Max(3f, Settings.brushRadius * 0.7f), 40f);
            }
        }
    }
}
