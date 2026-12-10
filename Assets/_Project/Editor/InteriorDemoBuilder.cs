using System.Collections.Generic;
using Survival.CameraRig;
using Survival.Fog;
using Survival.Player;
using Survival.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.OnScreen;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Survival.EditorTools
{
    /// <summary>
    /// Builds Assets/_Project/Scenes/InteriorTest.unity: a greybox of the 36' x 52'-4" single-story
    /// house floor plan, an isometric player, fog of war and mobile controls.
    /// Coordinates are traced from the plan image in pixels (31.6 px per foot), then converted to
    /// metres: x grows left to right, z grows from the front (bottom of the plan) to the back.
    /// Re-run the menu item to regenerate the scene after editing the layout below.
    /// </summary>
    public static class InteriorDemoBuilder
    {
        const string Root = "Assets/_Project";
        const string ScenePath = Root + "/Scenes/InteriorTest.unity";
        const string MatDir = Root + "/Materials";

        const float PxPerFoot = 31.6f;
        const float S = 0.3048f / PxPerFoot;   // metres per plan pixel
        const float PlanLeft = 100f, PlanBottom = 1790f;

        const float WallHeight = 2.4f;
        const float ExtThick = 0.2f;
        const float IntThick = 0.12f;

        static float X(float px) => (px - PlanLeft) * S;
        static float Z(float py) => (PlanBottom - py) * S;

        static Material _floor, _wall, _porch, _ground, _furniture, _soft, _tile, _player, _accent;
        static Transform _walls, _floors, _props;

        [MenuItem("Survival/Build Interior Test Scene")]
        public static void BuildMenu() => Build();

        public static string Build()
        {
            var shader = Shader.Find("Survival/FogLit");
            if (!shader) return "Shader Survival/FogLit not found";

            _floor = Mat("Floor", shader, new Color(0.78f, 0.74f, 0.66f));
            _wall = Mat("Wall", shader, new Color(0.9f, 0.9f, 0.88f));
            _porch = Mat("Porch", shader, new Color(0.55f, 0.56f, 0.58f));
            _ground = Mat("Ground", shader, new Color(0.3f, 0.36f, 0.27f));
            _furniture = Mat("Furniture", shader, new Color(0.55f, 0.44f, 0.34f));
            _soft = Mat("Soft", shader, new Color(0.45f, 0.5f, 0.6f));
            _tile = Mat("Tile", shader, new Color(0.7f, 0.76f, 0.78f));
            _player = Mat("Player", shader, new Color(0.15f, 0.5f, 0.95f));
            _accent = Mat("PlayerFacing", shader, new Color(1f, 0.8f, 0.2f));
            _player.SetFloat("_NoCut", 1f);
            _accent.SetFloat("_NoCut", 1f);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var lightGo = new GameObject("Sun");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.None;
            lightGo.transform.rotation = Quaternion.Euler(55f, -35f, 0f);

            var house = new GameObject("House").transform;
            _floors = Child("Floors", house);
            _walls = Child("Walls", house);
            _props = Child("Props", house);

            BuildFloors();
            BuildWalls();
            BuildProps();

            // Player: feet at y=0, spawns in the foyer inside the front door.
            var player = new GameObject("Player");
            player.layer = 2; // Ignore Raycast: never blocks its own line of sight
            player.transform.position = new Vector3(X(550), 0.05f, Z(1285));
            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.3f; cc.center = new Vector3(0, 0.9f, 0);
            cc.stepOffset = 0.3f; cc.skinWidth = 0.02f;
            var body = Box("Body", player.transform, new Vector3(0, 0.9f, 0), Vector3.one, _player, PrimitiveType.Capsule);
            body.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.layer = 2;
            var nose = Box("Facing", player.transform, new Vector3(0, 1.35f, 0.32f), new Vector3(0.2f, 0.12f, 0.25f), _accent);
            Object.DestroyImmediate(nose.GetComponent<Collider>());
            nose.layer = 2;
            var controller = player.AddComponent<IsoPlayerController>();

            // Camera
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 6.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.01f, 0.012f, 0.018f);
            cam.nearClipPlane = 0.3f; cam.farClipPlane = 80f;
            camGo.AddComponent<AudioListener>();
            var follow = camGo.AddComponent<IsoCameraFollow>();
            follow.target = player.transform;
            follow.Snap();
            camGo.AddComponent<OccluderFader>().target = player.transform;
            controller.cameraTransform = camGo.transform;

            // Fog of war
            var fog = new GameObject("FogOfWar").AddComponent<FogOfWar>();
            fog.viewer = player.transform;
            fog.worldOrigin = new Vector2(-1.5f, -1.5f);
            fog.worldSize = new Vector2(X(1238) + 3f, Z(145) + 3f);
            fog.cellSize = 0.15f;

            BuildUI();

            Directory(Root + "/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);
            return $"Built {ScenePath}: {_walls.childCount} wall pieces, {_props.childCount} props, house {X(1238):F2} x {Z(145):F2} m";
        }

        // ---------------------------------------------------------------- layout (plan pixels)

        static void BuildFloors()
        {
            float pad = 1.5f;
            var g = Box("Ground", _floors, Vector3.zero, Vector3.one, _ground);
            float gw = X(1238) + pad * 2, gd = Z(145) + pad * 2;
            g.transform.position = new Vector3(X(1238) * 0.5f, -0.06f, Z(145) * 0.5f);
            g.transform.localScale = new Vector3(gw, 0.1f, gd);

            FloorRect("Floor_Living", 100, 145, 675, 1195, _floor);       // kitchen, dining, great room
            FloorRect("Floor_East", 675, 398, 1232, 1345, _floor);        // primary suite, baths, laundry, bedroom 1
            FloorRect("Floor_Hall", 455, 1195, 805, 1355, _floor);        // foyer + hall
            FloorRect("Floor_South", 645, 1345, 1232, 1790, _floor);      // bedroom 2 + bath
            FloorRect("Floor_PBath", 840, 800, 1232, 995, _tile);
            FloorRect("Floor_HallBath", 675, 800, 840, 995, _tile);
            FloorRect("Floor_Bath2", 1025, 1345, 1232, 1790, _tile);
            FloorRect("RearPorch", 675, 145, 1238, 398, _porch, -0.04f);
            FloorRect("FrontPorch_A", 150, 1195, 455, 1460, _porch, -0.04f);
            FloorRect("FrontPorch_B", 455, 1360, 645, 1460, _porch, -0.04f);
            FloorRect("FrontSteps", 445, 1460, 640, 1560, _porch, -0.08f);
            FloorRect("RearSteps", 685, 65, 810, 145, _porch, -0.08f);
        }

        static void BuildWalls()
        {
            // Exterior shell
            HWall(145, 100, 675, ExtThick);                                   // kitchen back wall
            VWall(100, 145, 1195, ExtThick);                                  // west wall (fireplace side)
            HWall(1195, 100, 455, ExtThick);                                  // great room / front porch
            VWall(455, 1195, 1360, ExtThick);                                 // foyer west
            HWall(1360, 455, 645, ExtThick, (505, 595));                      // FRONT DOOR
            VWall(645, 1360, 1790, ExtThick);                                 // bedroom 2 west
            HWall(1790, 645, 1232, ExtThick);                                 // south wall
            VWall(1232, 398, 1790, ExtThick);                                 // east wall
            HWall(398, 675, 1232, ExtThick, (975, 1065));                     // primary suite -> rear porch slider
            VWall(675, 145, 690, ExtThick, (285, 385));                       // kitchen -> rear porch door, WIC west

            // Interior partitions
            HWall(690, 675, 822, IntThick);                                   // WIC south
            VWall(822, 398, 800, IntThick, (600, 690), (705, 785));           // WIC door, primary suite door
            HWall(800, 675, 1232, IntThick, (690, 765), (1100, 1180));        // hall bath door, primary bath door
            VWall(675, 800, 1195, IntThick);                                  // great room east
            VWall(840, 800, 995, IntThick);                                   // hall bath | primary bath
            HWall(995, 675, 1232, IntThick);                                  // baths | laundry + bedroom 1
            VWall(868, 995, 1195, IntThick);                                  // laundry | bedroom 1
            HWall(1195, 675, 868, IntThick, (695, 770));                      // laundry door
            VWall(805, 1195, 1345, IntThick, (1215, 1300));                   // bedroom 1 door
            HWall(1345, 805, 1232, IntThick, (1105, 1160));                   // bedroom 1 | bath 2 door
            HWall(1350, 645, 805, IntThick, (660, 745));                      // bedroom 2 door
            VWall(1025, 1420, 1790, IntThick, (1460, 1540));                  // bedroom 2 | bath 2 door
            Solid("Closets", 755, 1350, 1060, 1420, WallHeight, _wall, _walls); // back-to-back closets

            // Porch posts
            foreach (var (px, py) in new[] { (690f, 152f), (1225f, 152f), (160f, 1455f), (455f, 1455f), (640f, 1455f) })
            {
                var post = Box("Post", _walls, new Vector3(X(px), WallHeight * 0.5f, Z(py)), new Vector3(0.2f, WallHeight, 0.2f), _wall);
                post.name = "PorchPost";
            }
        }

        static void BuildProps()
        {
            // Kitchen
            Solid("Counter_Back", 115, 150, 675, 215, 0.9f, _furniture);
            Solid("Counter_West", 115, 215, 180, 515, 0.9f, _furniture);
            Solid("Island", 290, 325, 510, 435, 0.9f, _furniture);
            // Dining
            Solid("DiningTable", 305, 585, 495, 665, 0.75f, _furniture);
            Solid("Buffet", 125, 540, 170, 715, 0.9f, _furniture);
            // Great room
            Solid("Fireplace", 105, 825, 150, 1045, 1.1f, _wall);
            Solid("Sofa_East", 415, 825, 500, 1050, 0.8f, _soft);
            Solid("Sofa_South", 205, 1095, 400, 1170, 0.8f, _soft);
            Solid("MediaConsole", 505, 840, 545, 1035, 0.6f, _furniture);
            Solid("Armchair", 145, 760, 230, 845, 0.8f, _soft);
            // Primary suite
            Solid("Bed_Primary", 1005, 520, 1215, 680, 0.6f, _soft);
            Solid("Armchair_Primary", 840, 420, 920, 500, 0.8f, _soft);
            Solid("WIC_Shelf", 690, 415, 720, 680, 1.0f, _furniture);
            // Baths
            Solid("Shower_Primary", 850, 810, 940, 985, 0.15f, _tile);
            Solid("Vanity_Primary", 1050, 925, 1222, 990, 0.9f, _furniture);
            Solid("Vanity_Hall", 780, 805, 835, 880, 0.9f, _furniture);
            Solid("Vanity_Bath2", 1165, 1355, 1222, 1545, 0.9f, _furniture);
            Solid("Shower_Bath2", 1140, 1640, 1222, 1780, 0.15f, _tile);
            // Laundry
            Solid("WasherDryer", 680, 1000, 865, 1085, 0.95f, _furniture);
            // Bedrooms
            Solid("Bed_1", 980, 1000, 1120, 1200, 0.6f, _soft);
            Solid("Bed_2", 660, 1565, 860, 1710, 0.6f, _soft);
            // Rear porch
            Solid("PorchTable", 1000, 330, 1050, 380, 0.5f, _furniture);
        }

        // ---------------------------------------------------------------- helpers

        static void FloorRect(string name, float x0, float y0, float x1, float y1, Material m, float top = 0f)
        {
            float t = 0.1f;
            var go = Box(name, _floors,
                new Vector3((X(x0) + X(x1)) * 0.5f, top - t * 0.5f, (Z(y0) + Z(y1)) * 0.5f),
                new Vector3(Mathf.Abs(X(x1) - X(x0)), t, Mathf.Abs(Z(y0) - Z(y1))), m);
            go.isStatic = true;
        }

        static void Solid(string name, float x0, float y0, float x1, float y1, float h, Material m, Transform parent = null)
        {
            var go = Box(name, parent ? parent : _props,
                new Vector3((X(x0) + X(x1)) * 0.5f, h * 0.5f, (Z(y0) + Z(y1)) * 0.5f),
                new Vector3(Mathf.Abs(X(x1) - X(x0)), h, Mathf.Abs(Z(y0) - Z(y1))), m);
            go.isStatic = true;
        }

        /// <summary>Horizontal wall (along X) at plan row py, from px x0 to x1, with door openings.</summary>
        static void HWall(float py, float x0, float x1, float thick, params (float a, float b)[] openings)
        {
            foreach (var (a, b) in Segments(x0, x1, openings))
            {
                float ea = a == x0 ? thick * 0.5f : 0f, eb = b == x1 ? thick * 0.5f : 0f;
                float wx0 = X(a) - ea, wx1 = X(b) + eb;
                var go = Box("Wall_H", _walls, new Vector3((wx0 + wx1) * 0.5f, WallHeight * 0.5f, Z(py)),
                    new Vector3(wx1 - wx0, WallHeight, thick), _wall);
                go.isStatic = true;
            }
        }

        /// <summary>Vertical wall (along Z) at plan column px, from py y0 to y1, with door openings.</summary>
        static void VWall(float px, float y0, float y1, float thick, params (float a, float b)[] openings)
        {
            foreach (var (a, b) in Segments(y0, y1, openings))
            {
                float ea = a == y0 ? thick * 0.5f : 0f, eb = b == y1 ? thick * 0.5f : 0f;
                float za = Z(a) + ea, zb = Z(b) - eb; // plan y grows downward, world z grows upward
                var go = Box("Wall_V", _walls, new Vector3(X(px), WallHeight * 0.5f, (za + zb) * 0.5f),
                    new Vector3(thick, WallHeight, za - zb), _wall);
                go.isStatic = true;
            }
        }

        static IEnumerable<(float, float)> Segments(float start, float end, (float a, float b)[] openings)
        {
            var list = new List<(float a, float b)>(openings);
            list.Sort((p, q) => p.a.CompareTo(q.a));
            float cur = start;
            foreach (var (a, b) in list)
            {
                if (a > cur) yield return (cur, a);
                cur = Mathf.Max(cur, b);
            }
            if (end > cur) yield return (cur, end);
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material m,
            PrimitiveType type = PrimitiveType.Cube)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }

        static Transform Child(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static Material Mat(string name, Shader shader, Color c)
        {
            Directory(MatDir);
            string path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetColor("_BaseColor", c);
            EditorUtility.SetDirty(m);
            return m;
        }

        static void Directory(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            Directory(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static void AddToBuildSettings(string path)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == path);
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ---------------------------------------------------------------- UI

        static void BuildUI()
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();

            var canvasGo = new GameObject("HUD");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var knobSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Help text (top-left)
            var help = new GameObject("Help", typeof(RectTransform), typeof(Text));
            help.transform.SetParent(canvasGo.transform, false);
            var hrt = help.GetComponent<RectTransform>();
            hrt.anchorMin = hrt.anchorMax = hrt.pivot = new Vector2(0, 1);
            hrt.anchoredPosition = new Vector2(24, -20);
            hrt.sizeDelta = new Vector2(1600, 60);
            var ht = help.GetComponent<Text>();
            ht.font = font; ht.fontSize = 26; ht.color = new Color(1, 1, 1, 0.75f);
            ht.text = "WASD move  ·  mouse look  ·  Shift sprint  ·  Right mouse aim  ·  F2 touch controls";

            // Mobile controls root
            var mobile = new GameObject("MobileControls", typeof(RectTransform));
            mobile.transform.SetParent(canvasGo.transform, false);
            var mrt = mobile.GetComponent<RectTransform>();
            mrt.anchorMin = Vector2.zero; mrt.anchorMax = Vector2.one;
            mrt.offsetMin = mrt.offsetMax = Vector2.zero;

            // Joystick (bottom-left)
            var bg = UIImage("JoystickBase", mobile.transform, knobSprite, new Color(1, 1, 1, 0.18f), 300);
            var bgrt = bg.GetComponent<RectTransform>();
            bgrt.anchorMin = bgrt.anchorMax = new Vector2(0, 0);
            bgrt.anchoredPosition = new Vector2(260, 240);
            var knob = UIImage("JoystickKnob", bg.transform, knobSprite, new Color(1, 1, 1, 0.55f), 130);
            var stick = knob.AddComponent<OnScreenStick>();
            stick.movementRange = 110;
            stick.controlPath = "<Gamepad>/leftStick";

            // Sprint button (bottom-right)
            var sprint = UIImage("SprintButton", mobile.transform, knobSprite, new Color(1f, 0.8f, 0.3f, 0.45f), 170);
            var srt = sprint.GetComponent<RectTransform>();
            srt.anchorMin = srt.anchorMax = new Vector2(1, 0);
            srt.anchoredPosition = new Vector2(-230, 220);
            sprint.AddComponent<OnScreenButton>().controlPath = "<Gamepad>/buttonEast";
            Label(sprint.transform, "RUN", font);

            // Aim button (above the run button): narrows the vision cone, extends its range.
            var aim = UIImage("AimButton", mobile.transform, knobSprite, new Color(0.4f, 0.8f, 1f, 0.45f), 150);
            var art = aim.GetComponent<RectTransform>();
            art.anchorMin = art.anchorMax = new Vector2(1, 0);
            art.anchoredPosition = new Vector2(-380, 360);
            aim.AddComponent<OnScreenButton>().controlPath = "<Gamepad>/leftTrigger";
            Label(aim.transform, "AIM", font);

            var mc = canvasGo.AddComponent<MobileControls>();
            mc.controlsRoot = mobile;
        }

        static void Label(Transform parent, string text, Font font)
        {
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(parent, false);
            var lrt = label.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = lrt.offsetMax = Vector2.zero;
            var lt = label.GetComponent<Text>();
            lt.font = font; lt.fontSize = 30; lt.alignment = TextAnchor.MiddleCenter; lt.color = Color.white;
            lt.text = text; lt.raycastTarget = false;
        }

        static GameObject UIImage(string name, Transform parent, Sprite sprite, Color c, float size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(size, size);
            var img = go.GetComponent<Image>();
            img.sprite = sprite; img.color = c;
            return go;
        }
    }
}
