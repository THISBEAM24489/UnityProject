using Survival.Player;
using UnityEngine;

namespace Survival.Fog
{
    /// <summary>
    /// Line-of-sight fog of war. Each update casts a fan of rays from the viewer's eye height;
    /// colliders on the occluder layers (walls) stop them. A grid over the level is then marked
    /// visible / explored / unseen and uploaded to a small texture that the Survival/FogLit
    /// shader samples by world XZ position.
    /// Low props (below eye height) do not block vision.
    /// What counts as "in sight" is shaped like human vision: a main cone where the player faces,
    /// dimmer peripheral edges with a shorter range, and a small all-round awareness circle.
    /// Sprinting narrows the cone; aiming down sights narrows it further but extends its range.
    /// </summary>
    public class FogOfWar : MonoBehaviour
    {
        public Transform viewer;

        [Header("Fog grid (world XZ)")]
        public Vector2 worldOrigin = new Vector2(-1.5f, -1.5f);
        public Vector2 worldSize = new Vector2(14f, 19f);
        [Min(0.05f)] public float cellSize = 0.2f;

        [Header("Vision cone (degrees are the full angle)")]
        public float coneAngle = 120f;
        public float viewRadius = 14f;
        public float sprintConeAngle = 90f;
        public float aimConeAngle = 60f;
        public float aimViewRadius = 18f;
        [Tooltip("Soft edge of the cones, in degrees.")]
        public float coneSoftness = 8f;
        [Tooltip("How fast the cone widens/narrows when sprinting or aiming starts and stops.")]
        public float coneLerpSpeed = 6f;

        [Header("Peripheral and close awareness")]
        public float peripheralAngle = 180f;
        public float peripheralRadius = 6f;
        [Range(0f, 1f)] public float peripheralLevel = 0.6f;
        public float awarenessRadius = 1.8f;

        [Header("Rays")]
        [Range(32, 1440)] public int rayCount = 540;
        public float eyeHeight = 1.2f;
        [Tooltip("Extra distance past a ray hit that still counts as visible, so the near wall face and top are lit.")]
        public float wallMargin = 0.3f;
        public LayerMask occluders = ~(1 << 2); // everything except Ignore Raycast (player)
        [Tooltip("Seconds between visibility recalculations (0 = every frame).")]
        public float updateInterval = 0f;

        [Header("Look")]
        [Range(0f, 1f)] public float exploredLevel = 0.3f;
        public float fadeSpeed = 5f;

        static readonly int FogTexId = Shader.PropertyToID("_FogTex");
        static readonly int FogParamsId = Shader.PropertyToID("_FogParams");
        static readonly int FogEnabledId = Shader.PropertyToID("_FogEnabled");
        static readonly int FogExploredId = Shader.PropertyToID("_FogExplored");

        Texture2D _tex;
        float[] _value;
        float[] _target;
        bool[] _explored;
        byte[] _pixels;
        float[] _hit;
        int _w, _h;
        float _timer;
        IsoPlayerController _controller;
        float _curCone, _curRadius;

        public Texture2D FogTexture => _tex;

        void OnEnable()
        {
            _w = Mathf.Max(1, Mathf.CeilToInt(worldSize.x / cellSize));
            _h = Mathf.Max(1, Mathf.CeilToInt(worldSize.y / cellSize));
            int n = _w * _h;
            _value = new float[n];
            _target = new float[n];
            _explored = new bool[n];
            _pixels = new byte[n];
            _hit = new float[rayCount];

            _tex = new Texture2D(_w, _h, TextureFormat.R8, false, true)
            {
                name = "FogOfWar",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _tex.SetPixelData(_pixels, 0);
            _tex.Apply(false);

            Shader.SetGlobalTexture(FogTexId, _tex);
            Shader.SetGlobalVector(FogParamsId, new Vector4(worldOrigin.x, worldOrigin.y,
                1f / (_w * cellSize), 1f / (_h * cellSize)));
            Shader.SetGlobalFloat(FogExploredId, exploredLevel);
            Shader.SetGlobalFloat(FogEnabledId, 1f);
            _timer = 0f;
            _curCone = coneAngle;
            _curRadius = viewRadius;
        }

        void OnDisable()
        {
            Shader.SetGlobalFloat(FogEnabledId, 0f);
            if (_tex) Destroy(_tex);
        }

        void LateUpdate()
        {
            if (!viewer) return;
            if (!_controller) _controller = viewer.GetComponent<IsoPlayerController>();

            float wantCone = coneAngle, wantRadius = viewRadius;
            if (_controller && _controller.IsAiming) { wantCone = aimConeAngle; wantRadius = aimViewRadius; }
            else if (_controller && _controller.IsSprinting) wantCone = sprintConeAngle;
            float k = 1f - Mathf.Exp(-coneLerpSpeed * Time.deltaTime);
            _curCone = Mathf.Lerp(_curCone, wantCone, k);
            _curRadius = Mathf.Lerp(_curRadius, wantRadius, k);

            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _timer = updateInterval;
                ComputeVisibility();
            }

            float step = fadeSpeed * Time.deltaTime;
            for (int i = 0; i < _value.Length; i++)
            {
                _value[i] = Mathf.MoveTowards(_value[i], _target[i], step);
                _pixels[i] = (byte)(_value[i] * 255f);
            }
            _tex.SetPixelData(_pixels, 0);
            _tex.Apply(false);
            Shader.SetGlobalFloat(FogExploredId, exploredLevel);
        }

