using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Survival.World;

namespace Survival.EditorTools
{
    /// <summary>
    /// Dresses the greybox demo with Synty POLYGON Town / Office art. Greybox boxes keep their colliders
    /// (movement and fog sight still use them); their own renderer is hidden and a Synty prop is fitted
    /// into the box footprint, its back turned to the nearest wall. Synty materials are swapped for
    /// FogLit copies that sample the Synty colour atlas, so the props take part in the fog of war.
    /// </summary>
    public static class SyntyDresser
    {
        const string TownProps = "Assets/Synty/PolygonTown/Prefabs/";
        const string OfficeProps = "Assets/Synty/PolygonOffice/Prefabs/";
        const string MatDir = "Assets/_Project/Materials/Synty";

        static readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>();
        static readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
        static Shader _fogLit;
        static int _seed;

        public static bool Available => AssetDatabase.IsValidFolder("Assets/Synty/PolygonTown");

        public static void Begin()
        {
            _prefabs.Clear(); _mats.Clear(); _seed = 0;
            _fogLit = Shader.Find("Survival/FogLit");
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/_Project/Materials", "Synty");
        }

        // ------------------------------------------------------------------ what each greybox becomes

        class Spec
        {
            public string[] tiles;     // one prefab, or modules laid side by side along the box's long side
            public string extra;       // decoration added around it
            public Spec(string extra, params string[] tiles) { this.extra = extra; this.tiles = tiles; }
        }

