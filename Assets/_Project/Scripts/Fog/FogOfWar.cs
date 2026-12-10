using Survival.Player;
using UnityEngine;

namespace Survival.Fog
{
    /// <summary>
    /// Line-of-sight fog of war.
    ///
    /// Every frame a fan of rays is cast from the viewer's eye height; colliders on the occluder
    /// layers (walls) stop them. Low props below eye height do not block vision.
    ///
    /// Two layers reach the Survival/FogLit shader:
    /// - "In sight" is computed per pixel in the shader from the ray hit distances (uploaded as a
    ///   1-pixel-high texture) and the vision cone settings, so its edges are crisp like a flashlight
    ///   beam and wall shadows follow the geometry exactly.
    /// - "Explored" memory is a grid texture; the shader turns its bilinear sample into a smooth
    ///   contour, so never-seen edges are rounded instead of stair-stepped.
    ///
    /// Vision is shaped like a person's: a main cone where the player faces, dimmer peripheral edges
    /// with a shorter range, and a small all-round awareness circle. Sprinting narrows the cone;
    /// aiming down sights narrows it further and extends its range.
    /// </summary>
    public class FogOfWar : MonoBehaviour
    {
        public Transform viewer;

        [Header("Explored grid (world XZ)")]
        public Vector2 worldOrigin = new Vector2(-1.5f, -1.5f);
        public Vector2 worldSize = new Vector2(14f, 19f);
        [Min(0.05f)] public float cellSize = 0.1f;
        [Tooltip("Seconds between explored-grid updates.")]
        public float exploredInterval = 0.05f;

        [Header("Vision cone (degrees are the full angle)")]
        public float coneAngle = 120f;
        public float viewRadius = 14f;
        public float sprintConeAngle = 90f;
        public float aimConeAngle = 60f;
        public float aimViewRadius = 18f;
        [Tooltip("Width of the cone's side edge, in degrees. Small = sharp flashlight edge.")]
        public float coneEdgeSoftness = 1.5f;
        [Tooltip("Width of the fade at the end of the beam, in metres.")]
        public float rangeEdgeSoftness = 0.4f;
        [Tooltip("How fast the cone widens/narrows when sprinting or aiming starts and stops.")]
        public float coneLerpSpeed = 6f;

        [Header("Peripheral and close awareness")]
        public float peripheralAngle = 180f;
        public float peripheralRadius = 6f;
        [Range(0f, 1f)] public float peripheralLevel = 0.6f;
        public float awarenessRadius = 1.8f;

        [Header("Rays")]
        [Range(64, 2048)] public int rayCount = 720;
        [Tooltip("Used only when the viewer has no IsoPlayerController; otherwise its EyeHeight (stance) is used.")]
        public float eyeHeight = 1.2f;
        [Tooltip("Extra distance past a ray hit that still counts as visible, so the near wall face and top are lit.")]
        public float wallMargin = 0.3f;
        public LayerMask occluders = ~(1 << 2); // everything except Ignore Raycast (player)

        [Header("Look: how dark the fog is")]
        [Tooltip("Brightness of explored (remembered) areas: 0 = black, 1 = as bright as in sight.")]
        [Range(0f, 1f)] public float memoryBrightness = 0.08f;
        [Tooltip("How grey remembered areas look: 0 = full colour, 1 = fully grey.")]
        [Range(0f, 1f)] public float memoryDesaturation = 1f;
        [Tooltip("Extra darkening of remembered walls vs floors: 1 = same as floors, lower = darker walls.")]
        [Range(0f, 1f)] public float memoryWallBrightness = 0.6f;
        [Tooltip("Brightness of never-seen areas, drawn the same way as remembered areas (grey, darker walls). 0 = black.")]
        [Range(0f, 1f)] public float unseenBrightness = 0.02f;
        [Tooltip("Extra tint added to never-seen areas (black = none).")]
        public Color unseenColor = Color.black;
        [Tooltip("Faint outline on never-seen wall tops so the floor plan stays readable (0 = off).")]
        [Range(0f, 0.5f)] public float unseenWallTopOutline = 0.016f;
        [Tooltip("Where remembered sits between never-seen (0) and in sight (1). Mostly affects the blend.")]
        [Range(0f, 1f)] public float exploredLevel = 0.3f;
        [Tooltip("How fast newly explored ground fades in from black.")]
        public float exploreFadeSpeed = 4f;
        [Tooltip("Seconds an area stays remembered after you last saw it (0 = remember forever).")]
        public float memoryDuration = 30f;
        [Tooltip("Seconds a forgotten area takes to fade from remembered back to never-seen.")]
        public float memoryFadeOutTime = 10f;

