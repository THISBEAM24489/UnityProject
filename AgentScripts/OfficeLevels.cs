using System.Collections.Generic;
using System.Linq;
using Survival.CameraRig;
using Survival.Fog;
using Survival.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// OfficeLightTest: ceiling + roof shown from outside and cut away when you walk in (LevelVisibility),
// and walls between the camera and the player fade out (OccluderFader on IsoCamera).
// Storeys are 3 m: ground floor (0), the roof terrace the stairs lead to (1), the stair housing on the roof (2).
public static class OfficeLevels
{
    const string ScenePath = "Assets/_Project/Scenes/OfficeLightTest.unity";
    const float Storey = 3f;

    static GameObject Root(string n) =>
        UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().First(g => g.name == n);

    static Transform Bucket(Transform parent, string name)
    {
        var t = parent.Find(name);
        if (!t) { t = new GameObject(name).transform; Undo.RegisterCreatedObjectUndo(t.gameObject, name); t.SetParent(parent, false); }
        return t;
    }

    /// <summary>Moves each direct child of root into root/&lt;prefix&gt;_L1 or _L2 by height. Below 2.5 m stays out (and off).</summary>
    static (Transform l1, Transform l2, int off) Split(GameObject root, string prefix)
    {
        var l1 = Bucket(root.transform, prefix + "_L1");
        var l2 = Bucket(root.transform, prefix + "_L2");
        int off = 0;
        var kids = Enumerable.Range(0, root.transform.childCount).Select(i => root.transform.GetChild(i)).ToList();
        foreach (var c in kids)
        {
            if (c == l1 || c == l2) continue;
            float y = c.position.y;
            if (c.name.StartsWith("ShadowBlocker")) continue;      // lighting helper, left as it was
            if (y < 2.5f) { if (c.gameObject.activeSelf) { Undo.RecordObject(c.gameObject, "off"); c.gameObject.SetActive(false); off++; } continue; }
            Undo.SetTransformParent(c, y < 5f ? l1 : l2, "storey");
        }
        return (l1, l2, off);
    }

    public static string Run()
    {
        if (Application.isPlaying) return "playing: stop Play Mode first";
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath) return "open OfficeLightTest first";
        Undo.SetCurrentGroupName("Office levels");

        var roof = Root("Roof"); var ceiling = Root("Ceiling");
        var (r1, r2, roofOff) = Split(roof, "Roof");
        var (c1, c2, ceilOff) = Split(ceiling, "Ceiling");
        Undo.RecordObject(roof, "on"); roof.SetActive(true);
        Undo.RecordObject(ceiling, "on"); ceiling.SetActive(true);

        // No shadows from the roof and ceiling: the interior keeps today's sun and lamp look.
        int shadowsOff = 0;
        foreach (var r in roof.GetComponentsInChildren<Renderer>(true).Concat(ceiling.GetComponentsInChildren<Renderer>(true)))
        {
            if (r.name.StartsWith("ShadowBlocker")) continue;
            if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
            { Undo.RecordObject(r, "shadow"); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; shadowsOff++; }
        }

        // Footprint = where there is a ground-floor ceiling (plus the stair housing on the roof).
        var rects = new List<Rect>();
        foreach (var r in c1.GetComponentsInChildren<Renderer>(true).Concat(c2.GetComponentsInChildren<Renderer>(true)))
        {
            var b = r.bounds;
            if (b.size.x < 0.5f || b.size.z < 0.5f) continue;   // sprinklers, lights
            rects.Add(new Rect(b.min.x, b.min.z, b.size.x, b.size.z));
        }

        var player = Root("Player").transform;
        var holder = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "OfficeLevels");
        if (!holder) { holder = new GameObject("OfficeLevels"); Undo.RegisterCreatedObjectUndo(holder, "levels"); }
        var lv = holder.GetComponent<LevelVisibility>() ?? Undo.AddComponent<LevelVisibility>(holder);
        Undo.RecordObject(lv, "levels");
        lv.viewer = player;
        lv.levelHeight = Storey;
        lv.groups = new[]
        {
            new LevelVisibility.Group { root = c1, level = 1 },
            new LevelVisibility.Group { root = r1, level = 1 },
            new LevelVisibility.Group { root = c2, level = 2 },
            new LevelVisibility.Group { root = r2, level = 2 },
        };
        lv.footprint = rects.ToArray();

        var fog = Object.FindFirstObjectByType<FogOfWar>();
        Undo.RecordObject(fog, "fog"); fog.levelHeight = Storey; fog.floorCount = 2;

        var cam = Root("IsoCamera");
        var fader = cam.GetComponent<OccluderFader>() ?? Undo.AddComponent<OccluderFader>(cam);
        Undo.RecordObject(fader, "fader"); fader.target = player;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return $"roof L1 {r1.childCount} / L2 {r2.childCount}, ceiling L1 {c1.childCount} / L2 {c2.childCount}; {roofOff + ceilOff} low pieces left off; {shadowsOff} shadows off; footprint {rects.Count} rects; fog 2 floors of {Storey} m; wall fade on IsoCamera";
    }
}

public static class OfficeLevelsFade
{
    public static string Run(float seconds)
    {
        if (Application.isPlaying) return "playing: stop Play Mode first";
        var lv = Object.FindFirstObjectByType<LevelVisibility>();
        Undo.RecordObject(lv, "fade time"); lv.dissolveTime = seconds;
        var scene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        return "dissolveTime " + seconds;
    }
}

public static class OfficeLevelsRoof
{
    // The roof covers the ceiling from outside and the ceiling is cut away inside, so the ceiling layer is never
    // seen; its lamps poked through the roof. Turn it off and keep only the roof groups. Also sets the fade time.
    // Works on the office scene opened additively, so whatever scene is open in the Editor stays open.
    public static string Run()
    {
        if (Application.isPlaying) return "playing: stop Play Mode first";
        const string path = "Assets/_Project/Scenes/OfficeLightTest.unity";
        var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
        bool opened = false;
        if (!scene.isLoaded) { scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive); opened = true; }
        var roots = scene.GetRootGameObjects();
        var ceiling = roots.First(g => g.name == "Ceiling");
        ceiling.SetActive(false);
        var lv = roots.First(g => g.name == "OfficeLevels").GetComponent<LevelVisibility>();
        lv.groups = lv.groups.Where(g => g.root && !g.root.IsChildOf(ceiling.transform)).ToArray();
        lv.dissolveTime = 0.4f;
        lv.roofClearHeight = 2.9f;
        EditorUtility.SetDirty(lv);
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        string groups = string.Join(", ", lv.groups.Select(g => g.root.name + "=" + g.level));
        if (opened) EditorSceneManager.CloseScene(scene, true);
        return $"ceiling off; groups: {groups}; fade {lv.dissolveTime}s";
    }
}
