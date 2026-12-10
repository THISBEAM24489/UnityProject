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

        [Header("Floors")]
        [Tooltip("Height of one storey. Each floor keeps its own memory of what was seen.")]
        public float levelHeight = 2.6f;
        [Min(1)] public int floorCount = 2;

        [Header("Vision cone (degrees are the full angle)")]
        public float coneAngle = 120f;
        public float viewRadius = 14f;
        public float sprintConeAngle = 90f;
        public float aimConeAngle = 60f;
        public float aimViewRadius = 18f;
        [Tooltip("Width of the cone's drawn side edge, in degrees (visual only: what counts as seen keeps a sharp edge).")]
        public float coneEdgeSoftness = 6f;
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
        [Tooltip("Extra distance past a ray hit that still counts as seen for wall and prop tops (drawn and remembered), so a top is lit across the wall's thickness.")]
        public float wallMargin = 0.3f;
        [Tooltip("Extra distance past a ray hit that still counts as seen for gameplay checks (enemies, loot) and floor memory. Keep small so nothing behind a wall counts as seen.")]
        public float objectMargin = 0.05f;
        [Tooltip("Layers that block vision. Ignore Raycast (player, enemies) and Glass (windows) are left out.")]
        public LayerMask occluders = ~((1 << 2) | (1 << 6));

        [Header("Look: how dark the fog is")]
        [Tooltip("Brightness of explored (remembered) areas: 0 = black, 1 = as bright as in sight.")]
        [Range(0f, 1f)] public float memoryBrightness = 0.3f;
        [Tooltip("How grey remembered areas look: 0 = full colour, 1 = fully grey.")]
        [Range(0f, 1f)] public float memoryDesaturation = 0.9f;
        [Tooltip("Extra darkening of remembered walls vs floors: 1 = same as floors, lower = darker walls.")]
        [Range(0f, 1f)] public float memoryWallBrightness = 0.75f;
        [Tooltip("Brightness of never-seen areas, drawn the same way as remembered areas (grey, darker walls). 0 = black.")]
        [Range(0f, 1f)] public float unseenBrightness = 0.2f;
        [Tooltip("Colour of unseen and remembered areas (multiplies their grey). Cold blue-grey reads as night.")]
        public Color fogTint = new Color(0.72f, 0.82f, 1f);
        [Tooltip("Extra tint added to never-seen areas (black = none).")]
        public Color unseenColor = Color.black;
        [Tooltip("Faint outline on never-seen wall tops so the floor plan stays readable (0 = off).")]
        [Range(0f, 0.5f)] public float unseenWallTopOutline = 0.016f;
        [Tooltip("How fast newly explored ground fades in from black.")]
        public float exploreFadeSpeed = 4f;
        [Tooltip("Seconds an area stays remembered after you last saw it (0 = remember forever).")]
        public float memoryDuration = 30f;
        [Tooltip("Seconds a forgotten area takes to fade from remembered back to never-seen.")]
        public float memoryFadeOutTime = 10f;

        /// <summary>Where remembered sits between never-seen (0) and in sight (1) in the shader blend.</summary>
        const float ExploredLevel = 0.3f;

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
        static readonly int FogTintId = Shader.PropertyToID("_FogTint");

        /// <summary>Memory of one storey.</summary>
        class FloorMem
        {
            public float[] explored; public bool[] seen; public float[] lastSeen;
            public bool[] wallCell; public bool[] isActive; public byte[] pixels;
            public readonly System.Collections.Generic.List<int> active = new();
            public Texture2D tex;
        }
        FloorMem[] _mem;
        int _floor = -1;

        Texture2D _exploredTex;
        Texture2D _raysTex;
        float[] _hit;
        float[] _vis;        // CPU copy of "in sight" per cell, for gameplay queries
        float[] _explored;   // 0..1, fades in
        bool[] _seen;
        float[] _lastSeen;   // Time.time the cell was last in sight
        bool[] _wallCell;    // cell lies under a wall or tall prop (its top may be remembered with wallMargin)
        bool[] _isActive;    // cell is in _active (remembered or fading)
        RectInt _lastBox;    // grid cells updated by the last UpdateGrid
        byte[] _pixels;
        int _w, _h;
        float _timer;
        IsoPlayerController _controller;
        float _curCone, _curRadius;
        float _farthestHit;
        Vector3 _eye;
        float _facing;

        void OnEnable()
        {
            _w = Mathf.Max(1, Mathf.CeilToInt(worldSize.x / cellSize));
            _h = Mathf.Max(1, Mathf.CeilToInt(worldSize.y / cellSize));
            int n = _w * _h;
            _vis = new float[n];
            _lastBox = new RectInt(0, 0, 0, 0);
            _mem = new FloorMem[floorCount];
            for (int f = 0; f < floorCount; f++)
            {
                var m = _mem[f] = new FloorMem
                {
                    explored = new float[n], seen = new bool[n], lastSeen = new float[n],
                    isActive = new bool[n], pixels = new byte[n],
                    wallCell = BuildWallMask(f * levelHeight),
                    tex = new Texture2D(_w, _h, TextureFormat.R8, false, true)
                    {
                        name = $"FogExplored_{f}", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                    },
                };
                m.tex.SetPixelData(m.pixels, 0);
                m.tex.Apply(false);
            }
            _floor = -1;
            UseFloor(0);
            AllocateRays();

            Shader.SetGlobalVector(FogParamsId, new Vector4(worldOrigin.x, worldOrigin.y,
                1f / (_w * cellSize), 1f / (_h * cellSize)));
            Shader.SetGlobalFloat(FogEnabledId, 1f);
            _timer = 0f;
            _curCone = coneAngle;
            _curRadius = viewRadius;
        }

        /// <summary>
        /// Marks grid cells under walls and tall props (doors and windows excluded), so their tops
        /// can be remembered while floor cells only count what is truly in sight.
        /// </summary>
        bool[] BuildWallMask(float baseY)
        {
            var mask = new bool[_w * _h];
            var hits = new Collider[4];
            var half = new Vector3(cellSize * 0.1f, 0.3f, cellSize * 0.1f); // cell centre must be inside the wall
            for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                var c = new Vector3(worldOrigin.x + (x + 0.5f) * cellSize, baseY + 1.2f, worldOrigin.y + (y + 0.5f) * cellSize);
                int n = Physics.OverlapBoxNonAlloc(c, half, hits, Quaternion.identity, occluders, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++)
                    if (!hits[k].GetComponentInParent<Survival.World.Door>()) { mask[y * _w + x] = true; break; }
            }
            return mask;
        }

        /// <summary>Storey index for a height (feet on a floor, or anything up to its ceiling).</summary>
        public int FloorOf(float y) => Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) / levelHeight), 0, floorCount - 1);

        /// <summary>Switch the memory shown and updated to another storey.</summary>
        void UseFloor(int f)
        {
            if (f == _floor) return;
            _floor = f;
            var m = _mem[f];
            _explored = m.explored; _seen = m.seen; _lastSeen = m.lastSeen; _wallCell = m.wallCell;
            _isActive = m.isActive; _pixels = m.pixels; _exploredTex = m.tex;
            System.Array.Clear(_vis, 0, _vis.Length);
            _lastBox = new RectInt(0, 0, 0, 0);
            Shader.SetGlobalTexture(FogTexId, _exploredTex);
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
            if (_mem != null) foreach (var m in _mem) if (m.tex) Destroy(m.tex);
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
            UseFloor(FloorOf(viewer.position.y));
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
            Shader.SetGlobalVector(FogEdgeId, new Vector4(Mathf.Max(0.01f, rangeEdgeSoftness), wallMargin, _floor * levelHeight, 0));
            Shader.SetGlobalFloat(FogExploredId, ExploredLevel);
            Shader.SetGlobalVector(FogLookId, new Vector4(memoryBrightness, memoryDesaturation, memoryWallBrightness, unseenWallTopOutline));
            Shader.SetGlobalVector(FogUnseenId, new Vector4(unseenColor.r, unseenColor.g, unseenColor.b, unseenBrightness));
            Shader.SetGlobalVector(FogTintId, fogTint);

            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _timer = exploredInterval;
                UpdateGrid(eye, facing);
            }

            // Only cells that are remembered or fading are touched each frame.
            float stepIn = exploreFadeSpeed * Time.deltaTime;
            float stepOut = Time.deltaTime / Mathf.Max(0.01f, memoryFadeOutTime);
            float forgetBefore = Time.time - memoryDuration;
            bool forgets = memoryDuration > 0f;
            foreach (var m in _mem)
            {
                bool changed = false;
                var active = m.active;
                for (int j = active.Count - 1; j >= 0; j--)
                {
                    int i = active[j];
                    float before = m.explored[i];
                    // Remembered for memoryDuration after last seen, then slowly fades back to never-seen.
                    if (m.seen[i] && forgets && m.lastSeen[i] < forgetBefore)
                    {
                        m.explored[i] = Mathf.MoveTowards(before, 0f, stepOut);
                        if (m.explored[i] <= 0f) m.seen[i] = false;
                    }
                    else
                        m.explored[i] = Mathf.MoveTowards(before, m.seen[i] ? 1f : 0f, stepIn);
                    if (m.explored[i] != before) { m.pixels[i] = (byte)(m.explored[i] * 255f); changed = true; }
                    if (!m.seen[i] && m.explored[i] <= 0f)
                    {
                        m.isActive[i] = false;
                        active[j] = active[active.Count - 1];
                        active.RemoveAt(active.Count - 1);
                    }
                }
                if (changed)
                {
                    m.tex.SetPixelData(m.pixels, 0);
                    m.tex.Apply(false);
                }
            }
        }

        float MaxRange => Mathf.Max(_curRadius, peripheralRadius, awarenessRadius);

        void CastRays(Vector3 eye)
        {
            float maxRange = MaxRange;
            float twoPi = Mathf.PI * 2f;
            _farthestHit = 0f;
            for (int r = 0; r < rayCount; r++)
            {
                // Ray r points at angle ((r + 0.5) / N) * 2PI - PI, matching the shader's lookup.
                float a = (r + 0.5f) / rayCount * twoPi - Mathf.PI;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _hit[r] = Physics.Raycast(eye, dir, out RaycastHit h, maxRange, occluders, QueryTriggerInteraction.Ignore)
                    ? h.distance
                    : maxRange;
                if (_hit[r] > _farthestHit) _farthestHit = _hit[r];
            }
            _raysTex.SetPixelData(_hit, 0);
            _raysTex.Apply(false);
        }

        /// <summary>
        /// In-sight value (0..1, peripheral gives peripheralLevel) for a point offset (cx, cz) from
        /// the eye. Same rules as the shader's SightAt; margin is how far past the ray hit still counts.
        /// </summary>
        float SightOffset(float cx, float cz, float facing, float margin)
        {
            float d2 = cx * cx + cz * cz;
            float maxR = MaxRange;
            if (d2 >= maxR * maxR || _hit == null) return 0f;
            float d = Mathf.Sqrt(d2);

            // Shape first (cheap), so most cells never need the ray lookup.
            float near = d <= awarenessRadius ? 1f : 0f;
            float cosOff = d > 1e-4f ? (cx * Mathf.Cos(facing) + cz * Mathf.Sin(facing)) / d : 1f;
            float cone = (d <= _curRadius && cosOff >= Mathf.Cos(_curCone * 0.5f * Mathf.Deg2Rad)) ? 1f : 0f;
            float peri = (d <= peripheralRadius && cosOff >= Mathf.Cos(peripheralAngle * 0.5f * Mathf.Deg2Rad)) ? peripheralLevel : 0f;
            float shape = Mathf.Max(cone, Mathf.Max(peri, near));
            if (shape <= 0f) return 0f;

            float a = Mathf.Atan2(cz, cx);
            float u = (a + Mathf.PI) / (Mathf.PI * 2f) * rayCount - 0.5f;
            int r0 = Mathf.FloorToInt(u);
            float t = u - r0;
            r0 = (r0 % rayCount + rayCount) % rayCount;
            int r1 = (r0 + 1) % rayCount;
            float hit = Mathf.Lerp(_hit[r0], _hit[r1], t);
            return d > hit + margin ? 0f : shape;
        }

        /// <summary>
        /// Marks explored ground and keeps a CPU copy of in-sight per grid cell. Only the square of
        /// cells within vision range is visited, so the cost does not grow with the map size.
        /// </summary>
        void UpdateGrid(Vector3 eye, float facing)
        {
            // Clear cells that were in range last time.
            for (int y = _lastBox.yMin; y < _lastBox.yMax; y++)
                for (int x = _lastBox.xMin; x < _lastBox.xMax; x++)
                    _vis[y * _w + x] = 0f;

            // Nothing past the farthest ray hit can be seen, so indoors the box stays small.
            float r = Mathf.Min(MaxRange, _farthestHit) + wallMargin + cellSize;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((eye.x - r - worldOrigin.x) / cellSize), 0, _w);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((eye.x + r - worldOrigin.x) / cellSize), 0, _w);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((eye.z - r - worldOrigin.y) / cellSize), 0, _h);
            int y1 = Mathf.Clamp(Mathf.CeilToInt((eye.z + r - worldOrigin.y) / cellSize), 0, _h);
            _lastBox = new RectInt(x0, y0, x1 - x0, y1 - y0);

            float ex = eye.x, ez = eye.z, now = Time.time;
            for (int y = y0; y < y1; y++)
            {
                float cz = worldOrigin.y + (y + 0.5f) * cellSize - ez;
                for (int x = x0; x < x1; x++)
                {
                    int i = y * _w + x;
                    float cx = worldOrigin.x + (x + 0.5f) * cellSize - ex;
                    float vis = SightOffset(cx, cz, facing, objectMargin);
                    _vis[i] = vis;
                    // Wall and prop tops may be remembered across their thickness; floors only when truly seen.
                    bool seen = vis > 0.3f || (_wallCell[i] && SightOffset(cx, cz, facing, wallMargin) > 0.3f);
                    if (!seen) continue;
                    _seen[i] = true;
                    _lastSeen[i] = now;
                    if (!_isActive[i]) { _isActive[i] = true; _mem[_floor].active.Add(i); }
                }
            }
        }

        /// <summary>The eye position used for the latest vision update.</summary>
        public Vector3 EyePosition => _eye;

        /// <summary>Exact in-sight value right now for a world point (0 = hidden, 1 = in the cone).</summary>
        public float InSight(Vector3 worldPos)
        {
            if (!viewer || _hit == null) return 0f;
            return SightOffset(worldPos.x - _eye.x, worldPos.z - _eye.z, _facing, objectMargin);
        }

        /// <summary>
        /// Full 3D check: the point is inside the vision shape, no wall is in the way at eye height,
        /// and nothing (low props included) blocks the straight line from the eye to it. A target
        /// crouched behind a counter is hidden even though the counter is below eye height.
        /// </summary>
        public bool CanSee(Vector3 worldPos, float threshold = 0.5f)
        {
            if (InSight(worldPos) < threshold) return false;
            return !Physics.Linecast(_eye, worldPos, occluders, QueryTriggerInteraction.Ignore);
        }

        /// <summary>How strongly a point is remembered (0 = never seen or forgotten, 1 = remembered).</summary>
        public float Memory(Vector3 worldPos)
        {
            int x = Mathf.FloorToInt((worldPos.x - worldOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPos.z - worldOrigin.y) / cellSize);
            if (x < 0 || y < 0 || x >= _w || y >= _h || _mem == null) return 0f;
            return _mem[FloorOf(worldPos.y)].explored[y * _w + x];
        }

        /// <summary>0 = unseen, 0.3 = remembered, 1 = in sight (peripheral gives peripheralLevel).</summary>
        public float SampleVisibility(Vector3 worldPos)
        {
            int x = Mathf.FloorToInt((worldPos.x - worldOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPos.z - worldOrigin.y) / cellSize);
            if (x < 0 || y < 0 || x >= _w || y >= _h || _vis == null) return 0f;
            int i = y * _w + x;
            return Mathf.Max(_vis[i], _explored[i] * ExploredLevel);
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
