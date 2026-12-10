using UnityEngine;

namespace Survival.Fog
{
    /// <summary>
    /// Line-of-sight fog of war. Each update casts a fan of rays from the viewer's eye height;
    /// colliders on the occluder layers (walls) stop them. A grid over the level is then marked
    /// visible / explored / unseen and uploaded to a small texture that the Survival/FogLit
    /// shader samples by world XZ position.
    /// Low props (below eye height) do not block vision.
    /// </summary>
    public class FogOfWar : MonoBehaviour
    {
        public Transform viewer;

        [Header("Fog grid (world XZ)")]
        public Vector2 worldOrigin = new Vector2(-1.5f, -1.5f);
        public Vector2 worldSize = new Vector2(14f, 19f);
        [Min(0.05f)] public float cellSize = 0.2f;

        [Header("Vision")]
        public float viewRadius = 14f;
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
        }

        void OnDisable()
        {
            Shader.SetGlobalFloat(FogEnabledId, 0f);
            if (_tex) Destroy(_tex);
        }

        void LateUpdate()
        {
            if (!viewer) return;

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

            Vector3 eye = viewer.position + Vector3.up * eyeHeight;
            float twoPi = Mathf.PI * 2f;
            for (int r = 0; r < rayCount; r++)
            {
                float a = (r + 0.5f) / rayCount * twoPi - Mathf.PI;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _hit[r] = Physics.Raycast(eye, dir, out RaycastHit h, viewRadius, occluders, QueryTriggerInteraction.Ignore)
                    ? h.distance
                    : viewRadius;
            }

            float edge = Mathf.Max(0.01f, viewRadius * 0.15f);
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
                    if (d < viewRadius)
                    {
                        float a = Mathf.Atan2(cz, cx); // -PI..PI
                        int r = Mathf.FloorToInt((a + Mathf.PI) / twoPi * rayCount);
                        if (r >= rayCount) r = rayCount - 1;
                        if (d <= _hit[r] + wallMargin)
                            vis = Mathf.Clamp01((viewRadius - d) / edge);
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
            if (viewer) Gizmos.DrawWireSphere(viewer.position, viewRadius);
        }
    }
}
