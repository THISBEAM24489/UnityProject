using System.Linq;
using Survival.Fog;
using Survival.World;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Survival.EditorTools
{
    /// <summary>
    /// Rival operators (enemy PMCs), first pass: roaming only, moved by the clips' root motion. Builds the RivalOperator Animator Controller
    /// (rifle idle / walk / run from the Mixamo Rifle 8-Way pack), and puts operators in the open scene where
    /// the test zombies stand, with the zombies' routes, then switches the zombies off (kept, not deleted).
    /// Stand-in art: Synty POLYGON Office security guards holding the Office pack's toy rifle (no military
    /// characters or real rifles are imported yet). Re-runnable.
    /// </summary>
    public static class RivalOperatorSetup
    {
        public const string ControllerPath = "Assets/_Project/Animations/RivalOperator.controller";
        const string ClipDir = "Assets/_Project/Animations/Mixamo/Rifle8Way";
        const string RifleMaterialPath = "Assets/_Project/Materials/OperatorRifle_Dark.mat";
        const string RifleProp = "Assets/Synty/PolygonOffice/Prefabs/Props/Misc/SM_Wep_ToyGun_Rifle_01.prefab";

        static readonly string[] Characters =
        {
            "Assets/Synty/PolygonOffice/Prefabs/Characters/SM_Chr_Security_Male_01.prefab",
            "Assets/Synty/PolygonOffice/Prefabs/Characters/SM_Chr_Security_Female_01.prefab",
            "Assets/Synty/PolygonOffice/Prefabs/Characters/SM_Chr_Security_Male_01.prefab",
        };

        // Rifle in the right hand (hand-bone space), tuned against the Mixamo rifle idle / walk.
        public static Vector3 GripPosition = new Vector3(-0.08f, 0.05f, 0.03f);
        public static Vector3 GripEuler = new Vector3(0f, 90f, -90f);

        static AnimationClip Clip(string n)
        {
            var c = AssetDatabase.LoadAllAssetsAtPath($"{ClipDir}/{n}.fbx").OfType<AnimationClip>().FirstOrDefault(x => !x.name.StartsWith("__"));
            if (!c) throw new System.Exception("missing clip " + n);
            return c;
        }

        static float RootSpeed(string n) { var v = Clip(n).averageSpeed; return Mathf.Max(0.05f, new Vector2(v.x, v.z).magnitude); }

        [MenuItem("Survival/Enemies/Build Rival Operator Controller")]
        static void BuildMenu() => Debug.Log(BuildController());

        public static string BuildController()
        {
            float walk = RootSpeed("walk forward"), run = RootSpeed("run forward");
            var ac = PlayerAnimationSetup.FreshController(ControllerPath);
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter("MoveRate", AnimatorControllerParameterType.Float);
            ac.parameters = ac.parameters.Select(p => { if (p.name == "MoveRate") p.defaultFloat = 1f; return p; }).ToArray();
            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "Speed",
                useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, ac);
            tree.AddChild(Clip("idle"), 0f);
            tree.AddChild(Clip("walk forward"), walk);
            tree.AddChild(Clip("run forward"), run);
            var s = ac.layers[0].stateMachine.AddState("Locomotion", new Vector2(300, 100));
            s.motion = tree; s.tag = "Locomotion"; s.iKOnFeet = true; s.writeDefaultValues = true;
            s.speedParameter = "MoveRate"; s.speedParameterActive = true;
            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssets();
            return $"RivalOperator controller: idle 0, walk {walk:0.00}, run {run:0.00} m/s";
        }

        [MenuItem("Survival/Enemies/Replace Zombies With Rival Operators")]
        static void PlaceMenu() => Debug.Log(Place());

        public static string Place()
        {
            if (Application.isPlaying) return "stop Play mode first";
            BuildController();
            var actors = GameObject.Find("TestActors");
            if (!actors) return "no TestActors in the open scene";
            var scene = actors.scene;
            var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "RivalOperators");
            if (old) Undo.DestroyObjectImmediate(old);
            var group = new GameObject("RivalOperators");
            Undo.RegisterCreatedObjectUndo(group, "Rival operators");
            SceneManager_Move(group, scene);

            var zombies = actors.GetComponentsInChildren<ZombieAI>(true).Select(z => z.transform).ToList();
            float walk = RootSpeed("walk forward"), run = RootSpeed("run forward");
            int i = 0;
            foreach (var z in zombies)
            {
                var root = new GameObject("Operator_" + z.name.Replace("Zombie_", ""));
                Undo.RegisterCreatedObjectUndo(root, "Rival operator");
                root.transform.SetParent(group.transform, false);
                root.transform.SetPositionAndRotation(z.position, z.rotation);
                root.layer = 2; // Ignore Raycast, like every enemy (fog sight lines pass through)

                // Fog: same settings as the zombie it replaces.
                var fog = root.AddComponent<FogHideable>();
                var zf = z.GetComponent<FogHideable>();
                if (zf) EditorUtility.CopySerialized(zf, fog);

                var agent = root.AddComponent<UnityEngine.AI.NavMeshAgent>();
                agent.radius = 0.3f; agent.height = 1.8f; agent.baseOffset = 0f;
                agent.angularSpeed = 0f; agent.acceleration = 8f; agent.stoppingDistance = 0.2f;
                agent.obstacleAvoidanceType = UnityEngine.AI.ObstacleAvoidanceType.LowQualityObstacleAvoidance;

                var ai = root.AddComponent<RivalOperatorAI>();
                ai.walkClipSpeed = walk; ai.runClipSpeed = run;
                var za = z.GetComponent<ZombieAI>();
                ai.waypoints = za && za.waypoints != null && za.waypoints.Length > 0 ? za.waypoints
                    : z.GetComponent<PatrolMover>()?.waypoints;

                var model = AddModel(root.transform, Characters[i++ % Characters.Length]);
                model.AddComponent<RivalOperatorAnimator>().ai = ai; // root motion -> RivalOperatorAI

                Undo.RecordObject(z.gameObject, "Disable zombie");
                z.gameObject.SetActive(false);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            return $"rival operators: {string.Join(", ", group.transform.Cast<Transform>().Select(t => t.name))}; zombies switched off: {zombies.Count}";
        }

        static void SceneManager_Move(GameObject go, UnityEngine.SceneManagement.Scene scene)
        {
            if (go.scene != scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
        }

        /// <summary>The toy rifle's atlas material darkened, so the blue / orange toy reads as a gunmetal rifle.</summary>
        static Material RifleMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(RifleMaterialPath);
            if (m) return m;
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(RifleProp).GetComponentInChildren<Renderer>().sharedMaterial;
            m = new Material(src) { name = "OperatorRifle_Dark" };
            var tint = new Color(0.22f, 0.22f, 0.22f, 1f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Materials")) AssetDatabase.CreateFolder("Assets/_Project", "Materials");
            AssetDatabase.CreateAsset(m, RifleMaterialPath);
            return m;
        }

        static GameObject AddModel(Transform root, string prefabPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.SetParent(root, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * 0.95f;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.gameObject.activeSelf) { Object.DestroyImmediate(smr.gameObject); continue; }
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                smr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                smr.updateWhenOffscreen = true;
            }
            var anim = model.GetComponent<Animator>();
            anim.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // renderers are switched off out of sight

            // Rifle in the right hand (a static mesh: also hidden by the fog, it sits under the FogHideable root).
            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            var rifle = AssetDatabase.LoadAssetAtPath<GameObject>(RifleProp);
            if (hand && rifle)
            {
                var gun = (GameObject)PrefabUtility.InstantiatePrefab(rifle);
                PrefabUtility.UnpackPrefabInstance(gun, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                gun.name = "Rifle";
                gun.transform.SetParent(hand, false);
                gun.transform.localPosition = GripPosition;
                gun.transform.localRotation = Quaternion.Euler(GripEuler);
                gun.transform.localScale = Vector3.one / Mathf.Max(0.01f, hand.lossyScale.x);
                foreach (var c in gun.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                var dark = RifleMaterial();
                foreach (var r in gun.GetComponentsInChildren<Renderer>(true))
                    r.sharedMaterials = r.sharedMaterials.Select(_ => dark).ToArray();
            }
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            return model;
        }
    }
}
