using System.Collections.Generic;
using Survival.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace Survival.Fog
{
    /// <summary>
    /// Line-of-sight fog of war.
    ///
    /// Every frame the walls are rendered on the GPU as seen from the viewer's eye, in a thin 360°
    /// slice at eye height (a "vision shadow map": four 90° faces, the nearest wall distance per
    /// pixel). Only colliders on the occluder layers are drawn, using their collider shapes, so it
    /// blocks exactly what a ray would. Gameplay reads the map back a frame or two later; if the
    /// device can't, a fan of CPU rays is used instead. Low props below eye height do not block vision.
    ///
    /// Two layers reach the Survival/FogLit shader:
    /// - "In sight" is computed per pixel in the shader from the vision map and the vision cone settings, so its edges are crisp like a flashlight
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
        [Tooltip("The grid is updated every frame in this many interlaced passes (2 = half the rows each frame).")]
        [Range(1, 4)] public int gridInterlace = 2;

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
        [Tooltip("Width of the cone's side edge, in degrees. Small = sharp flashlight edge.")]
        public float coneEdgeSoftness = 3.5f;
        [Tooltip("Width of the fade at the end of the beam, in metres.")]
        public float rangeEdgeSoftness = 1f;
        [Tooltip("How fast the cone widens/narrows when sprinting or aiming starts and stops.")]
        public float coneLerpSpeed = 6f;
        [Tooltip("Lag of the cone behind the player's turn, in seconds (time constant: about 90% of a quick turn after 2.3x this). 0 = snaps.")]
        public float turnSmoothTime = 0.045f;
        [Tooltip("Seconds ground takes to fade from in sight to remembered when it leaves your view (visual only; gameplay stays exact).")]
        public float sightFadeOutTime = 0.5f;
        [Tooltip("Seconds newly seen ground takes to fade in (visual only). Hiding is slower than revealing, which feels natural.")]
        public float sightFadeInTime = 0.15f;

        [Header("Peripheral and close awareness")]
        public float peripheralAngle = 180f;
        public float peripheralRadius = 6f;
        [Range(0f, 1f)] public float peripheralLevel = 0.6f;
        public float awarenessRadius = 1.8f;

        [Header("Vision map")]
        [Tooltip("Render wall depth from the eye on the GPU (smooth, shimmer-free shadow edges). Falls back to CPU rays when the device can't read the map back.")]
        public bool gpuVision = true;
        [Tooltip("Shader that draws the vision map (Hidden/Survival/FogVision). Referenced here so builds include it.")]
        public Shader visionShader;
        [Tooltip("Size of one texel of the remembered-area texture, in metres (smaller = smoother edges).")]
        public float memoryTexel = 0.04f;
        [Tooltip("Size of one texel of the top-down wall outline map, in metres.")]
        public float footprintTexel = 0.025f;

        [Header("Obstacle heights (above their own floor)")]
        [Tooltip("Obstacles at least this tall always block sight (walls, closed doors, fridge, wardrobe, shelves).")]
        public float fullCoverHeight = 1.5f;
        [Tooltip("Obstacles at least this tall (but below full) block sight only while crouched (counters, island, sofas, sills). Lower ones never block.")]
        public float lowCoverHeight = 0.5f;

        [Tooltip("CPU fallback: rays around the eye, and gameplay's source until the first GPU readback arrives.")]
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
        public enum FogStyle { Dark, Haze, TacticalMap, Blueprint }
        [Header("Style")]
        [Tooltip("Dark: the brightness values above. Haze: a light grey haze. Tactical map: remembered areas keep faded colours with light wall outlines, never-seen areas are a dark drifting mist.")]
        public FogStyle style = FogStyle.TacticalMap;

        [Header("Tactical map")]
        [Tooltip("How much of their real colour remembered areas keep (0 = grey, 1 = full colour).")]
        [Range(0f, 1f)] public float mapMemoryColour = 0.55f;
        [Tooltip("Brightness of remembered areas compared with in sight.")]
        [Range(0f, 1f)] public float mapMemoryBrightness = 0.85f;
        [Tooltip("How much of the real scene (dimmed) shows through the never-seen mist (0 = mist only).")]
        [Range(0f, 1f)] public float mapUnseenScene = 0.45f;
        [Tooltip("Colour of the light outline on remembered wall tops.")]
        public Color mapWallOutline = new Color(0.85f, 0.87f, 0.9f);
        [Tooltip("Colour of the mist over never-seen areas.")]
        public Color mapMistColour = new Color(0.4f, 0.43f, 0.48f);
        [Tooltip("How much the mist brightness varies as it drifts (0 = flat).")]
        [Range(0f, 1f)] public float mapMistVariation = 0.12f;
        [Tooltip("Mist drift speed (m/s).")]
        public float mapMistSpeed = 0.25f;
        [Tooltip("Width of the soft edge at the sides of wall shadows and doorways (m). Visual only.")]
        public float mapSoftEdge = 0.5f;

        [Header("Screen-space fog (any material)")]
        [Tooltip("Draw the fog as a full-screen pass over the finished image instead of inside the Survival/FogLit material, so it works with any material (Synty shader graphs, URP Lit). Needs the FogOfWarScreen pass on the renderer (Survival > Fog > Add screen-space pass). Tactical map look only.")]
        public bool screenSpace;
        [Tooltip("Screen-space: brightness of remembered areas compared with the lit scene.")]
        [Range(0f, 1f)] public float screenMemoryBrightness = 0.5f;
        [Tooltip("Screen-space: brightness of the grey layout hint under the never-seen mist.")]
        [Range(0f, 1f)] public float screenUnseenBrightness = 0.35f;
        [Tooltip("Screen-space: strength of the light outline on wall tops.")]
        [Range(0f, 1f)] public float screenWallOutline = 0.6f;
        [Tooltip("Screen-space: height of the walls above the floor (m), so their tops get the outline.")]
        public float screenWallHeight = 3f;

        [Header("Blueprint")]
        [Tooltip("Paper colour of the blueprint (remembered floors; never seen is darker).")]
        public Color blueprintPaper = new Color(0.16f, 0.36f, 0.62f);
        [Tooltip("Colour of the blueprint line work.")]
        public Color blueprintLines = new Color(0.85f, 0.93f, 1f);
        [Tooltip("Strength of the 1 m grid on floors.")]
        [Range(0f, 1f)] public float blueprintGrid = 0.12f;

        [Header("Haze (cloudy-day look instead of black)")]
        [Tooltip("Legacy switch: with style Haze. Kept so old scenes load.")]
        public bool useHaze = true;
        public Color hazeColor = new Color(0.42f, 0.44f, 0.46f);
        [Tooltip("How much of the level shows through the haze in remembered areas (0 = flat haze, 1 = full grey detail).")]
        [Range(0f, 1f)] public float hazeMemoryDetail = 0.65f;
        [Tooltip("How much of the level shows through the haze where never seen. Keep below the remembered value.")]
        [Range(0f, 1f)] public float hazeUnseenDetail = 0.15f;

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
        static readonly int FogRecentId = Shader.PropertyToID("_FogRecent");
        static readonly int FogFacesId = Shader.PropertyToID("_FogFaces");
        static readonly int FogVisionId = Shader.PropertyToID("_FogVision");
        static readonly int VisEyeId = Shader.PropertyToID("_VisEye");
        static readonly int VisFaceId = Shader.PropertyToID("_VisFace");
        static readonly int FogFootId = Shader.PropertyToID("_FogFoot");
        static readonly int FogFootParamsId = Shader.PropertyToID("_FogFootParams");
        static readonly int FogMemId = Shader.PropertyToID("_FogMem");
        static readonly int FogMemPrevId = Shader.PropertyToID("_FogMemPrev");
        static readonly int FogMemParamsId = Shader.PropertyToID("_FogMemParams");
        static readonly int MemPassId = Shader.PropertyToID("_MemPass");
        static readonly int FogScreenId = Shader.PropertyToID("_FogScreen");
        static readonly int FogScreenLookId = Shader.PropertyToID("_FogScreenLook");

        /// <summary>Memory of one storey.</summary>
        class FloorMem
        {
            public float[] explored; public bool[] seen; public float[] lastSeen;
            public bool[] wallCell; public bool[] isActive; public byte[] pixels;
            public readonly List<int> active = new();
            public Texture2D tex;
        }
        FloorMem[] _mem;
        int _floor = -1;

        Texture2D _exploredTex;
        Texture2D _raysTex;
        float[] _hit;        // CPU rays (fallback)
        float[] _vis;        // CPU copy of "in sight" per cell, for gameplay queries
        float[] _explored;   // 0..1, fades in
        bool[] _seen;
        float[] _lastSeen;   // Time.time the cell was last in sight
        bool[] _wallCell;    // cell lies under a wall or tall prop (its top may be remembered with wallMargin)
        bool[] _isActive;    // cell is in _active (remembered or fading)
        RectInt[] _lastBox;  // grid cells updated by the last pass of each interlace phase
        int _phase;
        byte[] _pixels;
        int _w, _h;
        IsoPlayerController _controller;
        float _curCone, _curRadius;
        float _farthestHit;
        Vector3 _eye;
        float _facing;                 // radians, smoothed
        float _facingDeg;
        // Per-frame constants for SightOffset.
        float _cosF, _sinF, _cosCone, _cosPeri, _maxR;
        bool _facingInit;

        // Recently in sight (visual fade-out), current storey only.
        float[] _recent; byte[] _recentPx; Texture2D _recentTex;
        readonly List<int> _recentList = new();
        bool[] _inRecent;

        // GPU vision map.
        bool _gpu;                      // GPU map is drawn and sampled by the shader
        RenderTexture _facesRT;
        int _faceRes;
        bool _halfFormat;
        float[] _faceHit;               // CPU copy from readback
        bool _faceValid;
        Vector3 _faceEye;               // eye the read-back map was drawn from
        float _losDx, _losDz;           // current eye minus that eye (line of sight is tested from where the map was drawn)
        int _pending;
        CommandBuffer _cmd;
        Material _visMat;
        Mesh _cube;
        readonly List<Collider> _occ = new();
        float _occRefreshAt;
        readonly List<Matrix4x4[]> _batches = new();
        readonly List<(Mesh mesh, Matrix4x4 m)> _meshes = new();
        RenderTexture _footRT;               // top-down outline of what blocks sight (current storey)
        RenderTexture[,] _memRT;             // per storey, ping-pong: r = seen (smooth edge), g = memory timer, b = recently in sight
        int[] _memCur;
        int _memW, _memH;
        float _decayAcc;

        /// <summary>
        /// Layer for sound rings and last-seen ghosts: "FogMarkers" when the project has it (the renderer
        /// draws that layer after the screen-space fog, so markers are never hidden by it), else Ignore Raycast.
        /// </summary>
        public static int MarkerLayer
        {
            get { int l = LayerMask.NameToLayer("FogMarkers"); return l >= 0 ? l : 2; }
        }

        /// <summary>True when the GPU vision map is in use (false = CPU rays).</summary>
        public bool UsingGpuVision => _gpu;
        /// <summary>True once gameplay reads the GPU map (before that, CPU rays are used).</summary>
        public bool GpuReadbackReady => _gpu && _faceValid;

        void OnEnable()
        {
            _w = Mathf.Max(1, Mathf.CeilToInt(worldSize.x / cellSize));
            _h = Mathf.Max(1, Mathf.CeilToInt(worldSize.y / cellSize));
            int n = _w * _h;
            _vis = new float[n];
            _lastBox = new RectInt[4];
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
            _recent = new float[n]; _recentPx = new byte[n]; _inRecent = new bool[n]; _recentList.Clear();
            _recentTex = new Texture2D(_w, _h, TextureFormat.R8, false, true)
            {
                name = "FogRecent", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            _recentTex.SetPixelData(_recentPx, 0);
            _recentTex.Apply(false);
            Shader.SetGlobalTexture(FogRecentId, _recentTex);

            _floor = -1;
            UseFloor(0);
            AllocateRays();
            SetupGpu();

            Shader.SetGlobalVector(FogParamsId, new Vector4(worldOrigin.x, worldOrigin.y,
                1f / (_w * cellSize), 1f / (_h * cellSize)));
            // Screen-space mode: the full-screen pass draws the fog, so FogLit materials must not draw it too.
            Shader.SetGlobalFloat(FogEnabledId, screenSpace ? 0f : 1f);
            Shader.SetGlobalFloat(FogScreenId, screenSpace ? 1f : 0f);
            _curCone = coneAngle;
            _curRadius = viewRadius;
            _facingInit = false;
        }

        void SetupGpu()
        {
            _gpu = false; _faceValid = false; _pending = 0;
            if (!visionShader) visionShader = Shader.Find("Hidden/Survival/FogVision");
            if (!gpuVision || !visionShader || !visionShader.isSupported || !SystemInfo.supportsAsyncGPUReadback) return;
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)) return;
            RenderTextureFormat fmt;
            if (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat)) { fmt = RenderTextureFormat.RFloat; _halfFormat = false; }
            else if (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf)) { fmt = RenderTextureFormat.RHalf; _halfFormat = true; }
            else return;

            // Four 90° faces side by side in one row: 4 x 1024 where allowed, else 4 x 512.
            _faceRes = SystemInfo.maxTextureSize >= 4096 ? 1024 : 512;
            _facesRT = new RenderTexture(_faceRes * 4, 1, 24, fmt)
            {
                name = "FogVisionMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false
            };
            _facesRT.Create();
            _faceHit = new float[_faceRes * 4];
            _visMat = new Material(visionShader) { name = "FogVision", enableInstancing = SystemInfo.supportsInstancing, hideFlags = HideFlags.HideAndDontSave };
            _cube = BuildCube();
            _cmd = new CommandBuffer { name = "Fog vision map" };
            _occRefreshAt = 0f;

            // Top-down outline map and the smooth memory textures cover the same world rectangle.
            int fw = Mathf.CeilToInt(worldSize.x / footprintTexel), fh = Mathf.CeilToInt(worldSize.y / footprintTexel);
            _footRT = new RenderTexture(fw, fh, 0, RenderTextureFormat.R8)
            { name = "FogFootprint", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false };
            _footRT.Create();
            Shader.SetGlobalVector(FogFootParamsId, new Vector4(worldOrigin.x, worldOrigin.y, 1f / (fw * footprintTexel), 1f / (fh * footprintTexel)));
            Shader.SetGlobalTexture(FogFootId, _footRT);

            _memW = Mathf.CeilToInt(worldSize.x / memoryTexel); _memH = Mathf.CeilToInt(worldSize.y / memoryTexel);
            _memRT = new RenderTexture[floorCount, 2];
            _memCur = new int[floorCount];
            var clear = new CommandBuffer();
            for (int f = 0; f < floorCount; f++)
                for (int j = 0; j < 2; j++)
                {
                    var rt = _memRT[f, j] = new RenderTexture(_memW, _memH, 0, RenderTextureFormat.ARGBHalf)
                    { name = $"FogMemory_{f}_{j}", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false };
                    rt.Create();
                    clear.SetRenderTarget(rt); clear.ClearRenderTarget(false, true, Color.clear);
                }
            Graphics.ExecuteCommandBuffer(clear);
            clear.Release();
            Shader.SetGlobalFloat("_FogMemTexel", memoryTexel);
            Shader.SetGlobalVector(FogMemParamsId, new Vector4(worldOrigin.x, worldOrigin.y, 1f / (_memW * memoryTexel), 1f / (_memH * memoryTexel)));
            _decayAcc = 0f;

            _gpu = true;
            Shader.SetGlobalTexture(FogFacesId, _facesRT);
        }

        static Mesh BuildCube()
        {
            var m = new Mesh { name = "FogVisionCube", hideFlags = HideFlags.HideAndDontSave };
            var v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
            m.vertices = v;
            m.triangles = new[]
            {
                0, 2, 3, 0, 3, 1,  4, 5, 7, 4, 7, 6,  0, 1, 5, 0, 5, 4,
                2, 6, 7, 2, 7, 3,  0, 4, 6, 0, 6, 2,  1, 3, 7, 1, 7, 5,
            };
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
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
            for (int i = 0; i < _lastBox.Length; i++) _lastBox[i] = new RectInt(0, 0, 0, 0);
            // The fade-out belongs to the storey just left.
            foreach (int i in _recentList) { _recent[i] = 0f; _recentPx[i] = 0; _inRecent[i] = false; }
            _recentList.Clear();
            if (_recentTex) { _recentTex.SetPixelData(_recentPx, 0); _recentTex.Apply(false); }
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
            Shader.SetGlobalFloat(FogScreenId, 0f);
            if (_mem != null) foreach (var m in _mem) if (m.tex) Destroy(m.tex);
            if (_raysTex) Destroy(_raysTex);
            if (_recentTex) Destroy(_recentTex);
            if (_gpu) AsyncGPUReadback.WaitAllRequests();
            _gpu = false;
            if (_facesRT) { _facesRT.Release(); Destroy(_facesRT); }
            if (_footRT) { _footRT.Release(); Destroy(_footRT); }
            if (_memRT != null) foreach (var rt in _memRT) if (rt) { rt.Release(); Destroy(rt); }
            _memRT = null;
            if (_visMat) Destroy(_visMat);
            if (_cube) Destroy(_cube);
            _cmd?.Release(); _cmd = null;
            _faceHit = null;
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
            _eye = eye;

            // The cone eases toward where the player faces instead of snapping.
            Vector3 fwd = viewer.forward;
            float wantDeg = Mathf.Atan2(fwd.z, fwd.x) * Mathf.Rad2Deg;
            if (!_facingInit || turnSmoothTime <= 0f) { _facingDeg = wantDeg; _facingInit = true; }
            else _facingDeg += Mathf.DeltaAngle(_facingDeg, wantDeg) * (1f - Mathf.Exp(-Time.deltaTime / turnSmoothTime));
            _facingDeg = Mathf.Repeat(_facingDeg + 180f, 360f) - 180f;
            float facing = _facingDeg * Mathf.Deg2Rad;
            _facing = facing;
            CacheShape();


            Shader.SetGlobalVector(FogEyeId, new Vector4(eye.x, eye.y, eye.z, facing));
            Shader.SetGlobalVector(FogConeId, new Vector4(_curCone * 0.5f * Mathf.Deg2Rad, _curRadius,
                peripheralAngle * 0.5f * Mathf.Deg2Rad, peripheralRadius));
            Shader.SetGlobalVector(FogCone2Id, new Vector4(awarenessRadius, peripheralLevel,
                Mathf.Max(0.001f, coneEdgeSoftness * Mathf.Deg2Rad), rayCount));
            Shader.SetGlobalVector(FogEdgeId, new Vector4(Mathf.Max(0.01f, rangeEdgeSoftness), wallMargin, _floor * levelHeight, 0));
            Shader.SetGlobalVector(FogVisionId, new Vector4(_faceRes, _gpu ? 1f : 0f, MaxRange, 0));
            Shader.SetGlobalFloat(FogExploredId, ExploredLevel);
            Shader.SetGlobalVector(FogLookId, new Vector4(memoryBrightness, memoryDesaturation, memoryWallBrightness, unseenWallTopOutline));
            Shader.SetGlobalVector(FogUnseenId, new Vector4(unseenColor.r, unseenColor.g, unseenColor.b, unseenBrightness));
            var haze = hazeColor.linear;   // authored in sRGB like other colours
            Shader.SetGlobalVector("_FogHaze", new Vector4(haze.r, haze.g, haze.b, style == FogStyle.Haze ? 1f : 0f));
            var paper = blueprintPaper.linear; var lines = blueprintLines.linear;
            Shader.SetGlobalVector("_FogBlue", new Vector4(paper.r, paper.g, paper.b, style == FogStyle.Blueprint ? 1f : 0f));
            Shader.SetGlobalVector("_FogBlue2", new Vector4(lines.r, lines.g, lines.b, blueprintGrid));
            var mist = mapMistColour.linear; var outline = mapWallOutline.linear;
            Shader.SetGlobalVector("_FogMap2", new Vector4(mapUnseenScene, 0f, 0f, 0f));
            Shader.SetGlobalVector("_FogMap", new Vector4(mapMemoryColour, mapMemoryBrightness, mapMistVariation, style == FogStyle.TacticalMap ? 1f : 0f));
            Shader.SetGlobalVector("_FogMist", new Vector4(mist.r, mist.g, mist.b, mapMistSpeed));
            Shader.SetGlobalVector("_FogOutline", new Vector4(outline.r, outline.g, outline.b, Mathf.Max(0f, mapSoftEdge)));
            Shader.SetGlobalVector("_FogHaze2", new Vector4(hazeMemoryDetail, hazeUnseenDetail, 0f, 0f));
            Shader.SetGlobalVector(FogScreenLookId, new Vector4(screenMemoryBrightness, screenUnseenBrightness, screenWallOutline, screenWallHeight));
            Shader.SetGlobalFloat(FogScreenId, screenSpace && _gpu ? 1f : 0f);   // the screen pass needs the GPU vision map

            if (_gpu) RenderVision(eye);
            if (!_gpu || !_faceValid) { CastRays(eye); _losDx = _losDz = 0f; }
            else { _losDx = eye.x - _faceEye.x; _losDz = eye.z - _faceEye.z; }

            // Part of the grid every frame (interlaced rows), so memory never steps at a low rate.
            int passes = Mathf.Clamp(gridInterlace, 1, 4);
            _phase = (_phase + 1) % passes;
            UpdateGrid(eye, facing, _phase, passes);

            FadeMemory();
            FadeRecent();
        }

        void FadeMemory()
        {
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
                if (changed && !_gpu)   // the GPU path draws its own smooth memory
                {
                    m.tex.SetPixelData(m.pixels, 0);
                    m.tex.Apply(false);
                }
            }
        }

        void FadeRecent()
        {
            if (_gpu || _recentList.Count == 0) return;
            float step = Time.deltaTime / Mathf.Max(0.01f, sightFadeOutTime);
            for (int j = _recentList.Count - 1; j >= 0; j--)
            {
                int i = _recentList[j];
                float v = _recent[i] - step;
                if (v <= 0f)
                {
                    v = 0f; _inRecent[i] = false;
                    _recentList[j] = _recentList[_recentList.Count - 1];
                    _recentList.RemoveAt(_recentList.Count - 1);
                }
                _recent[i] = v;
                _recentPx[i] = (byte)(v * 255f);
            }
            _recentTex.SetPixelData(_recentPx, 0);
            _recentTex.Apply(false);
        }

        float MaxRange => Mathf.Max(_curRadius, peripheralRadius, awarenessRadius);

        void CacheShape()
        {
            _cosF = Mathf.Cos(_facing); _sinF = Mathf.Sin(_facing);
            _cosCone = Mathf.Cos(_curCone * 0.5f * Mathf.Deg2Rad);
            _cosPeri = Mathf.Cos(peripheralAngle * 0.5f * Mathf.Deg2Rad);
            _maxR = MaxRange;
        }

        /// <summary>Two neighbouring wall distances: blend them, but across a corner (big jump) take the nearer sample's side, so no wedge leaks past the corner.</summary>
        static float Blend(float h0, float h1, float t) => Mathf.Abs(h0 - h1) > 0.25f ? (t < 0.5f ? h0 : h1) : h0 + (h1 - h0) * t;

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

        // ---------- GPU vision map ----------

        void RefreshOccluders()
        {
            _occ.Clear();
            foreach (var c in FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (!c.isTrigger && (occluders.value & (1 << c.gameObject.layer)) != 0 && !(c is CharacterController))
                    _occ.Add(c);
        }

        /// <summary>
        /// Draws every occluder collider that crosses eye height and is in range into the four 90°
        /// faces (nearest horizontal distance per pixel), then asks for a readback for gameplay.
        /// Collider shapes are drawn (not the visible meshes), so the map blocks exactly what a ray would.
        /// </summary>
        void RenderVision(Vector3 eye)
        {
            if (Time.unscaledTime >= _occRefreshAt) { RefreshOccluders(); _occRefreshAt = Time.unscaledTime + 1f; }
            float range = MaxRange + 0.5f;
            float r2 = range * range;
            int boxes = 0;
            _meshes.Clear();
            bool crouched = _controller && _controller.IsCrouching;
            int viewerFloor = _floor;
            foreach (var c in _occ)
            {
                if (!c || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                var b = c.bounds;
                if (eye.y > b.max.y + 3f || eye.y < b.min.y || b.SqrDistance(eye) > r2) continue;
                // Thin posts and pillars don't cast floor shadows (gameplay line checks still see them).
                if (b.size.x < 0.35f && b.size.z < 0.35f) continue;
                // Height class: full cover always blocks, low cover only while crouched, the rest never.
                // Cover below eye height on the viewer's storey is stretched up to the eye so the slice sees it.
                float stretchTo = 0f;
                if (eye.y > b.max.y)
                {
                    int f = FloorOf(b.min.y + 0.05f);
                    if (f != viewerFloor) continue;
                    float top = b.max.y - f * levelHeight;
                    bool blocks = top >= fullCoverHeight || (crouched && top >= lowCoverHeight);
                    if (!blocks) continue;
                    stretchTo = eye.y + 0.2f;
                }
                Matrix4x4 m;
                if (c is BoxCollider bc)
                {
                    var t = bc.transform;
                    Vector3 center = bc.center, size = bc.size;
                    if (stretchTo > 0f)
                    {
                        if (Vector3.Dot(t.up, Vector3.up) < 0.99f || Mathf.Abs(t.lossyScale.y) < 1e-4f) { m = Matrix4x4.TRS(new Vector3(b.center.x, (b.min.y + stretchTo) * 0.5f, b.center.z), Quaternion.identity, new Vector3(b.size.x, stretchTo - b.min.y, b.size.z)); goto add; }
                        float extra = (stretchTo - b.max.y) / Mathf.Abs(t.lossyScale.y);
                        center.y += extra * 0.5f; size.y += extra;
                    }
                    Vector3 lp = t.InverseTransformPoint(eye) - center, hs = size * 0.5f;
                    if (Mathf.Abs(lp.x) < hs.x && Mathf.Abs(lp.y) < hs.y && Mathf.Abs(lp.z) < hs.z) continue; // eye inside: a ray ignores it too
                    m = t.localToWorldMatrix * Matrix4x4.TRS(center, Quaternion.identity, size);
                }
                else if (c is MeshCollider mc && mc.sharedMesh && stretchTo <= 0f)
                {
                    _meshes.Add((mc.sharedMesh, mc.transform.localToWorldMatrix));
                    continue;
                }
                else
                {
                    float y1 = Mathf.Max(b.max.y, stretchTo);
                    if (b.Contains(eye) || (b.min.y <= eye.y && eye.y <= y1 && new Bounds(b.center, new Vector3(b.size.x, 1e4f, b.size.z)).Contains(eye))) continue;
                    m = Matrix4x4.TRS(new Vector3(b.center.x, (b.min.y + y1) * 0.5f, b.center.z), Quaternion.identity, new Vector3(b.size.x, y1 - b.min.y, b.size.z));
                }
                add:
                int bi = boxes / 1023;
                if (bi >= _batches.Count) _batches.Add(new Matrix4x4[1023]);
                _batches[bi][boxes % 1023] = m;
                boxes++;
            }

            _cmd.Clear();
            _cmd.SetRenderTarget(_facesRT);
            _cmd.ClearRenderTarget(true, true, new Color(1000f, 0f, 0f, 0f));
            _cmd.SetGlobalVector(VisEyeId, eye);
            bool instanced = _visMat.enableInstancing;
            for (int f = 0; f < 4; f++)
            {
                float c = f * Mathf.PI * 0.5f;
                _cmd.SetViewport(new Rect(f * _faceRes, 0, _faceRes, 1));
                _cmd.SetGlobalVector(VisFaceId, new Vector4(Mathf.Cos(c), Mathf.Sin(c), 0f, 0f));
                for (int bi = 0; bi * 1023 < boxes; bi++)
                {
                    int count = Mathf.Min(1023, boxes - bi * 1023);
                    if (instanced) _cmd.DrawMeshInstanced(_cube, 0, _visMat, 0, _batches[bi], count);
                    else for (int i = 0; i < count; i++) _cmd.DrawMesh(_cube, _batches[bi][i], _visMat, 0, 0);
                }
                foreach (var (mesh, mm) in _meshes)
                    for (int sub = 0; sub < mesh.subMeshCount; sub++) _cmd.DrawMesh(mesh, mm, _visMat, sub, 0);
            }

            // Top-down outline of the same shapes: lets the shader light a wall as one solid block.
            _cmd.SetRenderTarget(_footRT);
            _cmd.ClearRenderTarget(false, true, Color.clear);
            for (int bi = 0; bi * 1023 < boxes; bi++)
            {
                int count = Mathf.Min(1023, boxes - bi * 1023);
                if (instanced) _cmd.DrawMeshInstanced(_cube, 0, _visMat, 1, _batches[bi], count);
                else for (int i = 0; i < count; i++) _cmd.DrawMesh(_cube, _batches[bi][i], _visMat, 0, 1);
            }
            foreach (var (mesh, mm) in _meshes)
                for (int sub = 0; sub < mesh.subMeshCount; sub++) _cmd.DrawMesh(mesh, mm, _visMat, sub, 1);

            // Remembered area, drawn smoothly at memoryTexel: r = seen (anti-aliased edge), g = timer, b = recently in sight.
            _decayAcc += Time.deltaTime;
            float decayG = 0f;
            if (_decayAcc >= 0.1f) { decayG = memoryDuration > 0f ? _decayAcc / Mathf.Max(0.01f, memoryFadeOutTime) : 0f; _decayAcc = 0f; }
            float hold = memoryDuration > 0f ? 1f + memoryDuration / Mathf.Max(0.01f, memoryFadeOutTime) : 60000f;
            float decayB = Time.deltaTime / Mathf.Max(0.01f, sightFadeOutTime);
            for (int f = 0; f < floorCount; f++)
            {
                int src = _memCur[f], dst = 1 - src;
                _cmd.SetGlobalTexture(FogMemPrevId, _memRT[f, src]);
                _cmd.SetGlobalVector(MemPassId, new Vector4(decayG, decayB, hold, f == _floor ? 1f : 0f));
                _cmd.SetGlobalVector("_MemPass2", new Vector4(Time.deltaTime / Mathf.Max(0.01f, sightFadeInTime), 0f, 0f, 0f));
                _cmd.SetRenderTarget(_memRT[f, dst]);
                _cmd.DrawProcedural(Matrix4x4.identity, _visMat, 2, MeshTopology.Triangles, 3);
                _memCur[f] = dst;
            }
            Graphics.ExecuteCommandBuffer(_cmd);
            Shader.SetGlobalTexture(FogMemId, _memRT[_floor, _memCur[_floor]]);

            if (_pending < 3)
            {
                _pending++;
                Vector3 drawnFrom = eye;
                AsyncGPUReadback.Request(_facesRT, 0, r => OnReadback(r, drawnFrom));
            }
        }

        void OnReadback(AsyncGPUReadbackRequest req, Vector3 drawnFrom)
        {
            _pending = Mathf.Max(0, _pending - 1);
            if (!this || _faceHit == null || req.hasError) return;
            float maxR = MaxRange, far = 0f;
            if (_halfFormat)
            {
                var d = req.GetData<ushort>();
                if (d.Length < _faceHit.Length) return;
                for (int i = 0; i < _faceHit.Length; i++) _faceHit[i] = Mathf.HalfToFloat(d[i]);
            }
            else
            {
                var d = req.GetData<float>();
                if (d.Length < _faceHit.Length) return;
                Unity.Collections.NativeArray<float>.Copy(d, _faceHit, _faceHit.Length);
            }
            for (int i = 0; i < _faceHit.Length; i++) far = Mathf.Max(far, Mathf.Min(_faceHit[i], maxR));
            _farthestHit = far + Vector3.Distance(drawnFrom, _eye);
            _faceEye = drawnFrom;
            _faceValid = true;
        }

        /// <summary>Distance to the nearest wall at eye height in the direction a (radians, atan2(z, x)).</summary>
        float HitAt(float a)
        {
            if (_gpu && _faceValid)
            {
                const float Quarter = Mathf.PI * 0.5f;
                int k = Mathf.RoundToInt(a / Quarter);
                float th = a - k * Quarter;
                k = ((k % 4) + 4) % 4;
                float u = (Mathf.Tan(th) * 0.5f + 0.5f) * _faceRes - 0.5f;
                int i0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, _faceRes - 1);
                int i1 = Mathf.Min(i0 + 1, _faceRes - 1);
                float t = Mathf.Clamp01(u - i0);
                float maxR = MaxRange;
                return Blend(Mathf.Min(_faceHit[k * _faceRes + i0], maxR), Mathf.Min(_faceHit[k * _faceRes + i1], maxR), t);
            }
            float ur = (a + Mathf.PI) / (Mathf.PI * 2f) * rayCount - 0.5f;
            int r0 = Mathf.FloorToInt(ur);
            float tr = ur - r0;
            r0 = (r0 % rayCount + rayCount) % rayCount;
            int r1 = (r0 + 1) % rayCount;
            return Blend(_hit[r0], _hit[r1], tr);
        }

        /// <summary>Wall distance at eye height in a world direction (for tests and tools).</summary>
        public float WallDistance(float angleRad) => HitAt(angleRad);

        /// <summary>
        /// In-sight value (0..1, peripheral gives peripheralLevel) for a point offset (cx, cz) from
        /// the eye. Same rules as the shader's SightAt; margin is how far past the wall hit still counts.
        /// </summary>
        float SightOffset(float cx, float cz, float facing, float margin)
        {
            float d2 = cx * cx + cz * cz;
            if (d2 >= _maxR * _maxR || _hit == null) return 0f;
            float d = Mathf.Sqrt(d2);

            // Shape first (cheap), so most cells never need the wall lookup.
            float near = d <= awarenessRadius ? 1f : 0f;
            float cosOff = d > 1e-4f ? (cx * _cosF + cz * _sinF) / d : 1f;
            float cone = (d <= _curRadius && cosOff >= _cosCone) ? 1f : 0f;
            float peri = (d <= peripheralRadius && cosOff >= _cosPeri) ? peripheralLevel : 0f;
            float shape = Mathf.Max(cone, Mathf.Max(peri, near));
            if (shape <= 0f) return 0f;

            // Line of sight from where the wall map was drawn (the read-back map is a frame or two old;
            // testing from its own eye keeps it exact instead of shifting walls by the player's movement).
            float lx = cx + _losDx, lz = cz + _losDz;
            float ld = Mathf.Sqrt(lx * lx + lz * lz);
            return ld > HitAt(Mathf.Atan2(lz, lx)) + margin ? 0f : shape;
        }

        /// <summary>
        /// Marks explored ground and keeps a CPU copy of in-sight per grid cell. One interlaced pass
        /// (every passes-th row) runs each frame, and only the square of cells within vision range
        /// is visited, so the cost does not grow with the map size.
        /// </summary>
        void UpdateGrid(Vector3 eye, float facing, int phase, int passes)
        {
            // Clear this pass's rows that were in range last time.
            var last = _lastBox[phase];
            int ys = last.yMin + ((phase - last.yMin) % passes + passes) % passes;
            for (int y = ys; y < last.yMax; y += passes)
                for (int x = last.xMin; x < last.xMax; x++)
                    _vis[y * _w + x] = 0f;

            // Nothing past the farthest wall hit can be seen, so indoors the box stays small.
            float r = Mathf.Min(MaxRange, _farthestHit) + wallMargin + cellSize;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((eye.x - r - worldOrigin.x) / cellSize), 0, _w);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((eye.x + r - worldOrigin.x) / cellSize), 0, _w);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((eye.z - r - worldOrigin.y) / cellSize), 0, _h);
            int y1 = Mathf.Clamp(Mathf.CeilToInt((eye.z + r - worldOrigin.y) / cellSize), 0, _h);
            _lastBox[phase] = new RectInt(x0, y0, x1 - x0, y1 - y0);

            float ex = eye.x, ez = eye.z, now = Time.time;
            int yStart = y0 + ((phase - y0) % passes + passes) % passes;
            for (int y = yStart; y < y1; y += passes)
            {
                float cz = worldOrigin.y + (y + 0.5f) * cellSize - ez;
                float span = r * r - cz * cz;
                if (span <= 0f) continue;
                span = Mathf.Sqrt(span);
                int xa = Mathf.Max(x0, Mathf.FloorToInt((ex - span - worldOrigin.x) / cellSize));
                int xb = Mathf.Min(x1, Mathf.CeilToInt((ex + span - worldOrigin.x) / cellSize));
                for (int x = xa; x < xb; x++)
                {
                    int i = y * _w + x;
                    float cx = worldOrigin.x + (x + 0.5f) * cellSize - ex;
                    float vis = SightOffset(cx, cz, facing, objectMargin);
                    _vis[i] = vis;
                    // Wall and prop tops may be remembered across their thickness; floors only when truly seen.
                    float wallVis = (vis <= 0.3f && _wallCell[i]) ? SightOffset(cx, cz, facing, wallMargin) : 0f;
                    bool seen = vis > 0.3f || wallVis > 0.3f;
                    if (!seen) continue;
                    _seen[i] = true;
                    _lastSeen[i] = now;
                    if (!_isActive[i]) { _isActive[i] = true; _mem[_floor].active.Add(i); }
                    // Visual fade-out once it leaves sight (CPU fallback only).
                    if (_gpu) continue;
                    float rv = Mathf.Max(vis, wallVis);
                    if (rv > _recent[i]) _recent[i] = rv;
                    if (!_inRecent[i]) { _inRecent[i] = true; _recentList.Add(i); }
                }
            }
        }

        /// <summary>The eye position used for the latest vision update.</summary>
        public Vector3 EyePosition => _eye;

        /// <summary>Facing of the vision cone (degrees, atan2(z, x)); eases toward the player's facing.</summary>
        public float ConeFacingDegrees => _facingDeg;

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

        /// <summary>Visual fade-out value (0..1) of a point on the viewer's storey that recently left sight.</summary>
        public float RecentSight(Vector3 worldPos)
        {
            int x = Mathf.FloorToInt((worldPos.x - worldOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPos.z - worldOrigin.y) / cellSize);
            if (x < 0 || y < 0 || x >= _w || y >= _h || _recent == null) return 0f;
            return _recent[y * _w + x];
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
