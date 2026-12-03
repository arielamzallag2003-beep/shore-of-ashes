using System;
using ShoreOfAshes.Core;
using ShoreOfAshes.Utils;
using UnityEngine;

namespace ShoreOfAshes.Render
{
    public sealed class BloomChain : IDisposable
    {
        private const int Levels = 5;

        private readonly ComputeShader cs;
        private readonly int kBright, kDown, kUp, kComposite;

        private RenderTexture[] down = Array.Empty<RenderTexture>();
        private RenderTexture[] up   = Array.Empty<RenderTexture>();
        private Vector2Int size;

        public BloomChain(ComputeShader shader)
        {
            cs         = shader;
            kBright    = cs.FindKernel("KBrightPass");
            kDown      = cs.FindKernel("KDownsample");
            kUp        = cs.FindKernel("KUpsample");
            kComposite = cs.FindKernel("KComposite");
        }

        public void Resize(Vector2Int fullSize)
        {
            if (size == fullSize && down.Length == Levels) return;
            ReleaseMips();

            size = fullSize;
            down = new RenderTexture[Levels];
            up   = new RenderTexture[Levels - 1];

            for (int i = 0; i < Levels; i++)
            {
                int w = Mathf.Max(1, fullSize.x >> (i + 1));
                int h = Mathf.Max(1, fullSize.y >> (i + 1));
                down[i] = ComputeUtils.CreateTarget(w, h, $"SOA_BloomDown{i}");
                if (i < Levels - 1) up[i] = ComputeUtils.CreateTarget(w, h, $"SOA_BloomUp{i}");
            }
        }

        public void Render(RenderTexture scene, RenderTexture destination,
                           SimulationSettings settings, float time)
        {
            if (down.Length != Levels) return;

            cs.SetFloat(ShaderIDs.BloomThreshold, settings.bloomThreshold);
            cs.SetFloat(ShaderIDs.BloomIntensity, settings.bloomIntensity);
            cs.SetFloat(ShaderIDs.HeatHaze,       settings.heatHaze);
            cs.SetFloat(ShaderIDs.Grain,          settings.grain);
            cs.SetFloat(ShaderIDs.Vignette,       settings.vignette);
            cs.SetFloat(ShaderIDs.Time,           time);

            Pass(kBright, scene, down[0]);

            for (int i = 0; i < Levels - 1; i++) Pass(kDown, down[i], down[i + 1]);

            for (int i = Levels - 2; i >= 0; i--)
            {
                RenderTexture src = (i == Levels - 2) ? down[Levels - 1] : up[i + 1];
                Pass(kUp, src, up[i], down[i]);
            }

            cs.SetTexture(kComposite, ShaderIDs.Source,      scene);
            cs.SetTexture(kComposite, ShaderIDs.BloomTex,    up[0]);
            cs.SetTexture(kComposite, ShaderIDs.Destination, destination);
            ComputeUtils.SetInts(cs, ShaderIDs.SrcSize, scene.width, scene.height);
            ComputeUtils.SetInts(cs, ShaderIDs.DstSize, destination.width, destination.height);
            cs.Dispatch(kComposite,
                ComputeUtils.Groups(destination.width, 8),
                ComputeUtils.Groups(destination.height, 8), 1);
        }

        private void Pass(int kernel, RenderTexture src, RenderTexture dst, RenderTexture add = null)
        {
            cs.SetTexture(kernel, ShaderIDs.Source,      src);
            cs.SetTexture(kernel, ShaderIDs.Destination, dst);
            if (add != null) cs.SetTexture(kernel, ShaderIDs.BloomTex, add);
            ComputeUtils.SetInts(cs, ShaderIDs.SrcSize, src.width, src.height);
            ComputeUtils.SetInts(cs, ShaderIDs.DstSize, dst.width, dst.height);
            cs.Dispatch(kernel,
                ComputeUtils.Groups(dst.width, 8),
                ComputeUtils.Groups(dst.height, 8), 1);
        }

        private void ReleaseMips()
        {
            for (int i = 0; i < down.Length; i++) ComputeUtils.Release(ref down[i]);
            for (int i = 0; i < up.Length; i++)   ComputeUtils.Release(ref up[i]);
            down = Array.Empty<RenderTexture>();
            up   = Array.Empty<RenderTexture>();
        }

        public void Dispose() => ReleaseMips();
    }
}
