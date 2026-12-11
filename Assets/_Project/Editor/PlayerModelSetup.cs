using Survival.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Survival.EditorTools
{
    /// <summary>
    /// Replaces the player's capsule with a Synty POLYGON Office character, animated by the PlayerLocomotion Animator Controller (PlayerAnimator).
    /// Re-runnable: an earlier model is removed first.
    /// </summary>
    public static class PlayerModelSetup
    {
        const string DefaultPrefab = "Assets/Synty/PolygonOffice/Prefabs/Characters/SM_Chr_Developer_Male_01.prefab";
        const string ModelName = "Model";

        [MenuItem("Survival/Player Model/Use Developer Male")]
        static void Menu() => Debug.Log(Apply(DefaultPrefab));

        public static string Apply(string prefabPath = DefaultPrefab, float scale = 0.95f)
        {
            if (Application.isPlaying) return "stop Play mode first";
            var controller = Object.FindFirstObjectByType<IsoPlayerController>();
            if (!controller) return "no player in the open scene";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (!prefab) return "missing " + prefabPath;

            var player = controller.transform;
            var visual = player.Find("Visual");
            int layer = player.gameObject.layer;
            if (visual)
            {
                var body = visual.Find("Body");
                if (body) layer = body.gameObject.layer;
                foreach (var n in new[] { "Body", "Facing" })
                {
                    var t = visual.Find(n);
                    if (t) Undo.DestroyObjectImmediate(t.gameObject);
                }
            }
            var old = player.Find(ModelName);
            if (old) Undo.DestroyObjectImmediate(old.gameObject);

            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            Undo.RegisterCreatedObjectUndo(model, "Player model");
            model.name = ModelName;
            model.transform.SetParent(player, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * scale;

            // The prefab carries every office character's mesh; keep only the active one.
            string kept = null;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.gameObject.activeSelf) { Object.DestroyImmediate(smr.gameObject); continue; }
                kept = smr.name;
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                smr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                smr.updateWhenOffscreen = true; // bones move outside the bind-pose bounds
            }
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

            var anim = model.GetComponent<Animator>() ?? model.GetComponentInChildren<Animator>();
            if (anim)
            {
                anim.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(PlayerAnimationSetup.ControllerPath);
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.enabled = true;
                var drive = model.AddComponent<PlayerAnimator>();
                drive.controller = controller;
            }

            // The capsule was squashed for crouching; the model crouches with its knees instead.
            Undo.RecordObject(controller, "Player model");
            controller.visual = null;
            controller.useRootMotion = true; // the clips move the player; untick for in-place animation

            EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
            return $"player model = {kept} (scale {scale}), layer {LayerMask.LayerToName(layer)}";
        }
    }
}
