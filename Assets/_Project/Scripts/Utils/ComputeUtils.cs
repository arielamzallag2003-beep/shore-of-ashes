using UnityEngine;

namespace ShoreOfAshes.Utils
{
    public static class ComputeUtils
    {
        private static readonly int[] Int2 = new int[2];
        private static readonly int[] Int3 = new int[3];

        public static void SetInts(ComputeShader cs, int id, int x, int y)
        {
            Int2[0] = x; Int2[1] = y;
            cs.SetInts(id, Int2);
        }

        public static void SetInts(ComputeShader cs, int id, int x, int y, int z)
        {
            Int3[0] = x; Int3[1] = y; Int3[2] = z;
            cs.SetInts(id, Int3);
        }

        public static int Groups(int total, int groupSize)
        {
            return (total + groupSize - 1) / groupSize;
        }

        public static void Release(ref ComputeBuffer buffer)
        {
            if (buffer == null) return;
            buffer.Release();
            buffer = null;
        }

        public static void Release(ref RenderTexture rt)
        {
            if (rt == null) return;
            if (RenderTexture.active == rt) RenderTexture.active = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            rt = null;
        }

        public static RenderTexture CreateTarget(int width, int height, string name,
                                                 RenderTextureFormat format = RenderTextureFormat.ARGBHalf)
        {
            var rt = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
            {
                name              = name,
                enableRandomWrite = true,
                filterMode        = FilterMode.Point,
                wrapMode          = TextureWrapMode.Clamp,
                useMipMap         = false,
                autoGenerateMips  = false,
            };
            rt.Create();
            return rt;
        }
    }
}
