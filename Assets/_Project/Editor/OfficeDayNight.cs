using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Survival.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Survival.EditorTools
{
    /// <summary>
    /// Bakes a day and a night lighting set for OfficeLightTest and wires them into a DayNightLighting component.
    /// Day: realtime sun, lamps and screens off, warm bright window light, daylight ambient.
    /// Night: the OfficeRelight setup (moon, lamps, cool windows). The scene's own bake is left as night.
    /// </summary>
    public static class OfficeDayNight
    {
        const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
        const string Folder = "Assets/_Project/Lighting";

        static readonly Color DaySky = new Color(0.60f, 0.64f, 0.70f), DayEquator = new Color(0.52f, 0.49f, 0.45f), DayGround = new Color(0.32f, 0.28f, 0.24f);
        const float NightWindowIntensity = 2.5f, NightWindowTemp = 9000f, DayWindowIntensity = 6f, DayWindowTemp = 6500f;

        [MenuItem("Survival/Office/Day-Night (bake both)")]
        static async void Menu() { Debug.Log(Setup()); Debug.Log(await BakeDay()); Debug.Log(await BakeNight()); }

        static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == name);

        /// <summary>Creates or refreshes the DayNightLighting component and its references.</summary>
        public static string Setup()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);
            var rig = Root("SampleRecipeLighting");
            var dn = rig.GetComponent<DayNightLighting>() ?? rig.AddComponent<DayNightLighting>();
            dn.enabled = false;   // don't swap lighting while we bake

            dn.sun = Root("Lighting").transform.Find("Directional Light").GetComponent<Light>();
            dn.nightOnly = new[] { "Moon", "CeilingLights", "PropLights" }.Select(n => rig.transform.Find(n)?.gameObject).Where(g => g).ToArray();
            dn.reflectionProbes = rig.transform.Find("Probes").GetComponentsInChildren<ReflectionProbe>(true);
            dn.roomGradeVolumes = rig.transform.Find("RoomVolumes").GetComponentsInChildren<Volume>(true);

            dn.night.ambientSky = RenderSettings.ambientSkyColor; dn.night.ambientEquator = RenderSettings.ambientEquatorColor;
            dn.night.ambientGround = RenderSettings.ambientGroundColor; dn.night.reflectionIntensity = RenderSettings.reflectionIntensity;
            dn.night.roomGradeWeight = 1f;
            dn.day.ambientSky = DaySky; dn.day.ambientEquator = DayEquator; dn.day.ambientGround = DayGround;
            dn.day.reflectionIntensity = 0.8f; dn.day.roomGradeWeight = 0f;

            EditorUtility.SetDirty(dn);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return $"DayNight: sun {dn.sun.name}, {dn.nightOnly.Length} night groups, {dn.reflectionProbes.Length} reflection probes, {dn.roomGradeVolumes.Length} room volumes";
        }

        public static async Task<string> BakeDay()
        {
            var dn = Root("SampleRecipeLighting").GetComponent<DayNightLighting>();
            dn.enabled = false;
            ConfigureForBake(dn, day: true);
            // Day bake keeps the roof and ceiling hidden, so sky light fills the rooms from above like the realtime sun.
            // Warm, strong sun. Mixed + Baked Indirect: direct light and shadows stay realtime, its bounce light is baked into the day set.
            dn.sun.transform.rotation = Quaternion.Euler(64f, 236.7f, 0f);
            dn.sun.color = new Color(1f, 0.92f, 0.80f); dn.sun.intensity = 2f; dn.sun.bounceIntensity = 1f;
            dn.sun.lightmapBakeType = LightmapBakeType.Mixed;
            Lightmapping.lightingSettings.mixedBakeMode = MixedLightingMode.IndirectOnly;
            EditorUtility.SetDirty(dn.sun); EditorUtility.SetDirty(Lightmapping.lightingSettings);
            var started = System.DateTime.Now;
            if (!Lightmapping.BakeAsync()) return "day bake did not start";
            while (Lightmapping.isRunning) await Task.Delay(500);
            string r = $"baked in {(System.DateTime.Now - started).TotalSeconds:F0} s";
            Capture(dn.day, "OfficeDay");
            ConfigureForBake(dn, day: false);
            Save(dn);
            return "day: " + r;
        }

        public static async Task<string> BakeNight()
        {
            var dn = Root("SampleRecipeLighting").GetComponent<DayNightLighting>();
            dn.enabled = false;
            ConfigureForBake(dn, day: false);
            string r = await OfficeRelight.Bake();
            Capture(dn.night, "OfficeNight");
            dn.mode = DayNightLighting.Mode.Night;
            dn.enabled = true;
            Save(dn);
            return "night: " + r;
        }

        static void ConfigureForBake(DayNightLighting dn, bool day)
        {
            foreach (var go in dn.nightOnly) go.SetActive(!day);
            dn.sun.gameObject.SetActive(day);
            foreach (var l in Root("SampleRecipeLighting").transform.Find("WindowLights").GetComponentsInChildren<Light>(true))
            {
                l.intensity = day ? DayWindowIntensity : NightWindowIntensity;
                l.colorTemperature = day ? DayWindowTemp : NightWindowTemp;
                EditorUtility.SetDirty(l);
            }
            var set = day ? dn.day : dn.night;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = set.ambientSky; RenderSettings.ambientEquatorColor = set.ambientEquator; RenderSettings.ambientGroundColor = set.ambientGround;
            RenderSettings.reflectionIntensity = set.reflectionIntensity;
        }

        /// <summary>Copies the just-baked lightmaps and reflection probes out of the scene's lighting folder (the next bake overwrites them).</summary>
        static void Capture(DayNightLighting.LightingSet set, string name)
        {
            string dir = $"{Folder}/{name}";
            if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/_Project", "Lighting");
            AssetDatabase.CreateFolder(Folder, name);

            T Copy<T>(Object src) where T : Object
            {
                if (!src) return null;
                string from = AssetDatabase.GetAssetPath(src);
                string to = $"{dir}/{System.IO.Path.GetFileName(from)}";
                AssetDatabase.CopyAsset(from, to);
                return AssetDatabase.LoadAssetAtPath<T>(to);
            }

            var maps = LightmapSettings.lightmaps;
            set.lightmapColor = maps.Select(m => Copy<Texture2D>(m.lightmapColor)).ToArray();
            set.lightmapDir = maps.Select(m => Copy<Texture2D>(m.lightmapDir)).ToArray();
            set.probeCoefficients = DayNightLighting.CaptureProbes();
            var dn = Root("SampleRecipeLighting").GetComponent<DayNightLighting>();
            set.reflections = dn.reflectionProbes.Select(p => Copy<Texture>(p.bakedTexture)).ToArray();
            AssetDatabase.SaveAssets();
        }

        static void Save(DayNightLighting dn)
        {
            EditorUtility.SetDirty(dn);
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        }
    }
}
