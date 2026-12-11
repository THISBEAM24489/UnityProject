using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// One-off cleanup of the OfficeLightTest colliders (run with `unity command script run`).
//  1. Small clutter (cups, drinks, phones, sockets, switches...) and thin things hung on walls go on the
//     Ignore Raycast layer: still solid, but no longer fog / aim / occluder-fade blockers.
//  2. Concave MeshColliders on props (they reused the full render mesh) become BoxColliders of the same mesh bounds.
// Buildings (SM_Bld_*: walls, windows, doors) are never touched.
public static class OfficeColliderCleanup
{
    const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
    const int IgnoreRaycast = 2;
    const float SmallSize = 0.6f;     // whole prop smaller than this in every direction
    const float ThinDepth = 0.15f;    // flat wall items: thinner than this...
    const float WallItemMinY = 0.5f;  // ...and hung above the floor

    static bool IsProp(string n) => n.StartsWith("SM_Prop_") || n.StartsWith("SM_Wep_");

    static GameObject PropRoot(Component c, out string name)
    {
        name = null;
        var root = PrefabUtility.GetOutermostPrefabInstanceRoot(c.gameObject);
        if (!root) return null;
        var src = PrefabUtility.GetCorrespondingObjectFromSource(root);
        name = src ? src.name : root.name;
        return IsProp(name) ? root : null;
    }

    static bool TryBounds(GameObject root, out Bounds b)
    {
        b = default; bool any = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        return any;
    }

    public static string Run(bool apply)
    {
        if (Application.isPlaying) return "playing: stop Play Mode first";
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        int sightMask = ~((1 << 2) | (1 << 6));

        var small = new Dictionary<string, int>();
        var boxed = new Dictionary<string, int>();
        int layerChanged = 0, swapped = 0;
        var cols = Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Undo.SetCurrentGroupName("Office collider cleanup");
        int group = Undo.GetCurrentGroup();

        foreach (var c in cols)
        {
            if (!c || c.isTrigger) continue;
            var root = PropRoot(c, out string name);
            if (!root) continue;

            // 2. concave mesh collider -> box of the mesh bounds
            if (c is MeshCollider mc && !mc.convex && mc.sharedMesh)
            {
                var mb = mc.sharedMesh.bounds; var go = mc.gameObject; var mat = mc.sharedMaterial;
                if (apply)
                {
                    Undo.DestroyObjectImmediate(mc);
                    var bc = Undo.AddComponent<BoxCollider>(go);
                    bc.center = mb.center; bc.size = mb.size; bc.sharedMaterial = mat;
                }
                boxed[name] = boxed.TryGetValue(name, out var k) ? k + 1 : 1; swapped++;
            }
        }

        // 1. small clutter / thin wall items -> Ignore Raycast (all colliders of the prop)
        var roots = new HashSet<GameObject>();
        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!c || c.isTrigger || ((1 << c.gameObject.layer) & sightMask) == 0) continue;
            var root = PropRoot(c, out string name);
            if (!root || !roots.Add(root) || !TryBounds(root, out var b)) continue;
            var s = b.size;
            bool isSmall = Mathf.Max(s.x, Mathf.Max(s.y, s.z)) < SmallSize;
            bool isWallItem = Mathf.Min(s.x, s.z) < ThinDepth && b.min.y - Mathf.Floor(b.min.y / 3f) * 3f > WallItemMinY;
            if (!isSmall && !isWallItem) continue;
            foreach (var pc in root.GetComponentsInChildren<Collider>(true))
            {
                if (pc.isTrigger || ((1 << pc.gameObject.layer) & sightMask) == 0) continue;
                if (apply) { Undo.RecordObject(pc.gameObject, "layer"); pc.gameObject.layer = IgnoreRaycast; }
                layerChanged++;
            }
            string key = name + (isSmall ? "" : " (wall)");
            small[key] = small.TryGetValue(key, out var k) ? k + 1 : 1;
        }
        Undo.CollapseUndoOperations(group);

        if (apply) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
        string list(Dictionary<string, int> d) => string.Join(", ", d.OrderByDescending(p => p.Value).Select(p => $"{p.Key} x{p.Value}"));
        return $"{(apply ? "APPLIED" : "DRY RUN")}: {swapped} concave colliders -> boxes; {layerChanged} colliders on {small.Values.Sum()} props -> Ignore Raycast\nBOXED: {list(boxed)}\nSEE-THROUGH: {list(small)}";
    }
}