        static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>
        {
            { "Counter_Back", new Spec("counterTop", "SM_Prop_Kitchen_Counter_01", "SM_Prop_Kitchen_Counter_02", "SM_Prop_Kitchen_CounterSink_01", "SM_Prop_Kitchen_Counter_01", "SM_Prop_Kitchen_Counter_02") },
            { "Counter_West", new Spec(null, "SM_Prop_Kitchen_Counter_01", "SM_Prop_Kitchen_Counter_02") },
            { "Counter_Sink", new Spec(null, "SM_Prop_Kitchen_CounterSink_01") },
            { "Island", new Spec("islandTop", "SM_Prop_Kitchen_Counter_01") },
            { "Fridge", new Spec(null, "SM_Prop_Kitchen_Fridge_01") },
            { "DiningTable", new Spec("dining", "SM_Prop_DiningTable_01") },
            { "Buffet", new Spec("plantTop", "SM_Prop_Dresser_01") },
            { "Sideboard", new Spec("plantTop", "SM_Prop_Dresser_02") },
            { "Fireplace", new Spec("art", "SM_Prop_Fireplace_01") },
            { "Sofa_East", new Spec("sofa", "SM_Prop_Couch_04") },
            { "Sofa_South", new Spec("sofa", "SM_Prop_Couch_02") },
            { "Sofa", new Spec("sofa", "SM_Prop_Couch_04") },
            { "Sofa_Lounge", new Spec("sofa", "SM_Prop_Couch_02") },
            { "LoftSofa", new Spec("sofa", "SM_Prop_Couch_02") },
            { "Chaise", new Spec(null, "SM_Prop_Couch_03") },
            { "DayBed", new Spec("cushion", "SM_Prop_Bed_Single_02") },
            { "Armchair", new Spec("lamp", "SM_Prop_Couch_06") },
            { "Armchair_Primary", new Spec("lamp", "SM_Prop_Couch_07") },
            { "Armchair_Bed", new Spec(null, "SM_Prop_Couch_07") },
            { "Armchair_1", new Spec(null, "SM_Prop_Couch_06") },
            { "Armchair_Hall", new Spec("plant", "SM_Prop_Couch_07") },
            { "Armchair_Big", new Spec("lamp", "SM_Prop_Couch_06") },
            { "MediaConsole", new Spec("coffeeTop", "SM_Prop_CoffeeTable_01") },
            { "CoffeeTable", new Spec("coffeeTop", "SM_Prop_CoffeeTable_02") },
            { "TVConsole", new Spec("tv", "SM_Prop_TVCabinet_01") },
            { "PorchTable", new Spec("porch", "SM_Prop_CoffeeTable_02") },
            { "Bed_Primary", new Spec("bed", "SM_Prop_Bed_Double_01") },
            { "Bed_Big", new Spec("bed", "SM_Prop_Bed_Double_02") },
            { "Bed", new Spec("bed", "SM_Prop_Bed_Double_03") },
            { "Bed_1", new Spec("bed", "SM_Prop_Bed_Single_01") },
            { "Bed_2", new Spec("bed", "SM_Prop_Bed_Double_02") },
            { "Bed_3", new Spec("bed", "SM_Prop_Bed_Single_03") },
            { "Bed_4", new Spec("bed", "SM_Prop_Bed_Single_01") },
            { "WIC_Shelf", new Spec(null, "SM_Prop_Shelf_01", "SM_Prop_Shelf_01") },
            { "Wardrobe_2", new Spec(null, "SM_Prop_Wardrobe_01") },
            { "Wardrobe_3", new Spec(null, "SM_Prop_Wardrobe_02") },
            { "Dresser_4", new Spec("plantTop", "SM_Prop_Dresser_01", "SM_Prop_Dresser_01") },
            { "Shelf", new Spec(null, "SM_Prop_Bookshelf_01") },
            { "Desk_3", new Spec("desk", "SM_Prop_Desk_02") },
            { "Desk_Office", new Spec("desk", "SM_Prop_Desk_01") },
            { "Desk_Study", new Spec("desk", "SM_Prop_Desk_02") },
            { "Desk_Big", new Spec("desk", "SM_Prop_Desk_01") },
            { "Shower_Primary", new Spec(null, "SM_Prop_Shower_01") },
            { "Shower_Bath2", new Spec(null, "SM_Prop_Shower_01") },
            { "Shower", new Spec(null, "SM_Prop_Shower_02") },
            { "Shower_Up", new Spec(null, "SM_Prop_Shower_02") },
            { "Vanity_Primary", new Spec("mirror", "SM_Prop_BathroomSink_02", "SM_Prop_BathroomSink_02") },
            { "Vanity_Hall", new Spec("mirror", "SM_Prop_BathroomSink_01") },
            { "Vanity_Bath2", new Spec("mirror", "SM_Prop_BathroomSink_02", "SM_Prop_BathroomSink_02") },
            { "Sink", new Spec("mirror", "SM_Prop_BathroomSink_01") },
            { "Sink_Up", new Spec("mirror", "SM_Prop_BathroomSink_01") },
            { "Toilet", new Spec(null, "SM_Prop_Toilet_01") },
            { "Toilet_Up", new Spec(null, "SM_Prop_Toilet_02") },
            { "WasherDryer", new Spec("laundry", "SM_Prop_Laundry_WasherFront_01", "SM_Prop_Laundry_WasherFront_01") },
        };

        // ------------------------------------------------------------------ greybox furniture

        /// <summary>Replace the look of a greybox furniture box with Synty art (if there is a match).</summary>
        public static void Dress(GameObject box, float floorY)
        {
            if (!Available || !Specs.TryGetValue(box.name, out var spec)) return;
            var c = box.transform.position; var size = box.transform.lossyScale;
            bool longX = size.x >= size.z;
            float len = longX ? size.x : size.z, depth = longX ? size.z : size.x;
            var first = Prefab(spec.tiles[0]);
            if (!first) return;

            // Facing: the back goes to the nearest wall among the directions the prop's shape allows.
            var nat = NaturalSize(first);
            bool square = Mathf.Abs(nat.x - nat.z) < 0.2f * Mathf.Max(nat.x, nat.z);
            bool boxSquare = Mathf.Abs(size.x - size.z) < 0.2f * Mathf.Max(size.x, size.z);
            var candidates = new List<Vector3>();
            if (spec.tiles.Length > 1) candidates.AddRange(longX ? new[] { Vector3.forward, Vector3.back } : new[] { Vector3.left, Vector3.right });
            else if (square || boxSquare) candidates.AddRange(new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right });
            else
            {
                bool propLongX = nat.x >= nat.z;   // prop long side along its local X (sideways): back is across the box's short side
                bool backAlongZ = propLongX == longX;
                if (backAlongZ) candidates.AddRange(new[] { Vector3.forward, Vector3.back });
                else candidates.AddRange(new[] { Vector3.left, Vector3.right });
            }
            float best = float.MaxValue; var back = candidates[0];
            foreach (var d in candidates)
            {
                float dist = WallDistance(c, d, floorY);
                if (dist < best) { best = dist; back = d; }
            }
            var front = -back;
            float yaw = Mathf.Atan2(front.x, front.z) * Mathf.Rad2Deg;

