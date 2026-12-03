using UnityEngine;

namespace ShoreOfAshes.Sim
{
    public sealed class BrushStroke
    {
        private const int   History = 8;
        private const float Margin  = 2.5f;

        private readonly Vector3[] recent = new Vector3[History];
        private int recentCount, recentHead;

        public bool  Active { get; private set; }
        public bool  Erase  { get; private set; }
        public float Depth  { get; private set; }

        public void End()
        {
            Active      = false;
            recentCount = 0;
        }

        public bool Next(Ray ray, bool hasPick, Vector3 pick, bool pickOnSurface,
                         bool erase, bool cursorMoved, float radius, out Vector3 target)
        {
            if (Active && erase != Erase) End();

            if (!Active)
            {
                target = default;
                if (!hasPick) return false;

                Active      = true;
                Erase       = erase;
                Depth       = Vector3.Dot(pick - ray.origin, ray.direction);
                recentCount = 0;
            }
            else if (hasPick && pickOnSurface && !IsOwnWork(pick, radius))
            {
                float pickDepth = Vector3.Dot(pick - ray.origin, ray.direction);
                if (pickDepth > Depth || cursorMoved) Depth = pickDepth;
            }

            target = ray.origin + ray.direction * Depth;

            recent[recentHead] = target;
            recentHead  = (recentHead + 1) % History;
            recentCount = Mathf.Min(recentCount + 1, History);
            return true;
        }

        private bool IsOwnWork(Vector3 p, float radius)
        {
            float reach = radius + Margin;
            float r2    = reach * reach;
            for (int i = 0; i < recentCount; i++)
                if ((recent[i] - p).sqrMagnitude <= r2) return true;
            return false;
        }
    }
}
