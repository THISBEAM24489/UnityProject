using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Convex mesh colliders on props that block sight and reach above standing eye height become BoxColliders of the
// same mesh bounds. The fog draws each mesh collider as its own draw calls (5 a frame); boxes are instanced.
// Play Mode A/B on 2026-12-11: batches 1,041 -> 801, SetPass 337 -> 99, render time 2.9 -> 1.75 ms.
public static class OfficeTallBoxes
{
    public static string Run(bool apply)
    {
        if (Application.isPlaying) return "playing: stop Play Mode first";
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != "Assets/_Project/Scenes/OfficeLightTest.unity") return "open OfficeLightTest first";
        var fog = Object.FindFirstObjectByType<Survival.Fog.FogOfWar>();
        int mask = fog.occluders.value, n = 0;
        Undo.SetCurrentGroupName("Office tall colliders to boxes");
        foreach (var mc in Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!mc.convex || mc.isTrigger || !mc.sharedMesh || ((1 << mc.gameObject.layer) & mask) == 0) continue;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(mc.gameObject);
            var src = root ? PrefabUtility.GetCorrespondingObjectFromSource(root) : null;
            string name = src ? src.name : mc.name;
            if (name.StartsWith("SM_Bld_")) continue;   // walls, windows, doors stay as they are
            var b = mc.bounds;
            float top = b.max.y - Mathf.Floor((b.min.y + 0.05f) / fog.levelHeight) * fog.levelHeight;
            if (top < fog.fullCoverHeight) continue;
            n++;
            if (!apply) continue;
            var go = mc.gameObject; var mb = mc.sharedMesh.bounds; var mat = mc.sharedMaterial;
            Undo.DestroyObjectImmediate(mc);
            var bc = Undo.AddComponent<BoxCollider>(go);
            bc.center = mb.center; bc.size = mb.size; bc.sharedMaterial = mat;
        }
        if (apply) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
        return $"{(apply ? "APPLIED" : "DRY RUN")}: {n} tall convex colliders -> boxes";
    }
}
