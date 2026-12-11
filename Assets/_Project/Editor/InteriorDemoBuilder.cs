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
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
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
        const float SlabThick = 0.2f;
        const float Level2 = WallHeight + SlabThick;   // floor height of the upper storey
        static float _baseY;                           // floor height of the storey being built
        const float ExtThick = 0.2f;
        const float IntThick = 0.12f;

        // Plan-to-world mapping. Defaults are house 1; BuildHouse2 swaps in its own plan for a while.
        static float _mapX0, _mapZ0, _mapLeft = PlanLeft, _mapBottom = PlanBottom, _mapS = S;
        static float X(float px) => _mapX0 + (px - _mapLeft) * _mapS;
        static float Z(float py) => _mapZ0 + (_mapBottom - py) * _mapS;
        static void UseMap(float x0, float z0, float left, float bottom, float s) { _mapX0 = x0; _mapZ0 = z0; _mapLeft = left; _mapBottom = bottom; _mapS = s; }
        static void UseHouse1Map() => UseMap(0f, 0f, PlanLeft, PlanBottom, S);

        // House 2 (two storeys, from the second floor plan): placed east of house 1, front door facing north.
        const float H2X = 14f, H2Z = 2f, H2Left = 165f, H2Bottom = 405f, H2S = 0.02f;   // 535 x 300 px = 10.7 x 6.0 m
        const float WorldMaxX = 26.2f, WorldMaxZ = 17.4f;                                 // ground and fog cover both houses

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
            _ground = Mat("Ground", shader, new Color(0.38f, 0.43f, 0.31f));   // natural grass, not a bright green highlight
            _furniture = Mat("Furniture", shader, new Color(0.55f, 0.44f, 0.34f));
            _soft = Mat("Soft", shader, new Color(0.45f, 0.5f, 0.6f));
            _tile = Mat("Tile", shader, new Color(0.7f, 0.76f, 0.78f));
            _player = Mat("Player", shader, new Color(0.15f, 0.5f, 0.95f));
            _accent = Mat("PlayerFacing", shader, new Color(1f, 0.8f, 0.2f));
            _door = Mat("Door", shader, new Color(0.42f, 0.3f, 0.2f));
            _enemy = Mat("DummyEnemy", shader, new Color(0.9f, 0.2f, 0.18f));
            // Rim lights so characters stand out against any fog style.
            _player.SetColor("_RimColor", new Color(0.75f, 0.9f, 1f, 1.1f));
            _player.SetFloat("_FogIgnore", 1f); _enemy.SetFloat("_FogIgnore", 1f);
            _enemy.SetColor("_RimColor", new Color(1f, 0.8f, 0.7f, 0.9f));
            _ghost = GhostMat();
            _loot = Mat("Loot", shader, new Color(1f, 0.78f, 0.15f));
            // Smoothness: polished floors and tiles reflect the room probes; walls and grass stay matte.
            _floor.SetFloat("_Smoothness", 0.35f); _tile.SetFloat("_Smoothness", 0.55f); _wall.SetFloat("_Smoothness", 0.05f);
            _ground.SetFloat("_Smoothness", 0f); _porch.SetFloat("_Smoothness", 0.12f); _door.SetFloat("_Smoothness", 0.25f);
            _floor.SetFloat("_Grime", 0.55f); _tile.SetFloat("_Grime", 0.35f); _porch.SetFloat("_Grime", 0.5f);
            _ground.SetFloat("_Grime", 0.45f); _ground.SetFloat("_Outdoor", 1f); _porch.SetFloat("_Outdoor", 1f);
            _furniture.SetFloat("_Smoothness", 0.25f); _soft.SetFloat("_Smoothness", 0.05f); _glass.SetFloat("_Smoothness", 0.9f);
            _player.SetFloat("_NoCut", 1f);
            _accent.SetFloat("_NoCut", 1f);

            SyntyDresser.Begin();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var lightGo = new GameObject("Sun");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            // Bright midday sun with soft shadows, plus a strong sky / bounce ambient so shade still reads as daylight.
            light.color = new Color(1f, 0.96f, 0.9f);
            light.intensity = 2.3f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.85f;
            light.shadowBias = 0.05f; light.shadowNormalBias = 0.4f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.68f, 0.78f);
            RenderSettings.ambientEquatorColor = new Color(0.5f, 0.48f, 0.45f);
            RenderSettings.ambientGroundColor = new Color(0.28f, 0.25f, 0.22f);
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(new Color(0.58f, 0.6f, 0.63f));
            sh.AddDirectionalLight(Vector3.up, new Color(0.38f, 0.45f, 0.58f), 1f);
            sh.AddDirectionalLight(Vector3.down, new Color(0.22f, 0.19f, 0.14f), 1f);
            RenderSettings.ambientProbe = sh;
            RenderSettings.sun = light;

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
            var level2 = BuildUpstairs(house);
            var roof = BuildRoof(house);
            var upperRoof = BuildUpperRoof(house);
            string house2 = BuildHouse2();

            // Player: feet at y=0, spawns in the foyer inside the front door.
            var player = new GameObject("Player");
            player.layer = 2; // Ignore Raycast: never blocks its own line of sight
            player.transform.position = new Vector3(X(550), 0.05f, Z(1285));
            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.3f; cc.center = new Vector3(0, 0.9f, 0);
            cc.stepOffset = 0.3f; cc.skinWidth = 0.02f; cc.slopeLimit = 50f; // stair ramp is 41 degrees
            var visual = Child("Visual", player.transform);
            var body = Box("Body", visual, new Vector3(0, 0.9f, 0), Vector3.one, _player, PrimitiveType.Capsule);
            body.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.layer = 2;
            // Outline of the player shown through anything that hides them (drawn only where hidden).
            var xray = new Material(Shader.Find("Survival/XRaySilhouette")) { name = "PlayerXRay" };
            xray.SetColor("_Color", new Color(0.45f, 0.75f, 1f, 0.75f));
            AssetDatabase.DeleteAsset("Assets/_Project/Materials/PlayerXRay.mat");
            AssetDatabase.CreateAsset(xray, "Assets/_Project/Materials/PlayerXRay.mat");
            body.GetComponent<Renderer>().sharedMaterials = new[] { _player, xray };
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
            cam.backgroundColor = new Color(0.16f * 0.55f, 0.36f * 0.55f, 0.62f * 0.55f);   // matches the blueprint paper (never seen)
            cam.nearClipPlane = 0.3f; cam.farClipPlane = 80f;
            camGo.AddComponent<AudioListener>();
            var follow = camGo.AddComponent<IsoCameraFollow>();
            follow.target = player.transform;
            follow.orthographicSize = 5.5f;   // a little closer than 6.5: more of the screen is lit art
            follow.Snap();
            camGo.AddComponent<OccluderFader>().target = player.transform;
            controller.cameraTransform = camGo.transform;

            // Fog of war
            var fog = new GameObject("FogOfWar").AddComponent<FogOfWar>();
            fog.viewer = player.transform;
            fog.worldOrigin = new Vector2(-1.5f, -1.5f);
            fog.worldSize = new Vector2(WorldMaxX + 1.5f, WorldMaxZ + 1.5f);
            fog.cellSize = 0.1f;
            fog.levelHeight = Level2;
            fog.floorCount = 2;
            fog.visionShader = Shader.Find("Hidden/Survival/FogVision");
            fog.style = Survival.Fog.FogOfWar.FogStyle.TacticalMap;
            cam.backgroundColor = fog.mapMistColour;   // matches the never-seen mist

            // One storey at a time: inside on the ground floor, the upper floor and roofs are hidden.
            var levels = house.gameObject.AddComponent<LevelVisibility>();
            levels.gameObject.AddComponent<BuildingExterior>();
            levels.viewer = player.transform;
            foreach (var lv in Object.FindObjectsByType<LevelVisibility>(FindObjectsSortMode.None)) lv.viewer = player.transform;
            levels.levelHeight = Level2;
            levels.groups = new[]
            {
                new LevelVisibility.Group { root = level2, level = 1 },
                new LevelVisibility.Group { root = roof, level = 1 },
                new LevelVisibility.Group { root = upperRoof, level = 2 },
            };
            levels.footprint = new[]
            {
                PlanRect(100, 145, 675, 1195), PlanRect(675, 398, 1232, 1345),
                PlanRect(455, 1195, 805, 1355), PlanRect(645, 1345, 1232, 1790),
            };
            var markers = fog.gameObject.AddComponent<NoiseMarkers>();
            markers.fog = fog;
            markers.markerMaterial = RippleMat("NoiseMarker", new Color(1f, 0.55f, 0.15f, 0.9f));
            markers.gunshotMaterial = RippleMat("NoiseMarkerGunshot", new Color(1f, 0.25f, 0.2f, 0.95f));

            // Room lights (warm, local shadows near the player) and a gentle colour grade.
            var lightsRoot = Child("RoomLights", house);
            AddRoomLights(lightsRoot, levels.footprint, 0f);
            AddRoomLights(level2, new[] { PlanRect(100, 145, 675, 1195) }, Level2);
            var lighting = new GameObject("Lighting");
            var shadowsMgr = lighting.AddComponent<LocalLightShadows>();
            shadowsMgr.viewer = player.transform;
            shadowsMgr.roots = new[] { house, GameObject.Find("House2") ? GameObject.Find("House2").transform : null };
            var grade = new GameObject("LookGrade").AddComponent<Volume>();
            grade.isGlobal = true;
            grade.sharedProfile = LookGradeProfile();
            var camData = camGo.GetComponent<UniversalAdditionalCameraData>() ?? camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            camData.volumeTrigger = player.transform;   // indoor / outdoor grade follows the player, not the high camera
            IndoorGrade(Rect.MinMaxRect(0f, 0f, 10.98f, 15.87f));
            IndoorGrade(Rect.MinMaxRect(H2X, H2Z, H2X + 10.7f, H2Z + 6f));
            camData.renderShadows = true;
            camData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

            // Night look (switch off the NightMode object for the daytime look).
            var night = new GameObject("NightMode").AddComponent<NightMode>();
            night.sun = light;
            night.player = controller;
            night.fog = fog;
            night.mainCamera = cam;
            night.rainMaterial = RainMat();

            BuildYards();
            BuildTestActors();
            interactor.prompt = BuildUI();

            Directory(Root + "/Scenes");
            // Baked bounce light, probes and reflections (bake with Survival/Bake Demo Lighting).
            BakedLightingSetup.Setup(Rect.MinMaxRect(-1.2f, -1.2f, WorldMaxX - 0.3f, WorldMaxZ - 0.4f),
                new[] { PlanRect(100, 145, 675, 1195), PlanRect(675, 398, 1232, 1345), PlanRect(455, 1195, 805, 1355), PlanRect(645, 1345, 1232, 1790),
                        Rect.MinMaxRect(H2X, H2Z, H2X + 10.7f, H2Z + 6f) },
                new[] { PlanRect(100, 145, 675, 1195), Rect.MinMaxRect(H2X, H2Z, H2X + 10.7f, H2Z + 6f) },
                WallHeight, Level2);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);
            return $"Built {ScenePath}: {_walls.childCount} wall pieces ({_lipsTrimmed} lips trimmed), {_props.childCount} props, {_doorCount} doors, house {X(1238):F2} x {Z(145):F2} m; {house2}";
        }

        // ---------------------------------------------------------------- layout (plan pixels)

        static void BuildFloors()
        {
            float pad = 1.5f;
            var g = Box("Ground", _floors, Vector3.zero, Vector3.one, _ground);
            float gw = WorldMaxX + pad, gd = WorldMaxZ + pad;
            g.transform.position = new Vector3((WorldMaxX - pad) * 0.5f, -0.06f, (WorldMaxZ - pad) * 0.5f);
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
            // Seating faces the fireplace and leaves a 1.3 m walkway along the stair (foyer -> dining).
            Solid("Sofa_East", 360, 860, 440, 1040, 0.8f, _soft);
            Solid("Sofa_South", 190, 1105, 330, 1185, 0.8f, _soft);
            Solid("MediaConsole", 225, 890, 285, 1010, 0.45f, _furniture);  // low table between sofa and fireplace
            // (bookshelf removed: the stair to the upper floor runs along this wall)
            Solid("Armchair", 145, 760, 230, 845, 0.8f, _soft);
            // Primary suite
            Solid("Bed_Primary", 1005, 520, 1215, 680, 0.6f, _soft);
            Solid("Armchair_Primary", 828, 408, 908, 488, 0.8f, _soft);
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
            Solid("Wardrobe_2", 899, 1720, 1019, 1782, 2.0f, _furniture);
            // Rear porch
            Solid("PorchTable", 1000, 330, 1050, 380, 0.5f, _furniture);
        }

        // ---------------------------------------------------------------- yards (Synty Town art)

        /// <summary>Gardens around both houses: fences and hedges on the lot edges, trees, bushes and
        /// flowers, cars, bins, a mailbox and street lamps. World metres; house 1 spans x 0-10.9, z 0-15.9,
        /// house 2 x 14-24.7, z 2-8 with its door to the north.</summary>
        static void BuildYards()
        {
            if (!SyntyDresser.Available) return;
            var yard = new GameObject("Yards").transform;
            float x0 = -1.3f, x1 = WorldMaxX - 0.2f, z0 = -1.3f, z1 = WorldMaxZ - 0.3f;
            // Lot edges: white picket fence on the street (south) side and the east, wood fence at the back, hedge on the west.
            SyntyDresser.Run("SM_Env_Fence_White_Straight_01", yard, new Vector3(x0, 0, z0), new Vector3(x1, 0, z0), 2.5f);
            SyntyDresser.Run("SM_Env_Fence_White_Straight_01", yard, new Vector3(x1, 0, z0), new Vector3(x1, 0, z1), 2.5f);
            SyntyDresser.Run("SM_Env_Fence_Wood_Straight_01", yard, new Vector3(x0, 0, z1), new Vector3(16.4f, 0, z1), 2.5f);
            SyntyDresser.Place("SM_Env_Fence_Wood_Gate_01", yard, new Vector3(17.2f, 0, z1), 0f);
            SyntyDresser.Run("SM_Env_Fence_Wood_Straight_01", yard, new Vector3(18.0f, 0, z1), new Vector3(x1, 0, z1), 2.5f);
            SyntyDresser.Run("SM_Env_Hedge_01", yard, new Vector3(-0.85f, 0, z0 + 0.3f), new Vector3(-0.85f, 0, z1 - 0.3f), 6.2f);

            // Trees
            SyntyDresser.Tree("SM_Env_Tree_01", yard, new Vector3(15.2f, 0, 15.6f), 20f);
            SyntyDresser.Tree("SM_Env_Tree_03", yard, new Vector3(25.0f, 0, 15.8f), 110f);
            SyntyDresser.Tree("SM_Env_Tree_01", yard, new Vector3(12.4f, 0, 16.3f), 200f, 0.85f);
            SyntyDresser.Tree("SM_Env_Tree_02", yard, new Vector3(0.7f, 0, 0.4f), 0f, 1.2f);
            SyntyDresser.Tree("SM_Env_Tree_02", yard, new Vector3(12.4f, 0, 1.0f), 60f, 1.3f);
            SyntyDresser.Tree("SM_Env_Tree_Pine_01", yard, new Vector3(25.3f, 0, 9.6f), 0f, 0.8f);

            // Bushes and flowers along the house fronts
            string[] bushes = { "SM_Env_Bush_01", "SM_Env_Bush_02", "SM_Env_Bush_03", "SM_Env_Bush_04" };
            float[] h2Front = { 14.8f, 19.4f, 21.2f, 23.0f, 24.3f };
            for (int i = 0; i < h2Front.Length; i++)
                SyntyDresser.Place(bushes[i % 4], yard, new Vector3(h2Front[i], 0, 8.75f), i * 70f, 0.6f);
            for (int i = 0; i < 4; i++)
                SyntyDresser.Place("SM_Env_FlowerPatch_0" + (1 + i % 3), yard, new Vector3(1.6f + i * 0.8f, 0, 1.7f), i * 40f);
            SyntyDresser.Place("SM_Env_FlowerPatch_02", yard, new Vector3(15.6f, 0, 8.9f), 0f);
            SyntyDresser.Place("SM_Env_FlowerPatch_03", yard, new Vector3(18.7f, 0, 8.9f), 0f);
            SyntyDresser.Place(bushes[1], yard, new Vector3(6.0f, 0, -0.5f), 30f, 0.55f);
            SyntyDresser.Place(bushes[3], yard, new Vector3(10.2f, 0, -0.5f), 120f, 0.55f);
            SyntyDresser.Place(bushes[2], yard, new Vector3(13.2f, 0, 9.3f), 0f, 0.6f);

            // Cars, bins, mailboxes, lamps and garden pieces
            SyntyDresser.Place("SM_Veh_Pickup_01", yard, new Vector3(23.2f, 0, 12.6f), 10f, 1f, true);
            SyntyDresser.Place("SM_Veh_Convertable_01", yard, new Vector3(20.0f, 0, 0.25f), 90f, 1f, true);
            SyntyDresser.Place("SM_Prop_RubbishBin_01", yard, new Vector3(11.5f, 0, 8.8f), 90f, 1f, true);
            SyntyDresser.Place("SM_Prop_RubbishBin_02", yard, new Vector3(11.5f, 0, 9.6f), 90f, 1f, true);
            SyntyDresser.Place("SM_Prop_LetterBox_01", yard, new Vector3(5.5f, 0, -0.8f), 180f);
            SyntyDresser.Place("SM_Prop_LetterBox_02", yard, new Vector3(18.6f, 0, 16.6f), 0f);
            SyntyDresser.Place("SM_Prop_Streetlamp_01", yard, new Vector3(8.2f, 0, -0.9f), 180f, 1f, true);
            SyntyDresser.Place("SM_Prop_Streetlamp_01", yard, new Vector3(24.5f, 0, -0.9f), 180f, 1f, true);
            SyntyDresser.Place("SM_Prop_Trampoline_01", yard, new Vector3(20.4f, 0, 12.4f), 0f, 0.65f, true);
            SyntyDresser.Place("SM_Prop_BirdBath_01", yard, new Vector3(21.4f, 0, 14.9f), 0f);
            SyntyDresser.Place("SM_Env_Garden_Straight_01", yard, new Vector3(20.2f, 0, 16.4f), 90f);
            SyntyDresser.Place("SM_Env_Garden_Straight_01", yard, new Vector3(22.8f, 0, 16.4f), 90f);
            SyntyDresser.Place("SM_Env_Driveway_01", yard, new Vector3(23.2f, -0.03f, 12.6f), 0f);
            SyntyDresser.Place("SM_Prop_WashingLine_01", yard, new Vector3(12.4f, 0, 12.4f), 90f);
            SyntyDresser.Place("SM_Prop_Outdoor_Table_02", yard, new Vector3(15.0f, 0, 12.8f), 0f, 1f, true);
            SyntyDresser.Place("SM_Prop_Deckchair_03", yard, new Vector3(15.0f, 0, 11.9f), 0f);
            SyntyDresser.Place("SM_Prop_Deckchair_03", yard, new Vector3(15.0f, 0, 13.7f), 180f);
            // Stepping-stone paths from the front doors
            foreach (float z in new[] { 9.6f, 11.2f, 12.8f, 14.4f, 16.0f })
                SyntyDresser.Place("SM_Env_PathBlock_01", yard, new Vector3(17.3f, -0.1f, z), 0f, 0.6f);
            foreach (float z in new[] { 1.2f, -0.2f })
                SyntyDresser.Place("SM_Env_PathBlock_01", yard, new Vector3(4.25f, -0.1f, z), 0f, 0.6f);
            SyntyDresser.Place("SM_Prop_Flamingo_01", yard, new Vector3(16.0f, 0, 10.2f), 140f);
            SyntyDresser.Place("SM_Env_Gardenbox_Double_01", yard, new Vector3(12.4f, 0, 5.5f), 90f, 1f, true);
            SyntyDresser.Place("SM_Prop_HoseReel_01", yard, new Vector3(11.3f, 0, 6.8f), 90f);
            SyntyDresser.Place("SM_Prop_Wheelbarrow_01", yard, new Vector3(13.3f, 0, 14.2f), 30f);
            SyntyDresser.Place("SM_Prop_Doghouse_01", yard, new Vector3(25.2f, 0, 3.5f), -90f, 1f, true);
            SyntyDresser.Place("SM_Prop_PetBowl_01", yard, new Vector3(24.6f, 0, 2.6f), 0f);
            // Porch pots
            SyntyDresser.Place("SM_Prop_PotPlant_05", yard, new Vector3(0.75f, 0, 3.5f), 0f);
            SyntyDresser.Place("SM_Prop_PotPlant_04", yard, new Vector3(3.0f, 0, 3.5f), 0f);
            SyntyDresser.Place("SM_Prop_PotPlant_05", yard, new Vector3(10.5f, 0, 12.8f), 0f);
            SyntyDresser.Place("SM_Prop_FloorMat_01", yard, new Vector3(4.2f, 0.01f, 3.0f), 0f);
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
            hide.ghostMaterial = _ghost;
        }

        static Material _ghost;

        /// <summary>Flat colour drawn over everything, so sound ripples behind walls stay visible.</summary>
        static Material RippleMat(string name, Color c)
        {
            string path = $"{MatDir}/{name}.mat";
            AssetDatabase.DeleteAsset(path);
            var m = new Material(Shader.Find("Survival/XRaySilhouette")) { name = name };
            m.SetColor("_Color", c);
            m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            m.SetFloat("_Fill", 1f);
            m.renderQueue = 3100;
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>Faint red see-through ghost left where an enemy was last seen.</summary>
        static Material GhostMat()
        {
            const string path = "Assets/_Project/Materials/EnemyGhost.mat";
            AssetDatabase.DeleteAsset(path);
            var m = new Material(Shader.Find("Survival/XRaySilhouette")) { name = "EnemyGhost" };
            m.SetColor("_Color", new Color(1f, 0.35f, 0.3f, 0.6f));
            m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            m.SetFloat("_Fill", 0.3f);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static void Loot(Transform root, float px, float py)
        {
            var go = Box("LootCrate", root, new Vector3(X(px), _baseY + 0.2f, Z(py)), new Vector3(0.45f, 0.4f, 0.35f), _loot);
            go.layer = 2;
            var hide = go.AddComponent<FogHideable>();
            hide.mode = FogHideable.Mode.Static;
            hide.checkHeight = 0.1f;
            hide.topHeight = 0.4f;
        }

        // ---------------------------------------------------------------- upper floor and roof

        // Stairwell (plan px): along the great room's east wall, climbing south from the dining side.
        const float StairX0 = 575, StairX1 = 670, StairBottom = 830, StairTop = 1141;

        /// <summary>
        /// Upper storey over the kitchen / dining / great room wing: floor slab with a stairwell,
        /// the stair, a railing, two bedrooms and a loft. Returns its root (shown one storey at a time).
        /// </summary>
        static Transform BuildUpstairs(Transform house)
        {
            var root = Child("Level2", house);
            Transform keepFloors = _floors, keepWalls = _walls, keepProps = _props, keepDoors = _doors;
            _floors = Child("Floors", root); _walls = Child("Walls", root);
            _props = Child("Props", root); _doors = Child("Doors", root);

            // Slab (ceiling of the ground floor, floor of this one) around the stairwell.
            Slab("Slab_North", 100, 145, 675, StairBottom);
            Slab("Slab_South", 100, StairTop, 675, 1195);
            Slab("Slab_West", 100, StairBottom, StairX0, StairTop);

            // Stair: visible steps (no colliders) over one smooth ramp collider.
            const int steps = 13;
            float run = Z(StairBottom) - Z(StairTop), rise = Level2;
            float xa = X(StairX0), xb = X(StairX1), w = xb - xa;
            var stair = Child("Stair", keepFloors); // part of the ground floor, so it stays visible below
            for (int i = 0; i < steps; i++)
            {
                float top = rise * (i + 1) / steps;
                float z0 = Z(StairBottom) - run * i / steps, z1 = Z(StairBottom) - run * (i + 1) / steps;
                var st = Box($"Step_{i + 1:00}", stair, new Vector3((xa + xb) * 0.5f, top * 0.5f, (z0 + z1) * 0.5f),
                    new Vector3(w, top, z0 - z1), i % 2 == 0 ? _furniture : _floor);
                Object.DestroyImmediate(st.GetComponent<Collider>());
                st.isStatic = true;
            }
            float len = Mathf.Sqrt(run * run + rise * rise), ang = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            var ramp = new GameObject("StairRamp");
            ramp.transform.SetParent(stair, false);
            ramp.transform.position = new Vector3((xa + xb) * 0.5f, rise * 0.5f - 0.05f, (Z(StairBottom) + Z(StairTop)) * 0.5f);
            ramp.transform.rotation = Quaternion.Euler(ang, 0f, 0f); // high end to the south
            ramp.AddComponent<BoxCollider>().size = new Vector3(w, 0.1f, len);
            ramp.isStatic = true;

            _baseY = Level2;
            // Railing around the stairwell (below eye height: you can see over it, not walk off).
            const float railH = 1.0f, railT = 0.06f;
            Box("Railing_W", _walls, new Vector3(X(StairX0) - railT * 0.5f, Level2 + railH * 0.5f, (Z(StairBottom) + Z(StairTop)) * 0.5f),
                new Vector3(railT, railH, run), _furniture).isStatic = true;
            Box("Railing_N", _walls, new Vector3((xa + xb) * 0.5f, Level2 + railH * 0.5f, Z(StairBottom) + railT * 0.5f),
                new Vector3(w + railT, railH, railT), _furniture).isStatic = true;

            _windows.Clear();
            _windows.Add((true, 145, 230, 400));     // bedroom 3, north
            _windows.Add((false, 100, 300, 460));    // bedroom 3, west
            _windows.Add((false, 100, 820, 980));    // bedroom 4, west
            _windows.Add((true, 1195, 200, 340));    // bedroom 4, south
            _windows.Add((false, 675, 240, 400));    // bedroom 3, east over the rear porch
            _windows.Add((false, 675, 600, 760));    // loft, east over the roof
            HWall(145, 100, 675, ExtThick);
            VWall(100, 145, 1195, ExtThick);
            HWall(1195, 100, 675, ExtThick);
            VWall(675, 145, 1195, ExtThick);
            HWall(600, 100, 675, IntThick, (450, 535));       // bedroom 3 door
            VWall(400, 600, 1195, IntThick, (1050, 1135));    // bedroom 4 door
            _lipsTrimmed += TrimWallLips();

            // Furniture sits flush against walls; the loft keeps a clear path from the stair to both bedrooms.
            Solid("Bed_3", 110, 155, 310, 315, 0.6f, _soft);
            Solid("Desk_3", 560, 160, 660, 230, 0.75f, _furniture);
            Solid("Wardrobe_3", 115, 470, 160, 590, 2.0f, _furniture);
            Solid("Bed_4", 110, 700, 270, 900, 0.6f, _soft);
            Solid("Dresser_4", 110, 1110, 295, 1185, 0.9f, _furniture);
            Solid("LoftSofa", 590, 610, 665, 750, 0.8f, _soft);          // under the loft window

            _baseY = 0f;
            _floors = keepFloors; _walls = keepWalls; _props = keepProps; _doors = keepDoors;
            return root;
        }

        static void Slab(string name, float x0, float y0, float x1, float y1)
        {
            var go = Box(name, _floors,
                new Vector3((X(x0) + X(x1)) * 0.5f, WallHeight + SlabThick * 0.5f, (Z(y0) + Z(y1)) * 0.5f),
                new Vector3(Mathf.Abs(X(x1) - X(x0)), SlabThick, Mathf.Abs(Z(y0) - Z(y1))), _floor);
            go.isStatic = true;
        }

        /// <summary>
        /// Roof over the single-storey east wing (bedrooms, baths, hall): a gable roof along the long
        /// side plus flat roofs on the foyer and bedroom 2's west strip.
        /// </summary>
        static Transform BuildRoof(Transform house)
        {
            var root = Child("Roof", house);
            var roofMat = Mat("Roof", Shader.Find("Survival/FogLit"), new Color(0.46f, 0.3f, 0.25f));
            const float over = 0.3f, ridge = 1.4f;
            // Gable: west eave stops at the upper floor's wall, the other sides overhang.
            float x0 = X(675), x1 = X(1232) + over, z0 = Z(1790) - over, z1 = Z(398) + over;
            Gable(root, "Roof_Gable", roofMat, x0, x1, z0, z1, Level2, ridge);

            // Flat roofs (slab on top of the walls).
            FlatRoof(root, roofMat, X(455) - over, X(675), Z(1360) - 0f, Z(1195), Level2);    // foyer and hall
            FlatRoof(root, roofMat, X(645) - over, X(675), Z(1790) - over, Z(1360), Level2);  // bedroom 2 west strip
            return root;
        }

        /// <summary>Roof over the upper storey (shown from outside only).</summary>
        static Transform BuildUpperRoof(Transform house)
        {
            var root = Child("Roof_Upper", house);
            var roofMat = Mat("Roof", Shader.Find("Survival/FogLit"), new Color(0.46f, 0.3f, 0.25f));
            const float over = 0.3f;
            Gable(root, "Roof_Upper_Gable", roofMat, X(100) - over, X(675) + over, Z(1195) - over, Z(145) + over, Level2 + WallHeight, 1.6f);
            return root;
        }

        static void Gable(Transform root, string name, Material m, float x0, float x1, float z0, float z1, float baseY, float ridge, bool alongX = false)
        {
            var gable = new GameObject(name);
            gable.transform.SetParent(root, false);
            var mesh = PrismMesh(x0, x1, z0, z1, baseY, ridge, alongX);
            mesh.name = name;
            Directory(Root + "/Meshes");
            string mp = $"{Root}/Meshes/{name}.asset";
            AssetDatabase.DeleteAsset(mp);
            AssetDatabase.CreateAsset(mesh, mp);
            gable.AddComponent<MeshFilter>().sharedMesh = mesh;
            gable.AddComponent<MeshRenderer>().sharedMaterial = m;
            gable.AddComponent<MeshCollider>().sharedMesh = mesh;
            gable.isStatic = true;
        }

        static void FlatRoof(Transform root, Material m, float x0, float x1, float z0, float z1, float top)
        {
            var go = Box("Roof_Flat", root, new Vector3((x0 + x1) * 0.5f, top - SlabThick * 0.5f, (z0 + z1) * 0.5f),
                new Vector3(x1 - x0, SlabThick, z1 - z0), m);
            go.isStatic = true;
        }

        /// <summary>Triangular prism (gable roof) with flat-shaded faces, ridge running along Z.</summary>
        static Mesh PrismMesh(float x0, float x1, float z0, float z1, float baseY, float height, bool alongX = false)
        {
            if (alongX)
            {
                // Build with the ridge along Z in swapped axes, then swap X and Z back (mirroring flips winding).
                var sw = PrismMesh(z0, z1, x0, x1, baseY, height);
                var vs = sw.vertices; for (int i = 0; i < vs.Length; i++) vs[i] = new Vector3(vs[i].z, vs[i].y, vs[i].x);
                var tr = sw.triangles; for (int i = 0; i < tr.Length; i += 3) (tr[i + 1], tr[i + 2]) = (tr[i + 2], tr[i + 1]);
                sw.vertices = vs; sw.triangles = tr; sw.RecalculateNormals(); sw.RecalculateBounds();
                return sw;
            }
            float xm = (x0 + x1) * 0.5f, yt = baseY + height;
            Vector3 a0 = new(x0, baseY, z0), b0 = new(x1, baseY, z0), r0 = new(xm, yt, z0);
            Vector3 a1 = new(x0, baseY, z1), b1 = new(x1, baseY, z1), r1 = new(xm, yt, z1);
            var v = new List<Vector3>(); var t = new List<int>();
            void Quad(Vector3 p, Vector3 q, Vector3 r, Vector3 s) { int i = v.Count; v.Add(p); v.Add(q); v.Add(r); v.Add(s); t.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 }); }
            void Tri(Vector3 p, Vector3 q, Vector3 r) { int i = v.Count; v.Add(p); v.Add(q); v.Add(r); t.AddRange(new[] { i, i + 2, i + 1 }); }
            Quad(a0, r0, r1, a1);   // west slope
            Quad(b1, r1, r0, b0);   // east slope
            Tri(a0, b0, r0);        // south gable end
            Tri(b1, a1, r1);        // north gable end
            Quad(a0, a1, b1, b0);   // underside
            var m = new Mesh { name = "Roof_Gable" };
            m.SetVertices(v); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Warm ceiling lights on a ~3.4 m grid over the given floor areas (skipping spots inside walls
        /// and lights closer than 1.6 m to another). Shadows are switched on near the player by LocalLightShadows.
        /// </summary>
        static void AddRoomLights(Transform parent, Rect[] areas, float baseY)
        {
            Physics.SyncTransforms();
            var placed = new List<Vector3>();
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.name.StartsWith("RoomLight")) placed.Add(l.transform.position);
            const float cell = 3.4f;
            int mask = ~((1 << 2) | (1 << 6));
            foreach (var a in areas)
            {
                int nx = Mathf.Max(1, Mathf.CeilToInt(a.width / cell)), nz = Mathf.Max(1, Mathf.CeilToInt(a.height / cell));
                for (int ix = 0; ix < nx; ix++)
                for (int iz = 0; iz < nz; iz++)
                {
                    var c = new Vector3(a.xMin + (ix + 0.5f) * a.width / nx, baseY + 2.1f, a.yMin + (iz + 0.5f) * a.height / nz);
                    Vector3? spot = null;
                    foreach (var off in new[] { Vector3.zero, new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 0, 0), new Vector3(0, 0, 0.5f), new Vector3(0, 0, -0.5f) })
                        if (!Physics.CheckSphere(c + off, 0.3f, mask, QueryTriggerInteraction.Ignore)) { spot = c + off; break; }
                    if (spot == null) continue;
                    bool near = false;
                    foreach (var q in placed) if ((q - spot.Value).sqrMagnitude < 1.6f * 1.6f) { near = true; break; }
                    if (near) continue;
                    placed.Add(spot.Value);
                    var go = new GameObject("RoomLight");
                    go.transform.SetParent(parent, false);
                    go.transform.position = spot.Value;
                    var l = go.AddComponent<Light>();
                    l.type = LightType.Point;
                    l.color = new Color(1f, 0.94f, 0.84f);   // daytime: neutral fill, not evening lamps
                    l.range = 4.2f;
                    l.intensity = 1.5f;
                    l.shadows = LightShadows.None;
                    l.shadowStrength = 0.9f;
                    l.shadowNearPlane = 0.1f;
                }
            }
        }

        static Material RainMat()
        {
            string path = Root + "/Materials/Rain.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetColor("_BaseColor", new Color(0.75f, 0.8f, 0.88f, 0.16f));
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = 3000;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Indoor grade inside a house footprint (blends in over 1 m at the walls): a little warmer
        /// and softer than outside, with more bloom on bright windows, like the sample's indoor volumes.</summary>
        static void IndoorGrade(Rect r)
        {
            var go = new GameObject("IndoorGrade");
            go.layer = 2;
            go.transform.position = new Vector3(r.center.x, 3f, r.center.y);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(r.width, 8f, r.height);
            var v = go.AddComponent<Volume>();
            v.isGlobal = false; v.blendDistance = 1f; v.priority = 10;
            string path = Root + "/Settings/IndoorGrade.asset";
            var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (!p)
            {
                p = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(p, path);
                var wb = p.Add<WhiteBalance>(true); wb.temperature.Override(8f);
                var ca = p.Add<ColorAdjustments>(true); ca.postExposure.Override(0.6f); ca.contrast.Override(10f); ca.saturation.Override(10f);
                var bl = p.Add<Bloom>(true); bl.threshold.Override(0.85f); bl.intensity.Override(0.6f); bl.scatter.Override(0.65f);
                foreach (var c in p.components) AssetDatabase.AddObjectToAsset(c, p);
                EditorUtility.SetDirty(p);
            }
            v.sharedProfile = p;
        }

        /// <summary>Gentle daytime grade: ACES tone mapping, brighter exposure, a little contrast and colour, soft bloom (no vignette).</summary>
        static VolumeProfile LookGradeProfile()
        {
            const string path = "Assets/_Project/Settings/LookGrade.asset";
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Settings")) AssetDatabase.CreateFolder("Assets/_Project", "Settings");
            var old = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (old) AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            var tm = profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0.5f); ca.contrast.Override(12f); ca.saturation.Override(8f);   // baked bounce light adds brightness; a bit more contrast for depth
            var wb = profile.Add<WhiteBalance>(true); wb.temperature.Override(3f);
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.0f); bloom.intensity.Override(0.35f); bloom.scatter.Override(0.6f);
            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        static Rect PlanRect(float x0, float y0, float x1, float y1)
            => Rect.MinMaxRect(X(x0), Z(y1), X(x1), Z(y0));

        // ---------------------------------------------------------------- house 2

        /// <summary>
        /// Second house, two storeys, built from its floor plan (plan pixels, 2 cm each; both storeys use
        /// the ground-floor plan's coordinates). Ground: bathroom, kitchen, open living and dining, stair,
        /// office and bedroom. Upstairs: bathroom, three bedrooms, a lounge and a small sitting area.
        /// </summary>
        static string BuildHouse2()
        {
            UseMap(H2X, H2Z, H2Left, H2Bottom, H2S);
            Transform keepFloors = _floors, keepWalls = _walls, keepProps = _props, keepDoors = _doors;
            int doorsBefore = _doorCount;
            var house = new GameObject("House2").transform;

            // ---- ground floor
            _floors = Child("Floors", house); _walls = Child("Walls", house); _props = Child("Props", house); _doors = Child("Doors", house);
            FloorRect("Floor", 165, 105, 700, 405, _floor);
            FloorRect("Floor_Bath", 165, 105, 255, 280, _tile);
            FloorRect("FrontStep", 290, 70, 370, 105, _porch, -0.04f);
            _baseY = 0f;
            _windows.Clear();
            _windows.Add((true, 105, 438, 505));
            _windows.Add((true, 405, 197, 262)); _windows.Add((true, 405, 305, 370)); _windows.Add((true, 405, 415, 480));
            _windows.Add((false, 700, 128, 195)); _windows.Add((false, 700, 287, 355));
            HWall(105, 165, 700, ExtThick, (305, 352));                   // front door (north)
            HWall(405, 165, 700, ExtThick);
            VWall(165, 105, 405, ExtThick);
            VWall(700, 105, 405, ExtThick);
            VWall(255, 105, 280, IntThick, (112, 152));                   // bathroom door
            HWall(280, 165, 255, IntThick);
            VWall(565, 105, 405, IntThick, (112, 152), (222, 262));       // office, bedroom doors
            HWall(215, 565, 700, IntThick);
            _lipsTrimmed += TrimWallLips();
            // Bathroom
            Solid("Toilet", 175, 138, 205, 165, 0.45f, _tile);
            Solid("Sink", 225, 180, 250, 210, 0.9f, _furniture);
            Solid("Shower", 170, 222, 230, 275, 0.15f, _tile);
            // Kitchen (counters along the west wall)
            Solid("Counter_West", 170, 310, 195, 400, 0.9f, _furniture);
            Solid("Counter_Sink", 200, 285, 250, 305, 0.9f, _furniture);
            // Living / dining
            Solid("TVConsole", 370, 115, 465, 135, 0.6f, _furniture);
            Solid("Sofa", 365, 210, 475, 248, 0.8f, _soft);
            Solid("Chaise", 435, 188, 475, 210, 0.8f, _soft);
            Solid("Armchair", 262, 205, 298, 255, 0.8f, _soft);
            Solid("Sideboard", 535, 165, 560, 215, 0.9f, _furniture);
            Solid("DiningTable", 290, 318, 385, 362, 0.75f, _furniture);
            // Office and bedroom
            Solid("Desk_Office", 655, 120, 690, 185, 0.75f, _furniture);
            Solid("Bed", 600, 320, 662, 395, 0.6f, _soft);
            Solid("Armchair_Bed", 652, 232, 690, 280, 0.8f, _soft);

            // Stair: bottom by the south wall, climbing north into the upstairs hall.
            const float sx0 = 510, sx1 = 560, sBottom = 385, sTop = 225;
            Stair(_floors, sx0, sx1, sBottom, sTop);

            // ---- upper floor
            var up = Child("Level2", house);
            _floors = Child("Floors", up); _walls = Child("Walls", up); _props = Child("Props", up); _doors = Child("Doors", up);
            Slab("Slab_West", 165, 105, sx0, 405);
            Slab("Slab_North", sx0, 105, 700, sTop);
            Slab("Slab_East", sx1, sTop, 700, 405);
            _baseY = Level2;
            _windows.Clear();
            _windows.Add((true, 105, 300, 370)); _windows.Add((true, 105, 433, 500));
            _windows.Add((true, 405, 195, 262)); _windows.Add((true, 405, 410, 478));
            _windows.Add((false, 700, 130, 195)); _windows.Add((false, 700, 293, 360));
            HWall(105, 165, 700, ExtThick);
            HWall(405, 165, 700, ExtThick);
            VWall(165, 105, 405, ExtThick);
            VWall(700, 105, 405, ExtThick);
            VWall(255, 105, 260, IntThick, (112, 152));                   // bathroom door
            VWall(428, 105, 260, IntThick, (205, 250));                   // bedroom 1 -> hall
            HWall(260, 165, 505, IntThick, (295, 335), (455, 498));       // lounge door, study door
            VWall(335, 260, 405, IntThick);                               // lounge | study
            VWall(505, 260, 405, IntThick);                               // study | stairwell
            VWall(565, 105, 405, IntThick, (112, 152));                   // big bedroom door
            _lipsTrimmed += TrimWallLips();
            Solid("Toilet_Up", 175, 125, 205, 150, 0.45f, _tile);
            Solid("Sink_Up", 225, 162, 250, 192, 0.9f, _furniture);
            Solid("Shower_Up", 170, 200, 230, 255, 0.15f, _tile);
            Solid("Bed_1", 330, 112, 395, 192, 0.6f, _soft);
            Solid("Armchair_1", 398, 112, 424, 160, 0.8f, _soft);   // beside the bed, clear of the walk to the bathroom
            Solid("Armchair_Hall", 433, 115, 470, 165, 0.8f, _soft);
            Solid("Sofa_Lounge", 172, 282, 210, 380, 0.8f, _soft);
            Solid("CoffeeTable", 236, 303, 266, 360, 0.45f, _furniture);
            Solid("Shelf", 308, 322, 330, 398, 1.2f, _furniture);       // clear of the lounge door
            Solid("DayBed", 345, 355, 425, 398, 0.5f, _soft);
            Solid("Desk_Study", 462, 300, 498, 355, 0.75f, _furniture);
            Solid("Desk_Big", 655, 125, 692, 192, 0.75f, _furniture);
            Solid("Armchair_Big", 572, 225, 610, 275, 0.8f, _soft);
            Solid("Bed_Big", 600, 318, 662, 398, 0.6f, _soft);
            _baseY = 0f;

            // ---- roof (shown from outside only)
            var roof = Child("Roof", house);
            var roofMat = Mat("Roof", Shader.Find("Survival/FogLit"), new Color(0.46f, 0.3f, 0.25f));
            Gable(roof, "Roof_House2", roofMat, X(165) - 0.3f, X(700) + 0.3f, Z(405) - 0.3f, Z(105) + 0.3f, Level2 + WallHeight, 1.5f, alongX: true);

            // ---- something to find: a patrolling dummy downstairs, loot upstairs
            var actors = Child("TestActors", house);
            Dummy(actors, "Dummy_House2", (300, 280), (480, 280), (480, 160));
            _baseY = Level2; Loot(actors, 470, 380); _baseY = 0f;

            var levels = house.gameObject.AddComponent<LevelVisibility>();
            levels.gameObject.AddComponent<BuildingExterior>();
            levels.levelHeight = Level2;
            levels.groups = new[]
            {
                new LevelVisibility.Group { root = up, level = 1 },
                new LevelVisibility.Group { root = roof, level = 2 },
            };
            levels.footprint = new[] { PlanRect(165, 105, 700, 405) };
            AddRoomLights(Child("RoomLights", house), levels.footprint, 0f);
            AddRoomLights(up, levels.footprint, Level2);

            string info = $"house 2 {X(700) - X(165):F1} x {Z(105) - Z(405):F1} m, {_doorCount - doorsBefore} doors";
            _floors = keepFloors; _walls = keepWalls; _props = keepProps; _doors = keepDoors;
            UseHouse1Map();
            return info;
        }

        /// <summary>Stair from plan row pyBottom (floor) to pyTop (upper floor): visible steps over a ramp collider.</summary>
        static void Stair(Transform parent, float px0, float px1, float pyBottom, float pyTop)
        {
            const int steps = 13;
            float zb = Z(pyBottom), zt = Z(pyTop), run = Mathf.Abs(zt - zb), rise = Level2, dir = Mathf.Sign(zt - zb);
            float xa = X(px0), xb = X(px1), w = xb - xa;
            var stair = Child("Stair", parent);
            for (int i = 0; i < steps; i++)
            {
                float top = rise * (i + 1) / steps;
                float z0 = zb + dir * run * i / steps, z1 = zb + dir * run * (i + 1) / steps;
                var st = Box($"Step_{i + 1:00}", stair, new Vector3((xa + xb) * 0.5f, top * 0.5f, (z0 + z1) * 0.5f),
                    new Vector3(w, top, Mathf.Abs(z1 - z0)), i % 2 == 0 ? _furniture : _floor);
                Object.DestroyImmediate(st.GetComponent<Collider>());
                st.isStatic = true;
            }
            float len = Mathf.Sqrt(run * run + rise * rise), ang = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            var ramp = new GameObject("StairRamp");
            ramp.transform.SetParent(stair, false);
            ramp.transform.position = new Vector3((xa + xb) * 0.5f, rise * 0.5f - 0.05f, (zb + zt) * 0.5f);
            ramp.transform.rotation = Quaternion.Euler(-ang * dir, 0f, 0f);
            ramp.AddComponent<BoxCollider>().size = new Vector3(w, 0.1f, len);
            ramp.isStatic = true;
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
                new Vector3((X(x0) + X(x1)) * 0.5f, _baseY + h * 0.5f, (Z(y0) + Z(y1)) * 0.5f),
                new Vector3(Mathf.Abs(X(x1) - X(x0)), h, Mathf.Abs(Z(y0) - Z(y1))), m);
            go.isStatic = true;
            SyntyDresser.Dress(go, _baseY);
        }

        /// <summary>Horizontal wall (along X) at plan row py, from px x0 to x1, with door openings.</summary>
        static void HWall(float py, float x0, float x1, float thick, params (float a, float b)[] openings)
        {
            foreach (var (a, b) in openings)
                MakeDoor(new Vector3(X(a), _baseY, Z(py)), Vector3.right, X(b) - X(a), thick);
            var wins = WindowsOn(true, py, x0, x1);
            foreach (var (a, b) in wins)
                MakeWindow(new Vector3(X(a), _baseY, Z(py)), Vector3.right, X(b) - X(a), thick);
            foreach (var (a, b) in Segments(x0, x1, Concat(openings, wins)))
            {
                float ea = a == x0 ? thick * 0.5f : 0f, eb = b == x1 ? thick * 0.5f : 0f;
                float wx0 = X(a) - ea, wx1 = X(b) + eb;
                var go = Box("Wall_H", _walls, new Vector3((wx0 + wx1) * 0.5f, _baseY + WallHeight * 0.5f, Z(py)),
                    new Vector3(wx1 - wx0, WallHeight, thick), _wall);
                go.isStatic = true;
            }
        }

        /// <summary>Vertical wall (along Z) at plan column px, from py y0 to y1, with door openings.</summary>
        static void VWall(float px, float y0, float y1, float thick, params (float a, float b)[] openings)
        {
            foreach (var (a, b) in openings)
                MakeDoor(new Vector3(X(px), _baseY, Z(a)), Vector3.back, Z(a) - Z(b), thick);
            var wins = WindowsOn(false, px, y0, y1);
            foreach (var (a, b) in wins)
                MakeWindow(new Vector3(X(px), _baseY, Z(a)), Vector3.back, Z(a) - Z(b), thick);
            foreach (var (a, b) in Segments(y0, y1, Concat(openings, wins)))
            {
                float ea = a == y0 ? thick * 0.5f : 0f, eb = b == y1 ? thick * 0.5f : 0f;
                float za = Z(a) + ea, zb = Z(b) - eb; // plan y grows downward, world z grows upward
                var go = Box("Wall_V", _walls, new Vector3(X(px), _baseY + WallHeight * 0.5f, (za + zb) * 0.5f),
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
            // (only pieces of the storey being built are in _walls)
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
