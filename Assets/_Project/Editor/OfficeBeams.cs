using System.Linq;
using Survival.Player;
using Survival.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Survival.EditorTools
{
    /// <summary>
    /// Adds soft visible light beams to OfficeLightTest: a cone on the player's flashlight (and, if IncludeWindows,
    /// a shaft at every window light), all controlled by the LightBeamSettings switch on the "LightBeams" object.
    /// </summary>
    public static class OfficeBeams
    {
        const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
        const string MatPath = "Assets/_Project/Materials/LightBeam.mat";
        public static float FlashlightStrength = 0.6f, WindowStrength = 0.6f;
        /// <summary>Window shafts read badly from the top-down camera (the windows sit high, so each shaft becomes a sheet across the room); off by default.</summary>
        public static bool IncludeWindows = false;

        [MenuItem("Survival/Office/Light beams")]
        static void Menu() => Debug.Log(Setup());

        public static string Setup()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);
            var roots = scene.GetRootGameObjects();

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (!mat) { mat = new Material(Shader.Find("Survival/LightBeam")); AssetDatabase.CreateAsset(mat, MatPath); }

            foreach (var old in Object.FindObjectsByType<LightBeam>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            var root = roots.FirstOrDefault(g => g.name == "LightBeams") ?? new GameObject("LightBeams");
            if (!root.GetComponent<LightBeamSettings>()) root.AddComponent<LightBeamSettings>();

            int n = 0;
            var player = roots.First(g => g.name == "Player");
            var flash = player.GetComponentsInChildren<Flashlight>(true).FirstOrDefault()?.GetComponent<Light>();
            if (flash) { Make(flash.transform, flash, LightBeam.Shape.Cone, mat, FlashlightStrength, 7f, Vector2.zero, Quaternion.identity); n++; }

            var windows = roots.First(g => g.name == "SampleRecipeLighting").transform.Find("WindowLights");
            if (IncludeWindows) foreach (var l in windows.GetComponentsInChildren<Light>(true))
            {
                // A shaft placed at the window, tilted down like light falling in through the pane.
                var anchor = new GameObject("WindowBeam_" + l.name).transform;
                anchor.SetParent(root.transform, false);
                anchor.SetPositionAndRotation(l.transform.position, l.transform.rotation * Quaternion.Euler(28f, 0f, 0f));
                Make(anchor, l, LightBeam.Shape.Slab, mat, WindowStrength, 2.4f, l.areaSize, Quaternion.identity);
                n++;
            }

            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return $"{n} beams ({(flash ? 1 : 0)} flashlight, {n - (flash ? 1 : 0)} windows)";
        }

        static void Make(Transform parent, Light src, LightBeam.Shape shape, Material mat, float strength, float length, Vector2 slab, Quaternion tilt)
        {
            var go = new GameObject("LightBeam", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localRotation = tilt;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            var b = go.AddComponent<LightBeam>(); b.source = src; b.shape = shape; b.intensity = strength; b.length = length;
            if (shape == LightBeam.Shape.Slab) b.slabSize = slab;
        }
    }
}
