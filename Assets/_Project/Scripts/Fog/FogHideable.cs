using UnityEngine;

namespace Survival.Fog
{
    /// <summary>
    /// Hides an object's renderers when the player cannot see it.
    /// - Dynamic (enemies, anything that moves): visible only while in sight.
    /// - Static (loot, items): appears once seen and stays while its spot is remembered; the fog
    ///   shader keeps it dim. It hides again once the memory of that spot fades out.
    /// </summary>
    public class FogHideable : MonoBehaviour
    {
        public enum Mode { Dynamic, Static }

        public Mode mode = Mode.Dynamic;
        [Tooltip("Visibility (0..1) needed to count as seen. Peripheral vision gives 0.6.")]
        [Range(0.05f, 1f)] public float threshold = 0.5f;
        [Tooltip("Height above the pivot used as the point that must be seen.")]
        public float checkHeight = 0.5f;
        [Tooltip("Top of the object (head). Seen if either this or checkHeight has a clear sight line. Below checkHeight = not used.")]
        public float topHeight = -1f;

        [Tooltip("Seconds a dynamic object takes to dissolve in or out at the edge of sight (0 = instant).")]
        public float dissolveTime = 0.15f;

        [Header("Last-seen ghost (dynamic objects)")]
        [Tooltip("When this goes out of sight, leave a faint ghost where it was last seen. Empty = no ghost.")]
        public Material ghostMaterial;
        [Tooltip("Seconds the ghost takes to fade out.")]
        public float ghostTime = 3f;
        [Tooltip("Seconds to fade out once the player looks at the ghost's spot and it is not there.")]
        public float ghostClearTime = 0.35f;

        GameObject _ghost;
        Renderer[] _ghostRenderers;
        float _ghostAge, _ghostLife;
        Vector3 _ghostPos;
        MaterialPropertyBlock _ghostMpb;
        static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>True while a last-seen ghost is shown (for tests).</summary>
        public bool GhostVisible => _ghost && _ghost.activeSelf;

        FogOfWar _fog;
        Renderer[] _renderers;
        bool _shown = true;
        bool _everSeen;

        public bool IsSeen { get; private set; }

        void Start()
        {
            _fog = FindFirstObjectByType<FogOfWar>();
            _renderers = GetComponentsInChildren<Renderer>(true);
            _vis = 0f;
            foreach (var r in _renderers) if (r) r.enabled = false;
            _shown = false;
        }

        void LateUpdate()
        {
            if (!_fog) { Set(true); return; }
            Vector3 p = transform.position;
            IsSeen = _fog.CanSee(p + Vector3.up * checkHeight, threshold)
                || (topHeight > checkHeight && _fog.CanSee(p + Vector3.up * topHeight, threshold));
            if (IsSeen) _everSeen = true;
            else if (_everSeen && _fog.Memory(transform.position) < 0.5f) _everSeen = false;
            bool wasShown = _shown;
            Set(mode == Mode.Dynamic ? IsSeen : _everSeen);
            if (mode == Mode.Dynamic && ghostMaterial)
            {
                if (wasShown && !_shown) ShowGhost();
                else if (_shown) HideGhost();
                UpdateGhost();
            }
        }

        void OnDisable() => HideGhost();
        void OnDestroy()
        {
            if (!_ghost) return;
            foreach (var mf in _ghost.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh && mf.sharedMesh.name.EndsWith("(ghost pose)")) Destroy(mf.sharedMesh);
            Destroy(_ghost);
        }

        // The mesh a renderer draws: a MeshFilter's, or a skinned mesh (baked in its pose for the ghost).
        static Mesh GhostSource(Renderer r)
        {
            if (!r) return null;
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            var mf = r.GetComponent<MeshFilter>();
            return mf ? mf.sharedMesh : null;
        }

        // A frozen copy of the visible meshes at the spot where this was last seen.
        void ShowGhost()
        {
            if (!_ghost)
            {
                _ghost = new GameObject(name + " (last seen)") { layer = FogOfWar.MarkerLayer };
                var list = new System.Collections.Generic.List<Renderer>();
                foreach (var r in _renderers)
                {
                    var mesh = GhostSource(r);
                    if (!mesh) continue;
                    var go = new GameObject(r.name) { layer = FogOfWar.MarkerLayer };
                    go.transform.SetParent(_ghost.transform, false);
                    // Skinned meshes get their own mesh, baked in the current pose each time the ghost is left.
                    go.AddComponent<MeshFilter>().sharedMesh = r is SkinnedMeshRenderer ? new Mesh { name = r.name + " (ghost pose)" } : mesh;
                    var gr = go.AddComponent<MeshRenderer>();
                    gr.sharedMaterial = ghostMaterial;
                    gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    gr.receiveShadows = false;
                    list.Add(gr);
                }
                _ghostRenderers = list.ToArray();
                _ghostMpb = new MaterialPropertyBlock();
            }
            // Copy the current pose of every part.
            for (int i = 0, k = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (!GhostSource(r)) continue;
                var gr = _ghostRenderers[k++];
                var t = gr.transform;
                t.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.BakeMesh(gr.GetComponent<MeshFilter>().sharedMesh, true); // scale baked in
                    t.localScale = Vector3.one;
                }
                else t.localScale = r.transform.lossyScale;
            }
            _ghostPos = transform.position;
            _ghostAge = 0f;
            _ghostLife = ghostTime;
            _ghost.SetActive(true);
        }

        void HideGhost() { if (_ghost) _ghost.SetActive(false); }

        void UpdateGhost()
        {
            if (!_ghost || !_ghost.activeSelf) return;
            // Looking at the spot and finding nothing there clears the ghost quickly.
            if (_fog.CanSee(_ghostPos + Vector3.up * checkHeight, threshold))
                _ghostLife = Mathf.Min(_ghostLife, _ghostAge + ghostClearTime);
            _ghostAge += Time.deltaTime;
            if (_ghostAge >= _ghostLife) { HideGhost(); return; }
            float a = 1f - _ghostAge / _ghostLife;
            var c = ghostMaterial.GetColor(ColorId);
            c.a *= a * a * (3f - 2f * a);
            _ghostMpb.SetColor(ColorId, c);
            foreach (var gr in _ghostRenderers) gr.SetPropertyBlock(_ghostMpb);
        }

        float _vis = 1f;
        MaterialPropertyBlock _mpb;
        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");

        void Set(bool show)
        {
            // Static objects (and dissolveTime 0) switch at once; dynamic ones dissolve over dissolveTime.
            bool fade = mode == Mode.Dynamic && dissolveTime > 0f && _fog;
            float target = show ? 1f : 0f;
            _vis = fade ? Mathf.MoveTowards(_vis, target, Time.deltaTime / dissolveTime) : target;
            bool on = _vis > 0f;
            _mpb ??= new MaterialPropertyBlock();
            foreach (var r in _renderers)
            {
                if (!r) continue;
                if (r.enabled != on) r.enabled = on;
                if (fade && r.sharedMaterial && r.sharedMaterial.HasProperty(DissolveId))
                {
                    r.GetPropertyBlock(_mpb);
                    _mpb.SetFloat(DissolveId, 1f - _vis);
                    r.SetPropertyBlock(_mpb);
                }
            }
            _shown = show;
        }
    }
}