            // Modules along the long side (counters, shelves), or the one prop filling the box.
            var axis = longX ? Vector3.right : Vector3.forward;
            int n = spec.tiles.Length;
            var made = new List<GameObject>();
            if (n == 1)
                made.Add(Fit(first, box.transform.parent, c, size.x, size.z, yaw, floorY));
            else
            {
                float natW = NaturalSize(first).x;
                int count = Mathf.Max(1, Mathf.RoundToInt(len / Mathf.Max(0.4f, natW)));
                float step = len / count;
                for (int i = 0; i < count; i++)
                {
                    var p = Prefab(spec.tiles[i % n]) ?? first;
                    var pc = c + axis * (-len * 0.5f + step * (i + 0.5f));
                    float sx = longX ? step : depth, sz = longX ? depth : step;
                    made.Add(Fit(p, box.transform.parent, pc, sx, sz, yaw, floorY));
                }
            }
            made.RemoveAll(m => !m);
            if (made.Count == 0) return;

            // The greybox keeps its collider; its look is gone for good (level / fog scripts re-enable renderers).
            Object.DestroyImmediate(box.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(box.GetComponent<MeshFilter>());
            var proxy = box.AddComponent<VisualProxy>();
            var rs = new List<Renderer>();
            foreach (var m in made) rs.AddRange(m.GetComponentsInChildren<Renderer>());
            proxy.renderers = rs.ToArray();

            // Frame of the dressed piece: right, front, half widths, top.
            var right = new Vector3(front.z, 0f, -front.x);
            float hw = Mathf.Abs(Vector3.Dot(right, Vector3.right)) > 0.5f ? size.x * 0.5f : size.z * 0.5f;
            float hd = Mathf.Abs(Vector3.Dot(front, Vector3.right)) > 0.5f ? size.x * 0.5f : size.z * 0.5f;
            float top = floorY; foreach (var r in rs) top = Mathf.Max(top, r.bounds.max.y);
            float wall = best < 3f ? best : -1f;
            if (spec.extra != null) Extras(spec.extra, box.transform.parent, c, right, front, hw, hd, top, yaw, floorY, wall, box.name);
        }

