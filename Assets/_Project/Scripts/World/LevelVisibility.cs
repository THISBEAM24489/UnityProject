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
            [NonSerialized] public bool[] dissolves;   // material has _Dissolve (FogLit); others fade through a transparent copy
            [NonSerialized] public Material[][] originals;   // non-FogLit renderers: their own materials, while faded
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
        public float dissolveTime = 0.4f;
        [Tooltip("Light probes stop at the ground floor's ceiling, so anything above it gets wildly over-bright light from extrapolated probes. Upper storeys' unbaked renderers, and the viewer while upstairs, use the scene ambient instead.")]
        public bool upperFloorsUseAmbient = true;
        Renderer[] _viewerRenderers;
        UnityEngine.Rendering.LightProbeUsage[] _viewerProbeUsage;
        bool _viewerOnAmbient;
        [Tooltip("From outside, the screen-space fog leaves everything above this height over the building's footprint as it is (the roof). 0 = off.")]
        public float roofClearHeight = 2.9f;

        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        static readonly int ClearOnId = Shader.PropertyToID("_FogClearOn");
        static readonly int ClearYId = Shader.PropertyToID("_FogClearY");
        static readonly int ClearRectId = Shader.PropertyToID("_FogClearRect");
        Vector4 _clearRect;
        MaterialPropertyBlock _mpb;
        int _shownUpTo = int.MinValue;

        /// <summary>Renderers faded by a LevelVisibility through material swaps; other faders leave them alone.</summary>
        public static readonly System.Collections.Generic.HashSet<Renderer> Managed = new();

        void OnDestroy()
        {
            if (groups == null) return;
            foreach (var g in groups)
                if (g.renderers != null) foreach (var r in g.renderers) if (r) Managed.Remove(r);
        }

        /// <summary>Storey the viewer is on right now.</summary>
        public int CurrentLevel { get; private set; }
        public bool ViewerInside { get; private set; }

        void Start() => Init();

        void Init()
        {
            _mpb = new MaterialPropertyBlock();
            foreach (var g in groups)
            {
                g.renderers = g.root ? g.root.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                g.shadowModes = new UnityEngine.Rendering.ShadowCastingMode[g.renderers.Length];
                g.dissolves = new bool[g.renderers.Length];
                g.originals = new Material[g.renderers.Length][];
                for (int i = 0; i < g.renderers.Length; i++)
                {
                    var r = g.renderers[i];
                    g.shadowModes[i] = r ? r.shadowCastingMode : default;
                    g.dissolves[i] = r && r.sharedMaterial && r.sharedMaterial.HasProperty(DissolveId);
                    if (r && !g.dissolves[i]) Managed.Add(r);
                    if (r && upperFloorsUseAmbient && g.level >= 1 && (r.lightmapIndex < 0 || r.lightmapIndex >= 65534))
                        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                }
                g.lights = g.root ? g.root.GetComponentsInChildren<Light>(true) : new Light[0];
            }
            if (viewer)
            {
                _viewerRenderers = viewer.GetComponentsInChildren<Renderer>(true);
                _viewerProbeUsage = new UnityEngine.Rendering.LightProbeUsage[_viewerRenderers.Length];
                for (int i = 0; i < _viewerRenderers.Length; i++) _viewerProbeUsage[i] = _viewerRenderers[i].lightProbeUsage;
            }
            Refresh();
            foreach (var g in groups) { g.dissolve = g.level <= _shownUpTo ? 0f : 1f; Apply(g); }
            if (footprint != null && footprint.Length > 0)
            {
                Vector2 mn = footprint[0].min, mx = footprint[0].max;
                foreach (var r in footprint) { mn = Vector2.Min(mn, r.min); mx = Vector2.Max(mx, r.max); }
                _clearRect = new Vector4(mn.x - 0.5f, mn.y - 0.5f, mx.x + 0.5f, mx.y + 0.5f);
            }
        }

        void OnDisable() => Shader.SetGlobalFloat(ClearOnId, 0f);

        void LateUpdate()
        {
            if (_mpb == null || (groups.Length > 0 && groups[0].renderers == null)) Init();   // after a script reload in Play Mode
            Refresh();
            bool ambient = upperFloorsUseAmbient && CurrentLevel >= 1;
            if (ambient != _viewerOnAmbient && _viewerRenderers != null)
            {
                _viewerOnAmbient = ambient;
                for (int i = 0; i < _viewerRenderers.Length; i++)
                    if (_viewerRenderers[i] && _viewerProbeUsage[i] == UnityEngine.Rendering.LightProbeUsage.BlendProbes)
                        _viewerRenderers[i].lightProbeUsage = ambient ? UnityEngine.Rendering.LightProbeUsage.Off : UnityEngine.Rendering.LightProbeUsage.BlendProbes;
            }
            bool clear = roofClearHeight > 0f && !ViewerInside;
            Shader.SetGlobalFloat(ClearOnId, clear ? 1f : 0f);
            if (clear) { Shader.SetGlobalFloat(ClearYId, roofClearHeight); Shader.SetGlobalVector(ClearRectId, _clearRect); }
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
                if (!g.dissolves[i]) { FadeBySwap(g, i, r); continue; }
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(DissolveId, g.dissolve);
                r.SetPropertyBlock(_mpb);
            }
        }

        /// <summary>
        /// Materials without _Dissolve (Synty): during the transition they are swapped to transparent copies and
        /// faded through _BaseColor alpha; fully shown or hidden they get their own materials back and no property
        /// block, so they stay in the SRP batcher.
        /// </summary>
        void FadeBySwap(Group g, int i, Renderer r)
        {
            bool mid = g.dissolve > 0f && g.dissolve < 1f;
            if (mid)
            {
                if (g.originals[i] == null)
                {
                    var mats = r.sharedMaterials;
                    g.originals[i] = mats;
                    var copy = new Material[mats.Length];
                    for (int k = 0; k < mats.Length; k++) copy[k] = SeeThroughMaterials.Of(mats[k]);
                    r.sharedMaterials = copy;
                }
                float t = 1f - g.dissolve;
                SeeThroughMaterials.SetOpacity(r, t * t * (3f - 2f * t), _mpb);   // smoothstep
            }
            else if (g.originals[i] != null)
            {
                r.sharedMaterials = g.originals[i];
                g.originals[i] = null;
                SeeThroughMaterials.Clear(r);
            }
        }
    }
}