        void ComputeVisibility()
        {
            if (_hit.Length != rayCount) _hit = new float[rayCount];

            float maxRange = Mathf.Max(_curRadius, peripheralRadius, awarenessRadius);
            Vector3 eye = viewer.position + Vector3.up * eyeHeight;
            float twoPi = Mathf.PI * 2f;
            for (int r = 0; r < rayCount; r++)
            {
                float a = (r + 0.5f) / rayCount * twoPi - Mathf.PI;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _hit[r] = Physics.Raycast(eye, dir, out RaycastHit h, maxRange, occluders, QueryTriggerInteraction.Ignore)
                    ? h.distance
                    : maxRange;
            }

            Vector3 fwd = viewer.forward;
            float facing = Mathf.Atan2(fwd.z, fwd.x) * Mathf.Rad2Deg;
            float halfCone = _curCone * 0.5f, halfPeri = peripheralAngle * 0.5f;
            float soft = Mathf.Max(0.01f, coneSoftness);
            float edge = Mathf.Max(0.01f, _curRadius * 0.15f);
            float periEdge = Mathf.Max(0.01f, peripheralRadius * 0.25f);

            float ex = eye.x, ez = eye.z;
            for (int y = 0; y < _h; y++)
            {
                float cz = worldOrigin.y + (y + 0.5f) * cellSize - ez;
                for (int x = 0; x < _w; x++)
                {
                    int i = y * _w + x;
                    float cx = worldOrigin.x + (x + 0.5f) * cellSize - ex;
                    float d = Mathf.Sqrt(cx * cx + cz * cz);

                    float vis = 0f;
                    if (d < maxRange)
                    {
                        float a = Mathf.Atan2(cz, cx); // -PI..PI
                        int r = Mathf.FloorToInt((a + Mathf.PI) / twoPi * rayCount);
                        if (r >= rayCount) r = rayCount - 1;
                        if (d <= _hit[r] + wallMargin)
                        {
                            float off = Mathf.Abs(Mathf.DeltaAngle(facing, a * Mathf.Rad2Deg));
                            // Main cone: full detail, full range.
                            float cone = Mathf.Clamp01((halfCone + soft * 0.5f - off) / soft)
                                       * Mathf.Clamp01((_curRadius - d) / edge);
                            // Peripheral edges: dimmer, shorter range.
                            float peri = Mathf.Clamp01((halfPeri + soft * 0.5f - off) / soft)
                                       * Mathf.Clamp01((peripheralRadius - d) / periEdge) * peripheralLevel;
                            // Close awareness all around (you'd hear someone right behind you).
                            float near = Mathf.Clamp01((awarenessRadius - d) / 0.4f);
                            vis = Mathf.Max(cone, Mathf.Max(peri, near));
                        }
                    }

                    if (vis > 0.5f) _explored[i] = true;
                    float baseLevel = _explored[i] ? exploredLevel : 0f;
                    _target[i] = Mathf.Max(baseLevel, vis);
                }
            }
        }

        /// <summary>0 = unseen, exploredLevel = remembered, 1 = in sight.</summary>
        public float SampleVisibility(Vector3 worldPos)
        {
            int x = Mathf.FloorToInt((worldPos.x - worldOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPos.z - worldOrigin.y) / cellSize);
            if (x < 0 || y < 0 || x >= _w || y >= _h || _value == null) return 0f;
            return _value[y * _w + x];
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0f, 1f, 1f, 0.5f);
            var c = new Vector3(worldOrigin.x + worldSize.x * 0.5f, 0f, worldOrigin.y + worldSize.y * 0.5f);
            Gizmos.DrawWireCube(c, new Vector3(worldSize.x, 0.1f, worldSize.y));
            if (!viewer) return;
            Gizmos.DrawWireSphere(viewer.position, awarenessRadius);
            Vector3 l = Quaternion.Euler(0, -coneAngle * 0.5f, 0) * viewer.forward;
            Vector3 r = Quaternion.Euler(0, coneAngle * 0.5f, 0) * viewer.forward;
            Gizmos.DrawLine(viewer.position, viewer.position + l * viewRadius);
            Gizmos.DrawLine(viewer.position, viewer.position + r * viewRadius);
        }
    }
}
