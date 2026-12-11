using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Survival.EditorTools
{
    /// <summary>
    /// Baked global illumination for the demo, the way Unity's URP 3D sample is lit: sun and room lights
    /// are Mixed (direct light and shadows stay real-time, bounced light is baked), walls, floors, roofs
    /// and ground get lightmaps, props and moving things read a light probe grid, rooms get box-projected
    /// reflection probes. Sizes are kept small for mobile (1024 lightmaps, 64 px probes).
    /// </summary>
    public static class BakedLightingSetup
    {
        const string SettingsPath = "Assets/_Project/Settings/DemoLighting.lighting";

        /// <param name="ground">Areas on the ground storey (world XZ) to fill with probes; rooms is where reflection probes go.</param>
        public static void Setup(Rect world, Rect[] groundRooms, Rect[] upperRooms, float storeyHeight, float upperFloorY)
        {
            // ---- lightmapping settings
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(SettingsPath);
            if (!ls) { ls = new LightingSettings { name = "DemoLighting" }; AssetDatabase.CreateAsset(ls, SettingsPath); }
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.Shadowmask;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.lightmapResolution = 20f;          // texels per metre (sample: 10 to 24)
            ls.lightmapPadding = 2;
            ls.lightmapMaxSize = 1024;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.directionalityMode = LightmapsMode.CombinedDirectional;
            ls.ao = true; ls.aoMaxDistance = 0.8f; ls.aoExponentIndirect = 1f; ls.aoExponentDirect = 0f;
            ls.directSampleCount = 32;
            ls.indirectSampleCount = 512;
            ls.environmentSampleCount = 256;
            ls.maxBounces = 4;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            ls.albedoBoost = 1.5f;
            ls.indirectScale = 1.1f;
            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;

            // ---- shadowmask: PC keeps real-time sun shadows nearby, mobile uses the baked ones
            int q0 = QualitySettings.GetQualityLevel();
            for (int q = 0; q < QualitySettings.names.Length; q++)
            {
                QualitySettings.SetQualityLevel(q, false);
                QualitySettings.shadowmaskMode = QualitySettings.names[q].Contains("Mobile") ? ShadowmaskMode.Shadowmask : ShadowmaskMode.DistanceShadowmask;
            }
            QualitySettings.SetQualityLevel(q0, false);

            // ---- sky: daytime procedural sky lights the scene (ambient) and fills reflections
            var skyPath = "Assets/_Project/Materials/DaySky.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
            if (!sky) { sky = new Material(Shader.Find("Skybox/Procedural")); AssetDatabase.CreateAsset(sky, skyPath); }
            sky.SetFloat("_SunSize", 0.04f); sky.SetFloat("_AtmosphereThickness", 0.9f);
            sky.SetColor("_SkyTint", new Color(0.55f, 0.62f, 0.75f)); sky.SetColor("_GroundColor", new Color(0.42f, 0.4f, 0.36f));
            sky.SetFloat("_Exposure", 1.15f);
            EditorUtility.SetDirty(sky);
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;

            // ---- lights: sun Mixed (real-time direct + baked bounce and shadowmask)
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                l.lightmapBakeType = LightmapBakeType.Mixed;
                if (l.type == LightType.Directional) l.bounceIntensity = 1.2f;
            }

            // ---- room lights become soft baked ceiling panels, the way the sample lights its rooms
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (!l.name.StartsWith("RoomLight")) continue;
                var go = l.gameObject;
                var p = go.transform.position;
                Object.DestroyImmediate(l);
                go.name = "CeilingPanel";
                go.transform.position = new Vector3(p.x, p.y + 0.25f, p.z);   // just under the 2.4 m ceiling
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);         // shines down
                var a = go.AddComponent<Light>();
                a.type = LightType.Rectangle;
                a.lightmapBakeType = LightmapBakeType.Baked;
                a.areaSize = new Vector2(1.2f, 1.2f);
                a.color = new Color(1f, 0.93f, 0.82f);
                a.intensity = 2.2f;
                a.range = 6f;
            }

            // ---- daylight through every window: a baked area light the size of the glass, facing in
            Physics.SyncTransforms();
            int windows = 0;
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r.name.StartsWith("Window_")) continue;
                var b = r.bounds;
                bool thinX = b.size.x < b.size.z;
                var axis = thinX ? Vector3.right : Vector3.forward;
                foreach (var dir in new[] { axis, -axis })
                {
                    if (!IndoorFloorBelow(b.center + dir * 0.6f)) continue;
                    var go = new GameObject("WindowLight");
                    go.transform.SetParent(r.transform.parent, false);
                    go.transform.position = b.center + dir * 0.06f;
                    go.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    var a = go.AddComponent<Light>();
                    a.type = LightType.Rectangle;
                    a.lightmapBakeType = LightmapBakeType.Baked;
                    a.areaSize = new Vector2(thinX ? b.size.z : b.size.x, b.size.y);
                    a.color = new Color(0.9f, 0.95f, 1f);   // daylight from the sky
                    a.intensity = 2.6f;
                    a.range = 8f;
                    windows++;
                }
            }
            Debug.Log($"BakedLightingSetup: {windows} window lights");

            // ---- renderers: lightmaps on static shells, probes on props
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var go = r.gameObject;
                if (!go.isStatic) { r.lightProbeUsage = LightProbeUsage.BlendProbes; continue; }
                var mat = r.sharedMaterial;
                string mn = mat ? mat.name : "";
                bool glass = mn.StartsWith("Glass") || (mat && mat.renderQueue >= 2500);
                var flags = GameObjectUtility.GetStaticEditorFlags(go);
                if (glass) flags &= ~StaticEditorFlags.ContributeGI; else flags |= StaticEditorFlags.ContributeGI;
                GameObjectUtility.SetStaticEditorFlags(go, flags);
                bool synty = mn.StartsWith("T_") || mn.StartsWith("C_");
                bool small = r.bounds.size.magnitude < 1.5f;
                r.receiveGI = synty || small ? ReceiveGI.LightProbes : ReceiveGI.Lightmaps;
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                if (r.receiveGI == ReceiveGI.Lightmaps)
                {
                    // Big flat pieces (ground, roofs) need fewer texels than walls and floors.
                    float area = r.bounds.size.x * r.bounds.size.z;
                    var so = new SerializedObject(r);
                    so.FindProperty("m_ScaleInLightmap").floatValue = go.name == "Ground" ? 0.35f : area > 60f ? 0.5f : 1f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // ---- light probe grid (two heights per storey)
            var root = new GameObject("GlobalIllumination").transform;
            var probes = new GameObject("LightProbes", typeof(LightProbeGroup));
            probes.transform.SetParent(root, false);
            var pts = new List<Vector3>();
            const float step = 1.5f;
            for (float x = world.xMin; x <= world.xMax + 0.01f; x += step)
                for (float z = world.yMin; z <= world.yMax + 0.01f; z += step)
                {
                    pts.Add(new Vector3(x, 0.35f, z));
                    pts.Add(new Vector3(x, 1.7f, z));
                }
            foreach (var rr in upperRooms)
                for (float x = rr.xMin + 0.4f; x <= rr.xMax - 0.3f; x += step)
                    for (float z = rr.yMin + 0.4f; z <= rr.yMax - 0.3f; z += step)
                    {
                        pts.Add(new Vector3(x, upperFloorY + 0.35f, z));
                        pts.Add(new Vector3(x, upperFloorY + 1.7f, z));
                    }
            probes.GetComponent<LightProbeGroup>().probePositions = pts.ToArray();

            // ---- reflection probes: one box per room block, one for the yard
            int i = 0;
            foreach (var rr in groundRooms) Reflection(root, "Reflections_" + i++, rr, 0f, storeyHeight);
            foreach (var rr in upperRooms) Reflection(root, "Reflections_Up" + i++, rr, upperFloorY, storeyHeight);
            var yard = Reflection(root, "Reflections_Yard", world, 0f, 6f);
            yard.importance = 0;
        }

        static bool IndoorFloorBelow(Vector3 p)
        {
            if (!Physics.Raycast(p, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore)) return false;
            string n = hit.collider.name;
            return n.StartsWith("Floor") || n.StartsWith("Slab") || n.StartsWith("Stair");
        }

        static ReflectionProbe Reflection(Transform parent, string name, Rect r, float y0, float h)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(r.center.x, y0 + Mathf.Min(1.4f, h * 0.5f), r.center.y);
            var p = go.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Baked;
            p.resolution = 64;
            p.boxProjection = true;
            p.blendDistance = 0.4f;
            p.size = new Vector3(r.width, h, r.height);
            p.center = new Vector3(0f, y0 + h * 0.5f - go.transform.position.y, 0f);
            p.importance = 1;
            p.hdr = true;
            return p;
        }

        /// <summary>Bake lightmaps, light probes and reflection probes for the open scene, then save it.</summary>
        public static async Task<string> Bake()
        {
            var t0 = Time.realtimeSinceStartup;
            if (!Lightmapping.BakeAsync()) return "bake did not start";
            while (Lightmapping.isRunning) await Task.Delay(500);
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            return $"baked in {Time.realtimeSinceStartup - t0:F0} s, {LightmapSettings.lightmaps.Length} lightmaps, {LightmapSettings.lightProbes?.count ?? 0} probes";
        }

        [MenuItem("Survival/Bake Demo Lighting")]
        static async void BakeMenu() => Debug.Log(await Bake());
    }
}
