using System.Collections.Generic;
using Survival.Fog;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// While the viewer is outside a building, its exterior (outer walls, upper storeys and roofs)
    /// is shown as one piece: fully lit if any part of the outside is in sight, at remembered
    /// brightness if it was seen recently, otherwise dark. This replaces the per-pixel fog on those
    /// surfaces, which looked patchy on roofs and eaves with flat (2D) vision. Inside, the normal
    /// fog applies (upper storeys and roofs are cut away there anyway).
    /// </summary>
    [RequireComponent(typeof(LevelVisibility))]
    public class BuildingExterior : MonoBehaviour
    {
        public FogOfWar fog;
        [Tooltip("Seconds between sight checks.")]
        public float checkInterval = 0.1f;
        [Tooltip("How far outside an outer wall its sight check points sit (m).")]
        public float probeOffset = 0.3f;
        [Tooltip("Seconds to blend between dark, remembered and lit.")]
        public float blendTime = 0.25f;

        static readonly int OverrideId = Shader.PropertyToID("_FogOverride");
        const float Remembered = 0.3f;   // matches FogOfWar's remembered level

        LevelVisibility _levels;
        readonly List<Renderer> _exterior = new();
        readonly List<Vector3> _probes = new();
        MaterialPropertyBlock _mpb;
        float _nextCheck, _lastSeen = -1e9f, _value, _shownValue = -2f;
        bool _seenNow, _everSeen, _active;

        /// <summary>Current fog value of the exterior (1 lit, 0.3 remembered, 0 dark); -1 while inside.</summary>
        public float Value => _active ? _value : -1f;
        public int RendererCount => _exterior.Count;

        void Start()
        {
            _levels = GetComponent<LevelVisibility>();
            if (!fog) fog = FindFirstObjectByType<FogOfWar>();
            _mpb = new MaterialPropertyBlock();
            Collect();
        }

        bool InFootprint(Vector2 p)
        {
            foreach (var r in _levels.footprint) if (r.Contains(p)) return true;
            return false;
        }

        void Collect()
        {
            _exterior.Clear(); _probes.Clear();
            var set = new HashSet<Renderer>();
            // Everything above the ground storey (upper floors, roofs).
            foreach (var g in _levels.groups)
                if (g.level >= 1 && g.root)
                    foreach (var r in g.root.GetComponentsInChildren<Renderer>(true)) set.Add(r);
            // Ground-storey outer walls and their windows (sills, lintels, glass): one side inside the footprint, the other outside.
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                bool shell = r.name.StartsWith("Wall"), opening = r.name.StartsWith("Lintel") || r.name.StartsWith("Sill") || r.name.StartsWith("Window");
                if (!(shell || opening) || set.Contains(r)) continue;
                var b = r.bounds;
                if (b.min.y > 0.5f) continue;
                bool alongX = b.size.x >= b.size.z;
                var n = alongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
                var c = new Vector2(b.center.x, b.center.z);
                float half = (alongX ? b.size.z : b.size.x) * 0.5f + probeOffset;
                bool a = InFootprint(c + n * half), z = InFootprint(c - n * half);
                if (a == z) continue;
                set.Add(r);
                if (!shell) continue;   // window parts follow their wall; sight is checked along walls
                var outward = a ? -n : n;
                float len = alongX ? b.size.x : b.size.z;
                int count = Mathf.Max(2, Mathf.CeilToInt(len / 0.5f) + 1);
                for (int i = 0; i < count; i++)
                {
                    float t = (i + 0.5f) / count - 0.5f;
                    var along = alongX ? new Vector2(1f, 0f) : new Vector2(0f, 1f);
                    var q = c + along * (t * len) + outward * half;
                    _probes.Add(new Vector3(q.x, 0.1f, q.y));
                }
            }
            _exterior.AddRange(set);
        }

        void LateUpdate()
        {
            if (!fog || !_levels) return;
            bool outside = !_levels.ViewerInside;
            if (!outside)
            {
                if (_active) { _active = false; SetAll(-1f); }
                return;
            }

            if (Time.time >= _nextCheck)
            {
                _nextCheck = Time.time + checkInterval;
                _seenNow = false;
                foreach (var p in _probes)
                    if (fog.InSight(p) > 0.3f) { _seenNow = true; break; }
                if (_seenNow) { _lastSeen = Time.time; _everSeen = true; }
            }

            float target = 0f;
            if (_seenNow) target = 1f;
            else if (_everSeen)
            {
                float age = Time.time - _lastSeen;
                if (fog.memoryDuration <= 0f || age <= fog.memoryDuration) target = Remembered;
                else target = Remembered * Mathf.Clamp01(1f - (age - fog.memoryDuration) / Mathf.Max(0.01f, fog.memoryFadeOutTime));
                if (target <= 0f) _everSeen = false;
            }

            if (!_active) { _active = true; _value = target; }
            else _value = Mathf.MoveTowards(_value, target, Time.deltaTime / Mathf.Max(0.01f, blendTime));
            if (!Mathf.Approximately(_value, _shownValue)) SetAll(_value);
        }

        void SetAll(float v)
        {
            _shownValue = v;
            foreach (var r in _exterior)
            {
                if (!r) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(OverrideId, v);
                r.SetPropertyBlock(_mpb);
            }
        }

        void OnDisable() { if (_mpb != null) SetAll(-1f); _active = false; }
    }
}
