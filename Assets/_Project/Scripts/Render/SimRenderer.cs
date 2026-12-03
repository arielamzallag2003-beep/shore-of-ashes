using ShoreOfAshes.Core;
using ShoreOfAshes.Sim;
using ShoreOfAshes.Utils;
using UnityEngine;

namespace ShoreOfAshes.Render
{
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class SimRenderer : MonoBehaviour, IPacedView
    {
        [SerializeField] private ComputeShader voxelRenderShader;
        [SerializeField] private ComputeShader bloomShader;
        [SerializeField] private SandSimulation simulation;
        [SerializeField] private SolidField solidField;

        [Tooltip("Direction the key light comes FROM.")]
        [SerializeField] private Vector3 lightDirection = new Vector3(0.45f, 0.8f, 0.35f);

        private BloomChain    bloom;
        private RenderTexture colorTarget;
        private RenderTexture presentTarget;
        private Vector2Int    targetSize;
        private int           kRaymarch;
        private Camera        cam;

        private readonly FramePacer pacer = new FramePacer();

        public float DynamicScale => pacer.DynamicScale;

        private bool    cursorActive;
        private Vector3 cursorPos;
        private float   cursorRadius;

        public Camera Cam => cam;

        public RenderTexture PresentTexture => presentTarget;

        private void OnEnable()  => Initialize();
        private void OnDisable() => Shutdown();

        public void Initialize()
        {
            if (bloom != null) Shutdown();
            cam = GetComponent<Camera>();
            if (simulation == null) simulation = FindAnyObjectByType<SandSimulation>();
            if (solidField == null) solidField = FindAnyObjectByType<SolidField>();
            if (voxelRenderShader == null || bloomShader == null || simulation == null)
            {
                Debug.LogError("[SimRenderer] Missing compute shader or simulation reference.", this);
                enabled = false;
                return;
            }

            kRaymarch = voxelRenderShader.FindKernel("KRaymarch");
            bloom = new BloomChain(bloomShader);

            simulation.Reallocated += OnSimulationReallocated;
            OnSimulationReallocated();

            cam.clearFlags      = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.cullingMask     = 0;
        }

        public void Shutdown()
        {
            PresentRegistry.Withdraw(this);
            pacer.Restore();
            if (simulation != null) simulation.Reallocated -= OnSimulationReallocated;
            bloom?.Dispose();
            bloom = null;
            ComputeUtils.Release(ref colorTarget);
            ComputeUtils.Release(ref presentTarget);
            targetSize = Vector2Int.zero;
        }

        private void OnSimulationReallocated()
        {
            var res = simulation.Resources;
            if (res == null) return;

            res.SetGridConstants(voxelRenderShader);
            voxelRenderShader.SetBuffer(kRaymarch, ShaderIDs.Cells,          res.Cells);
            voxelRenderShader.SetBuffer(kRaymarch, ShaderIDs.ChunkOccupancy, res.ChunkOccupancy);
            voxelRenderShader.SetBuffer(kRaymarch, ShaderIDs.ChunkWake,      res.ChunkWake);
            voxelRenderShader.SetBuffer(kRaymarch, ShaderIDs.MaterialTable,  res.MaterialTable);

            voxelRenderShader.SetBuffer(kRaymarch, ShaderIDs.Solids,          res.Solids);
        }

        private void EnsureTargets(int width, int height)
        {
            var wanted = new Vector2Int(Mathf.Max(1, width), Mathf.Max(1, height));
            if (wanted == targetSize && colorTarget != null) return;

            ComputeUtils.Release(ref colorTarget);
            ComputeUtils.Release(ref presentTarget);

            targetSize    = wanted;
            colorTarget   = ComputeUtils.CreateTarget(wanted.x, wanted.y, "SOA_Color");
            presentTarget = ComputeUtils.CreateTarget(wanted.x, wanted.y, "SOA_Present",
                                                      RenderTextureFormat.ARGB32);
            presentTarget.filterMode = FilterMode.Bilinear;
            bloom.Resize(wanted);
        }

        private void LateUpdate()
        {
            bool flip = simulation != null && simulation.Settings != null
                        && simulation.Settings.flipPresentation;

            int w = cam != null ? cam.pixelWidth  : Screen.width;
            int h = cam != null ? cam.pixelHeight : Screen.height;

            var settings = simulation != null ? simulation.Settings : null;
            pacer.Tick(settings);

            float scale = settings != null
                          ? Mathf.Clamp(settings.renderScale * pacer.DynamicScale, 0.25f, 1f) : 1f;

            if (RenderToPresent(Mathf.Max(64, Mathf.RoundToInt(w * scale)),
                                Mathf.Max(64, Mathf.RoundToInt(h * scale)),
                                flip))
                PresentRegistry.Publish(this, presentTarget);
        }

        public bool RenderToPresent(int width, int height, bool flipY = false)
        {
            var res = simulation != null ? simulation.Resources : null;
            if (res == null || bloom == null || cam == null) return false;

            EnsureTargets(width, height);

            var settings = simulation.Settings;
            var cs = voxelRenderShader;

            float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float aspect  = (float)targetSize.x / targetSize.y;

            ComputeUtils.SetInts(cs, ShaderIDs.ScreenSize, targetSize.x, targetSize.y);
            cs.SetVector(ShaderIDs.CamPos,     cam.transform.position);
            cs.SetVector(ShaderIDs.CamForward, cam.transform.forward);
            cs.SetVector(ShaderIDs.CamRight,   cam.transform.right * tanHalf * aspect);
            cs.SetVector(ShaderIDs.CamUp,      cam.transform.up * tanHalf);
            cs.SetVector(ShaderIDs.LightDir,   lightDirection.normalized);
            cs.SetInt(ShaderIDs.Shadows,      settings.shadows ? 1 : 0);
            cs.SetInt(ShaderIDs.FlipY,        flipY ? 1 : 0);
            cs.SetFloat(ShaderIDs.Time,       RenderClock.Now);
            cs.SetInt(ShaderIDs.ShowOverlay,  settings.showChunkOverlay ? 1 : 0);

            cs.SetInt(ShaderIDs.CursorActive, cursorActive ? 1 : 0);
            if (cursorActive)
            {
                cs.SetVector(ShaderIDs.CursorPos, cursorPos);
                cs.SetFloat(ShaderIDs.CursorRadius, cursorRadius);
            }
            cs.SetTexture(kRaymarch, ShaderIDs.ColorTarget, colorTarget);

            if (solidField != null) solidField.BindToRenderer(cs, kRaymarch);
            else                    cs.SetInt(ShaderIDs.SolidCount, 0);

            cs.Dispatch(kRaymarch,
                ComputeUtils.Groups(targetSize.x, 8),
                ComputeUtils.Groups(targetSize.y, 8), 1);

            bloom.Render(colorTarget, presentTarget, settings, RenderClock.Now);
            return true;
        }

        public bool RenderFrame(RenderTexture destination)
        {
            int w = destination != null ? destination.width  : Screen.width;
            int h = destination != null ? destination.height : Screen.height;
            if (!RenderToPresent(w, h, false)) return false;

            Graphics.Blit(presentTarget, destination);
            return true;
        }

        public void SetCursor(bool active, Vector3 cellPosition, float radius)
        {
            cursorActive = active;
            cursorPos    = cellPosition;
            cursorRadius = radius;
        }

        public Ray ScreenRay(Vector2 screenPoint)
        {
            if (cam == null) cam = GetComponent<Camera>();
            return cam.ScreenPointToRay(screenPoint);
        }
    }
}
