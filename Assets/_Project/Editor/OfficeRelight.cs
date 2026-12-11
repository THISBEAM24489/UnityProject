using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Survival.EditorTools
{
    /// <summary>
    /// Relights OfficeLightTest with the URP 3D Sample recipe (see .claude/skills/scene-lighting):
    /// a light inside every lamp, screen and window, warm lamps against cool night light,
    /// light and reflection probes per room, a Shadowmask bake and per-room grade volumes.
    /// </summary>
    public static class OfficeRelight
    {
        const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
        const string RootName = "SampleRecipeLighting";
        const float Tile = 2.5f;

        // Colour temperatures (Kelvin): warm lamps against cool fill, as in the Garden scene.
        const float CeilingK = 3500f, LampK = 2700f, StreetK = 3000f, ScreenK = 7000f, WindowK = 9000f;

        public class Room { public int id; public List<Vector2Int> cells = new(); public float floorY; public bool outdoor; public Rect rect; }

        [MenuItem("Survival/Office/Relight (sample recipe)")]
        static void SetupMenu() => Debug.Log(Setup());

        [MenuItem("Survival/Office/Bake lighting")]
        static async void BakeMenu() => Debug.Log(await Bake());

        public static string Setup()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);
            var roots = scene.GetRootGameObjects();
            GameObject Root(string n) => roots.FirstOrDefault(g => g.name == n);

            var old = Root(RootName); if (old) Object.DestroyImmediate(old);
            var video = Root("VideoLighting"); if (video) video.SetActive(false);   // the earlier 74 realtime spots
            var roof = Root("Roof"); var ceiling = Root("Ceiling");
            if (roof) roof.SetActive(true); if (ceiling) ceiling.SetActive(true);    // needed for the room/outdoor test and the bake
            Physics.SyncTransforms();

            var root = new GameObject(RootName).transform;
            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);

            // ---- Rooms: flood fill over 2.5 m floor tiles, walls and doors split rooms ----
            var cells = new Dictionary<Vector2Int, float>();
            foreach (var f in renderers.Where(r => r.name.StartsWith("SM_Bld_Floor")))
                cells[Key(f.bounds.center)] = f.bounds.max.y;
            var walls = renderers.Where(r => r.name.StartsWith("SM_Bld_Wall") || r.name.StartsWith("SM_Bld_Door")).Select(r => r.bounds).ToList();
            bool Blocked(Vector2Int a, Vector2Int b)
            {
                var m = (Centre(a) + Centre(b)) / 2f; m.y = cells[a] + 1.2f;
                foreach (var w in walls) { var e = w; e.Expand(new Vector3(0.15f, 0, 0.15f)); if (e.Contains(m)) return true; }
                return false;
            }
            var rooms = new List<Room>(); var owner = new Dictionary<Vector2Int, Room>();
            foreach (var start in cells.Keys)
            {
                if (owner.ContainsKey(start)) continue;
                var room = new Room { id = rooms.Count, floorY = cells[start] }; rooms.Add(room);
                var q = new Queue<Vector2Int>(); q.Enqueue(start); owner[start] = room;
                while (q.Count > 0)
                {
                    var c = q.Dequeue(); room.cells.Add(c);
                    foreach (var d in new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down })
                    {
                        var n = c + d;
                        if (!cells.ContainsKey(n) || owner.ContainsKey(n) || Mathf.Abs(cells[n] - cells[c]) > 0.1f || Blocked(c, n)) continue;
                        owner[n] = room; q.Enqueue(n);
                    }
                }
                var min = room.cells.Aggregate((a, b) => Vector2Int.Min(a, b)); var max = room.cells.Aggregate((a, b) => Vector2Int.Max(a, b));
                room.rect = Rect.MinMaxRect(min.x * Tile, min.y * Tile, (max.x + 1) * Tile, (max.y + 1) * Tile);
                room.outdoor = room.cells.Count(c => !Covered(Centre(c) + Vector3.up * (room.floorY + 1f))) > room.cells.Count / 2;
            }

            // ---- Static flags: architecture and big props are lightmapped, small props use probes ----
            int lightmapped = 0;
            var needUV = new HashSet<string>();
            foreach (var r in renderers)
            {
                if (r.transform.IsChildOf(root) || r.GetComponentInParent<CharacterController>() || r.GetComponentInParent<Camera>()) continue;
                if (r.gameObject.scene != scene) continue;
                bool glass = r.name.Contains("Glass") || r.sharedMaterials.Any(m => m && m.name.ToLower().Contains("glass"));
                var flags = StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.BatchingStatic;
                if (glass) flags &= ~StaticEditorFlags.ContributeGI;                       // let light through windows
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
                bool big = r.name.StartsWith("SM_Bld") || Mathf.Max(r.bounds.size.x, r.bounds.size.y, r.bounds.size.z) > 1.5f;
                r.receiveGI = big && !glass ? ReceiveGI.Lightmaps : ReceiveGI.LightProbes;
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                if (r.receiveGI == ReceiveGI.Lightmaps) { lightmapped++; var p = AssetDatabase.GetAssetPath(r.GetComponent<MeshFilter>()?.sharedMesh); if (!string.IsNullOrEmpty(p)) needUV.Add(p); }
            }
            int uvChanged = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var p in needUV)
                    if (AssetImporter.GetAtPath(p) is ModelImporter mi && !mi.generateSecondaryUV) { mi.generateSecondaryUV = true; mi.SaveAndReimport(); uvChanged++; }
            }
            finally { AssetDatabase.StopAssetEditing(); }

            // ---- Moonlight and night sky ambient ----
            var sun = new GameObject("Moon").AddComponent<Light>(); sun.transform.SetParent(root);
            sun.type = LightType.Directional; sun.lightmapBakeType = LightmapBakeType.Baked;
            sun.color = new Color32(0xBF, 0xD6, 0xFF, 255); sun.intensity = 0.35f; sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50, 210, 0);
            foreach (var l in Root("Lighting")?.GetComponentsInChildren<Light>(true) ?? new Light[0])
                if (l.type != LightType.Directional) l.lightmapBakeType = LightmapBakeType.Baked;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color32(0x2A, 0x3A, 0x5C, 255);
            RenderSettings.ambientEquatorColor = new Color32(0x26, 0x2B, 0x38, 255);
            RenderSettings.ambientGroundColor = new Color32(0x12, 0x12, 0x14, 255);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.3f;

            // ---- Ceiling lights: Synty light panels where they exist, otherwise one panel per two tiles ----
            var ceilingLights = new GameObject("CeilingLights").transform; ceilingLights.SetParent(root);
            var panels = (ceiling ? ceiling.GetComponentsInChildren<MeshRenderer>(true) : new MeshRenderer[0]).Where(r => r.name.StartsWith("SM_Bld_Ceiling_Panel_01")).ToList();
                        foreach (var p in panels)
            {
                var k = Key(p.bounds.center); if (!owner.ContainsKey(k)) continue;
                Area(ceilingLights, "PanelLight", new Vector3(p.bounds.center.x, p.bounds.min.y - 0.05f, p.bounds.center.z), Quaternion.Euler(90, 0, 0), new Vector2(1.2f, 1.2f), 6f, CeilingK, 8f);
            }
            int grid = 0;
            // Rooms with Synty light panels still get grid lights in the parts the panels don't reach.
            bool NearPanel(Vector2Int c) => panels.Any(p => Vector2.Distance(new Vector2(p.bounds.center.x, p.bounds.center.z), new Vector2(Centre(c).x, Centre(c).z)) < 3.8f);
            foreach (var room in rooms.Where(r => !r.outdoor))
                foreach (var c in room.cells.Where(c => (((c.x + c.y) & 1) == 0 || room.cells.Count <= 2) && !NearPanel(c)))
                {
                    var pos = Centre(c); pos.y = room.floorY + 2.95f;
                    Area(ceilingLights, $"CeilingLight_R{room.id}", pos, Quaternion.Euler(90, 0, 0), new Vector2(1.2f, 0.6f), 8f, CeilingK, 8f); grid++;
                }

            // ---- Windows: a cool area light the size of each glass pane, facing into the room ----
            var windows = new GameObject("WindowLights").transform; windows.SetParent(root);
            int win = 0;
            foreach (var g in renderers.Where(r => r.name.Contains("Window") && r.name.EndsWith("_Glass") || r.name.Contains("Window") && r.name.Contains("_Glass ")))
            {
                var b = g.bounds; bool thinX = b.size.x < b.size.z; var n = thinX ? Vector3.right : Vector3.forward;
                bool inA = owner.ContainsKey(Key(b.center + n * 0.8f)) && Covered(b.center + n * 0.8f);
                bool inB = owner.ContainsKey(Key(b.center - n * 0.8f)) && Covered(b.center - n * 0.8f);
                if (inA == inB) continue;                                                     // interior glass or nothing behind it
                var inward = inA ? n : -n;
                Area(windows, "WindowLight", b.center + inward * 0.08f, Quaternion.LookRotation(inward), new Vector2(thinX ? b.size.z : b.size.x, b.size.y), 2.5f, WindowK, 6f);
                win++;
            }

            // ---- Lamps, screens, street lights ----
            var props = new GameObject("PropLights").transform; props.SetParent(root);
            int lamps = 0, screens = 0;
            foreach (var r in renderers)
            {
                var n = r.name; var b = r.bounds;
                if (n.Contains("DeskLamp") || n.Contains("Desklamp"))
                {
                    var top = new Vector3(b.center.x, b.max.y - 0.05f, b.center.z);
                    Point(props, "DeskLamp_Glow", top, 1.2f, LampK, 2.5f);
                    Spot(props, "DeskLamp_Pool", top, 6f, LampK, 2f, 110f); lamps++;
                }
                else if (n.StartsWith("SM_Prop_LampPost"))
                {
                    var top = new Vector3(b.center.x, b.max.y - 0.2f, b.center.z);
                    Point(props, "StreetLamp_Glow", top, 3f, StreetK, 6f);
                    Spot(props, "StreetLamp_Pool", top, 25f, StreetK, 7f, 120f); lamps++;
                }
                else if (n.StartsWith("SM_Prop_Bathroom_Light") || n.StartsWith("SM_Prop_Light_"))
                {
                    var size = new Vector2(Mathf.Max(b.size.x, b.size.z), Mathf.Max(0.2f, Mathf.Min(b.size.x, b.size.z)));
                    Area(props, "FixtureLight", new Vector3(b.center.x, b.min.y - 0.03f, b.center.z), Quaternion.Euler(90, b.size.x > b.size.z ? 0 : 90, 0), size, 10f, CeilingK, 6f); lamps++;
                }
                else if (n.StartsWith("SM_Prop_Computer_Monitor") || n.StartsWith("SM_Prop_TV") || n.StartsWith("SM_Prop_Monitor") || n.StartsWith("SM_Prop_Rolling_TV"))
                {
                    Point(props, "ScreenGlow", b.center + Vector3.up * 0.1f, 0.5f, ScreenK, 1.5f); screens++;
                }
            }

            // ---- Probes and volumes per room ----
            var probesRoot = new GameObject("Probes").transform; probesRoot.SetParent(root);
            var volRoot = new GameObject("RoomVolumes").transform; volRoot.SetParent(root);
            var roomProfile = Profile("Assets/_Project/Settings/OfficeRoomGrade.asset", 0.35f, -12f, 0.1f, 0.9f, 0.6f);
            var outdoorProfile = Profile("Assets/_Project/Settings/OfficeOutdoorGrade.asset", 0.6f, -20f, 0.05f, 0.8f, 0.8f);
            var pts = new List<Vector3>();
            foreach (var room in rooms)
            {
                foreach (var c in room.cells)
                    foreach (var o in new[] { new Vector2(-0.625f, -0.625f), new Vector2(0.625f, -0.625f), new Vector2(-0.625f, 0.625f), new Vector2(0.625f, 0.625f) })
                        foreach (var h in new[] { 0.4f, 1.6f })
                            pts.Add(Centre(c) + new Vector3(o.x, room.floorY + h, o.y));
                var r = room.rect; var centre = new Vector3(r.center.x, room.floorY + 1.5f, r.center.y);
                if (room.cells.Count >= 2)
                {
                    var rp = new GameObject($"ReflectionProbe_R{room.id}").AddComponent<ReflectionProbe>(); rp.transform.SetParent(probesRoot); rp.transform.position = centre;
                    rp.mode = ReflectionProbeMode.Baked; rp.resolution = 128; rp.hdr = true; rp.boxProjection = true;
                    rp.size = new Vector3(r.width, 3f, r.height); rp.blendDistance = room.outdoor ? 1f : 0.2f; rp.importance = room.outdoor ? 1 : 2;
                }
                var vgo = new GameObject($"Volume_R{room.id}{(room.outdoor ? "_Outdoor" : "")}"); vgo.transform.SetParent(volRoot); vgo.transform.position = centre;
                var box = vgo.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(r.width, 3.5f, r.height);
                var v = vgo.AddComponent<Volume>(); v.isGlobal = false; v.blendDistance = 2f; v.priority = room.outdoor ? 1 : 2; v.sharedProfile = room.outdoor ? outdoorProfile : roomProfile;
            }
            foreach (var l in root.GetComponentsInChildren<Light>()) if (l.type != LightType.Directional && l.type != LightType.Rectangle) pts.Add(l.transform.position - Vector3.up * 0.3f);
            var lpg = new GameObject("LightProbes").AddComponent<LightProbeGroup>(); lpg.transform.SetParent(probesRoot); lpg.probePositions = pts.ToArray();

            // ---- Bake settings: Terminal-level quality for iteration (see reference.md) ----
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>("Assets/_Project/Settings/OfficeLighting.lighting");
            if (!ls) { ls = new LightingSettings { name = "OfficeLighting" }; AssetDatabase.CreateAsset(ls, "Assets/_Project/Settings/OfficeLighting.lighting"); }
            ls.bakedGI = true; ls.realtimeGI = false; ls.mixedBakeMode = MixedLightingMode.Shadowmask;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.lightmapResolution = 12f; ls.lightmapPadding = 2; ls.lightmapMaxSize = 2048; ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.directSampleCount = 32; ls.indirectSampleCount = 256; ls.environmentSampleCount = 128; ls.maxBounces = 4;
            ls.ao = true; ls.aoMaxDistance = 0.5f; ls.aoExponentDirect = 0.3f; ls.aoExponentIndirect = 0.5f;
            ls.directionalityMode = LightmapsMode.CombinedDirectional; ls.albedoBoost = 1.6f; ls.indirectScale = 1f;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;

            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return $"rooms {rooms.Count} ({rooms.Count(r => r.outdoor)} outdoor), lightmapped renderers {lightmapped}, models given lightmap UVs {uvChanged}, " +
                   $"panel lights {panels.Count}, grid ceiling lights {grid}, window lights {win}, lamps {lamps}, screens {screens}, light probes {pts.Count}";
        }

        /// <summary>Bake with roof and ceiling present, then hide them again for the top-down view.</summary>
        public static async Task<string> Bake()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);
            var hide = scene.GetRootGameObjects().Where(g => g.name == "Roof" || g.name == "Ceiling").ToList();
            foreach (var g in hide) g.SetActive(true);
            var t = Time.realtimeSinceStartup;
            if (!Lightmapping.BakeAsync()) return "bake did not start";
            while (Lightmapping.isRunning) await Task.Delay(500);
            foreach (var g in hide) g.SetActive(false);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return $"baked in {Time.realtimeSinceStartup - t:F0} s, {LightmapSettings.lightmaps.Length} lightmaps";
        }

        static Vector2Int Key(Vector3 p) => new(Mathf.FloorToInt(p.x / Tile), Mathf.FloorToInt(p.z / Tile));
        static Vector3 Centre(Vector2Int c) => new((c.x + 0.5f) * Tile, 0, (c.y + 0.5f) * Tile);
        static bool Covered(Vector3 p) => Physics.Raycast(new Vector3(p.x, Mathf.Max(p.y, 0.5f), p.z), Vector3.up, 12f);

        static Light Make(Transform parent, string name, Vector3 pos, LightType type, float intensity, float kelvin, float range)
        {
            var l = new GameObject(name).AddComponent<Light>(); l.transform.SetParent(parent); l.transform.position = pos;
            l.type = type; l.lightmapBakeType = LightmapBakeType.Baked; l.intensity = intensity; l.range = range;
            l.useColorTemperature = true; l.colorTemperature = kelvin; l.color = Color.white; l.shadows = LightShadows.Soft;
            return l;
        }
        static void Point(Transform p, string n, Vector3 pos, float i, float k, float range) => Make(p, n, pos, LightType.Point, i, k, range);
        static void Spot(Transform p, string n, Vector3 pos, float i, float k, float range, float angle)
        {
            var l = Make(p, n, pos, LightType.Spot, i, k, range); l.transform.rotation = Quaternion.Euler(90, 0, 0); l.spotAngle = angle; l.innerSpotAngle = angle * 0.5f;
        }
        static void Area(Transform p, string n, Vector3 pos, Quaternion rot, Vector2 size, float i, float k, float range)
        {
            var l = Make(p, n, pos, LightType.Rectangle, i, k, range); l.transform.rotation = rot; l.areaSize = size;
        }

        static VolumeProfile Profile(string path, float exposure, float whiteBalance, float gammaLift, float bloomThreshold, float bloomIntensity)
        {
            var prof = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (!prof) { prof = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(prof, path); }
            T Get<T>() where T : VolumeComponent { if (!prof.TryGet<T>(out var c)) { c = prof.Add<T>(true); AssetDatabase.AddObjectToAsset(c, prof); } c.active = true; return c; }
            var ca = Get<ColorAdjustments>(); ca.postExposure.Override(exposure);
            var wb = Get<WhiteBalance>(); wb.temperature.Override(whiteBalance);
            var lgg = Get<LiftGammaGain>(); lgg.gamma.Override(new Vector4(1, 1, 1, gammaLift));
            var bl = Get<Bloom>(); bl.threshold.Override(bloomThreshold); bl.intensity.Override(bloomIntensity); bl.scatter.Override(0.6f);
            EditorUtility.SetDirty(prof); AssetDatabase.SaveAssets();
            return prof;
        }
    }
}
