using System.Linq;
using Survival.Fog;
using Survival.Player;
using Survival.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Survival.EditorTools
{
    /// <summary>
    /// Fog of war for the office (Synty) scene: the tactical-map fog from InteriorTest, drawn as a
    /// full-screen pass so it works over Synty's own materials and keeps the approved lighting look.
    /// - Adds the FogOfWarScreen full-screen pass to the PC renderer (does nothing unless a FogOfWar
    ///   with screenSpace on is running, so other scenes are unchanged).
    /// - Adds FogOfWar (screen-space, tactical map), sound rings, and puts window glass on the Glass
    ///   layer so you can see through windows and glass walls.
    /// </summary>
    public static class OfficeFog
    {
        const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
        const string RendererPath = "Assets/Settings/PC_Renderer.asset";
        const string MatPath = "Assets/_Project/Materials/FogScreen.mat";
        const string FeatureName = "FogOfWarScreen";
        const int GlassLayer = 6;

        [MenuItem("Survival/Fog/Add screen-space pass")]
        public static string AddScreenPass()
        {
            var shader = Shader.Find("Hidden/Survival/FogScreen");
            if (!shader) return "Shader Hidden/Survival/FogScreen not found";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (!mat) { mat = new Material(shader) { name = "FogScreen" }; AssetDatabase.CreateAsset(mat, MatPath); }
            else mat.shader = shader;

            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            var feature = data.rendererFeatures.OfType<FullScreenPassRendererFeature>().FirstOrDefault(f => f.name == FeatureName);
            if (!feature)
            {
                feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
                feature.name = FeatureName;
                AssetDatabase.AddObjectToAsset(feature, data);
                var so = new SerializedObject(data);
                var list = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feature;
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            // After transparents, so window glass and light beams are fogged too (glass drawn over the
            // fog showed floating panes in hidden rooms). Sound rings and last-seen ghosts are on the
            // FogMarkers layer, left out of the normal passes and drawn after the fog by a RenderObjects pass.
            feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
            feature.requirements = ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal;
            feature.fetchColorBuffer = true;
            feature.passMaterial = mat;
            feature.passIndex = 0;
            feature.SetActive(true);
            EditorUtility.SetDirty(feature);
            AddMarkerPass(data);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            return $"{FeatureName} and {MarkerFeatureName} on {RendererPath}";
        }

        const string MarkerFeatureName = "FogMarkers";
        const int MarkerLayer = 8;

        /// <summary>Layer 8 "FogMarkers", left out of the renderer's own passes and drawn after the fog.</summary>
        static void AddMarkerPass(UniversalRendererData data)
        {
            var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tags.FindProperty("layers");
            var slot = layers.GetArrayElementAtIndex(MarkerLayer);
            if (slot.stringValue != MarkerFeatureName)
            {
                if (!string.IsNullOrEmpty(slot.stringValue)) throw new System.Exception($"Layer {MarkerLayer} is already used by {slot.stringValue}");
                slot.stringValue = MarkerFeatureName;
                tags.ApplyModifiedPropertiesWithoutUndo();
            }
            int bit = 1 << MarkerLayer;
            data.opaqueLayerMask &= ~bit;
            data.transparentLayerMask &= ~bit;

            var feature = data.rendererFeatures.OfType<RenderObjects>().FirstOrDefault(f => f.name == MarkerFeatureName);
            if (!feature)
            {
                feature = ScriptableObject.CreateInstance<RenderObjects>();
                feature.name = MarkerFeatureName;
                AssetDatabase.AddObjectToAsset(feature, data);
                var so = new SerializedObject(data);
                var list = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feature;
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            // Same event as the fog pass and listed after it, so it runs right after the fog.
            feature.settings.Event = RenderPassEvent.BeforeRenderingPostProcessing;
            feature.settings.filterSettings.RenderQueueType = RenderQueueType.Transparent;
            feature.settings.filterSettings.LayerMask = bit;
            feature.settings.filterSettings.PassNames = new string[0];
            feature.SetActive(true);
            EditorUtility.SetDirty(feature);
        }

        [MenuItem("Survival/Office/Fog of war")]
        public static string Setup()
        {
            string pass = AddScreenPass();
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);

            var player = Object.FindFirstObjectByType<IsoPlayerController>();
            if (!player) return "No player";

            // Fog covers the whole map (both buildings), from the renderers' bounds.
            var rs = new[] { "MainOffice", "HomeOffice" }.Select(GameObject.Find).Where(g => g)
                .SelectMany(g => g.GetComponentsInChildren<Renderer>()).ToArray();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);

            var old = Object.FindFirstObjectByType<FogOfWar>(FindObjectsInactive.Include);
            if (old) Object.DestroyImmediate(old.gameObject);
            var fog = new GameObject("FogOfWar").AddComponent<FogOfWar>();
            fog.viewer = player.transform;
            fog.worldOrigin = new Vector2(Mathf.Floor(b.min.x) - 1f, Mathf.Floor(b.min.z) - 1f);
            fog.worldSize = new Vector2(Mathf.Ceil(b.size.x) + 2f, Mathf.Ceil(b.size.z) + 2f);
            // Open-plan office: view range reaches 14 m, so a coarser gameplay grid updated over 3 frames
            // keeps the CPU cost near 1 ms. The visible memory edge comes from the GPU texture, not this grid.
            fog.cellSize = 0.25f;
            fog.gridInterlace = 3;
            fog.levelHeight = 3.2f;
            fog.floorCount = 1;
            fog.visionShader = Shader.Find("Hidden/Survival/FogVision");
            fog.style = FogOfWar.FogStyle.TacticalMap;
            fog.screenSpace = true;
            // Night office: a dark blue-grey mist instead of InteriorTest's daytime haze.
            fog.mapMistColour = new Color(0.075f, 0.085f, 0.105f);
            fog.mapMistVariation = 0.18f;
            // Values the user tuned in Play mode and chose as the default (2026-12-11).
            fog.mapUnseenScene = 0.66f;
            fog.mapMemoryColour = 1f;
            fog.mapMemoryBrightness = 1f;
            fog.screenMemoryBrightness = 0.636f;
            fog.screenUnseenBrightness = 1f;
            fog.mapWallOutline = new Color(0.55f, 0.58f, 0.62f);

            var markers = fog.gameObject.AddComponent<NoiseMarkers>();
            markers.fog = fog;
            markers.markerMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/NoiseMarker.mat");
            markers.gunshotMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/NoiseMarkerGunshot.mat");

            // See through windows and glass walls: glass leaves the sight blockers (it still blocks movement).
            int glass = 0;
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.name.Contains("_Glass") && r.gameObject.layer != GlassLayer) { r.gameObject.layer = GlassLayer; glass++; }

            // Light decorations (balloons, bunting, posters) don't block sight: Ignore Raycast is left out of
            // the fog's sight blockers but still collides with the player.
            int decor = 0;
            foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if ((c.name.Contains("Balloon") || c.name.Contains("Bunting") || c.name.Contains("Poster") || c.name.Contains("Banner")) && c.gameObject.layer == 0)
                { c.gameObject.layer = 2; decor++; }

            string actors = AddTestActors();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"{pass}; fog {fog.worldOrigin} size {fog.worldSize}; {glass} glass pieces moved to the Glass layer; {decor} decorations see-through; {actors}";
        }

        /// <summary>
        /// Test walkers (as in InteriorTest) so the fog's gameplay side can be seen: they show only in
        /// sight, leave a red last-seen ghost when lost, and their footsteps make sound rings behind walls.
        /// Each walks the longest clear straight line found near its spot.
        /// </summary>
        public static string AddTestActors()
        {
            var old = GameObject.Find("TestActors");
            if (old) Object.DestroyImmediate(old);
            var root = new GameObject("TestActors").transform;
            var body = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/DummyEnemy.mat");
            var ghost = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/EnemyGhost.mat");
            var spots = new[] { ("Dummy_Office", new Vector3(10f, 0f, -1.5f)), ("Dummy_Corridor", new Vector3(8f, 0f, 5.5f)), ("Dummy_Lounge", new Vector3(1f, 0f, -1.5f)) };
            var made = new System.Collections.Generic.List<string>();
            foreach (var (name, spot) in spots)
            {
                if (!FreePatrol(spot, out var a, out var b)) { made.Add(name + " (no clear path)"); continue; }
                var go = new GameObject(name) { layer = 2 };
                go.transform.SetParent(root, false);
                go.transform.position = a;
                var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsule.name = "Body"; capsule.layer = 2;
                Object.DestroyImmediate(capsule.GetComponent<Collider>());
                capsule.transform.SetParent(go.transform, false);
                capsule.transform.localPosition = new Vector3(0, 0.9f, 0);
                capsule.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
                capsule.GetComponent<Renderer>().sharedMaterial = body;
                var eye = GameObject.CreatePrimitive(PrimitiveType.Cube);
                eye.name = "Facing"; eye.layer = 2;
                Object.DestroyImmediate(eye.GetComponent<Collider>());
                eye.transform.SetParent(go.transform, false);
                eye.transform.localPosition = new Vector3(0, 1.35f, 0.32f);
                eye.transform.localScale = new Vector3(0.2f, 0.12f, 0.25f);
                eye.GetComponent<Renderer>().sharedMaterial = body;
                var patrol = go.AddComponent<PatrolMover>();
                patrol.waypoints = new[] { a, b };
                var hide = go.AddComponent<FogHideable>();
                hide.mode = FogHideable.Mode.Dynamic;
                hide.checkHeight = 1.0f;
                hide.topHeight = 1.7f;
                hide.ghostMaterial = ghost;
                made.Add($"{name} {a:F1}-{b:F1}");
            }
            return "actors: " + string.Join(", ", made);
        }

        /// <summary>Longest clear straight walk (1.5 to 5 m) starting near a spot, for a 0.3 m wide walker.</summary>
        static bool FreePatrol(Vector3 spot, out Vector3 a, out Vector3 b)
        {
            a = b = spot;
            float best = 0f;
            for (int i = -3; i <= 3; i++)
            for (int j = -3; j <= 3; j++)
            {
                var s = spot + new Vector3(i * 0.5f, 0f, j * 0.5f);
                if (Physics.CheckCapsule(s + Vector3.up * 0.4f, s + Vector3.up * 1.6f, 0.32f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                for (int d = 0; d < 8; d++)
                {
                    var dir = Quaternion.Euler(0, d * 45f, 0) * Vector3.forward;
                    float len = Physics.CapsuleCast(s + Vector3.up * 0.4f, s + Vector3.up * 1.6f, 0.32f, dir, out var hit, 5f, ~(1 << 2), QueryTriggerInteraction.Ignore)
                        ? hit.distance - 0.1f : 5f;
                    if (len > best && len >= 1.5f) { best = len; a = s; b = s + dir * len; }
                }
            }
            return best > 0f;
        }
    }
}
