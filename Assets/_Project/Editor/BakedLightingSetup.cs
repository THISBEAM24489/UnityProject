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
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.lightmapResolution = 10f;          // texels per metre
            ls.lightmapPadding = 2;
            ls.lightmapMaxSize = 1024;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.ao = true; ls.aoMaxDistance = 0.8f; ls.aoExponentIndirect = 1f; ls.aoExponentDirect = 0f;
            ls.directSampleCount = 32;
            ls.indirectSampleCount = 256;
            ls.environmentSampleCount = 256;
            ls.maxBounces = 3;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            ls.albedoBoost = 1.2f;
            ls.indirectScale = 1.1f;
            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;

            // ---- lights: Mixed (real-time direct + baked bounce)
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                l.lightmapBakeType = LightmapBakeType.Mixed;
                if (l.type == LightType.Directional) l.bounceIntensity = 1.2f;
            }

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
