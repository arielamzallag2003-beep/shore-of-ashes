using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace ShoreOfAshes.Render
{
    public sealed class SimPresentFeature : ScriptableRendererFeature
    {
        private sealed class PresentPass : ScriptableRenderPass
        {
            private RTHandle imported;

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                RenderTexture src = PresentRegistry.Current;
                if (src == null) return;

                if (imported == null || imported.rt != src)
                {
                    imported?.Release();
                    imported = RTHandles.Alloc(src);
                }

                var resources = frameData.Get<UniversalResourceData>();
                TextureHandle source      = renderGraph.ImportTexture(imported);
                TextureHandle destination = resources.activeColorTexture;

                if (!source.IsValid() || !destination.IsValid()) return;

                renderGraph.AddBlitPass(source, destination, Vector2.one, Vector2.zero,
                                        passName: "Shore of Ashes present");
            }

            public void Dispose()
            {
                imported?.Release();
                imported = null;
            }
        }

        private PresentPass pass;

        public override void Create()
        {
            pass = new PresentPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques,
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (PresentRegistry.Current == null || pass == null) return;
            if (renderingData.cameraData.cameraType != CameraType.Game) return;
            renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing)
        {
            pass?.Dispose();
            pass = null;
        }
    }
}
