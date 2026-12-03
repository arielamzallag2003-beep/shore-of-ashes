using ShoreOfAshes.Core;
using ShoreOfAshes.Sim;
using ShoreOfAshes.Utils;
using UnityEngine;

namespace ShoreOfAshes.Render
{
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class SimRenderer2D : MonoBehaviour, IPacedView
    {
        [SerializeField] private ComputeShader render2DShader;
        [SerializeField] private ComputeShader bloomShader;
        [SerializeField] private SandSimulation2D simulation;

        private BloomChain    bloom;
        private RenderTexture colorTarget;
        private RenderTexture presentTarget;
        private Vector2Int    targetSize;
        private int           kRender;
        private Camera        cam;

        private readonly FramePacer pacer = new FramePacer();
        public float DynamicScale => pacer.DynamicScale;

        public const float MinZoom = 0.6f;
        public const float MaxZoom = 14f;

        public Vector2 ViewCenter { get; private set; }
        public float   Zoom       { get; private set; } = 1f;

        private bool    cursorActive;
        private Vector2 cursorCell;
        private float   cursorRadius;
        private Color   cursorColor = Color.white;

        public RenderTexture PresentTexture => presentTarget;

        private void OnEnable()  => Initialize();
        private void OnDisable() => Shutdown();

        public void Initialize()
        {
            if (bloom != null) Shutdown();
            cam = GetComponent<Camera>();
            if (simulation == null) simulation = FindAnyObjectByType<SandSimulation2D>();
            if (render2DShader == null || bloomShader == null || simulation == null)
            {
                Debug.LogError("[SimRenderer2D] Missing compute shader or simulation reference.", this);
                enabled = false;
                return;
            }

            kRender = render2DShader.FindKernel("KRender2D");
            bloom   = new BloomChain(bloomShader);

            simulation.Reallocated += OnReallocated;
            OnReallocated();

            cam.clearFlags      = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.cullingMask     = 0;
        }

        public void Shutdown()
        {
            PresentRegistry.Withdraw(this);
            pacer.Restore();
            if (simulation != null) simulation.Reallocated -= OnReallocated;
            bloom?.Dispose();
            bloom = null;
            ComputeUtils.Release(ref colorTarget);
            ComputeUtils.Release(ref presentTarget);
            targetSize = Vector2Int.zero;
        }

        private void OnReallocated()
        {
            var res = simulation.Resources;
            if (res == null) return;

            res.SetGridConstants(render2DShader);
            render2DShader.SetBuffer(kRender, ShaderIDs.Cells,         res.Cells);
            render2DShader.SetBuffer(kRender, ShaderIDs.ChunkWake,     res.ChunkWake);
            render2DShader.SetBuffer(kRender, ShaderIDs.MaterialTable, res.MaterialTable);
            ResetView();
        }

        private Vector2 Grid => simulation != null && simulation.Resources != null
                                ? (Vector2)simulation.Resources.GridSize : Vector2.one;

        public void ResetView()
        {
            ViewCenter = Grid * 0.5f;
            Zoom = 1f;
        }

        private float ScaleFor(Vector2 target)
        {
            Vector2 g = Grid;
            return Mathf.Min(target.x / g.x, target.y / g.y) * 0.96f * Zoom;
        }

        private Vector2 ScreenPixels => cam != null ? new Vector2(cam.pixelWidth, cam.pixelHeight)
                                                    : new Vector2(Screen.width, Screen.height);

        public Vector2 ScreenToCell(Vector2 screen)
        {
            Vector2 px = ScreenPixels;
            return (screen - px * 0.5f) / ScaleFor(px) + ViewCenter;
        }

        public void ZoomAt(Vector2 screen, float factor)
        {
            Vector2 before = ScreenToCell(screen);
            Zoom = Mathf.Clamp(Zoom * factor, MinZoom, MaxZoom);
            Vector2 after = ScreenToCell(screen);
            ViewCenter += before - after;
            ClampView();
        }

        public void Pan(Vector2 screenDelta)
        {
            ViewCenter -= screenDelta / ScaleFor(ScreenPixels);
            ClampView();
        }

        private void ClampView()
        {
            Vector2 g = Grid;
            ViewCenter = new Vector2(Mathf.Clamp(ViewCenter.x, 0f, g.x), Mathf.Clamp(ViewCenter.y, 0f, g.y));
        }

        public void SetCursor(bool active, Vector2 cell, float radius, Color color)
        {
            cursorActive = active;
            cursorCell   = cell;
            cursorRadius = radius;
            cursorColor  = color;
        }

        private void EnsureTargets(int width, int height)
        {
            var wanted = new Vector2Int(Mathf.Max(1, width), Mathf.Max(1, height));
            if (wanted == targetSize && colorTarget != null) return;

            ComputeUtils.Release(ref colorTarget);
            ComputeUtils.Release(ref presentTarget);

            targetSize    = wanted;
            colorTarget   = ComputeUtils.CreateTarget(wanted.x, wanted.y, "SOA2D_Color");
            presentTarget = ComputeUtils.CreateTarget(wanted.x, wanted.y, "SOA2D_Present", RenderTextureFormat.ARGB32);
            presentTarget.filterMode = FilterMode.Bilinear;
            bloom.Resize(wanted);
        }

        private void LateUpdate()
        {
            var settings = simulation != null ? simulation.Settings : null;
            pacer.Tick(settings);

            Vector2 px = ScreenPixels;
            float scale = settings != null ? Mathf.Clamp(settings.renderScale * pacer.DynamicScale, 0.25f, 1f) : 1f;
            bool  flip  = settings != null && settings.flipPresentation;

            if (RenderToPresent(Mathf.Max(64, Mathf.RoundToInt(px.x * scale)),
                                Mathf.Max(64, Mathf.RoundToInt(px.y * scale)), flip))
                PresentRegistry.Publish(this, presentTarget);
        }

        public bool RenderToPresent(int width, int height, bool flipY = false)
        {
            var res = simulation != null ? simulation.Resources : null;
            if (res == null || bloom == null) return false;

            EnsureTargets(width, height);
            var settings = simulation.Settings;
            var cs = render2DShader;

            ComputeUtils.SetInts(cs, ShaderIDs.ScreenSize, targetSize.x, targetSize.y);
            cs.SetVector(ShaderIDs.ViewCenter, ViewCenter);
            cs.SetFloat(ShaderIDs.ViewScale, ScaleFor(targetSize));
            cs.SetFloat(ShaderIDs.ViewZoom, Zoom);
            cs.SetInt(ShaderIDs.FlipY, flipY ? 1 : 0);
            cs.SetInt(ShaderIDs.ShowOverlay, settings.showChunkOverlay ? 1 : 0);
            cs.SetInt(ShaderIDs.CursorActive, cursorActive ? 1 : 0);
            cs.SetVector(ShaderIDs.CursorCell, cursorCell);
            cs.SetFloat(ShaderIDs.CursorRadius, cursorRadius);
            cs.SetVector(ShaderIDs.CursorColor, cursorColor.linear);
            cs.SetFloat(ShaderIDs.Time, RenderClock.Now);
            cs.SetInt(ShaderIDs.AmbientTemp, settings.AmbientLevel);
            cs.SetTexture(kRender, ShaderIDs.ColorTarget, colorTarget);

            cs.Dispatch(kRender, ComputeUtils.Groups(targetSize.x, 8), ComputeUtils.Groups(targetSize.y, 8), 1);

            bloom.Render(colorTarget, presentTarget, settings, RenderClock.Now);
            return true;
        }

        public bool RenderFrame(RenderTexture destination)
        {
            if (!RenderToPresent(destination.width, destination.height, false)) return false;
            Graphics.Blit(presentTarget, destination);
            return true;
        }
    }
}
