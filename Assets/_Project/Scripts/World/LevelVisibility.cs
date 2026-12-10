using System;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Shows a building one storey at a time, the usual way for a top-down camera. While the player
    /// is inside on floor N, everything above floor N (upper floors, roofs) is hidden so the
    /// camera can look in. Outside, the whole building is shown. Colliders always stay active.
    /// </summary>
    public class LevelVisibility : MonoBehaviour
    {
        [Serializable]
        public class Group
        {
            public Transform root;
            [Tooltip("Storey this group belongs to: 0 = ground floor, 1 = first upper floor or a roof at that height.")]
            public int level;
            [NonSerialized] public Renderer[] renderers;
        }

        public Transform viewer;
        [Tooltip("Height of one storey, matching FogOfWar.levelHeight.")]
        public float levelHeight = 2.6f;
        public Group[] groups;
        [Tooltip("Floor plan of the building's inside (x, z, width, depth). Outside these, everything is shown.")]
        public Rect[] footprint;

        int _shownUpTo = int.MinValue;

        /// <summary>Storey the viewer is on right now.</summary>
        public int CurrentLevel { get; private set; }
        public bool ViewerInside { get; private set; }

        void Start()
        {
            foreach (var g in groups) g.renderers = g.root ? g.root.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            Refresh(true);
        }

        void LateUpdate() => Refresh(false);

        void Refresh(bool force)
        {
            if (!viewer) return;
            Vector3 p = viewer.position;
            CurrentLevel = Mathf.Max(0, Mathf.FloorToInt((p.y + 0.5f) / levelHeight));
            ViewerInside = false;
            var xz = new Vector2(p.x, p.z);
            foreach (var r in footprint) if (r.Contains(xz)) { ViewerInside = true; break; }
            int upTo = ViewerInside ? CurrentLevel : int.MaxValue;
            if (!force && upTo == _shownUpTo) return;
            _shownUpTo = upTo;
            foreach (var g in groups)
            {
                bool show = g.level <= upTo;
                foreach (var r in g.renderers) if (r) r.enabled = show;
            }
        }
    }
}
