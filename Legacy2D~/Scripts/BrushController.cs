using ShoreOfAshes.Core;
using UnityEngine;

namespace ShoreOfAshes.Sim
{
    [RequireComponent(typeof(SandSimulation))]
    public sealed class BrushController : MonoBehaviour
    {
        private SandSimulation sim;
        private SimulationSettings Settings => sim.Settings;

        private Vector2 lastCell;
        private bool    hasLast;

        public bool PointerOverUI { get; set; }

        private void Awake() => sim = GetComponent<SandSimulation>();

        private void Update()
        {
            HandleKeys();

            if (PointerOverUI)
            {
                hasLast = false;
                return;
            }

            Vector2 cell = ScreenToCell(Input.mousePosition);
            bool paint = Input.GetMouseButton(0);
            bool erase = Input.GetMouseButton(1);

            if (Input.GetMouseButtonDown(2))
            {
                PlaceEmitter(cell);
                return;
            }

            if (!paint && !erase)
            {
                hasLast = false;
                return;
            }

            CellMaterial material = erase ? CellMaterial.Empty : Settings.brushMaterial;
            float radius  = Settings.brushRadius;
            float density = erase ? 1f : Settings.brushDensity;

            if (hasLast)
            {
                float dist = Vector2.Distance(lastCell, cell);
                int steps  = Mathf.Clamp(Mathf.CeilToInt(dist / Mathf.Max(1f, radius * 0.5f)), 1, 64);
                for (int i = 1; i <= steps; i++)
                    sim.Paint(Vector2.Lerp(lastCell, cell, i / (float)steps), radius, material, density);
            }
            else
            {
                sim.Paint(cell, radius, material, density);
            }

            lastCell = cell;
            hasLast  = true;
        }

        private void PlaceEmitter(Vector2 cell)
        {
            sim.Emitters.Add(new SandSimulation.Emitter
            {
                Cell     = cell,
                Radius   = Mathf.Max(2f, Settings.brushRadius * 0.4f),
                Material = Settings.brushMaterial,
                Density  = 0.5f,
            });
        }

        private void HandleKeys()
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
                Settings.brushRadius = Mathf.Clamp(Settings.brushRadius + Mathf.RoundToInt(wheel * 2f), 1, 96);

            var palette = MaterialTable.Paintable;
            for (int i = 0; i < palette.Length && i < 9; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) Settings.brushMaterial = palette[i];
            }

            if (Input.GetKeyDown(KeyCode.Space))  Settings.paused = !Settings.paused;
            if (Input.GetKeyDown(KeyCode.Period)) { Settings.paused = true; sim.Step(); }
            if (Input.GetKeyDown(KeyCode.C))      sim.ResetGrid();
            if (Input.GetKeyDown(KeyCode.O))      Settings.showChunkOverlay = !Settings.showChunkOverlay;
            if (Input.GetKeyDown(KeyCode.E))      sim.Emitters.Clear();

            if (Input.GetKey(KeyCode.LeftBracket))  Settings.gravityAngle = Mathf.Repeat(Settings.gravityAngle - 90f * Time.deltaTime, 360f);
            if (Input.GetKey(KeyCode.RightBracket)) Settings.gravityAngle = Mathf.Repeat(Settings.gravityAngle + 90f * Time.deltaTime, 360f);
        }

        public Vector2 ScreenToCell(Vector3 screen)
        {
            Vector2Int grid = sim.Resources.GridSize;
            return new Vector2(
                screen.x / Mathf.Max(1, Screen.width)  * grid.x,
                screen.y / Mathf.Max(1, Screen.height) * grid.y);
        }
    }
}
