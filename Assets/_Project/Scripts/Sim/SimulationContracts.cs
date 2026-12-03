using ShoreOfAshes.Core;
using UnityEngine;

namespace ShoreOfAshes.Sim
{
    public interface ISimulationHost
    {
        SimulationSettings Settings { get; }
        SimulationStats    Stats    { get; }

        bool       Is2D        { get; }
        Vector3Int GridSize    { get; }
        int        CellCount   { get; }
        int        TotalChunks { get; }

        Vector3Int ResolutionOf(GridPreset preset);

        string HintText { get; }

        string[] HiddenControls { get; }

        void Step();
        void ResetGrid();
        void SeedScene();
        void ClearEmitters();
    }

    public interface IBrushInput
    {
        bool PointerOverUI { get; set; }
    }
}
