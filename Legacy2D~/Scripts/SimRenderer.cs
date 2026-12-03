using ShoreOfAshes.Core;
using ShoreOfAshes.Sim;
using ShoreOfAshes.Utils;
using UnityEngine;

namespace ShoreOfAshes.Render
{
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class SimRenderer : MonoBehaviour
    {
        [SerializeField] private ComputeShader cellRenderShader;
        [SerializeField] private ComputeShader bloomShader;
        [SerializeField] private SandSimulation simulation;

        private BloomChain bloom;
        private int kRenderChunks, kRenderFull, kOverlay;
        private bool needsFullRedraw = true;

        private void OnEnable()  => Initialize();
        private void OnDisable() => Shutdown();

        public void Initialize()
        {
            if (simulation == null) simulation = FindAnyObjectByType<SandSimulation>();
            if (cellRenderShader == null || bloomShader == null || simulation == null)
            {
                Debug.LogError("[SimRenderer] Missing compute shader or simulation reference.", this);
                enabled = false;
                return;
            }

            kRenderChunks = cellRenderShader.FindKernel("KRenderChunks");
            kRenderFull   = cellRenderShader.FindKernel("KRenderFull");
            kOverlay      = cellRenderShader.FindKernel("KDebugChunkOverlay");

            bloom = new BloomChain(bloomShader);

            simulation.Reallocated += OnSimulationReallocated;
            OnSimulationReallocated();

            var cam = GetComponent<Camera>();
            cam.clearFlags      = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.cullingMask     = 0;
        }

        public void Shutdown()
        {
            if (simulation != null) simulation.Reallocated -= OnSimulationReallocated;
            bloom?.Dispose();
            bloom = null;
        }

        private void OnSimulationReallocated()
        {
            var res = simulation.Resources;
            if (res == null) return;

            res.SetGridConstants(cellRenderShader);

            foreach (int k in new[] { kRenderChunks, kRenderFull, kOverlay })
            {
                cellRenderShader.SetBuffer(k, ShaderIDs.Cells,          res.Cells);
                cellRenderShader.SetBuffer(k, ShaderIDs.ActiveChunksRO, res.ActiveChunks);
                cellRenderShader.SetBuffer(k, ShaderIDs.ChunkWake,      res.ChunkWake);
                cellRenderShader.SetBuffer(k, ShaderIDs.MaterialTable,  res.MaterialTable);
                cellRenderShader.SetTexture(k, ShaderIDs.ColorTarget,   res.ColorTarget);
            }

            bloom.Resize(res.GridSize);
            needsFullRedraw = true;
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (!RenderFrame(destination)) Graphics.Blit(source, destination);
        }

        public bool RenderFrame(RenderTexture destination)
        {
            var res = simulation != null ? simulation.Resources : null;
            if (res == null || bloom == null) return false;

            var settings = simulation.Settings;
            cellRenderShader.SetFloat(ShaderIDs.Time, Time.time);

            if (needsFullRedraw)
            {
                cellRenderShader.Dispatch(kRenderFull,
                    ComputeUtils.Groups(res.GridSize.x, 8),
                    ComputeUtils.Groups(res.GridSize.y, 8), 1);
                needsFullRedraw = false;
            }
            else
            {
                simulation.BuildActiveChunkList();
                cellRenderShader.DispatchIndirect(kRenderChunks, res.IndirectArgs, 0);
            }

            if (settings.showChunkOverlay)
            {
                cellRenderShader.Dispatch(kOverlay,
                    ComputeUtils.Groups(res.GridSize.x, 8),
                    ComputeUtils.Groups(res.GridSize.y, 8), 1);
                needsFullRedraw = true;
            }

            bloom.Render(res.ColorTarget, res.PresentTarget, settings, Time.time);

            Graphics.Blit(res.PresentTarget, destination);
            return true;
        }

        public void RequestFullRedraw() => needsFullRedraw = true;
    }
}