        static void Extras(string kind, Transform parent, Vector3 c, Vector3 r, Vector3 f, float hw, float hd, float top, float yaw, float y0, float wall, string name)
        {
            Vector3 P(float side, float fwd, float y) => new Vector3(c.x, y, c.z) + r * side + f * fwd;
            var flat = new Vector3(c.x, y0, c.z);
            switch (kind)
            {
                case "counterTop":
                    Deco("SM_Prop_Microwave_01", parent, P(-hw * 0.7f, -hd * 0.3f, top - 0.02f), yaw);
                    Deco("SM_Prop_CoffeeMachine_01", parent, P(hw * 0.55f, -hd * 0.35f, top - 0.02f), yaw);
                    Deco("SM_Prop_Toaster_01", parent, P(hw * 0.75f, -hd * 0.35f, top - 0.02f), yaw);
                    Deco("SM_Prop_BreadBin_01", parent, P(-hw * 0.35f, -hd * 0.35f, top - 0.02f), yaw);
                    break;
                case "islandTop":
                    Deco("SM_Prop_FruitBowl_01", parent, P(0f, 0f, top - 0.02f), yaw);
                    Deco("SM_Prop_CuttingBoard_01", parent, P(hw * 0.5f, 0f, top - 0.02f), yaw + 15f);
                    Deco("SM_Prop_Stool_01", parent, P(-hw * 0.4f, hd + 0.35f, y0), yaw);
                    Deco("SM_Prop_Stool_01", parent, P(hw * 0.1f, hd + 0.35f, y0), yaw);
                    break;
                case "dining":
                {
                    // Chairs along both long sides, one at each end if it is long enough.
                    bool longR = hw >= hd;
                    float half = longR ? hw : hd, across = longR ? hd : hw;
                    var along = longR ? r : f; var side = longR ? f : r;
                    int per = half * 2f > 1.6f ? 2 : 1;
                    for (int s = -1; s <= 1; s += 2)
                        for (int i = 0; i < per; i++)
                        {
                            float t = per == 1 ? 0f : (i == 0 ? -0.45f : 0.45f) * half;
                            var pos = flat + along * t + side * s * (across + 0.3f);
                            Deco("SM_Prop_DiningChair_01", parent, pos, YawFacing(-side * s));
                        }
                    if (half * 2f > 1.6f)
                        for (int s = -1; s <= 1; s += 2)
                            Deco("SM_Prop_DiningChair_02", parent, flat + along * s * (half + 0.3f), YawFacing(-along * s));
                    Deco("SM_Prop_Candles_01", parent, new Vector3(c.x, top - 0.02f, c.z), 0f);
                    Deco("SM_Prop_Rug_03", parent, flat + Vector3.up * 0.01f, YawFacing(along) + 90f);
                    break;
                }
                case "sofa":
                    Deco("SM_Prop_Rug_0" + (1 + Next() % 2), parent, P(0f, hd + 1.0f, y0 + 0.01f), yaw);
                    Deco("SM_Prop_PotPlant_01", parent, P(hw + 0.3f, -hd * 0.4f, y0), yaw);
                    Deco("SM_Prop_Cushion_0" + (1 + Next() % 3), parent, P(-hw * 0.5f, 0f, y0 + 0.45f), yaw + 10f);
                    if (wall >= 0f) WallArt(parent, c, f, hd, wall, y0, yaw);
                    break;
                case "cushion":
                    Deco("SM_Prop_Cushion_02", parent, P(hw * 0.4f, -hd * 0.2f, y0 + 0.45f), yaw);
                    break;
                case "lamp":
                    Deco("SM_Prop_LampStanding_0" + (1 + Next() % 2), parent, P(hw + 0.25f, -hd * 0.4f, y0), yaw);
                    break;
                case "plant":
                    Deco("SM_Prop_PotPlant_0" + (3 + Next() % 2), parent, P(hw + 0.3f, -hd * 0.4f, y0), yaw);
                    break;
                case "plantTop":
                    Deco("SM_Prop_PotPlant_02", parent, P(hw * 0.5f, 0f, top - 0.02f), yaw);
                    Deco("SM_Prop_Book_Group_0" + (1 + Next() % 5), parent, P(-hw * 0.4f, 0f, top - 0.02f), yaw);
                    if (wall >= 0f) WallArt(parent, c, f, hd, wall, y0, yaw);
                    break;
                case "coffeeTop":
                    Deco("SM_Prop_Book_Group_0" + (1 + Next() % 5), parent, P(-hw * 0.4f, 0f, top - 0.02f), yaw + 20f);
                    Deco("SM_Prop_Television_Remote_01", parent, P(hw * 0.3f, 0f, top - 0.02f), yaw - 30f);
                    break;
                case "tv":
                    Deco("SM_Prop_Television_Flat_01", parent, P(0f, -hd * 0.2f, top - 0.02f), yaw);
                    Deco("SM_Prop_Stereo_Speaker_Tall_01", parent, P(hw + 0.25f, -hd * 0.2f, y0), yaw);
                    Deco("SM_Prop_Game_Console_01", parent, P(hw * 0.6f, 0f, top - 0.02f), yaw);
                    break;
                case "porch":
                    Deco("SM_Prop_Deckchair_01", parent, P(-hw - 0.45f, 0f, y0), yaw + 90f);
                    Deco("SM_Prop_Deckchair_02", parent, P(hw + 0.45f, 0f, y0), yaw - 90f);
                    Deco("SM_Prop_Barbeque_01", parent, P(0f, hd + 1.4f, y0), yaw + 180f);
                    break;
                case "bed":
                    // Bedside tables at the head end, a lamp on one, art above the headboard, a rug at the foot.
                    for (int s = -1; s <= 1; s += 2)
                        Deco("SM_Prop_BedsideTable_01", parent, P(s * (hw + 0.25f), -hd + 0.25f, y0), yaw);
                    Deco("SM_Prop_Lamp_01", parent, P(-(hw + 0.25f), -hd + 0.25f, y0 + 0.45f), yaw);
                    Deco("SM_Prop_Book_01", parent, P(hw + 0.25f, -hd + 0.25f, y0 + 0.45f), yaw + 25f);
                    Deco("SM_Prop_Rug_0" + (1 + Next() % 3), parent, P(0f, hd * 0.3f, y0 + 0.005f), yaw + 90f);
                    if (wall >= 0f) WallArt(parent, c, f, hd, wall, y0 + 0.1f, yaw);
                    break;
                case "desk":
                    Deco("SM_Prop_Computer_Screen_01", parent, P(0f, -hd * 0.35f, top - 0.02f), yaw);
                    Deco("SM_Prop_Computer_Keyboard_01", parent, P(0f, hd * 0.15f, top - 0.02f), yaw);
                    Deco("SM_Prop_Computer_Mouse_01", parent, P(0.3f, hd * 0.15f, top - 0.02f), yaw);
                    Deco("SM_Prop_Lamp_02", parent, P(-hw * 0.7f, -hd * 0.3f, top - 0.02f), yaw);
                    Deco("SM_Prop_DeskChair_01", parent, P(0f, hd + 0.4f, y0), yaw + 180f);
                    break;
                case "mirror":
                    if (wall >= 0f) Deco("SM_Prop_Mirror_01", parent, new Vector3(c.x, y0 + 1.25f, c.z) - f * (wall - 0.03f), yaw);
                    Deco("SM_Prop_BathroomRug_0" + (1 + Next() % 2), parent, P(0f, hd + 0.45f, y0 + 0.005f), yaw);
                    break;
                case "laundry":
                    Deco("SM_Prop_LaundryBin_01", parent, P(hw + 0.3f, 0f, y0), yaw);
                    Deco("SM_Prop_LaundryBox_01", parent, P(-hw * 0.4f, -hd * 0.2f, top - 0.02f), yaw);
                    break;
                case "art":
                    if (wall >= 0f) WallArt(parent, c, f, hd, wall, y0 + 0.4f, yaw);
                    Deco("SM_Prop_Candles_02", parent, P(hw * 0.6f, 0f, top - 0.02f), yaw);
                    Deco("SM_Prop_Clock_01", parent, P(-hw * 0.5f, 0f, top - 0.02f), yaw);
                    break;
            }
        }

