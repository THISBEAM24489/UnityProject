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
        public float lifetime = 1.1f;
        public float startRadius = 0.25f;
        public float endRadius = 0.9f;
        public float lineWidth = 0.07f;
        [Tooltip("Shortest time between two markers from the same source.")]
        public float perSourceCooldown = 0.5f;
        [Range(8, 64)] public int segments = 32;

        class Marker { public LineRenderer line; public float age; public Vector3 pos; }

        readonly List<Marker> _pool = new();
        readonly Dictionary<Transform, float> _lastBySource = new();

        void OnEnable() => Noise.Emitted += OnNoise;
        void OnDisable() => Noise.Emitted -= OnNoise;

        void OnNoise(Vector3 pos, float radius, Transform source)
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
            Spawn(pos);
        }

        bool IsVisible(Vector3 pos, Transform source)
        {
            var hide = source ? source.GetComponent<FogHideable>() : null;
            if (hide) return hide.IsSeen;
            return fog.CanSee(pos + Vector3.up * 0.5f);
        }

        void Spawn(Vector3 pos)
        {
            Marker m = null;
            foreach (var p in _pool) if (!p.line.enabled) { m = p; break; }
            if (m == null)
            {
                var go = new GameObject("NoiseMarker") { layer = 2 };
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
            m.age = 0f;
            m.pos = new Vector3(pos.x, 0.05f, pos.z);
            m.line.enabled = true;
            Draw(m);
        }

        void Update()
        {
            foreach (var m in _pool)
            {
                if (!m.line.enabled) continue;
                m.age += Time.deltaTime;
                if (m.age >= lifetime) { m.line.enabled = false; continue; }
                Draw(m);
            }
        }

        void Draw(Marker m)
        {
            float t = m.age / lifetime;
            float r = Mathf.Lerp(startRadius, endRadius, 1f - (1f - t) * (1f - t));
            m.line.widthMultiplier = lineWidth * (1f - t);
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                m.line.SetPosition(i, m.pos + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }
        }

        /// <summary>Number of markers on screen right now (for tests and debugging).</summary>
        public int ActiveCount { get { int n = 0; foreach (var m in _pool) if (m.line.enabled) n++; return n; } }
    }
}
