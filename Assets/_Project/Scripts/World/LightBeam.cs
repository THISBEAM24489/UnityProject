using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Fake volumetric light: a soft additive cone (spot lights) or slab (window area lights) drawn with
    /// the Survival/LightBeam shader. It fades along its length, at its edges and where it meets geometry.
    /// Follows the light's colour, angle, range and on/off state.
    /// </summary>
    [ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class LightBeam : MonoBehaviour
    {
        public enum Shape { Cone, Slab }

        public Light source;
        public Shape shape = Shape.Cone;
        [Tooltip("Beam length in metres (cones default to the light's range).")]
        public float length = 0f;
        [Tooltip("Slab only: width and height of the opening.")]
        public Vector2 slabSize = Vector2.one;
        [Tooltip("Slab only: how much the far end spreads.")]
        public float slabSpread = 1.3f;
        [Range(0f, 2f)] public float intensity = 0.35f;
        [Tooltip("Cone only: stop the beam at the first wall, door or floor it hits, so it never shows through walls.")]
        public bool stopAtGeometry = true;

        MeshRenderer _renderer;
        MaterialPropertyBlock _block;
        float _builtAngle = -1f, _builtLength = -1f;
        static readonly int ColorId = Shader.PropertyToID("_BeamColor");

        void OnEnable()
        {
            _renderer = GetComponent<MeshRenderer>();
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _builtAngle = -1f;
        }

        void LateUpdate()
        {
            if (!source) return;
            bool on = source.isActiveAndEnabled && LightBeamSettings.On;
            _renderer.enabled = on;
            if (!on) return;

            float len = length > 0f ? length : source.range;
            if (shape == Shape.Cone && stopAtGeometry) len = ClipToGeometry(len);
            float angle = shape == Shape.Cone ? source.spotAngle : 0f;
            if (!Mathf.Approximately(angle, _builtAngle) || !Mathf.Approximately(len, _builtLength))
            {
                GetComponent<MeshFilter>().sharedMesh = shape == Shape.Cone ? BuildCone(angle, len) : BuildSlab(slabSize, len, slabSpread);
                _builtAngle = angle; _builtLength = len;
            }

            _block ??= new MaterialPropertyBlock();
            Color c = source.color * (source.useColorTemperature ? Mathf.CorrelatedColorTemperatureToRGB(source.colorTemperature) : Color.white);
            c.a = 1f;
            _block.SetColor(ColorId, c * intensity * LightBeamSettings.Strength);
            _renderer.SetPropertyBlock(_block);
        }

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        /// <summary>Distance to the first solid surface along the beam (ignoring the light's own carrier), rounded so the mesh isn't rebuilt every frame.</summary>
        float ClipToGeometry(float maxLen)
        {
            var root = source.transform.root;
            int n = Physics.RaycastNonAlloc(transform.position, transform.forward, Hits, maxLen, ~0, QueryTriggerInteraction.Ignore);
            float best = maxLen;
            for (int i = 0; i < n; i++)
                if (Hits[i].distance < best && Hits[i].collider.transform.root != root) best = Hits[i].distance;
            return Mathf.Max(0.1f, Mathf.Ceil(best * 20f) / 20f);
        }

        // UV.y runs 0 at the source to 1 at the end; UV.x runs around the cone (for edge fade we use normals in the shader).
        static Mesh BuildCone(float angle, float length)
        {
            const int sides = 24, rings = 6;
            float r = Mathf.Tan(angle * 0.5f * Mathf.Deg2Rad) * length;
            var v = new Vector3[(sides + 1) * (rings + 1)]; var n = new Vector3[v.Length]; var uv = new Vector2[v.Length];
            for (int j = 0; j <= rings; j++)
            for (int i = 0; i <= sides; i++)
            {
                float t = j / (float)rings, a = i / (float)sides * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                int k = j * (sides + 1) + i;
                v[k] = dir * (0.03f + r * t) + Vector3.forward * (length * t);
                n[k] = (dir - Vector3.forward * (r / length)).normalized;
                uv[k] = new Vector2(i / (float)sides, t);
            }
            var tris = new int[sides * rings * 6]; int q = 0;
            for (int j = 0; j < rings; j++)
            for (int i = 0; i < sides; i++)
            {
                int a = j * (sides + 1) + i, b = a + 1, c = a + sides + 1, d = c + 1;
                tris[q++] = a; tris[q++] = c; tris[q++] = b; tris[q++] = b; tris[q++] = c; tris[q++] = d;
            }
            var m = new Mesh { name = "BeamCone", vertices = v, normals = n, uv = uv, triangles = tris };
            m.bounds = new Bounds(Vector3.forward * length * 0.5f, new Vector3(r * 2f + 0.2f, r * 2f + 0.2f, length + 0.2f));
            return m;
        }

        // Four sides of a box that widens along +Z: a shaft of light coming in through a window.
        static Mesh BuildSlab(Vector2 size, float length, float spread)
        {
            var near = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
            var v = new System.Collections.Generic.List<Vector3>(); var n = new System.Collections.Generic.List<Vector3>();
            var uv = new System.Collections.Generic.List<Vector2>(); var tris = new System.Collections.Generic.List<int>();
            for (int s = 0; s < 4; s++)
            {
                Vector2 p0 = near[s], p1 = near[(s + 1) % 4];
                var a0 = new Vector3(p0.x * size.x * 0.5f, p0.y * size.y * 0.5f, 0); var a1 = new Vector3(p1.x * size.x * 0.5f, p1.y * size.y * 0.5f, 0);
                var b0 = new Vector3(a0.x * spread, a0.y * spread, length); var b1 = new Vector3(a1.x * spread, a1.y * spread, length);
                var normal = new Vector3((p0.x + p1.x) * 0.5f, (p0.y + p1.y) * 0.5f, 0).normalized;
                int i = v.Count;
                v.AddRange(new[] { a0, a1, b0, b1 }); n.AddRange(new[] { normal, normal, normal, normal });
                uv.AddRange(new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
                tris.AddRange(new[] { i, i + 2, i + 1, i + 1, i + 2, i + 3 });
            }
            var m = new Mesh { name = "BeamSlab" }; m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
