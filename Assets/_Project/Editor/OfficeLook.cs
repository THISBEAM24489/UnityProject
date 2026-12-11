using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Survival.Player;
using Survival.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Survival.EditorTools
{
    /// <summary>
    /// Post-processing and atmosphere pass for OfficeLightTest: tonemapping and colour grading in our own global
    /// look volume, ambient occlusion tuning, grain and chromatic aberration, screen-space lens flare,
    /// gameplay status volumes (low health, stealth), fake volumetric beams and floor decals.
    /// </summary>
    public static class OfficeLook
    {
        const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
        const string Settings = "Assets/_Project/Settings";
        const string RendererPath = "Assets/Settings/PC_Renderer.asset";
        const string PipelinePath = "Assets/Settings/PC_RPAsset.asset";

        [MenuItem("Survival/Office/Post-processing and atmosphere")]
        static void Menu() => Debug.Log(Setup());

        public static string Setup()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);
            var roots = scene.GetRootGameObjects();
            var report = new List<string>();

            // ---- 1. Global look: tonemapping, grading, grain, CA, lens flare (replaces Synty's demo volume) ----
            var synty = roots.FirstOrDefault(g => g.name == "Global Volume");
            Texture dirt = null;
            if (synty && synty.TryGetComponent<Volume>(out var sv) && sv.sharedProfile && sv.sharedProfile.TryGet<Bloom>(out var sb)) dirt = sb.dirtTexture.value;
            if (synty) synty.SetActive(false);

            var look = Profile($"{Settings}/OfficeLook.asset");
            Set<Tonemapping>(look, t => t.mode.Override(TonemappingMode.ACES));
            Set<ColorAdjustments>(look, c => { c.postExposure.Override(0.95f); c.contrast.Override(8f); c.saturation.Override(10f); });
            Set<SplitToning>(look, s => { s.shadows.Override(new Color(0.45f, 0.55f, 0.58f)); s.highlights.Override(new Color(0.85f, 0.68f, 0.5f)); s.balance.Override(20f); });
            Set<LiftGammaGain>(look, l => { l.lift.Override(new Vector4(0.98f, 0.99f, 1.02f, 0f)); l.gain.Override(new Vector4(1.02f, 1f, 0.97f, 0f)); });
            Set<Bloom>(look, b =>
            {
                b.threshold.Override(0.95f); b.intensity.Override(0.6f); b.scatter.Override(0.65f);
                if (dirt) { b.dirtTexture.Override(dirt); b.dirtIntensity.Override(3f); }
            });
            Set<Vignette>(look, v => { v.intensity.Override(0.3f); v.smoothness.Override(0.45f); v.color.Override(Color.black); });
            Set<FilmGrain>(look, g => { g.type.Override(FilmGrainLookup.Thin2); g.intensity.Override(0.18f); g.response.Override(0.8f); });
            Set<ChromaticAberration>(look, c => c.intensity.Override(0.06f));
            Set<ScreenSpaceLensFlare>(look, f =>
            {
                f.intensity.Override(0.35f); f.firstFlareIntensity.Override(0.6f); f.secondaryFlareIntensity.Override(0.4f); f.warpedFlareIntensity.Override(0.5f);
                f.streaksIntensity.Override(0.25f); f.streaksLength.Override(0.35f); f.streaksThreshold.Override(0.35f); f.chromaticAbberationIntensity.Override(0.6f);
            });
            MakeVolume("GameLook", null, look, 1f, true);
            report.Add("look volume");

            // HDR grading so ACES works on the full range.
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            var so = new SerializedObject(urp); so.FindProperty("m_ColorGradingMode").intValue = (int)ColorGradingMode.HighDynamicRange; so.ApplyModifiedProperties();

            // ---- 2. Ambient occlusion: stronger and wider so furniture sits on the floor ----
            var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            var ssao = rendererData.rendererFeatures.FirstOrDefault(f => f && f.GetType().Name == "ScreenSpaceAmbientOcclusion");
            if (ssao)
            {
                var s = new SerializedObject(ssao);
                s.FindProperty("m_Settings.Intensity").floatValue = 1.4f;
                s.FindProperty("m_Settings.Radius").floatValue = 0.75f;
                s.FindProperty("m_Settings.DirectLightingStrength").floatValue = 0.35f;
                s.FindProperty("m_Settings.Falloff").floatValue = 60f;
                s.FindProperty("m_Settings.Samples").intValue = 0;        // High
                s.ApplyModifiedProperties();
                report.Add("SSAO tuned");
            }

            // ---- 3. Gameplay status volumes ----
            var player = roots.First(g => g.name == "Player");
            var hurt = Profile($"{Settings}/StatusLowHealth.asset");
            Set<Vignette>(hurt, v => { v.color.Override(new Color(0.55f, 0f, 0f)); v.intensity.Override(0.5f); v.smoothness.Override(0.6f); });
            Set<ColorAdjustments>(hurt, c => { c.saturation.Override(-65f); c.contrast.Override(15f); });
            Set<ChromaticAberration>(hurt, c => c.intensity.Override(0.35f));
            var stealth = Profile($"{Settings}/StatusStealth.asset");
            Set<WhiteBalance>(stealth, w => w.temperature.Override(-18f));
            Set<ColorAdjustments>(stealth, c => { c.saturation.Override(-25f); c.postExposure.Override(-0.15f); });
            Set<Vignette>(stealth, v => { v.color.Override(new Color(0.02f, 0.04f, 0.08f)); v.intensity.Override(0.45f); v.smoothness.Override(0.5f); });
            var fx = player.GetComponent<PlayerStatusFX>() ?? player.AddComponent<PlayerStatusFX>();
            fx.lowHealthVolume = MakeVolume("Status_LowHealth", null, hurt, 0f, true, 20);
            fx.stealthVolume = MakeVolume("Status_Stealth", null, stealth, 0f, true, 15);
            report.Add("status volumes");

            // ---- 4. Fake volumetric beams ----
            var beamMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/LightBeam.mat");
            if (!beamMat) { beamMat = new Material(Shader.Find("Survival/LightBeam")); AssetDatabase.CreateAsset(beamMat, "Assets/_Project/Materials/LightBeam.mat"); }
            foreach (var old in Object.FindObjectsByType<LightBeam>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            int beams = 0;
            var flash = player.GetComponentsInChildren<Light>(true).FirstOrDefault(l => l.GetComponent<Flashlight>());
            if (flash) { Beam(flash.transform, flash, LightBeam.Shape.Cone, beamMat, 0.9f, 7f, Vector2.zero, Quaternion.identity); beams++; }
            var windows = roots.FirstOrDefault(g => g.name == "SampleRecipeLighting")?.transform.Find("WindowLights");
            if (windows)
                foreach (var l in windows.GetComponentsInChildren<Light>())
                {
                    // Tilt the shaft downward, like moonlight falling through the pane.
                    Beam(l.transform, l, LightBeam.Shape.Slab, beamMat, 0.28f, 2.4f, l.areaSize, Quaternion.Euler(28f, 0f, 0f));
                    beams++;
                }
            report.Add($"{beams} beams");

            // ---- 5. Decals ----
            AddDecalFeature(rendererData);
            var grime = DecalMaterial("Grime", MakeDecalTexture("Grime", 11, new Color(0.12f, 0.1f, 0.08f), 0.75f, 5f));
            var puddle = DecalMaterial("Puddle", MakeDecalTexture("Puddle", 23, new Color(0.08f, 0.1f, 0.12f), 0.55f, 2.5f));
            var decalRoot = roots.FirstOrDefault(g => g.name == "Decals"); if (decalRoot) Object.DestroyImmediate(decalRoot);
            decalRoot = new GameObject("Decals");
            var floors = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.name.StartsWith("SM_Bld_Floor")).OrderBy(r => r.transform.position.x).ThenBy(r => r.transform.position.z).ToList();
            var rng = new System.Random(1234);
            int decals = 0;
            for (int i = 0; i < 46 && floors.Count > 0; i++)
            {
                var f = floors[rng.Next(floors.Count)];
                bool wet = i % 5 == 0;
                var d = new GameObject(wet ? "Puddle" : "Grime").AddComponent<DecalProjector>();
                d.transform.SetParent(decalRoot.transform);
                var b = f.bounds;
                d.transform.position = new Vector3(b.center.x + (float)(rng.NextDouble() - 0.5) * 2f, b.max.y + 0.25f, b.center.z + (float)(rng.NextDouble() - 0.5) * 2f);
                d.transform.rotation = Quaternion.Euler(90f, (float)rng.NextDouble() * 360f, 0f);
                float s = wet ? 0.9f + (float)rng.NextDouble() * 1.1f : 0.8f + (float)rng.NextDouble() * 1.6f;
                d.size = new Vector3(s, s * (0.6f + (float)rng.NextDouble() * 0.5f), 0.6f);
                d.pivot = new Vector3(0, 0, 0.3f);
                d.material = wet ? puddle : grime;
                d.fadeFactor = 0.55f + (float)rng.NextDouble() * 0.4f;
                decals++;
            }
            report.Add($"{decals} decals");

            EditorUtility.SetDirty(rendererData); EditorUtility.SetDirty(urp);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return string.Join(", ", report);
        }

        static VolumeProfile Profile(string path)
        {
            var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (!p) { p = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(p, path); }
            return p;
        }

        static void Set<T>(VolumeProfile p, System.Action<T> edit) where T : VolumeComponent
        {
            if (!p.TryGet<T>(out var c)) { c = p.Add<T>(); c.name = typeof(T).Name; AssetDatabase.AddObjectToAsset(c, p); }
            c.active = true; edit(c); EditorUtility.SetDirty(c); EditorUtility.SetDirty(p);
        }

        static Volume MakeVolume(string name, Transform parent, VolumeProfile profile, float weight, bool global, int priority = 1)
        {
            var go = GameObject.Find(name) ?? new GameObject(name);
            if (parent) go.transform.SetParent(parent, false);
            var v = go.GetComponent<Volume>() ?? go.AddComponent<Volume>();
            v.isGlobal = global; v.sharedProfile = profile; v.weight = weight; v.priority = priority;
            return v;
        }

        static void Beam(Transform parent, Light src, LightBeam.Shape shape, Material mat, float intensity, float length, Vector2 slab, Quaternion tilt)
        {
            var go = new GameObject("LightBeam", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localRotation = tilt;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            var b = go.AddComponent<LightBeam>(); b.source = src; b.shape = shape; b.intensity = intensity; b.length = length;
            if (shape == LightBeam.Shape.Slab) b.slabSize = slab;
        }

        static void AddDecalFeature(UniversalRendererData data)
        {
            if (data.rendererFeatures.Any(f => f is DecalRendererFeature)) return;
            var feature = ScriptableObject.CreateInstance<DecalRendererFeature>();
            feature.name = "Decal";
            AssetDatabase.AddObjectToAsset(feature, data);
            data.rendererFeatures.Add(feature);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
            var map = (List<long>)typeof(ScriptableRendererData).GetField("m_RendererFeatureMap", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(data);
            map.Add(id);
            data.SetDirty();
            EditorUtility.SetDirty(data);
        }

        /// <summary>Soft irregular blotch: fractal noise inside a fuzzy ellipse, colour in RGB, coverage in alpha.</summary>
        static Texture2D MakeDecalTexture(string name, int seed, Color colour, float maxAlpha, float detail)
        {
            Directory.CreateDirectory("Assets/_Project/Textures/Decals");
            string path = $"Assets/_Project/Textures/Decals/{name}.png";
            const int N = 512;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            float ox = seed * 13.1f, oy = seed * 7.7f;
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x / (float)N - 0.5f, v = y / (float)N - 0.5f;
                float n = 0f, amp = 0.5f, fr = detail;
                for (int o = 0; o < 5; o++) { n += amp * Mathf.PerlinNoise(ox + u * fr, oy + v * fr); amp *= 0.5f; fr *= 2f; }
                float r = Mathf.Sqrt(u * u + v * v) * 2f + (n - 0.5f) * 0.9f;
                float a = Mathf.Clamp01((1f - r) * 2.2f) * Mathf.Lerp(0.55f, 1f, n) * maxAlpha;
                px[y * N + x] = new Color(colour.r * (0.8f + n * 0.4f), colour.g * (0.8f + n * 0.4f), colour.b * (0.8f + n * 0.4f), a);
            }
            tex.SetPixels(px); tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.alphaIsTransparency = true; imp.wrapMode = TextureWrapMode.Clamp; imp.mipmapEnabled = true; imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material DecalMaterial(string name, Texture2D tex)
        {
            string path = $"Assets/_Project/Materials/Decal_{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Shader Graphs/Decal")); AssetDatabase.CreateAsset(m, path); }
            m.SetTexture("Base_Map", tex);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
