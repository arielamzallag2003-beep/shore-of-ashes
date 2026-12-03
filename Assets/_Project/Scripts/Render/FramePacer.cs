using ShoreOfAshes.Core;
using UnityEngine;

namespace ShoreOfAshes.Render
{
    public interface IPacedView
    {
        float DynamicScale { get; }
    }

    public sealed class FramePacer : IPacedView
    {
        private FrameCap? appliedCap;
        private int savedTargetFrameRate, savedVSyncCount;
        private float dynamicScale = 1f;
        private float smoothedCostMs;
        private int   overBudgetFrames, underBudgetFrames;
        private readonly FrameTiming[] timings = new FrameTiming[1];

        public float DynamicScale => dynamicScale;
        public float FrameBudgetMs { get; private set; } = 1000f / 60f;
        public bool HasGpuTiming { get; private set; }

        public void Tick(SimulationSettings settings)
        {
            if (settings == null) return;
            ApplyFrameCap(settings.frameCap);
            UpdateAdaptiveScale(settings.adaptiveResolution);
        }

        private void ApplyFrameCap(FrameCap cap)
        {
            float refresh = (float)Screen.currentResolution.refreshRateRatio.value;
            if (refresh < 24f) refresh = 60f;

            FrameBudgetMs = 1000f / (cap switch
            {
                FrameCap.Fps30  => 30f,
                FrameCap.Fps60  => 60f,
                FrameCap.Fps120 => 120f,
                FrameCap.VSync  => refresh,
                _               => 60f,
            });

            if (appliedCap == cap) return;
            if (appliedCap == null)
            {
                savedTargetFrameRate = Application.targetFrameRate;
                savedVSyncCount      = QualitySettings.vSyncCount;
            }
            appliedCap = cap;

            QualitySettings.vSyncCount  = cap == FrameCap.VSync ? 1 : 0;
            Application.targetFrameRate = cap switch
            {
                FrameCap.Fps30  => 30,
                FrameCap.Fps60  => 60,
                FrameCap.Fps120 => 120,
                _               => -1,
            };
        }

        public void Restore()
        {
            if (appliedCap == null) return;
            Application.targetFrameRate = savedTargetFrameRate;
            QualitySettings.vSyncCount  = savedVSyncCount;
            appliedCap = null;
        }

        private void UpdateAdaptiveScale(bool enabled)
        {
            if (!enabled) { dynamicScale = 1f; overBudgetFrames = underBudgetFrames = 0; return; }

            FrameTimingManager.CaptureFrameTimings();
            HasGpuTiming = FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0.0;

            float cost = HasGpuTiming ? (float)timings[0].gpuFrameTime
                                      : Time.unscaledDeltaTime * 1000f;
            smoothedCostMs = Mathf.Lerp(smoothedCostMs <= 0f ? cost : smoothedCostMs, cost, 0.1f);

            float budget = FrameBudgetMs;
            float over   = HasGpuTiming ? 0.85f : 1.15f;
            float under  = HasGpuTiming ? 0.55f : 1.02f;
            int   patienceUp = HasGpuTiming ? 120 : 600;

            overBudgetFrames  = smoothedCostMs > budget * over  ? overBudgetFrames + 1  : 0;
            underBudgetFrames = smoothedCostMs < budget * under ? underBudgetFrames + 1 : 0;

            if (overBudgetFrames >= 20 && dynamicScale > 0.5f)
            {
                dynamicScale = Mathf.Max(0.5f, dynamicScale - 0.1f);
                overBudgetFrames = underBudgetFrames = 0;
            }
            else if (underBudgetFrames >= patienceUp && dynamicScale < 1f)
            {
                dynamicScale = Mathf.Min(1f, dynamicScale + 0.05f);
                overBudgetFrames = underBudgetFrames = 0;
            }
        }
    }

    public static class PresentRegistry
    {
        private static object owner;
        public static RenderTexture Current { get; private set; }

        public static void Publish(object source, RenderTexture texture)
        {
            owner   = source;
            Current = texture;
        }

        public static void Withdraw(object source)
        {
            if (owner != source) return;
            owner   = null;
            Current = null;
        }
    }
}
