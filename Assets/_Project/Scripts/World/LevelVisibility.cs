using System;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Shows a building one storey at a time, the usual way for a top-down camera. While the player
    /// is inside on floor N, everything above floor N (upper floors, roofs) is cut away so the
    /// camera can look in. Outside, the whole building is shown. The cut is a short dithered
    /// dissolve (Survival/FogLit's _Dissolve), and it starts as you reach the door: the footprint
    /// is widened by entryMargin. Colliders always stay active.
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
            [NonSerialized] public UnityEngine.Rendering.ShadowCastingMode[] shadowModes;
            [NonSerialized] public bool[] dissolves;   // material has _Dissolve (FogLit); others just switch off
            [NonSerialized] public Light[] lights;
            [NonSerialized] public float dissolve;   // 0 = shown, 1 = gone
        }

        public Transform viewer;
        [Tooltip("Height of one storey, matching FogOfWar.levelHeight.")]
        public float levelHeight = 2.6f;
        public Group[] groups;
        [Tooltip("Floor plan of the building's inside (x, z, width, depth). Outside these, everything is shown.")]
        public Rect[] footprint;
        [Tooltip("The cut starts this far outside the walls, so the roof is gone as you reach the door.")]
        public float entryMargin = 0.6f;
        [Tooltip("Seconds the dissolve takes.")]
        public float dissolveTime = 0.25f;

        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        MaterialPropertyBlock _mpb;
        int _shownUpTo = int.MinValue;

        /// <summary>Storey the viewer is on right now.</summary>
        public int CurrentLevel { get; private set; }
        public bool ViewerInside { get; private set; }

        void Start()
        {
            _mpb = new MaterialPropertyBlock();
            foreach (var g in groups)
            {
                g.renderers = g.root ? g.root.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                g.shadowModes = new UnityEngine.Rendering.ShadowCastingMode[g.renderers.Length];
                g.dissolves = new bool[g.renderers.Length];
                for (int i = 0; i < g.renderers.Length; i++)
                {
                    var r = g.renderers[i];
                    g.shadowModes[i] = r ? r.shadowCastingMode : default;
                    g.dissolves[i] = r && r.sharedMaterial && r.sharedMaterial.HasProperty(DissolveId);
                }
                g.lights = g.root ? g.root.GetComponentsInChildren<Light>(true) : new Light[0];
            }
            Refresh();
            foreach (var g in groups) { g.dissolve = g.level <= _shownUpTo ? 0f : 1f; Apply(g); }
        }

        void LateUpdate()
        {
            Refresh();
            float step = Time.deltaTime / Mathf.Max(0.01f, dissolveTime);
            foreach (var g in groups)
            {
                float target = g.level <= _shownUpTo ? 0f : 1f;
                if (Mathf.Approximately(g.dissolve, target)) continue;
                g.dissolve = Mathf.MoveTowards(g.dissolve, target, step);
                Apply(g);
            }
        }

        void Refresh()
        {
            if (!viewer) return;
            Vector3 p = viewer.position;
            CurrentLevel = Mathf.Max(0, Mathf.FloorToInt((p.y + 0.5f) / levelHeight));
            ViewerInside = false;
            var xz = new Vector2(p.x, p.z);
            foreach (var r in footprint)
            {
                var grown = new Rect(r.x - entryMargin, r.y - entryMargin, r.width + entryMargin * 2f, r.height + entryMargin * 2f);
                if (grown.Contains(xz)) { ViewerInside = true; break; }
            }
            _shownUpTo = ViewerInside ? CurrentLevel : int.MaxValue;
        }

        void Apply(Group g)
        {
            bool visible = g.dissolve < 1f;
            foreach (var l in g.lights) if (l) l.enabled = visible;
            for (int i = 0; i < g.renderers.Length; i++)
            {
                var r = g.renderers[i];
                if (!r) continue;
                // A cut-away storey or roof is not drawn but still casts its shadow (shaded interiors).
                var mode = g.shadowModes[i];
                r.shadowCastingMode = visible || mode == UnityEngine.Rendering.ShadowCastingMode.Off
                    ? mode : UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                r.enabled = visible || mode != UnityEngine.Rendering.ShadowCastingMode.Off;
                if (!g.dissolves[i]) continue;   // a property block would take it out of the SRP batcher
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(DissolveId, g.dissolve);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