        static void WallArt(Transform parent, Vector3 c, Vector3 f, float hd, float wall, float y0, float yaw)
        {
            var pos = new Vector3(c.x, y0 + 1.45f, c.z) - f * (wall - 0.04f);
            Deco("SM_Prop_Art_0" + (1 + Next() % 9), parent, pos, yaw);
        }

        static float YawFacing(Vector3 dir) => Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        static int Next() => _seed++ * 7 + 3;

        // ------------------------------------------------------------------ outdoors

        /// <summary>Place an outdoor or decorative piece. block: give it a simple collider (vision and movement).</summary>
        public static GameObject Place(string prefab, Transform parent, Vector3 pos, float yaw, float scale = 1f, bool block = false)
        {
            var p = Prefab(prefab);
            if (!p) return null;
            var go = Spawn(p, parent, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;
            go.transform.position = pos;
            var b = Bounds(go);
            go.transform.position += new Vector3(pos.x - b.center.x, pos.y - b.min.y, pos.z - b.center.z);   // centred on pos, standing on it
            if (block)
            {
                b = Bounds(go);
                var col = go.AddComponent<BoxCollider>();
                col.center = go.transform.InverseTransformPoint(b.center);
                var s = go.transform.lossyScale;
                var local = Quaternion.Inverse(go.transform.rotation) * b.size;
                col.size = new Vector3(Mathf.Abs(local.x) / s.x, Mathf.Abs(local.y) / s.y, Mathf.Abs(local.z) / s.z);
                go.AddComponent<VisualProxy>().renderers = go.GetComponentsInChildren<Renderer>();
            }
            return go;
        }

        /// <summary>A tree: visual plus a trunk collider (so the camera fade knows it), not a sight wall.</summary>
        public static GameObject Tree(string prefab, Transform parent, Vector3 pos, float yaw, float scale = 1f)
        {
            var go = Place(prefab, parent, pos, yaw, scale);
            if (!go) return null;
            var col = go.AddComponent<CapsuleCollider>();
            col.radius = 0.25f / scale; col.height = 2f / scale; col.center = new Vector3(0f, 1f / scale, 0f);
            go.AddComponent<VisualProxy>().renderers = go.GetComponentsInChildren<Renderer>();
            return go;
        }

        /// <summary>A straight run of fence or hedge pieces from a to b.</summary>
        public static void Run(string piece, Transform parent, Vector3 a, Vector3 b, float pieceLen, bool block = true)
        {
            var d = b - a; float len = d.magnitude; if (len < 0.1f) return;
            int n = Mathf.Max(1, Mathf.RoundToInt(len / pieceLen));
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - 90f;   // piece runs along its local X
            for (int i = 0; i < n; i++)
            {
                var pos = a + d * ((i + 0.5f) / n);
                var go = Place(piece, parent, pos, yaw);
                if (!go) return;
                // centre the piece on its slot and stretch it to close gaps
                var bb = Bounds(go);
                go.transform.position += new Vector3(pos.x - bb.center.x, 0f, pos.z - bb.center.z);
                float along = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? bb.size.x : bb.size.z;
                var ls = go.transform.localScale; ls.x *= (len / n) / Mathf.Max(0.1f, along); go.transform.localScale = ls;
                if (block)
                {
                    bb = Bounds(go);
                    var col = go.AddComponent<BoxCollider>();
                    col.center = go.transform.InverseTransformPoint(bb.center);
                    var s = go.transform.lossyScale; var local = Quaternion.Inverse(go.transform.rotation) * bb.size;
                    col.size = new Vector3(Mathf.Abs(local.x) / s.x, Mathf.Abs(local.y) / s.y, Mathf.Abs(local.z) / s.z);
                    go.AddComponent<VisualProxy>().renderers = go.GetComponentsInChildren<Renderer>();
                }
            }
        }

        // ------------------------------------------------------------------ helpers

        static void Deco(string prefab, Transform parent, Vector3 pos, float yaw) => Place(prefab, parent, pos, yaw);

        static GameObject Fit(GameObject prefab, Transform parent, Vector3 centre, float sizeX, float sizeZ, float yaw, float floorY)
        {
            var go = Spawn(prefab, parent, Quaternion.Euler(0f, yaw, 0f));
            var b = Bounds(go);
            float sx = Mathf.Clamp(sizeX / Mathf.Max(0.05f, b.size.x), 0.55f, 1.8f);
            float sz = Mathf.Clamp(sizeZ / Mathf.Max(0.05f, b.size.z), 0.55f, 1.8f);
            float sy = Mathf.Clamp(Mathf.Sqrt(sx * sz), 0.8f, 1.15f);
            bool turned = Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad)) > 0.5f;
            go.transform.localScale = turned ? new Vector3(sz, sy, sx) : new Vector3(sx, sy, sz);
            b = Bounds(go);
            go.transform.position += new Vector3(centre.x - b.center.x, floorY - b.min.y, centre.z - b.center.z);
            return go;
        }

