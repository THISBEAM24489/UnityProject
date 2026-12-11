using System.Collections.Generic;
using Survival.World;
using UnityEngine;

namespace Survival.Fog
{
    /// <summary>
    /// Shows a short expanding ring where a sound was made that the player can hear but not see:
    /// an enemy walking behind a wall, a door opening in another room. Drawn unlit so it reads
    /// through the fog. Sounds from things in plain sight get no marker.
    /// </summary>
    public class NoiseMarkers : MonoBehaviour
    {
        public FogOfWar fog;
        [Tooltip("Unlit material for the rings.")]
        public Material markerMaterial;
        [Tooltip("Unlit material for gunshot rings (falls back to the marker material).")]
        public Material gunshotMaterial;
        public float lifetime = 1.1f;
        public float startRadius = 0.25f;
        public float endRadius = 0.9f;
        public float lineWidth = 0.07f;
        [Tooltip("Shortest time between two markers from the same source.")]
        public float perSourceCooldown = 0.5f;
        [Range(8, 64)] public int segments = 32;

        class Marker { public LineRenderer line; public float age, delay, life, scale; public Vector3 pos; }

        readonly List<Marker> _pool = new();
        readonly Dictionary<Transform, float> _lastBySource = new();

        void OnEnable() => Noise.EmittedKind += OnNoise;
        void OnDisable() => Noise.EmittedKind -= OnNoise;

        void OnNoise(Vector3 pos, float radius, Transform source, Noise.Kind kind)
        {
            if (!fog || !fog.viewer) return;
            if (source == fog.viewer) return;
            Vector3 d = pos - fog.viewer.position; d.y = 0f;
            if (d.magnitude > radius) return;                  // too far to hear
            if (IsVisible(pos, source)) return;                 // you can see it: no marker needed
            if (source)
            {
                if (_lastBySource.TryGetValue(source, out float t) && Time.time - t < perSourceCooldown) return;
                _lastBySource[source] = Time.time;
            }
            // A ripple: footsteps one small ring, doors two, gunshots three large rings.
            int rings = kind == Noise.Kind.Gunshot ? 3 : kind == Noise.Kind.Door ? 2 : 1;
            float scale = kind == Noise.Kind.Gunshot ? 2.6f : kind == Noise.Kind.Door ? 1.4f : 1f;
            var mat = kind == Noise.Kind.Gunshot && gunshotMaterial ? gunshotMaterial : markerMaterial;
            for (int i = 0; i < rings; i++) Spawn(pos, i * 0.18f, scale, mat);
        }

        bool IsVisible(Vector3 pos, Transform source)
        {
            var hide = source ? source.GetComponent<FogHideable>() : null;
            if (hide) return hide.IsSeen;
            return fog.CanSee(pos + Vector3.up * 0.5f);
        }

        void Spawn(Vector3 pos, float delay, float scale, Material mat)
        {
            Marker m = null;
            foreach (var p in _pool) if (!p.line.enabled && p.age >= 0f) { m = p; break; }
            if (m == null)
            {
                var go = new GameObject("NoiseMarker") { layer = FogOfWar.MarkerLayer };
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = markerMaterial;
                lr.loop = true;
                lr.useWorldSpace = true;
                lr.positionCount = segments;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.alignment = LineAlignment.TransformZ;
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // lie flat, facing up
                m = new Marker { line = lr };
                _pool.Add(m);
            }
            m.line.sharedMaterial = mat;
            m.age = -delay - 1e-4f;             // waits (hidden) for its delay, then expands
            m.delay = delay;
            m.life = lifetime * (0.85f + 0.15f * scale);
            m.scale = scale;
            m.pos = new Vector3(pos.x, 0.05f, pos.z);
            m.line.enabled = false;
        }


        void Update()
        {
            foreach (var m in _pool)
            {
                if (!m.line.enabled && m.age >= 0f) continue;   // idle
                m.age += Time.deltaTime;
                if (m.age < 0f) continue;                       // still waiting
                if (m.age >= m.life) { m.line.enabled = false; m.age = float.MaxValue; continue; }
                m.line.enabled = true;
                Draw(m);
            }
        }

        void Draw(Marker m)
        {
            float t = m.age / m.life;
            float r = Mathf.Lerp(startRadius, endRadius * m.scale, 1f - (1f - t) * (1f - t));
            m.line.widthMultiplier = lineWidth * Mathf.Sqrt(m.scale) * (1f - t);
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                m.line.SetPosition(i, m.pos + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }
        }

        /// <summary>Number of markers on screen right now (for tests and debugging).</summary>
        public int ActiveCount { get { int n = 0; foreach (var m in _pool) if (m.line.enabled || m.age < 0f) n++; return n; } }
    }
}
