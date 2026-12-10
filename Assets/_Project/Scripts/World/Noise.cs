using System;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Game-wide sound events: footsteps, doors, later gunshots and explosions. Anything that makes
    /// a sound calls Emit; listeners (noise markers on the HUD, later enemy hearing) subscribe.
    /// </summary>
    public static class Noise
    {
        /// <summary>position, radius it can be heard within, source (may be null).</summary>
        public static event Action<Vector3, float, Transform> Emitted;

        public static void Emit(Vector3 position, float radius, Transform source = null)
            => Emitted?.Invoke(position, radius, source);
    }
}
