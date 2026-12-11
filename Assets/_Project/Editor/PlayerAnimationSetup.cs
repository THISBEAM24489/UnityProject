using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Survival.EditorTools
{
    /// <summary>
    /// Mixamo Rifle 8-Way pack: Humanoid import settings for every FBX (X Bot makes the avatar, the
    /// clips copy it) and the PlayerLocomotion Animator Controller. Re-runnable.
    /// </summary>
    public static class PlayerAnimationSetup
    {
        public const string ClipDir = "Assets/_Project/Animations/Mixamo/Rifle8Way";
        const string AvatarModel = ClipDir + "/X Bot.fbx";

        static bool IsLoop(string n) =>
            n.StartsWith("idle") || n.StartsWith("walk") || n.StartsWith("run") || n.StartsWith("sprint") || n == "jump loop";

        [MenuItem("Survival/Player Model/Import Mixamo Rifle Clips")]
        static void ImportMenu() => Debug.Log(ImportClips());

        [MenuItem("Survival/Player Model/Build Locomotion Controller")]
        static void BuildMenu() => Debug.Log(BuildController());

        public static string ImportClips()
        {
            var sb = new StringBuilder();
            var xbot = (ModelImporter)AssetImporter.GetAtPath(AvatarModel);
            if (xbot.animationType != ModelImporterAnimationType.Human || xbot.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                xbot.animationType = ModelImporterAnimationType.Human;
                xbot.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                xbot.importAnimation = false;
                xbot.SaveAndReimport();
            }
            var avatar = AssetDatabase.LoadAllAssetsAtPath(AvatarModel).OfType<Avatar>().FirstOrDefault();
            if (!avatar || !avatar.isHuman) return "X Bot avatar is not a valid humanoid";

            foreach (var g in AssetDatabase.FindAssets("t:Model", new[] { ClipDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                if (p == AvatarModel) continue;
                string n = Path.GetFileNameWithoutExtension(p);
                var mi = (ModelImporter)AssetImporter.GetAtPath(p);
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                mi.sourceAvatar = avatar;
                mi.importAnimation = true;
                mi.materialImportMode = ModelImporterMaterialImportMode.None;

                var clips = mi.defaultClipAnimations;
                if (clips.Length == 0) { sb.AppendLine(n + ": no take"); continue; }
                var c = clips[0];
                c.name = n;
                bool loop = IsLoop(n);
                c.loopTime = loop;
                c.loopPose = loop;
                // The controller moves and turns the character: root rotation and height stay in the pose,
                // horizontal root motion is left as root motion, which the Animator discards (applyRootMotion off).
                c.lockRootRotation = true;
                c.keepOriginalOrientation = true;
                c.lockRootHeightY = true;
                c.keepOriginalPositionY = true;
                c.heightFromFeet = false;
                c.lockRootPositionXZ = false;
                c.keepOriginalPositionXZ = false;
                if (n.Contains("turn 90"))
                    c.lockRootRotation = false; // the 90-degree turn is root rotation; code turns the body instead
                mi.clipAnimations = new[] { c };
                mi.SaveAndReimport();
            }
            return sb.Length == 0 ? "imported" : sb.ToString();
        }

        public const string ControllerPath = "Assets/_Project/Animations/PlayerLocomotion.controller";
        static readonly string[] Dirs = { "forward", "forward right", "right", "backward right", "backward", "backward left", "left", "forward left" };

        static AnimationClip Clip(string name)
        {
            var c = AssetDatabase.LoadAllAssetsAtPath($"{ClipDir}/{name}.fbx").OfType<AnimationClip>().FirstOrDefault(x => x.name == name);
            if (!c) throw new System.Exception("missing clip " + name);
            return c;
        }

        // 2D freeform directional tree; each clip sits at its own root velocity in m/s, so the controller can feed
        // its real local velocity and the blend lands on the stride that matches it (no foot sliding).
        static BlendTree Tree(AnimatorController ac, string name, string idle, params string[] gaits)
        {
            var t = new BlendTree { name = name, blendType = BlendTreeType.FreeformDirectional2D,
                blendParameter = "MoveX", blendParameterY = "MoveY", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(t, ac);
            t.AddChild(Clip(idle), Vector2.zero);
            foreach (var g in gaits)
                foreach (var d in Dirs)
                {
                    var c = Clip($"{g} {d}");
                    Vector3 v = c.averageSpeed;
                    t.AddChild(c, new Vector2(v.x, v.z));
                }
            return t;
        }

        static AnimatorState State(AnimatorStateMachine sm, string name, Motion m, Vector2 pos, string tag = "Locomotion")
        {
            var s = sm.AddState(name, pos);
            s.motion = m;
            s.iKOnFeet = true;
            s.tag = tag;
            s.writeDefaultValues = true;
            return s;
        }

        static AnimatorStateTransition To(AnimatorState from, AnimatorState to, float dur, params (AnimatorConditionMode m, float t, string p)[] conds)
        {
            var tr = from.AddTransition(to);
            tr.hasExitTime = false; tr.duration = dur; tr.hasFixedDuration = true;
            tr.interruptionSource = TransitionInterruptionSource.Destination;
            foreach (var c in conds) tr.AddCondition(c.m, c.t, c.p);
            return tr;
        }

        /// <summary>
        /// An empty controller at <paramref name="path"/>. An existing one is emptied in place, so it keeps its GUID
        /// and every Animator that uses it stays linked (deleting and re-creating would break those references).
        /// </summary>
        public static AnimatorController FreshController(string path)
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (!ac) return AnimatorController.CreateAnimatorControllerAtPath(path);
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o && o != ac) Object.DestroyImmediate(o, true);
            ac.parameters = new AnimatorControllerParameter[0];
            var sm = new AnimatorStateMachine { name = "Base Layer", hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(sm, ac);
            ac.layers = new[] { new AnimatorControllerLayer { name = "Base Layer", stateMachine = sm, defaultWeight = 1f } };
            return ac;
        }

        public static string BuildController()
        {
            var ac = FreshController(ControllerPath);
            foreach (var p in new[] { "MoveX", "MoveY", "Speed" }) ac.AddParameter(p, AnimatorControllerParameterType.Float);
            ac.AddParameter("Crouch", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Aiming", AnimatorControllerParameterType.Bool);
            ac.AddParameter("TurnLeft", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("TurnRight", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
            ac.parameters = ac.parameters.Select(p => { if (p.name == "Grounded") p.defaultBool = true; return p; }).ToArray();
            ac.AddParameter("Jump", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Die", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("DeathIndex", AnimatorControllerParameterType.Int);

            var sm = ac.layers[0].stateMachine;
            var stand = State(sm, "Stand", Tree(ac, "Stand", "idle", "walk", "run", "sprint"), new Vector2(300, 0));
            var standAim = State(sm, "StandAim", Tree(ac, "StandAim", "idle aiming", "walk", "run", "sprint"), new Vector2(300, 120));
            var crouch = State(sm, "Crouch", Tree(ac, "Crouch", "idle crouching", "walk crouching"), new Vector2(600, 0));
            var crouchAim = State(sm, "CrouchAim", Tree(ac, "CrouchAim", "idle crouching aiming", "walk crouching"), new Vector2(600, 120));
            sm.defaultState = stand;

            const float x = 0.15f;
            var C = AnimatorConditionMode.If; var N = AnimatorConditionMode.IfNot;
            To(stand, standAim, x, (C, 0, "Aiming"));
            To(standAim, stand, x, (N, 0, "Aiming"));
            To(crouch, crouchAim, x, (C, 0, "Aiming"));
            To(crouchAim, crouch, x, (N, 0, "Aiming"));
            To(stand, crouch, x, (C, 0, "Crouch"));
            To(standAim, crouchAim, x, (C, 0, "Crouch"));
            To(crouch, stand, x, (N, 0, "Crouch"));
            To(crouchAim, standAim, x, (N, 0, "Crouch"));

            // Turn in place: the clip's root rotation is applied to the player by PlayerAnimator.OnAnimatorMove.
            void Turns(AnimatorState idleA, AnimatorState idleB, string prefix, bool crouched, float y)
            {
                foreach (var side in new[] { "left", "right" })
                {
                    var t = State(sm, (crouched ? "CrouchTurn" : "Turn") + (side == "left" ? "Left" : "Right"),
                        Clip($"{prefix}turn 90 {side}"), new Vector2(side == "left" ? 0 : 900, y), "Turn");
                    string trig = side == "left" ? "TurnLeft" : "TurnRight";
                    To(idleA, t, 0.1f, (C, 0, trig), (crouched ? C : N, 0, "Crouch"));
                    To(idleB, t, 0.1f, (C, 0, trig), (crouched ? C : N, 0, "Crouch"));
                    foreach (var (dest, aim) in new[] { (idleA, false), (idleB, true) })
                    {
                        var done = t.AddTransition(dest);
                        done.hasExitTime = true; done.exitTime = 0.8f; done.duration = 0.2f; done.hasFixedDuration = true;
                        done.AddCondition(aim ? C : N, 0, "Aiming");
                        To(t, dest, 0.15f, (AnimatorConditionMode.Greater, 0.4f, "Speed"), (aim ? C : N, 0, "Aiming"));
                    }
                }
            }
            Turns(stand, standAim, "", false, -120);
            Turns(crouch, crouchAim, "crouching ", true, 240);

            // Airborne: Jump trigger (no jump input yet) or a real fall (Grounded false).
            var up = State(sm, "JumpUp", Clip("jump up"), new Vector2(300, -260), "Air");
            var loop = State(sm, "JumpLoop", Clip("jump loop"), new Vector2(600, -260), "Air");
            var down = State(sm, "JumpDown", Clip("jump down"), new Vector2(900, -260), "Air");
            var jt = sm.AddAnyStateTransition(up); jt.AddCondition(C, 0, "Jump"); jt.duration = 0.1f; jt.canTransitionToSelf = false;
            var ft = sm.AddAnyStateTransition(loop); ft.AddCondition(N, 0, "Grounded"); ft.duration = 0.2f; ft.canTransitionToSelf = false;
            var ul = up.AddTransition(loop); ul.hasExitTime = true; ul.exitTime = 0.9f; ul.duration = 0.1f;
            To(up, down, 0.1f, (C, 0, "Grounded")).hasExitTime = true;
            To(loop, down, 0.1f, (C, 0, "Grounded"));
            var ds = down.AddTransition(stand); ds.hasExitTime = true; ds.exitTime = 0.7f; ds.duration = 0.2f;

            // Deaths: Die trigger with DeathIndex 0-5.
            string[] deaths = { "death from the front", "death from the back", "death from right", "death from front headshot", "death from back headshot", "death crouching headshot front" };
            for (int i = 0; i < deaths.Length; i++)
            {
                var d = State(sm, "Death" + i, Clip(deaths[i]), new Vector2(1200, -260 + i * 70), "Dead");
                d.iKOnFeet = false;
                var t = sm.AddAnyStateTransition(d);
                t.AddCondition(C, 0, "Die"); t.AddCondition(AnimatorConditionMode.Equals, i, "DeathIndex");
                t.duration = 0.15f; t.canTransitionToSelf = false;
            }

            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssets();
            return $"{ControllerPath}: {sm.states.Length} states, {ac.parameters.Length} params";
        }

        public static string Info()
        {
            var sb = new StringBuilder();
            foreach (var g in AssetDatabase.FindAssets("t:AnimationClip", new[] { ClipDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                foreach (var c in AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview")))
                    sb.AppendLine($"{c.name} len={c.length:F2} spd={c.averageSpeed.ToString("F2")} ({c.averageSpeed.magnitude:F2}) ang={c.averageAngularSpeed:F1} human={c.humanMotion} loop={c.isLooping}");
            }
            return sb.ToString();
        }
    }
}
