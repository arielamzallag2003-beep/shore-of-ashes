using UnityEngine;

namespace ShoreOfAshes.Render
{
    public static class RenderClock
    {
        public static float Override = -1f;

        public static float Now => Override >= 0f ? Override : Time.time;
    }
}
