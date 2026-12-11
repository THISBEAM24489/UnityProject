---
name: map-look
description: Apply the finished OfficeLightTest look (baked night lighting, day/night switch, post-processing stack, flashlight, visible beam, door shadow blockers) to a new map in this survival game. Use when the user asks to light a new level or scene, "make it look like the office", copy the office lighting or post-processing to another map, or set up day/night, flashlight or post effects on a new scene in Assets/_Project.
---

# Apply the office look to a new map

The office (`Assets/_Project/Scenes/OfficeLightTest.unity`) is the approved reference look, finished on 2026-12-11.
Every number is in [reference.md](reference.md). The lighting theory behind the bake (moods, probes, light
recipes from Unity's URP 3D Sample) is in the `scene-lighting` skill; read that one too before baking.

## What the user chose, and what they rejected

The user built this look **one effect at a time, picking from side-by-side captures**. Keep doing that on a new
map: apply one step, capture before and after from the iso camera, and let them pick. Don't apply everything at once.

- Rejected: a big all-at-once post pass (ACES, teal grade, beams, decals and status effects together). It was rolled back.
- Rejected: ACES tonemapping (too dark and contrasty). Neutral was chosen.
- Rejected: a separate bright **day bake**. It showed blotchy, streaky lightmaps (Synty wall UVs plus bright sky
  light expose every flaw). Day mode is the **night bake plus a realtime sun**, with all lamps still on.
- Rejected: visible light shafts at windows. From the top-down camera they draw as glowing sheets across rooms.
- Skipped: lens flare (no effect from top-down), gameplay screen effects (low health and so on), for now.

## Tools that already exist (all hard-code the office scene)

| File | Menu | What it does |
| --- | --- | --- |
| `Editor/OfficeRelight.cs` | Survival > Office > Relight / Bake lighting | Room flood fill over floor tiles; lights in ceiling panels, windows, lamps, screens; probes and a grade volume per room; Shadowmask bake with roof and ceiling on |
| `Editor/OfficeDayNight.cs` | Survival > Office > Day-Night (bake) | Bakes night, captures it into `Lighting/OfficeNight`, wires `DayNightLighting`; day shares the night set plus the sun |
| `Editor/OfficeInteractables.cs` | Survival > Office > Doors and flashlight | Hinged doors (E), player flashlight (F), help text and prompt, `AddDoorShadowBlockers()` |
| `Editor/OfficeBeams.cs` | Survival > Office > Light beams | Visible flashlight cone (`LightBeam`), master switch object `LightBeams` |
| `Scripts/World/DayNightLighting.cs` | | Swaps lightmaps, probes, reflections, ambient; sun on in day; room grade weight |
| `Scripts/Player/Flashlight.cs` | | Every flashlight setting in one Inspector; wall clearance; close dimming |
| `Scripts/World/LightBeam.cs`, `LightBeamSettings.cs`, `Shaders/LightBeam.shader` | | Soft additive cone that stops at the first wall |
| `Settings/OfficeTonemapping.asset`, `OfficeGrade.asset` | | The two global post profiles (reuse as they are) |

**First step on a new map:** turn these tools from office-only into map-agnostic ones. Replace the `ScenePath`
constant with the active scene (`EditorSceneManager.GetActiveScene()`), and the `OfficeNight` folder name with
one derived from the scene name. Keep the office working: run the office menu items afterwards and check nothing changed.

## The steps, in order (one at a time, with captures)

1. **Restore point.** `git commit` or stash. Check `unity command editor status`: if the user is in Play mode, tell
   them before stopping it. Hold the player still for captures (disable `IsoPlayerController`, pose it).
2. **Quality baseline.** PC URP asset: HDR on, 4096 main and additional shadow maps, soft shadows, 4 cascades,
   shadow distance 50. Camera: post-processing on, SMAA High. SSAO renderer feature in `PC_Renderer` (Medium).
   These are project-wide and already set; only check them.
3. **Relight and bake (night).** Run the relight on the new scene: lights in every lamp, screen and window,
   per-room probes and grade volumes, then the bake. Use the bake settings in reference.md. On a Mac the
   denoiser must be **OpenImageDenoise with Advanced filtering**; Auto picks Optix, which only works on NVIDIA,
   and the walls come out blotchy.
4. **Day/night.** Add `DayNightLighting` to the lighting root, run the day-night bake. Day = same bake, all lamps
   still on (user's request), realtime warm sun 1.4 at 64 degrees, room grades at half weight. Only the moon is night-only.
5. **Post-processing**, each its own global volume so it can be toggled:
   - `Tonemapping` volume (priority 1): Neutral, post exposure +0.4.
   - `ColourGrade` volume (priority 2): light split grade (cool shadows, warm highlights), film grain Thin1 0.2,
     chromatic aberration 0.06, soft vignette 0.3 / 0.5. Reuse `OfficeGrade.asset`.
   - If the map comes with a Synty demo volume, keep its bloom and colour adjustments; our ColourGrade overrides its vignette.
6. **Flashlight and beam.** Add the flashlight to the player and the beam. Keep shadow strength **1** (0.9 let 10%
   of the light through every wall), wall clearance 0.32, close dimming 1.5 m.
7. **Doors.** Hinge the doors, then `AddDoorShadowBlockers()` so light doesn't leak round the door edges.
8. **Fog of war.** Survival > Office > Fog of war (`Editor/OfficeFog.cs`): a `FogOfWar` with `screenSpace` on, drawn by the
   `FogOfWarScreen` full-screen pass on `PC_Renderer` (`Shaders/FogScreen.shader`), so it works over Synty materials and
   leaves the lit look untouched in sight. Window glass goes on the Glass layer (see-through). Gameplay grid 0.25 m,
   interlace 3 for open plans (about 1 ms CPU). FogLit materials stop drawing their own fog in this mode.
9. **Check** (below), then log the work and commit locally. Never push without the user's yes.

## Lessons that cost time on the office

- **Light through walls has several causes; check all of them:** shadow strength below 1; the light origin
  inside or within ~0.3 m of a wall (the player capsule is 0.3 m but the hand sits 0.36 m out); gaps around
  door leaves. Two-sided shadows, bias and resolution changes did **not** help.
- **A wall up close blows out white** (inverse-square falloff). Dim by distance, and sample the whole cone, not
  only straight ahead: facing along a wall misses it otherwise.
- **The sun Light component can be disabled** while its GameObject is on. `DayNightLighting.Apply` forces `enabled = true`.
- **Bright baked light exposes Synty lightmap UV flaws.** Keep baked light dim and moody; put bright, broad light
  (the sun) in realtime.
- **A field added to a component keeps its old serialized value in the scene.** After changing a default in code,
  set it on the scene object too and save the scene.
- **Two red "SerializedObjectNotCreatableException" errors on Play** come from the Inspector, not the game.

## Checks before showing the user

- `unity command console get --level error`: no errors from game code.
- Captures from the iso camera at night and in day, in a lit room, a dark room and next to a wall with the flashlight.
- Flashlight pressed against walls at a few angles: no glow in the room behind, no white blob.
- Frame rate in Play mode (office: about 450 fps night, 350 fps day on the dev Mac; minimum 221 in the smoke test).
- Log the request and work in the Development Plan & Log doc (see the dev-log memory).
