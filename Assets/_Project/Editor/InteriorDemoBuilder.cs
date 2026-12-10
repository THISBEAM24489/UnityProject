using System.Collections.Generic;
using Survival.CameraRig;
using Survival.Fog;
using Survival.Player;
using Survival.UI;
using Survival.World;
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

        static Material _glass, _floor, _wall, _porch, _ground, _furniture, _soft, _tile, _player, _accent, _door, _enemy, _loot;
        static Transform _walls, _floors, _props, _doors;
        static int _doorCount;

        [MenuItem("Survival/Build Interior Test Scene")]
        public static void BuildMenu() => Build();

        public static string Build()
        {
            var shader = Shader.Find("Survival/FogLit");
            if (!shader) return "Shader Survival/FogLit not found";

            _floor = Mat("Floor", shader, new Color(0.78f, 0.74f, 0.66f));
            _wall = Mat("Wall", shader, new Color(0.9f, 0.9f, 0.88f));
            _glass = GlassMat(shader);
            _porch = Mat("Porch", shader, new Color(0.55f, 0.56f, 0.58f));
            _ground = Mat("Ground", shader, new Color(0.3f, 0.36f, 0.27f));
            _furniture = Mat("Furniture", shader, new Color(0.55f, 0.44f, 0.34f));
            _soft = Mat("Soft", shader, new Color(0.45f, 0.5f, 0.6f));
            _tile = Mat("Tile", shader, new Color(0.7f, 0.76f, 0.78f));
            _player = Mat("Player", shader, new Color(0.15f, 0.5f, 0.95f));
            _accent = Mat("PlayerFacing", shader, new Color(1f, 0.8f, 0.2f));
            _door = Mat("Door", shader, new Color(0.42f, 0.3f, 0.2f));
            _enemy = Mat("DummyEnemy", shader, new Color(0.9f, 0.2f, 0.18f));
            _loot = Mat("Loot", shader, new Color(1f, 0.78f, 0.15f));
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
            _doors = Child("Doors", house);
            _doorCount = 0;
            _windowCount = 0;

            BuildFloors();
            BuildWalls();
            _lipsTrimmed = TrimWallLips();
            BuildProps();

            // Player: feet at y=0, spawns in the foyer inside the front door.
            var player = new GameObject("Player");
            player.layer = 2; // Ignore Raycast: never blocks its own line of sight
            player.transform.position = new Vector3(X(550), 0.05f, Z(1285));
            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.3f; cc.center = new Vector3(0, 0.9f, 0);
            cc.stepOffset = 0.3f; cc.skinWidth = 0.02f;
            var visual = Child("Visual", player.transform);
            var body = Box("Body", visual, new Vector3(0, 0.9f, 0), Vector3.one, _player, PrimitiveType.Capsule);
            body.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.layer = 2;
            var nose = Box("Facing", visual, new Vector3(0, 1.35f, 0.32f), new Vector3(0.2f, 0.12f, 0.25f), _accent);
            Object.DestroyImmediate(nose.GetComponent<Collider>());
            nose.layer = 2;
            var controller = player.AddComponent<IsoPlayerController>();
            controller.visual = visual;
            var interactor = player.AddComponent<PlayerInteractor>();

            // Aim line (unlit so it reads in the dark)
            var lineGo = new GameObject("AimLine") { layer = 2 };
            lineGo.transform.SetParent(player.transform, false);
            var lr = lineGo.AddComponent<LineRenderer>();
            lr.sharedMaterial = UnlitMat("AimLine", new Color(1f, 0.85f, 0.3f));
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.numCapVertices = 2;
            lineGo.AddComponent<AimLine>().controller = controller;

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
            fog.cellSize = 0.1f;
            var markers = fog.gameObject.AddComponent<NoiseMarkers>();
            markers.fog = fog;
            markers.markerMaterial = UnlitMat("NoiseMarker", new Color(1f, 0.55f, 0.15f));

            BuildTestActors();
            interactor.prompt = BuildUI();

            Directory(Root + "/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);
            return $"Built {ScenePath}: {_walls.childCount} wall pieces ({_lipsTrimmed} lips trimmed), {_props.childCount} props, {_doorCount} doors, house {X(1238):F2} x {Z(145):F2} m";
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
            _windows.Clear();
            // Windows: see through above a 0.9 m sill, can't walk through (sill blocks a crouched eye).
            _windows.Add((true, 145, 330, 470));    // kitchen, over the sink
            _windows.Add((false, 100, 555, 700));   // dining, west
            _windows.Add((true, 1195, 215, 385));   // great room, onto the front porch
            _windows.Add((false, 1232, 1095, 1245)); // bedroom 1, east
            _windows.Add((true, 1790, 730, 900));   // bedroom 2, south
            _windows.Add((true, 398, 830, 950));    // primary suite, onto the rear porch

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
            Solid("Counter_Back", 115, 150, 595, 215, 0.9f, _furniture);
            Solid("Fridge", 600, 150, 670, 225, 1.85f, _wall);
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
            Solid("Bookshelf", 640, 1060, 670, 1180, 2.0f, _furniture);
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
            Solid("Wardrobe_2", 880, 1720, 1000, 1782, 2.0f, _furniture);
            // Rear porch
            Solid("PorchTable", 1000, 330, 1050, 380, 0.5f, _furniture);
        }

        // ---------------------------------------------------------------- test actors

        /// <summary>Dummy enemies on patrol (hidden unless in sight) and loot crates (remembered once seen).</summary>
        static void BuildTestActors()
        {
            var root = new GameObject("TestActors").transform;
            Dummy(root, "Dummy_Primary", (870, 470), (1180, 470), (1180, 760));
            Dummy(root, "Dummy_Bedroom1", (900, 1260), (1200, 1260), (1200, 1050));
            Dummy(root, "Dummy_Dining", (250, 480), (600, 480), (600, 760));

            Loot(root, 760, 520);   // walk-in closet
            Loot(root, 770, 1150);  // laundry
            Loot(root, 950, 1500);  // bedroom 2
            Loot(root, 1150, 880);  // primary bath
            Loot(root, 220, 380);   // kitchen
        }

        static void Dummy(Transform root, string name, params (float x, float y)[] path)
        {
            var go = new GameObject(name) { layer = 2 };
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(X(path[0].x), 0f, Z(path[0].y));
            var body = Box("Body", go.transform, new Vector3(0, 0.9f, 0), new Vector3(0.6f, 0.9f, 0.6f), _enemy, PrimitiveType.Capsule);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.layer = 2;
            var eye = Box("Facing", go.transform, new Vector3(0, 1.35f, 0.32f), new Vector3(0.2f, 0.12f, 0.25f), _accent);
            Object.DestroyImmediate(eye.GetComponent<Collider>());
            eye.layer = 2;
            var patrol = go.AddComponent<PatrolMover>();
            patrol.waypoints = System.Array.ConvertAll(path, p => new Vector3(X(p.x), 0f, Z(p.y)));
            var hide = go.AddComponent<FogHideable>();
            hide.mode = FogHideable.Mode.Dynamic;
            hide.checkHeight = 1.0f;
            hide.topHeight = 1.7f;
        }

        static void Loot(Transform root, float px, float py)
        {
            var go = Box("LootCrate", root, new Vector3(X(px), 0.2f, Z(py)), new Vector3(0.45f, 0.4f, 0.35f), _loot);
            go.layer = 2;
            var hide = go.AddComponent<FogHideable>();
            hide.mode = FogHideable.Mode.Static;
            hide.checkHeight = 0.1f;
            hide.topHeight = 0.4f;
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
            foreach (var (a, b) in openings)
                MakeDoor(new Vector3(X(a), 0f, Z(py)), Vector3.right, X(b) - X(a), thick);
            var wins = WindowsOn(true, py, x0, x1);
            foreach (var (a, b) in wins)
                MakeWindow(new Vector3(X(a), 0f, Z(py)), Vector3.right, X(b) - X(a), thick);
            foreach (var (a, b) in Segments(x0, x1, Concat(openings, wins)))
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
            foreach (var (a, b) in openings)
                MakeDoor(new Vector3(X(px), 0f, Z(a)), Vector3.back, Z(a) - Z(b), thick);
            var wins = WindowsOn(false, px, y0, y1);
            foreach (var (a, b) in wins)
                MakeWindow(new Vector3(X(px), 0f, Z(a)), Vector3.back, Z(a) - Z(b), thick);
            foreach (var (a, b) in Segments(y0, y1, Concat(openings, wins)))
            {
                float ea = a == y0 ? thick * 0.5f : 0f, eb = b == y1 ? thick * 0.5f : 0f;
                float za = Z(a) + ea, zb = Z(b) - eb; // plan y grows downward, world z grows upward
                var go = Box("Wall_V", _walls, new Vector3(X(px), WallHeight * 0.5f, (za + zb) * 0.5f),
                    new Vector3(thick, WallHeight, za - zb), _wall);
                go.isStatic = true;
            }
        }

        // Windows to cut: (horizontal wall?, wall line in plan px, from, to).
        static readonly List<(bool h, float line, float a, float b)> _windows = new();
        static int _windowCount;

        static (float a, float b)[] WindowsOn(bool horizontal, float line, float from, float to)
        {
            var list = new List<(float, float)>();
            foreach (var w in _windows)
                if (w.h == horizontal && Mathf.Approximately(w.line, line) && w.a >= from && w.b <= to) list.Add((w.a, w.b));
            return list.ToArray();
        }

        static (float a, float b)[] Concat((float a, float b)[] x, (float a, float b)[] y)
        {
            var r = new (float a, float b)[x.Length + y.Length];
            x.CopyTo(r, 0); y.CopyTo(r, x.Length);
            return r;
        }

        /// <summary>
        /// Window: a wall-coloured sill up to 0.9 m, a glass pane to 2.1 m (on the Glass layer, so it
        /// blocks movement but not sight or the aim line) and a lintel above.
        /// </summary>
        static void MakeWindow(Vector3 start, Vector3 along, float width, float wallThick)
        {
            const float sill = 0.9f, top = 2.1f;
            _windowCount++;
            bool alongX = Mathf.Abs(along.x) > 0.5f;
            Vector3 mid = start + along * (width * 0.5f);
            Vector3 Size(float h, float t) => alongX ? new Vector3(width, h, t) : new Vector3(t, h, width);

            var sillGo = Box("Sill", _walls, mid + Vector3.up * (sill * 0.5f), Size(sill, wallThick), _wall);
            sillGo.isStatic = true;
            var glass = Box($"Window_{_windowCount:00}", _walls, mid + Vector3.up * ((sill + top) * 0.5f), Size(top - sill, 0.03f), _glass);
            glass.layer = 6; // Glass
            glass.isStatic = true;
            glass.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var lintel = Box("Lintel", _walls, mid + Vector3.up * ((top + WallHeight) * 0.5f), Size(WallHeight - top, wallThick), _wall);
            lintel.isStatic = true;
        }

        /// <summary>Hinged door filling an opening, plus a lintel from 2.1 m to the wall top.</summary>
        static void MakeDoor(Vector3 hinge, Vector3 along, float width, float wallThick)
        {
            const float doorHeight = 2.1f;
            _doorCount++;
            var hingeGo = new GameObject($"Door_{_doorCount:00}");
            hingeGo.transform.SetParent(_doors, false);
            hingeGo.transform.position = hinge;
            var door = hingeGo.AddComponent<Door>();
            door.panelDirection = along;
            door.width = width;

            bool alongX = Mathf.Abs(along.x) > 0.5f;
            // Panel overlaps 3 cm into the wall at both ends so no sight line slips past a closed door.
            float w = width + 0.06f, t = 0.05f;
            var panel = Box("Panel", hingeGo.transform, along * (width * 0.5f) + Vector3.up * (doorHeight * 0.5f),
                alongX ? new Vector3(w, doorHeight, t) : new Vector3(t, doorHeight, w), _door);
            panel.isStatic = false;
            var knob = Box("Handle", panel.transform, Vector3.zero, Vector3.one, _accent);
            Object.DestroyImmediate(knob.GetComponent<Collider>());
            knob.transform.localScale = alongX ? new Vector3(0.06f / w, 0.04f / doorHeight, 3f) : new Vector3(3f, 0.04f / doorHeight, 0.06f / w);
            knob.transform.localPosition = (alongX ? Vector3.right : Vector3.forward) * 0.4f * (alongX ? 1f : -1f);

            float lintelH = WallHeight - doorHeight;
            var lintel = Box("Lintel", _walls, hinge + along * (width * 0.5f) + Vector3.up * (doorHeight + lintelH * 0.5f),
                alongX ? new Vector3(width, lintelH, wallThick) : new Vector3(wallThick, lintelH, width), _wall);
            lintel.isStatic = true;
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

        static int _lipsTrimmed;

        /// <summary>
        /// Wall ends are stretched by half their own thickness to close corners. Where a thick wall
        /// ends against a thinner one, that leaves the thick wall poking a few centimetres past the
        /// thin wall's face. Seen along the face, that lip blocks the view and casts a long shadow,
        /// so each end is trimmed back to flush with the wall it runs into.
        /// </summary>
        static int TrimWallLips()
        {
            var pieces = new List<Transform>();
            foreach (Transform t in _walls) if (t.localScale.y >= 2f) pieces.Add(t);
            int trimmed = 0;
            foreach (var a in pieces)
            {
                Vector3 sa = a.localScale, pa = a.localPosition;
                if (Mathf.Abs(sa.x - sa.z) < 0.05f) continue;          // posts
                int ax = sa.x > sa.z ? 0 : 2, cr = 2 - ax;
                foreach (int dir in new[] { -1, 1 })
                {
                    float end = pa[ax] + dir * sa[ax] * 0.5f;
                    float trim = 0f;
                    foreach (var b in pieces)
                    {
                        if (b == a) continue;
                        Vector3 sb = b.localScale, pb = b.localPosition;
                        if (sb[cr] <= sb[ax]) continue;                    // b must run across a
                        // b covers most of a's width (an L corner overlaps only part of it)
                        float crossOverlap = Mathf.Min(pa[cr] + sa[cr] * 0.5f, pb[cr] + sb[cr] * 0.5f)
                                           - Mathf.Max(pa[cr] - sa[cr] * 0.5f, pb[cr] - sb[cr] * 0.5f);
                        if (crossOverlap < sa[cr] * 0.5f) continue;
                        float far = pb[ax] + dir * sb[ax] * 0.5f, near = pb[ax] - dir * sb[ax] * 0.5f;
                        float over = (end - far) * dir;                    // how far a pokes past b
                        // a must arrive from outside b (a real wall running into b), not be a short
                        // jamb stub that starts inside b and ends at a door opening
                        float otherEnd = pa[ax] - dir * sa[ax] * 0.5f;
                        bool startsInB = (near - otherEnd) * dir > 0.15f && (end - near) * dir > 0f;
                        if (over > 0.001f && over < 0.11f && startsInB) trim = Mathf.Max(trim, over);
                    }
                    if (trim <= 0f) continue;
                    sa[ax] -= trim; pa[ax] -= dir * trim * 0.5f;
                    a.localScale = sa; a.localPosition = pa;
                    trimmed++;
                }
            }
            return trimmed;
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

        static Material GlassMat(Shader shader)
        {
            var m = Mat("Glass", shader, new Color(0.62f, 0.8f, 0.9f, 0.3f));
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_NoCut", 1f);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.SetShaderPassEnabled("DepthOnly", false);
            m.SetShaderPassEnabled("DepthNormals", false);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material UnlitMat(string name, Color c)
        {
            Directory(MatDir);
            string path = $"{MatDir}/{name}.mat";
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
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

        static Text BuildUI()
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
            ht.text = "WASD move  ·  mouse look  ·  Shift sprint  ·  Right mouse aim  ·  C crouch  ·  E door  ·  F2 touch controls";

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

            // Use (doors) and crouch buttons
            var use = UIImage("UseButton", mobile.transform, knobSprite, new Color(0.5f, 1f, 0.5f, 0.45f), 140);
            var urt = use.GetComponent<RectTransform>();
            urt.anchorMin = urt.anchorMax = new Vector2(1, 0);
            urt.anchoredPosition = new Vector2(-200, 420);
            use.AddComponent<OnScreenButton>().controlPath = "<Gamepad>/buttonWest";
            Label(use.transform, "USE", font);

            var crouch = UIImage("CrouchButton", mobile.transform, knobSprite, new Color(0.8f, 0.6f, 1f, 0.45f), 140);
            var crt = crouch.GetComponent<RectTransform>();
            crt.anchorMin = crt.anchorMax = new Vector2(1, 0);
            crt.anchoredPosition = new Vector2(-420, 160);
            crouch.AddComponent<OnScreenButton>().controlPath = "<Gamepad>/buttonNorth";
            Label(crouch.transform, "CROUCH", font, 24);

            var mc = canvasGo.AddComponent<MobileControls>();
            mc.controlsRoot = mobile;

            // Interaction prompt (bottom centre)
            var promptGo = new GameObject("Prompt", typeof(RectTransform), typeof(Text));
            promptGo.transform.SetParent(canvasGo.transform, false);
            var prt = promptGo.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0);
            prt.anchoredPosition = new Vector2(0, 120);
            prt.sizeDelta = new Vector2(600, 60);
            var pt = promptGo.GetComponent<Text>();
            pt.font = font; pt.fontSize = 32; pt.alignment = TextAnchor.MiddleCenter; pt.color = Color.white;
            pt.raycastTarget = false; pt.enabled = false;
            return pt;
        }

        static void Label(Transform parent, string text, Font font, int size = 30)
        {
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(parent, false);
            var lrt = label.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = lrt.offsetMax = Vector2.zero;
            var lt = label.GetComponent<Text>();
            lt.font = font; lt.fontSize = size; lt.alignment = TextAnchor.MiddleCenter; lt.color = Color.white;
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
