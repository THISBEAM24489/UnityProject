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
    /// Synty POLYGON City Zombies as enemies: Humanoid import for Mixamo zombie clips, the ZombieLocomotion
    /// Animator Controller, and a helper that puts a zombie model under an enemy root. Re-runnable.
    /// Clips: put Mixamo FBX files in <see cref="ClipDir"/>; a file whose name has "idle", "walk",
    /// "attack" (or "punch", "bite", "scream") or "death" (or "dying") fills that role. Missing idle or walk
    /// clips fall back to the player's Rifle 8-Way idle and walk until zombie clips are added.
    /// </summary>
    public static class ZombieSetup
    {
        public const string ClipDir = "Assets/_Project/Animations/Mixamo/Zombie";
        public const string ControllerPath = "Assets/_Project/Animations/ZombieLocomotion.controller";
        const string AvatarModel = PlayerAnimationSetup.ClipDir + "/X Bot.fbx";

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

        static string Role(string n)
        {
            n = n.ToLowerInvariant();
            if (n.Contains("death") || n.Contains("dying")) return "death";
            if (n.Contains("attack") || n.Contains("punch") || n.Contains("bite") || n.Contains("scream")) return "attack";
            if (n.Contains("walk")) return "walk";
            if (n.Contains("idle")) return "idle";
            return null;
        }

        public static string ImportClips()
        {
            if (!AssetDatabase.IsValidFolder(ClipDir)) return "no zombie clips yet (" + ClipDir + ")";
            var avatar = AssetDatabase.LoadAllAssetsAtPath(AvatarModel).OfType<Avatar>().FirstOrDefault();
            if (!avatar || !avatar.isHuman) return "run Survival > Player Model > Import Mixamo Rifle Clips first (X Bot avatar)";
            var sb = new StringBuilder();
            foreach (var g in AssetDatabase.FindAssets("t:Model", new[] { ClipDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                string n = Path.GetFileNameWithoutExtension(p);
                string role = Role(n);
                var mi = (ModelImporter)AssetImporter.GetAtPath(p);
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                mi.sourceAvatar = avatar; // Mixamo rigs share bone names, so the X Bot avatar fits them all
                mi.importAnimation = true;
                mi.materialImportMode = ModelImporterMaterialImportMode.None;
                var clips = mi.defaultClipAnimations;
                if (clips.Length == 0) { sb.AppendLine(n + ": no take"); continue; }
                var c = clips[0];
                c.name = n;
                bool loop = role == "idle" || role == "walk";
                c.loopTime = loop;
                c.loopPose = loop;
                // The mover places and turns the enemy; horizontal root motion is discarded (applyRootMotion off).
                c.lockRootRotation = true; c.keepOriginalOrientation = true;
                c.lockRootHeightY = role != "death"; c.keepOriginalPositionY = true; c.heightFromFeet = false;
                c.lockRootPositionXZ = false; c.keepOriginalPositionXZ = false;
                mi.clipAnimations = new[] { c };
                mi.SaveAndReimport();
                sb.AppendLine($"{n}: {role ?? "unused"}");
            }
            return sb.ToString();
        }

        static AnimationClip FindClip(string role)
        {
            if (!AssetDatabase.IsValidFolder(ClipDir)) return null;
            return AssetDatabase.FindAssets("t:Model", new[] { ClipDir })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Role(Path.GetFileNameWithoutExtension(p)) == role)
                .OrderBy(p => p)
                .Select(p => AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview")))
                .FirstOrDefault(c => c);
        }

        static AnimationClip Fallback(string name) =>
            AssetDatabase.LoadAllAssetsAtPath($"{PlayerAnimationSetup.ClipDir}/{name}.fbx").OfType<AnimationClip>().FirstOrDefault(c => c.name == name);

        /// <summary>Ground speed of the walk clip (m/s); 1 for in-place clips.</summary>
        public static float WalkClipSpeed()
        {
            var walk = FindClip("walk") ?? Fallback("walk forward");
            float s = walk ? new Vector2(walk.averageSpeed.x, walk.averageSpeed.z).magnitude : 0f;
            return s > 0.1f ? s : 1f;
        }

        public static string BuildController()
        {
            var idle = FindClip("idle") ?? Fallback("idle");
            var walk = FindClip("walk") ?? Fallback("walk forward");
            var attack = FindClip("attack");
            var death = FindClip("death");
            if (!idle || !walk) return "missing idle/walk clips";

            AssetDatabase.DeleteAsset(ControllerPath);
            var ac = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter("WalkRate", AnimatorControllerParameterType.Float);
            ac.parameters = ac.parameters.Select(p => { if (p.name == "WalkRate") p.defaultFloat = 1f; return p; }).ToArray();
            ac.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Die", AnimatorControllerParameterType.Trigger);

            var sm = ac.layers[0].stateMachine;
            var sIdle = sm.AddState("Idle", new Vector3(300, 0));
            sIdle.motion = idle; sIdle.iKOnFeet = true;
            var sWalk = sm.AddState("Walk", new Vector3(300, 120));
            sWalk.motion = walk; sWalk.iKOnFeet = true;
            sWalk.speedParameter = "WalkRate"; sWalk.speedParameterActive = true;
            sm.defaultState = sIdle;

            var t = sIdle.AddTransition(sWalk); t.hasExitTime = false; t.duration = 0.2f; t.AddCondition(AnimatorConditionMode.Greater, 0.15f, "Speed");
            t = sWalk.AddTransition(sIdle); t.hasExitTime = false; t.duration = 0.25f; t.AddCondition(AnimatorConditionMode.Less, 0.08f, "Speed");

            if (attack)
            {
                var s = sm.AddState("Attack", new Vector3(600, 0)); s.motion = attack;
                var a = sm.AddAnyStateTransition(s); a.hasExitTime = false; a.duration = 0.1f; a.canTransitionToSelf = false; a.AddCondition(AnimatorConditionMode.If, 0, "Attack");
                var back = s.AddTransition(sIdle); back.hasExitTime = true; back.exitTime = 0.9f; back.duration = 0.15f;
            }
            if (death)
            {
                var s = sm.AddState("Death", new Vector3(600, 120)); s.motion = death;
                var a = sm.AddAnyStateTransition(s); a.hasExitTime = false; a.duration = 0.1f; a.canTransitionToSelf = false; a.AddCondition(AnimatorConditionMode.If, 0, "Die");
            }
            AssetDatabase.SaveAssets();
            return $"ZombieLocomotion: idle={idle.name} walk={walk.name} attack={(attack ? attack.name : "none")} death={(death ? death.name : "none")}";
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
            return model;
        }
    }
}
