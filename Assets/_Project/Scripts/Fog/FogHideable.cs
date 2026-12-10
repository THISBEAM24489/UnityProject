using UnityEngine;

namespace Survival.Fog
{
    /// <summary>
    /// Hides an object's renderers when the player cannot see it.
    /// - Dynamic (enemies, anything that moves): visible only while in sight.
    /// - Static (loot, items): appears once seen and then stays where it was last seen; the fog
    ///   shader keeps it dim while it is only remembered.
    /// </summary>
    public class FogHideable : MonoBehaviour
    {
        public enum Mode { Dynamic, Static }

        public Mode mode = Mode.Dynamic;
        [Tooltip("Visibility (0..1) needed to count as seen. Peripheral vision gives 0.6.")]
        [Range(0.05f, 1f)] public float threshold = 0.5f;
        [Tooltip("Height above the pivot used as the point that must be seen.")]
        public float checkHeight = 0.5f;

        FogOfWar _fog;
        Renderer[] _renderers;
        bool _shown = true;
        bool _everSeen;

        public bool IsSeen { get; private set; }

        void Start()
        {
            _fog = FindFirstObjectByType<FogOfWar>();
            _renderers = GetComponentsInChildren<Renderer>(true);
            Set(false);
        }

        void LateUpdate()
        {
            if (!_fog) { Set(true); return; }
            IsSeen = _fog.InSight(transform.position + Vector3.up * checkHeight) >= threshold;
            if (IsSeen) _everSeen = true;
            Set(mode == Mode.Dynamic ? IsSeen : _everSeen);
        }

        void Set(bool show)
        {
            if (show == _shown) return;
            _shown = show;
            foreach (var r in _renderers) if (r) r.enabled = show;
        }
    }
}
