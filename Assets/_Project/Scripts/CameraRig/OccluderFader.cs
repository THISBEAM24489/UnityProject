using System.Collections.Generic;
using UnityEngine;

namespace Survival.CameraRig
{
    /// <summary>
    /// Fades walls and tall props that actually hide the target from the camera.
    /// Each frame a few sphere casts run along the camera's view direction (orthographic, so view
    /// rays are parallel) from far on the camera side down to the target's body. Casting toward the
    /// target means walls the player is pressed against (corners) are found too. Renderers whose colliders are hit get a
    /// smooth see-through fade near the target; everything else stays solid.
    /// Visual only: colliders, movement and fog-of-war line of sight are unchanged.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class OccluderFader : MonoBehaviour
    {
        public Transform target;
        [Tooltip("Heights above the target's feet that are tested for being hidden.")]
        public float[] probeHeights = { 0.4f, 1.0f, 1.7f };
        public float probeRadius = 0.35f;
        public float castDistance = 40f;
        public LayerMask occluderLayers = ~((1 << 2) | (1 << 6)); // glass is see-through already

        [Header("Fade look")]
        [Tooltip("Radius around the target (across the view) where a hiding wall becomes see-through.")]
        public float fadeRadius = 2.2f;
        [Tooltip("Wall parts lower than this above the target's feet always stay solid.")]
        public float keepHeight = 0.9f;
        [Range(0f, 1f)] public float maxFade = 0.85f;
        public float fadeSpeed = 6f;
        [Tooltip("Swap a fading wall to a transparent copy of its material so it fades smoothly instead of with a dot pattern.")]
        public bool smoothFade = true;

        static readonly int FadeId = Shader.PropertyToID("_Fade");
        static readonly int CutEnabledId = Shader.PropertyToID("_CutEnabled");
        static readonly int CutCenterId = Shader.PropertyToID("_CutCenter");
        static readonly int CutParamsId = Shader.PropertyToID("_CutParams");

        readonly Dictionary<Renderer, float> _fades = new();
        readonly HashSet<Renderer> _hitThisFrame = new();
        readonly List<Renderer> _done = new();
        readonly RaycastHit[] _hits = new RaycastHit[32];
        MaterialPropertyBlock _mpb;
        readonly Dictionary<Material, Material> _seeThrough = new();
        readonly Dictionary<Renderer, Material[]> _original = new();
        static readonly int SeeThroughId = Shader.PropertyToID("_SeeThrough");
        static readonly int SurfaceId = Shader.PropertyToID("_Surface");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>Sets the fade on a renderer: _Fade for FogLit, _BaseColor alpha for the transparent Synty copies.</summary>
        void SetFade(Renderer r, float v)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (!m) continue;
                r.GetPropertyBlock(_mpb, i);
                if (m.HasProperty(FadeId)) _mpb.SetFloat(FadeId, v);
                else if (m.HasProperty(BaseColorId)) { var col = m.GetColor(BaseColorId); col.a *= 1f - v; _mpb.SetColor(BaseColorId, col); }
                r.SetPropertyBlock(_mpb, i);
            }
        }

        static void ClearFade(Renderer r)
        {
            var n = r.sharedMaterials.Length;
            for (int i = 0; i < n; i++) r.SetPropertyBlock(null, i);
        }

        // Transparent copy of a FogLit material: same look, alpha blended, no depth write.
        Material SeeThroughOf(Material m)
        {
            if (!m) return m;
            if (_seeThrough.TryGetValue(m, out var c)) return c;
            if (!m.HasProperty(SeeThroughId))
            {
                // Shader Graph / URP Lit materials (Synty): a transparent copy, faded through _BaseColor's alpha.
                if (!m.HasProperty(SurfaceId) || !m.HasProperty(BaseColorId)) return m;
                c = new Material(m) { name = m.name + " (see-through)", renderQueue = 3000 };
                c.SetFloat(SurfaceId, 1f);
                c.SetFloat("_Blend", 0f);
                c.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                c.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                c.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                c.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                c.SetFloat("_ZWrite", 0f);
                c.SetFloat("_AlphaClip", 0f);
                c.DisableKeyword("_ALPHATEST_ON");
                c.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                c.SetOverrideTag("RenderType", "Transparent");
                c.SetShaderPassEnabled("DepthOnly", false);
                c.SetShaderPassEnabled("ShadowCaster", true);
                _seeThrough[m] = c;
                return c;
            }
            c = new Material(m) { name = m.name + " (see-through)", renderQueue = 3000 };
            c.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            c.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            c.SetFloat("_ZWrite", 0f);
            c.SetFloat(SeeThroughId, 1f);
            _seeThrough[m] = c;
            return c;
        }

        void SwapIn(Renderer r)
        {
            if (!smoothFade || _original.ContainsKey(r)) return;
            var mats = r.sharedMaterials;
            _original[r] = mats;
            var copy = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++) copy[i] = SeeThroughOf(mats[i]);
            r.sharedMaterials = copy;
        }

        void Restore(Renderer r)
        {
            if (r && _original.TryGetValue(r, out var mats)) r.sharedMaterials = mats;
            _original.Remove(r);
        }

        static bool IsFogLit(Renderer r) { var m = r.sharedMaterial; return m && m.HasProperty(FadeId); }

        void OnDestroy() { foreach (var c in _seeThrough.Values) if (c) Destroy(c); }

        void Awake() => _mpb = new MaterialPropertyBlock();

        void OnDisable()
        {
            Shader.SetGlobalFloat(CutEnabledId, 0f);
            foreach (var r in new List<Renderer>(_original.Keys)) Restore(r);
            foreach (var r in _fades.Keys)
                if (r) { if (IsFogLit(r)) { r.GetPropertyBlock(_mpb); _mpb.SetFloat(FadeId, 0f); r.SetPropertyBlock(_mpb); } else ClearFade(r); }
            _fades.Clear();
        }

        void LateUpdate()
        {
            if (!target) return;
            _mpb ??= new MaterialPropertyBlock();   // also after a script reload in Play Mode (Awake doesn't run again)

            Vector3 back = -transform.forward;
            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Shader.SetGlobalFloat(CutEnabledId, 1f);
            Shader.SetGlobalVector(CutCenterId, target.position);
            Shader.SetGlobalVector(CutParamsId, new Vector4(f.x, f.z, fadeRadius, keepHeight));

            _hitThisFrame.Clear();
            foreach (float h in probeHeights)
            {
                Vector3 origin = target.position + Vector3.up * h;
                Vector3 start = origin + back * castDistance;
                int n = Physics.SphereCastNonAlloc(start, probeRadius, -back, _hits, castDistance,
                    occluderLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var hit = _hits[i];
                    if (hit.distance <= 0f) continue;
                    // Only things between the camera and the body, not walls behind the player.
                    if (Vector3.Dot(hit.point - origin, back) < 0.05f) continue;
                    if (hit.collider.transform.IsChildOf(target)) continue;
                    if (hit.point.y < target.position.y + keepHeight && hit.collider.bounds.max.y < target.position.y + keepHeight)
                        continue; // low prop, never hides the body
                    var proxy = hit.collider.GetComponent<Survival.World.VisualProxy>();
                    if (proxy) { foreach (var pr in proxy.renderers) if (pr) _hitThisFrame.Add(pr); continue; }
                    var r = hit.collider.GetComponent<Renderer>();
                    if (r && !Survival.World.LevelVisibility.Managed.Contains(r)) _hitThisFrame.Add(r); // roofs: the storey cut fades those
                }
            }

            foreach (var r in _hitThisFrame)
                if (!_fades.ContainsKey(r)) { _fades[r] = 0f; SwapIn(r); }

            float step = fadeSpeed * Time.deltaTime;
            _done.Clear();
            var keys = new List<Renderer>(_fades.Keys);
            foreach (var r in keys)
            {
                if (!r) { _original.Remove(r); _done.Add(r); continue; }
                float targetFade = _hitThisFrame.Contains(r) ? maxFade : 0f;
                float v = Mathf.MoveTowards(_fades[r], targetFade, step);
                _fades[r] = v;
                if (v <= 0f && targetFade <= 0f)
                {
                    Restore(r);
                    if (IsFogLit(r)) { r.GetPropertyBlock(_mpb); _mpb.SetFloat(FadeId, 0f); r.SetPropertyBlock(_mpb); } // keep storey dissolve
                    else ClearFade(r);   // no block left: back in the SRP batcher
                    _done.Add(r);
                    continue;
                }
                if (IsFogLit(r)) { r.GetPropertyBlock(_mpb); _mpb.SetFloat(FadeId, v); r.SetPropertyBlock(_mpb); }
                else SetFade(r, v);
            }
            foreach (var r in _done) _fades.Remove(r);
        }
    }
}
