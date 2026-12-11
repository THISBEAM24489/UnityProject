using System.Linq;
using Survival.Player;
using Survival.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Survival.EditorTools
{
    /// <summary>
    /// OfficeLightTest gameplay: every Synty door becomes a hinged <see cref="Door"/> the player opens with E,
    /// and the player gets a white flashlight (F).
    /// </summary>
    public static class OfficeInteractables
    {
        const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";

        // Door leaves that swing on a hinge at their pivot. Elevator, kitchen and appliance doors are left alone.
        static readonly string[] DoorPrefixes = { "SM_Bld_Door_0", "SM_Bld_Glass_Door_01", "SM_Bld_Door_Large_01_L", "SM_Bld_Door_Large_01_R", "SM_Prop_ToiletStalls_01_Door" };

        [MenuItem("Survival/Office/Doors and flashlight")]
        static void Menu() => Debug.Log(Setup());

        public static string Setup()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath);

            // ---- Doors ----
            // Remove hinges left empty by an earlier run (a leaf inside a prefab instance couldn't be reparented).
            foreach (var d in Object.FindObjectsByType<Door>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (d.transform.childCount == 0) Object.DestroyImmediate(d.gameObject);
            int doors = 0;
            var leaves = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(r => r.gameObject.scene == scene && DoorPrefixes.Any(p => r.name.StartsWith(p)) && !r.name.EndsWith("_Glass") && !r.GetComponentInParent<Door>())
                .ToList();
            foreach (var leaf in leaves)
            {
                var t = leaf.transform;
                var b = leaf.bounds;
                foreach (var c in leaf.GetComponentsInChildren<Renderer>(true)) b.Encapsulate(c.bounds);
                Vector3 toCentre = Vector3.ProjectOnPlane(b.center - t.position, Vector3.up);
                if (toCentre.magnitude < 0.1f) continue;                       // pivot not at an edge: can't hinge it

                // Children of prefab instances can't be reparented: unpack the instance first.
                if (PrefabUtility.IsPartOfPrefabInstance(t))
                    PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(t), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                var hinge = new GameObject($"DoorHinge_{leaf.name}").transform;
                hinge.SetParent(t.parent, false);
                hinge.position = t.position;
                hinge.rotation = Quaternion.identity;
                t.SetParent(hinge, true);
                if (t.parent != hinge) { Object.DestroyImmediate(hinge.gameObject); continue; }
                var door = hinge.gameObject.AddComponent<Door>();
                door.panelDirection = toCentre.normalized;
                door.width = toCentre.magnitude * 2f;

                foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                {
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);  // it moves now
                    if (r is MeshRenderer mr) { mr.receiveGI = ReceiveGI.LightProbes; mr.lightProbeUsage = LightProbeUsage.BlendProbes; }
                    foreach (var mc in r.GetComponents<MeshCollider>()) Object.DestroyImmediate(mc);
                }
                if (!leaf.GetComponent<BoxCollider>())
                {
                    var bc = leaf.gameObject.AddComponent<BoxCollider>();
                    var mesh = leaf.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh) { bc.center = mesh.bounds.center; bc.size = mesh.bounds.size; }
                }
                doors++;
            }

            // ---- Player: door interaction, flashlight, HUD prompt ----
            var player = scene.GetRootGameObjects().First(g => g.name == "Player");
            var interactor = player.GetComponent<PlayerInteractor>() ?? player.AddComponent<PlayerInteractor>();
            interactor.reach = 1.8f;

            var old = player.transform.Find("Flashlight"); if (old) Object.DestroyImmediate(old.gameObject);
            var fl = new GameObject("Flashlight").AddComponent<Light>();
            fl.transform.SetParent(player.transform, false);
            fl.transform.localPosition = new Vector3(0.2f, 1.3f, 0.3f);
            fl.transform.localRotation = Quaternion.Euler(24f, 0f, 0f);         // tilted down, so the beam lands on the floor
            fl.type = LightType.Spot; fl.lightmapBakeType = LightmapBakeType.Realtime;
            fl.useColorTemperature = true; fl.colorTemperature = 6500f; fl.color = Color.white;
            fl.intensity = 90f; fl.range = 14f; fl.spotAngle = 60f; fl.innerSpotAngle = 26f;
            fl.shadows = LightShadows.Soft; fl.shadowStrength = 1f;   // anything under 1 lets that share of the light through walls
            // Small near plane and biases: the light often sits right next to a thin wall, and larger values let it leak through.
            fl.shadowNearPlane = 0.05f; fl.shadowBias = 0.02f; fl.shadowNormalBias = 0.05f;
            var ld = fl.gameObject.AddComponent<UniversalAdditionalLightData>();
            ld.softShadowQuality = SoftShadowQuality.High;
            fl.gameObject.AddComponent<Flashlight>();

            if (!interactor.prompt)
            {
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                var canvasGo = new GameObject("HUD");
                var canvas = canvasGo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = canvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 1f;

                var help = new GameObject("Help", typeof(RectTransform), typeof(Text)); help.transform.SetParent(canvasGo.transform, false);
                var hrt = help.GetComponent<RectTransform>(); hrt.anchorMin = hrt.anchorMax = hrt.pivot = new Vector2(0, 1);
                hrt.anchoredPosition = new Vector2(24, -20); hrt.sizeDelta = new Vector2(1600, 60);
                var ht = help.GetComponent<Text>(); ht.font = font; ht.fontSize = 26; ht.color = new Color(1, 1, 1, 0.75f); ht.raycastTarget = false;
                ht.text = "WASD move  ·  mouse look  ·  Shift sprint  ·  C crouch  ·  E door  ·  F flashlight";

                var promptGo = new GameObject("Prompt", typeof(RectTransform), typeof(Text)); promptGo.transform.SetParent(canvasGo.transform, false);
                var prt = promptGo.GetComponent<RectTransform>(); prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0);
                prt.anchoredPosition = new Vector2(0, 120); prt.sizeDelta = new Vector2(600, 60);
                var pt = promptGo.GetComponent<Text>(); pt.font = font; pt.fontSize = 32; pt.alignment = TextAnchor.MiddleCenter; pt.color = Color.white;
                pt.raycastTarget = false; pt.enabled = false;
                interactor.prompt = pt;
            }

            int blockers = AddDoorShadowBlockers();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return $"doors {doors} of {leaves.Count} leaves, {blockers} door shadow blockers; flashlight added";
        }

        /// <summary>
        /// Synty door leaves are a little smaller than their frames, so a light right outside shines through the
        /// gap. Each solid door gets an invisible, shadow-only slab a bit larger than the leaf that swings with it.
        /// </summary>
        public static int AddDoorShadowBlockers()
        {
            int n = 0;
            foreach (var door in Object.FindObjectsByType<Door>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var leaf = door.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.name.StartsWith("SM_Bld_Door_0"));
                if (!leaf || !leaf.sharedMesh) continue;
                var old = leaf.transform.Find("ShadowBlocker"); if (old) Object.DestroyImmediate(old.gameObject);
                var b = leaf.sharedMesh.bounds;
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.name = "ShadowBlocker";
                go.transform.SetParent(leaf.transform, false);
                go.transform.localPosition = b.center;
                go.transform.localScale = new Vector3(b.size.x + 0.16f, b.size.y + 0.1f, Mathf.Max(0.04f, b.size.z * 0.5f));
                GameObjectUtility.SetStaticEditorFlags(go, 0);
                var r = go.GetComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                n++;
            }
            return n;
        }
    }
}