        static readonly int FogTexId = Shader.PropertyToID("_FogTex");
        static readonly int FogRaysId = Shader.PropertyToID("_FogRays");
        static readonly int FogParamsId = Shader.PropertyToID("_FogParams");
        static readonly int FogEnabledId = Shader.PropertyToID("_FogEnabled");
        static readonly int FogExploredId = Shader.PropertyToID("_FogExplored");
        static readonly int FogEyeId = Shader.PropertyToID("_FogEye");
        static readonly int FogConeId = Shader.PropertyToID("_FogCone");
        static readonly int FogCone2Id = Shader.PropertyToID("_FogCone2");
        static readonly int FogEdgeId = Shader.PropertyToID("_FogEdge");
        static readonly int FogLookId = Shader.PropertyToID("_FogLook");
        static readonly int FogUnseenId = Shader.PropertyToID("_FogUnseen");

        Texture2D _exploredTex;
        Texture2D _raysTex;
        float[] _hit;
        float[] _vis;        // CPU copy of "in sight" per cell, for gameplay queries
        float[] _explored;   // 0..1, fades in
        bool[] _seen;
        float[] _lastSeen;   // Time.time the cell was last in sight
        byte[] _pixels;
        int _w, _h;
        float _timer;
        IsoPlayerController _controller;
        float _curCone, _curRadius;
        Vector3 _eye;
        float _facing;

        void OnEnable()
        {
            _w = Mathf.Max(1, Mathf.CeilToInt(worldSize.x / cellSize));
            _h = Mathf.Max(1, Mathf.CeilToInt(worldSize.y / cellSize));
            int n = _w * _h;
            _vis = new float[n];
            _explored = new float[n];
            _seen = new bool[n];
            _lastSeen = new float[n];
            _pixels = new byte[n];

            _exploredTex = new Texture2D(_w, _h, TextureFormat.R8, false, true)
            {
                name = "FogExplored", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            _exploredTex.SetPixelData(_pixels, 0);
            _exploredTex.Apply(false);
            AllocateRays();

            Shader.SetGlobalTexture(FogTexId, _exploredTex);
            Shader.SetGlobalVector(FogParamsId, new Vector4(worldOrigin.x, worldOrigin.y,
                1f / (_w * cellSize), 1f / (_h * cellSize)));
            Shader.SetGlobalFloat(FogEnabledId, 1f);
            _timer = 0f;
            _curCone = coneAngle;
            _curRadius = viewRadius;
        }

        void AllocateRays()
        {
            if (_raysTex) Destroy(_raysTex);
            _hit = new float[rayCount];
            _raysTex = new Texture2D(rayCount, 1, TextureFormat.RFloat, false, true)
            {
                name = "FogRays", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat
            };
            Shader.SetGlobalTexture(FogRaysId, _raysTex);
        }

        void OnDisable()
        {
            Shader.SetGlobalFloat(FogEnabledId, 0f);
            if (_exploredTex) Destroy(_exploredTex);
            if (_raysTex) Destroy(_raysTex);
        }

        void LateUpdate()
        {
            if (!viewer) return;
            if (!_controller) _controller = viewer.GetComponent<IsoPlayerController>();
            if (_hit == null || _hit.Length != rayCount) AllocateRays();

            float wantCone = coneAngle, wantRadius = viewRadius;
            if (_controller && _controller.IsAiming) { wantCone = aimConeAngle; wantRadius = aimViewRadius; }
            else if (_controller && _controller.IsSprinting) wantCone = sprintConeAngle;
            float k = 1f - Mathf.Exp(-coneLerpSpeed * Time.deltaTime);
            _curCone = Mathf.Lerp(_curCone, wantCone, k);
            _curRadius = Mathf.Lerp(_curRadius, wantRadius, k);

            float eyeH = _controller ? _controller.EyeHeight : eyeHeight;
            Vector3 eye = viewer.position + Vector3.up * eyeH;
            CastRays(eye);

            Vector3 fwd = viewer.forward;
            float facing = Mathf.Atan2(fwd.z, fwd.x);
            _eye = eye;
            _facing = facing;
            Shader.SetGlobalVector(FogEyeId, new Vector4(eye.x, eye.y, eye.z, facing));
            Shader.SetGlobalVector(FogConeId, new Vector4(_curCone * 0.5f * Mathf.Deg2Rad, _curRadius,
                peripheralAngle * 0.5f * Mathf.Deg2Rad, peripheralRadius));
            Shader.SetGlobalVector(FogCone2Id, new Vector4(awarenessRadius, peripheralLevel,
                Mathf.Max(0.001f, coneEdgeSoftness * Mathf.Deg2Rad), rayCount));
            Shader.SetGlobalVector(FogEdgeId, new Vector4(Mathf.Max(0.01f, rangeEdgeSoftness), wallMargin, 0, 0));
            Shader.SetGlobalFloat(FogExploredId, exploredLevel);
            Shader.SetGlobalVector(FogLookId, new Vector4(memoryBrightness, memoryDesaturation, memoryWallBrightness, unseenWallTopOutline));
            Shader.SetGlobalVector(FogUnseenId, new Vector4(unseenColor.r, unseenColor.g, unseenColor.b, unseenBrightness));

            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _timer = exploredInterval;
                UpdateGrid(eye, facing);
            }

            float stepIn = exploreFadeSpeed * Time.deltaTime;
            float stepOut = Time.deltaTime / Mathf.Max(0.01f, memoryFadeOutTime);
            float forgetBefore = Time.time - memoryDuration;
            bool forgets = memoryDuration > 0f;
            for (int i = 0; i < _explored.Length; i++)
            {
                // Remembered for memoryDuration after last seen, then slowly fades back to never-seen.
                if (_seen[i] && forgets && _lastSeen[i] < forgetBefore)
                {
                    _explored[i] = Mathf.MoveTowards(_explored[i], 0f, stepOut);
                    if (_explored[i] <= 0f) _seen[i] = false;
                }
                else
                    _explored[i] = Mathf.MoveTowards(_explored[i], _seen[i] ? 1f : 0f, stepIn);
                _pixels[i] = (byte)(_explored[i] * 255f);
            }
            _exploredTex.SetPixelData(_pixels, 0);
            _exploredTex.Apply(false);
        }