        static GameObject Spawn(GameObject prefab, Transform parent, Quaternion rot)
        {
            var go = Object.Instantiate(prefab);
            go.name = prefab.name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(Vector3.zero, rot);
            foreach (var col in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>()) Object.DestroyImmediate(mb);
            foreach (var l in go.GetComponentsInChildren<Light>()) Object.DestroyImmediate(l);
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var ms = r.sharedMaterials;
                for (int i = 0; i < ms.Length; i++) ms[i] = FogMat(ms[i]);
                r.sharedMaterials = ms;
            }
            foreach (var t in go.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;
            return go;
        }

        static Vector3 NaturalSize(GameObject prefab)
        {
            var go = Object.Instantiate(prefab);
            var s = Bounds(go).size;
            Object.DestroyImmediate(go);
            return s;
        }

        static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Distance to the nearest wall in a direction (wall pieces, window sills and lintels,
        /// closets), 99 if none within 3 m. Two heights, so a window does not hide its wall.</summary>
        static float WallDistance(Vector3 c, Vector3 dir, float floorY)
        {
            Physics.SyncTransforms();
            float best = 99f;
            foreach (float y in new[] { 0.6f, 2.25f })
                foreach (var h in Physics.RaycastAll(new Vector3(c.x, floorY + y, c.z), dir, 3f, ~0, QueryTriggerInteraction.Ignore))
                    if (IsWall(h.collider.transform) && h.distance < best) best = h.distance;
            return best;
        }

        static bool IsWall(Transform t)
        {
            string n = t.name;
            if (n.StartsWith("Wall") || n.StartsWith("Sill") || n.StartsWith("Lintel") || n.StartsWith("Window") || n.StartsWith("Closets")) return true;
            for (var p = t.parent; p; p = p.parent) if (p.name == "Walls") return true;
            return false;
        }

        static GameObject Prefab(string name)
        {
            if (_prefabs.TryGetValue(name, out var p)) return p;
            p = null;
            foreach (var root in new[] { TownProps, OfficeProps, "Assets/Synty/PolygonGeneric/Prefabs/" })
            {
                foreach (var guid in AssetDatabase.FindAssets(name + " t:Prefab", new[] { root.TrimEnd('/') }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (System.IO.Path.GetFileNameWithoutExtension(path) == name) { p = AssetDatabase.LoadAssetAtPath<GameObject>(path); break; }
                }
                if (p) break;
            }
            if (!p) Debug.LogWarning("SyntyDresser: no prefab " + name);
            _prefabs[name] = p;
            return p;
        }

        /// <summary>FogLit copy of a Synty material: same colour atlas, fog of war and our lighting.</summary>
        static Material FogMat(Material src)
        {
            if (!src) return src;
            Texture tex = null;
            foreach (var prop in new[] { "_Albedo_Map", "_BaseMap", "_MainTex", "_Albedo" })
                if (src.HasProperty(prop) && src.GetTexture(prop)) { tex = src.GetTexture(prop); break; }
            var tint = Color.white;
            if (!tex)
                foreach (var prop in new[] { "_BaseColor", "_Color", "_Albedo_Tint" })
                    if (src.HasProperty(prop)) { tint = src.GetColor(prop); break; }
            string key = tex ? "T_" + tex.name : "C_" + ColorUtility.ToHtmlStringRGB(tint);
            if (_mats.TryGetValue(key, out var m)) return m;
            string path = $"{MatDir}/{key}.mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(_fogLit); AssetDatabase.CreateAsset(m, path); }
            m.shader = _fogLit;
            m.SetTexture("_BaseMap", tex ? tex : Texture2D.whiteTexture);
            m.SetFloat("_NoOutline", 1f);
            m.SetFloat("_Smoothness", 0.15f);
            // Synty's normal map (same UV layout as the colour atlas): surface detail on wood, fabric, siding.
            Texture nrm = null;
            foreach (var prop in new[] { "_Normal_Map", "_BumpMap", "_NormalMap" })
                if (src.HasProperty(prop) && src.GetTexture(prop)) { nrm = src.GetTexture(prop); break; }
            m.SetTexture("_BumpMap", nrm);
            m.SetFloat("_BumpScale", 1f);
            // Synty atlases are bright and saturated; a light grey tint keeps them in the same range as the greybox.
            m.SetColor("_BaseColor", tex ? new Color(0.92f, 0.92f, 0.92f, 1f) : new Color(tint.r, tint.g, tint.b, 1f));
            EditorUtility.SetDirty(m);
            _mats[key] = m;
            return m;
        }
    }
}
