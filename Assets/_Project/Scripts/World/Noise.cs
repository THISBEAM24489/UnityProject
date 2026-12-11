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
        public enum Kind { Footstep, Door, Gunshot }

        /// <summary>position, radius, source (may be null), kind.</summary>
        public static event Action<Vector3, float, Transform, Kind> EmittedKind;

        /// <summary>position, radius it can be heard within, source (may be null).</summary>
        public static event Action<Vector3, float, Transform> Emitted;

        public static void Emit(Vector3 position, float radius, Transform source = null)
            => Emit(position, radius, source, Kind.Footstep);

        public static void Emit(Vector3 position, float radius, Transform source, Kind kind)
        {
            Emitted?.Invoke(position, radius, source);
            EmittedKind?.Invoke(position, radius, source, kind);
        }
    }
}