        float MaxRange => Mathf.Max(_curRadius, peripheralRadius, awarenessRadius);

        void CastRays(Vector3 eye)
        {
            float maxRange = MaxRange;
            float twoPi = Mathf.PI * 2f;
            for (int r = 0; r < rayCount; r++)
            {
                // Ray r points at angle ((r + 0.5) / N) * 2PI - PI, matching the shader's lookup.
                float a = (r + 0.5f) / rayCount * twoPi - Mathf.PI;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _hit[r] = Physics.Raycast(eye, dir, out RaycastHit h, maxRange, occluders, QueryTriggerInteraction.Ignore)
                    ? h.distance
                    : maxRange;
            }
            _raysTex.SetPixelData(_hit, 0);
            _raysTex.Apply(false);
        }

        /// <summary>
        /// In-sight value (0..1, peripheral gives peripheralLevel) for a point offset (cx, cz) from
        /// the eye. Same rules as the shader's SightAt.
        /// </summary>
        float SightOffset(float cx, float cz, float facing)
        {
            float d = Mathf.Sqrt(cx * cx + cz * cz);
            if (d >= MaxRange || _hit == null) return 0f;
            float twoPi = Mathf.PI * 2f;
            float a = Mathf.Atan2(cz, cx);
            float u = (a + Mathf.PI) / twoPi * rayCount - 0.5f;
            int r0 = Mathf.FloorToInt(u);
            float t = u - r0;
            r0 = (r0 % rayCount + rayCount) % rayCount;
            int r1 = (r0 + 1) % rayCount;
            float hit = Mathf.Lerp(_hit[r0], _hit[r1], t);
            if (d > hit + wallMargin) return 0f;

            float off = Mathf.Abs(Mathf.DeltaAngle(facing * Mathf.Rad2Deg, a * Mathf.Rad2Deg));
            float cone = (off <= _curCone * 0.5f && d <= _curRadius) ? 1f : 0f;
            float peri = (off <= peripheralAngle * 0.5f && d <= peripheralRadius) ? peripheralLevel : 0f;
            float near = d <= awarenessRadius ? 1f : 0f;
            return Mathf.Max(cone, Mathf.Max(peri, near));
        }

        /// <summary>Marks explored ground and keeps a CPU copy of in-sight per grid cell.</summary>
        void UpdateGrid(Vector3 eye, float facing)
        {
            float ex = eye.x, ez = eye.z;
            for (int y = 0; y < _h; y++)
            {
                float cz = worldOrigin.y + (y + 0.5f) * cellSize - ez;
                for (int x = 0; x < _w; x++)
                {
                    int i = y * _w + x;
                    float cx = worldOrigin.x + (x + 0.5f) * cellSize - ex;
                    float vis = SightOffset(cx, cz, facing);
                    _vis[i] = vis;
                    if (vis > 0.3f) { _seen[i] = true; _lastSeen[i] = Time.time; }
                }
            }
        }

        /// <summary>Exact in-sight value right now for a world point (0 = hidden, 1 = in the cone).</summary>
        public float InSight(Vector3 worldPos)
        {
            if (!viewer || _hit == null) return 0f;
            return SightOffset(worldPos.x - _eye.x, worldPos.z - _eye.z, _facing);
        }

        /// <summary>How strongly a point is remembered (0 = never seen or forgotten, 1 = remembered).</summary>
        public float Memory(Vector3 worldPos)
        {
            int x = Mathf.FloorToInt((worldPos.x - worldOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPos.z - worldOrigin.y) / cellSize);
            if (x < 0 || y < 0 || x >= _w || y >= _h || _explored == null) return 0f;
            return _explored[y * _w + x];
        }

        /// <summary>0 = unseen, exploredLevel = remembered, 1 = in sight (peripheral gives peripheralLevel).</summary>
        public float SampleVisibility(Vector3 worldPos)
        {
            int x = Mathf.FloorToInt((worldPos.x - worldOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPos.z - worldOrigin.y) / cellSize);
            if (x < 0 || y < 0 || x >= _w || y >= _h || _vis == null) return 0f;
            int i = y * _w + x;
            return Mathf.Max(_vis[i], _explored[i] * exploredLevel);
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
