using System.Collections.Generic;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Room lights cast shadows only near the viewer: every few frames the closest active lights get
    /// soft shadows and the rest none, which keeps the shadow atlas small. On mobile no room light
    /// casts shadows (the mobile pipeline has additional-light shadows off).
    /// </summary>
    public class LocalLightShadows : MonoBehaviour
    {
        public Transform viewer;
        [Tooltip("How many of the closest room lights cast shadows (desktop).")]
        public int shadowedLights = 4;
        public float interval = 0.2f;
        [Tooltip("Lights considered: every Light under these roots whose name starts with RoomLight.")]
        public Transform[] roots;

        readonly List<Light> _lights = new();
        readonly List<(float d, Light l)> _sorted = new();
        float _next;

        void Start()
        {
            foreach (var r in roots)
                if (r) foreach (var l in r.GetComponentsInChildren<Light>(true))
                    if (l.name.StartsWith("RoomLight")) _lights.Add(l);
        }

        void LateUpdate()
        {
            if (!viewer || Time.time < _next) return;
            _next = Time.time + interval;
            int budget = Application.isMobilePlatform ? 0 : shadowedLights;
            _sorted.Clear();
            foreach (var l in _lights)
                if (l && l.isActiveAndEnabled) _sorted.Add(((l.transform.position - viewer.position).sqrMagnitude, l));
            _sorted.Sort((a, b) => a.d.CompareTo(b.d));
            for (int i = 0; i < _sorted.Count; i++)
            {
                var want = i < budget ? LightShadows.Soft : LightShadows.None;
                if (_sorted[i].l.shadows != want) _sorted[i].l.shadows = want;
            }
        }

        /// <summary>Number of room lights casting shadows right now.</summary>
        public int ShadowedNow { get { int n = 0; foreach (var l in _lights) if (l && l.isActiveAndEnabled && l.shadows != LightShadows.None) n++; return n; } }
        public int LightCount => _lights.Count;
    }
}
