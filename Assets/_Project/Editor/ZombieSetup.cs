using System.IO;
using System.Linq;
using System.Text;
using Survival.World;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Survival.EditorTools
{
    /// <summary>
    /// Synty POLYGON City Zombies as enemies: Humanoid import of the Mixamo zombie clips (zombie_walk, downloaded
    /// with skin, makes the avatar; the rest copy it), the ZombieLocomotion Animator Controller (calm, investigate,
    /// alert + scream, hunt, three attacks, two hit reactions, two deaths), and helpers that put a zombie model and
    /// a root-motion NavMesh brain (ZombieAI) on an enemy root. Re-runnable.
    /// </summary>
    public static class ZombieSetup
    {
        public const string ClipDir = "Assets/_Project/Animations/Mixamo/Zombie";
        public const string ControllerPath = "Assets/_Project/Animations/ZombieLocomotion.controller";
        const string AvatarModel = ClipDir + "/zombie_walk.fbx";

        public static readonly string[] Prefabs =
        {
            "Assets/Synty/PolygonCityZombies/Prefabs/Characters/SM_Chr_Zombie_Businessman_Male_01.prefab",
            "Assets/Synty/PolygonCityZombies/Prefabs/Characters/SM_Chr_Zombie_Business_Female_01.prefab",
            "Assets/Synty/PolygonCityZombies/Prefabs/Characters/SM_Chr_Zombie_BusinessShirt_Male_01.prefab",
        };

        [MenuItem("Survival/Enemies/Import Mixamo Zombie Clips")]
        static void ImportMenu() => Debug.Log(ImportClips());

        [MenuItem("Survival/Enemies/Build Zombie Controller")]
        static void BuildMenu() => Debug.Log(BuildController());

        static bool IsLoop(string n) => n.Contains("idle") || n.Contains("walk") || n == "zombie_run" || n == "zombie_crawl";

        public static string ImportClips()
        {
            if (!AssetDatabase.IsValidFolder(ClipDir)) return "no zombie clips yet (" + ClipDir + ")";
            var src = (ModelImporter)AssetImporter.GetAtPath(AvatarModel);
            if (!src) return "missing " + AvatarModel + " (the zombie walk downloaded with skin)";
            var sb = new StringBuilder();
            src.animationType = ModelImporterAnimationType.Human;
            src.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            Configure(src, AvatarModel);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(AvatarModel).OfType<Avatar>().FirstOrDefault();
            if (!avatar || !avatar.isHuman) return "zombie_walk avatar is not a valid humanoid";
            foreach (var g in AssetDatabase.FindAssets("t:Model", new[] { ClipDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                if (p == AvatarModel) continue;
                var mi = (ModelImporter)AssetImporter.GetAtPath(p);
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                mi.sourceAvatar = avatar;
                Configure(mi, p);
                sb.AppendLine(Path.GetFileNameWithoutExtension(p));
            }
            return "imported " + sb.ToString().Trim().Replace("\n", ", ");
        }

        static void Configure(ModelImporter mi, string path)
        {
            string n = Path.GetFileNameWithoutExtension(path);
            mi.importAnimation = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            var clips = mi.defaultClipAnimations;
            if (clips.Length == 0) return;
            var c = clips[0];
            c.name = n;
            bool loop = IsLoop(n);
            c.loopTime = loop;
            c.loopPose = loop;
            // Like the player: rotation and height stay in the pose, horizontal root motion moves the zombie
            // (ZombieAI applies it through the NavMeshAgent). The turn clip keeps its root rotation.
            c.lockRootRotation = n != "zombie_turn_right"; c.keepOriginalOrientation = true;
            c.lockRootHeightY = true; c.keepOriginalPositionY = true; c.heightFromFeet = false;
            c.lockRootPositionXZ = false; c.keepOriginalPositionXZ = false;
            mi.clipAnimations = new[] { c };
            mi.SaveAndReimport();
        }

        public static AnimationClip Clip(string name)
        {
            var c = AssetDatabase.LoadAllAssetsAtPath($"{ClipDir}/{name}.fbx").OfType<AnimationClip>().FirstOrDefault(x => x.name == name);
            if (!c) throw new System.Exception("missing clip " + name + " (run Survival > Enemies > Import Mixamo Zombie Clips)");
            return c;
        }

        static float RootSpeed(string name) { var v = Clip(name).averageSpeed; return Mathf.Max(0.05f, new Vector2(v.x, v.z).magnitude); }

        /// <summary>Ground speed of the walk clip at playback 1 (m/s).</summary>
        public static float WalkClipSpeed() => RootSpeed("zombie_walk");
        /// <summary>Ground speed of the run clip at playback 1 (m/s).</summary>
        public static float RunClipSpeed() => RootSpeed("zombie_run");

        static BlendTree Tree(AnimatorController ac, string name, params (string clip, float speed)[] kids)
        {
            var t = new BlendTree { name = name, blendType = BlendTreeType.Simple1D, blendParameter = "Speed",
                useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(t, ac);
            foreach (var k in kids) t.AddChild(Clip(k.clip), k.speed);
            return t;
        }

        static AnimatorState State(AnimatorStateMachine sm, string name, Motion m, Vector2 pos, string tag, bool rate = false)
        {
            var s = sm.AddState(name, pos);
            s.motion = m; s.tag = tag; s.iKOnFeet = tag != "Dead"; s.writeDefaultValues = true;
            if (rate) { s.speedParameter = "MoveRate"; s.speedParameterActive = true; }
            return s;
        }

        static AnimatorStateTransition To(AnimatorState a, AnimatorState b, float dur, float exitTime = -1f)
        {
            var t = a.AddTransition(b);
            t.duration = dur; t.hasFixedDuration = true;
            t.hasExitTime = exitTime >= 0f; if (exitTime >= 0f) t.exitTime = exitTime;
            return t;
        }

        public static string BuildController()
        {
            float walk = WalkClipSpeed(), run = RunClipSpeed();
            var ac = PlayerAnimationSetup.FreshController(ControllerPath);
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter("MoveRate", AnimatorControllerParameterType.Float);
            ac.parameters = ac.parameters.Select(p => { if (p.name == "MoveRate") p.defaultFloat = 1f; return p; }).ToArray();
            foreach (var b in new[] { "Hunting", "Investigating" }) ac.AddParameter(b, AnimatorControllerParameterType.Bool);
            foreach (var t in new[] { "Alert", "Attack", "Hit", "Die" }) ac.AddParameter(t, AnimatorControllerParameterType.Trigger);
            foreach (var i in new[] { "AttackIndex", "HitIndex", "DeathIndex" }) ac.AddParameter(i, AnimatorControllerParameterType.Int);
            var If = AnimatorConditionMode.If; var IfNot = AnimatorConditionMode.IfNot;

            var sm = ac.layers[0].stateMachine;
            var calm = State(sm, "Calm", Tree(ac, "Calm", ("zombie_idle_standing", 0f), ("zombie_walk", walk)), new Vector2(300, 0), "Calm", true);
            var investigate = State(sm, "Investigate", Tree(ac, "Investigate", ("zombie_idle_looking", 0f), ("zombie_walk_creeping", walk)), new Vector2(300, 120), "Calm", true);
            var hunt = State(sm, "Hunt", Tree(ac, "Hunt", ("zombie_idle_alert", 0f), ("zombie_walk", walk), ("zombie_run", run)), new Vector2(700, 0), "Hunt", true);
            var rise = State(sm, "AlertRise", Clip("zombie_alert_transition"), new Vector2(500, -140), "Alert");
            var scream = State(sm, "Scream", Clip("zombie_scream"), new Vector2(700, -140), "Alert");
            sm.defaultState = calm;

            // Calm <-> Investigate <-> Hunt. The Alert trigger is listed first so it wins over Hunting.
            foreach (var from in new[] { calm, investigate })
            {
                To(from, rise, 0.15f).AddCondition(If, 0, "Alert");
                To(from, hunt, 0.3f).AddCondition(If, 0, "Hunting");
            }
            To(calm, investigate, 0.3f).AddCondition(If, 0, "Investigating");
            To(investigate, calm, 0.3f).AddCondition(IfNot, 0, "Investigating");
            To(hunt, calm, 0.4f).AddCondition(IfNot, 0, "Hunting");
            To(rise, scream, 0.15f, 0.85f);
            To(scream, hunt, 0.2f, 0.85f);

            string[] attacks = { "zombie_attack_swipe", "zombie_attack_punch", "zombie_attack_headbutt" };
            for (int i = 0; i < attacks.Length; i++)
            {
                var s = State(sm, "Attack" + i, Clip(attacks[i]), new Vector2(1000, -140 + i * 70), "Attack");
                var t = To(hunt, s, 0.1f); t.AddCondition(If, 0, "Attack"); t.AddCondition(AnimatorConditionMode.Equals, i, "AttackIndex");
                To(s, hunt, 0.2f, 0.8f);
            }
            string[] hits = { "zombie_hit_flinch", "zombie_hit_stumble" };
            for (int i = 0; i < hits.Length; i++)
            {
                var s = State(sm, "Hit" + i, Clip(hits[i]), new Vector2(1000, 100 + i * 70), "Hit");
                var t = sm.AddAnyStateTransition(s); t.duration = 0.1f; t.canTransitionToSelf = true;
                t.AddCondition(If, 0, "Hit"); t.AddCondition(AnimatorConditionMode.Equals, i, "HitIndex");
                To(s, hunt, 0.25f, 0.75f);
            }
            string[] deaths = { "zombie_death_back", "zombie_death_forward" };
            for (int i = 0; i < deaths.Length; i++)
            {
                var s = State(sm, "Death" + i, Clip(deaths[i]), new Vector2(1000, 260 + i * 70), "Dead");
                var t = sm.AddAnyStateTransition(s); t.duration = 0.1f; t.canTransitionToSelf = false;
                t.AddCondition(If, 0, "Die"); t.AddCondition(AnimatorConditionMode.Equals, i, "DeathIndex");
            }
            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssets();
            return $"ZombieLocomotion: {sm.states.Length} states (walk {walk:F2} m/s, run {run:F2} m/s)";
        }

        [MenuItem("Survival/Enemies/Give Zombies AI")]
        static void BrainMenu() => Debug.Log(AddBrains());

        /// <summary>Puts a ZombieAI (root motion + NavMeshAgent) on every zombie under TestActors in the open scene.</summary>
        public static string AddBrains()
        {
            if (Application.isPlaying) return "stop Play mode first";
            var root = GameObject.Find("TestActors");
            if (!root) return "no TestActors in the open scene";
            var done = new System.Collections.Generic.List<string>();
            foreach (Transform w in root.transform) { AddBrain(w); done.Add(w.name); }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
            return "AI on: " + string.Join(", ", done);
        }

        /// <summary>NavMeshAgent (path only) + ZombieAI on an enemy root; a PatrolMover's waypoints become its wander route.</summary>
        public static ZombieAI AddBrain(Transform root)
        {
            var agent = root.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (!agent) agent = Undo.AddComponent<UnityEngine.AI.NavMeshAgent>(root.gameObject);
            Undo.RecordObject(agent, "Zombie AI");
            agent.radius = 0.3f; agent.height = 1.8f; agent.baseOffset = 0f;
            agent.angularSpeed = 0f; agent.acceleration = 20f; agent.stoppingDistance = 0.3f;
            agent.obstacleAvoidanceType = UnityEngine.AI.ObstacleAvoidanceType.LowQualityObstacleAvoidance;
            var ai = root.GetComponent<ZombieAI>();
            if (!ai) ai = Undo.AddComponent<ZombieAI>(root.gameObject);
            Undo.RecordObject(ai, "Zombie AI");
            ai.walkAnimSpeed = WalkClipSpeed();
            ai.runAnimSpeed = RunClipSpeed();
            var patrol = root.GetComponent<PatrolMover>();
            if (patrol)
            {
                ai.waypoints = patrol.waypoints;
                Undo.RecordObject(patrol, "Zombie AI");
                patrol.enabled = false;
            }
            var drive = root.GetComponentInChildren<ZombieAnimator>();
            if (drive) { Undo.RecordObject(drive, "Zombie AI"); drive.clipWalkSpeed = WalkClipSpeed(); }
            var anim = root.GetComponentInChildren<Animator>();
            if (anim)
            {
                Undo.RecordObject(anim, "Zombie AI");
                anim.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
                anim.applyRootMotion = false;
            }
            return ai;
        }

        [MenuItem("Survival/Enemies/Bake NavMesh")]
        static void BakeMenu() => Debug.Log(BakeNavMesh());

        /// <summary>
        /// Bakes the open scene's NavMesh for zombies (NavMeshSurface on a "NavMesh" object, from physics colliders,
        /// skipping Ignore Raycast actors and fog markers). Agent: 0.25 m radius so 0.9 m doors stay passable.
        /// Doors are left out of the bake and carve the NavMesh with a NavMeshObstacle instead, so a closed door
        /// blocks the path and an open one lets it through. The data is saved next to the scene.
        /// </summary>
        public static string BakeNavMesh()
        {
            if (Application.isPlaying) return "stop Play mode first";
            var settingsAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/NavMeshAreas.asset").FirstOrDefault();
            if (settingsAsset)
            {
                var so = new SerializedObject(settingsAsset);
                var a = so.FindProperty("m_Settings").GetArrayElementAtIndex(0);
                a.FindPropertyRelative("agentRadius").floatValue = 0.25f;
                a.FindPropertyRelative("agentHeight").floatValue = 1.8f;
                a.FindPropertyRelative("agentClimb").floatValue = 0.35f;
                a.FindPropertyRelative("agentSlope").floatValue = 40f;
                so.ApplyModifiedProperties();
            }

            int doors = 0;
            foreach (var door in Object.FindObjectsByType<Door>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var mod = door.GetComponent<Unity.AI.Navigation.NavMeshModifier>();
                if (!mod) mod = Undo.AddComponent<Unity.AI.Navigation.NavMeshModifier>(door.gameObject);
                mod.ignoreFromBuild = true;
                foreach (var box in door.GetComponentsInChildren<BoxCollider>(true))
                {
                    if (box.isTrigger) continue;
                    var ob = box.GetComponent<UnityEngine.AI.NavMeshObstacle>();
                    if (!ob) ob = Undo.AddComponent<UnityEngine.AI.NavMeshObstacle>(box.gameObject);
                    ob.shape = UnityEngine.AI.NavMeshObstacleShape.Box;
                    ob.center = box.center; ob.size = box.size;
                    ob.carving = true; ob.carveOnlyStationary = true;
                    doors++;
                }
            }

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var go = GameObject.Find("NavMesh");
            if (!go) { go = new GameObject("NavMesh"); Undo.RegisterCreatedObjectUndo(go, "NavMesh"); }
            var surface = go.GetComponent<Unity.AI.Navigation.NavMeshSurface>();
            if (!surface) surface = Undo.AddComponent<Unity.AI.Navigation.NavMeshSurface>(go);
            surface.collectObjects = Unity.AI.Navigation.CollectObjects.All;
            surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
            surface.layerMask = ~((1 << 2) | (1 << LayerMask.NameToLayer("FogMarkers")) | (1 << 5));
            surface.agentTypeID = 0;
            surface.BuildNavMesh();

            string dir = Path.Combine(Path.GetDirectoryName(scene.path), scene.name).Replace("\\", "/");
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(Path.GetDirectoryName(scene.path), scene.name);
            string assetPath = dir + "/NavMesh-Zombies.asset";
            AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(surface.navMeshData, assetPath);
            EditorUtility.SetDirty(surface);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            var tri = UnityEngine.AI.NavMesh.CalculateTriangulation();
            return $"NavMesh baked: {tri.vertices.Length} verts, {doors} door obstacles, saved {assetPath}";
        }

        [MenuItem("Survival/Enemies/Turn Test Walkers Into Zombies")]
        static void SwapMenu() => Debug.Log(ReplaceTestWalkers());

        /// <summary>
        /// Swaps the capsule body of every walker under TestActors in the open scene for a zombie model,
        /// keeping its place, patrol and fog settings.
        /// </summary>
        public static string ReplaceTestWalkers()
        {
            if (Application.isPlaying) return "stop Play mode first";
            var root = GameObject.Find("TestActors");
            if (!root) return "no TestActors in the open scene";
            var done = new System.Collections.Generic.List<string>();
            int i = 0;
            foreach (Transform w in root.transform)
            {
                foreach (var n in new[] { "Body", "Facing", "Model" })
                {
                    var t = w.Find(n);
                    if (t) Undo.DestroyObjectImmediate(t.gameObject);
                }
                var model = AddModel(w, Prefabs[i++ % Prefabs.Length], w.gameObject.layer);
                Undo.RegisterCreatedObjectUndo(model, "Zombie model");
                Undo.RecordObject(w.gameObject, "Zombie model");
                if (w.name.StartsWith("Dummy_")) w.name = "Zombie_" + w.name.Substring(6);
                var patrol = w.GetComponent<PatrolMover>();
                if (patrol) { Undo.RecordObject(patrol, "Zombie model"); patrol.speed = 0.9f; }
                AddBrain(w);
                done.Add(w.name);
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
            return "zombies: " + string.Join(", ", done);
        }

        /// <summary>
        /// Instantiates a zombie under <paramref name="root"/> (unpacked, only the prefab's active mesh kept),
        /// on <paramref name="layer"/>, animated by ZombieLocomotion. Returns the model.
        /// </summary>
        public static GameObject AddModel(Transform root, string prefabPath, int layer, float scale = 0.95f)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (!prefab) throw new System.Exception("missing " + prefabPath + " (import the POLYGON City Zombies pack)");
            if (!AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath)) BuildController();

            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.SetParent(root, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * scale;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.gameObject.activeSelf) { Object.DestroyImmediate(smr.gameObject); continue; }
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                smr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                smr.updateWhenOffscreen = true;
            }
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

            var anim = model.GetComponent<Animator>();
            anim.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // renderers are switched off out of sight
            var drive = model.AddComponent<ZombieAnimator>();
            drive.mover = root;
            drive.clipWalkSpeed = WalkClipSpeed();
            anim.applyRootMotion = false; // ZombieAnimator forwards root motion to ZombieAI
            return model;
        }
    }
}
