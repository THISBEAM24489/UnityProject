# Office look: exact values (read from OfficeLightTest on 2026-12-11)

## Bake: `Assets/_Project/Settings/OfficeLighting.lighting`

| Setting | Value |
| --- | --- |
| Lightmapper | Progressive GPU |
| Mixed lighting | Shadowmask |
| Directional mode | Directional |
| Resolution | 16 texels per metre, padding 2 |
| Max lightmap size / compression | 4096 / High Quality |
| Bounces | 4 |
| Samples: direct / indirect / environment | 64 / 512 / 512 |
| Filtering | Advanced, OpenImageDenoise on direct, indirect and AO (never Auto or Optix on Mac) |
| Ambient occlusion | On, max distance 0.5 m |
| Albedo boost / indirect scale | 1.6 / 1 |

Bake with the roof and ceiling switched on (no sky leaking in), then hide them. Night bake took about 170 s.

## Lights (under `SampleRecipeLighting`)

| Group | Count | Type, mode | Intensity | Colour | Range |
| --- | --- | --- | --- | --- | --- |
| Moon | 1 | Directional, Baked | 0.35 | ~6,600 K | - |
| CeilingLights | 84 | Rectangle area, Baked | 6 | 3,500 K | 8 |
| WindowLights | 48 | Rectangle area, Baked | 2.5 | 9,000 K | 6 |
| PropLights (lamps, screens) | 30 | Point, Baked | about 0.5 | 2,700 to 7,000 K | 1.5 |

Plus 19 reflection probes (one per room) and per-room light probes.

## Ambient and sun

| | Value |
| --- | --- |
| Ambient | Trilight: sky (0.50, 0.58, 0.70), equator (0.42, 0.41, 0.39), ground (0.20, 0.18, 0.16) |
| Reflection intensity | 0.8 |
| Fog | Off |
| Sun (day only) | Realtime, soft shadows, rotation (64, 236.7, 0), intensity 1.4, colour (1, 0.9, 0.75) |
| Room grade weight | Night 1, day 0.5 |

## Per-room grade volumes (priority 2, blend 2 m)

Post exposure +0.35, white balance temperature -12, gamma +0.1, bloom threshold 0.9 intensity 0.6 scatter 0.6.

## Global post volumes

| Volume | Priority | Profile | Settings |
| --- | --- | --- | --- |
| Synty `Global Volume` | 0 | `Synty/.../Office_Demo.asset` | Contrast 10, saturation 7, bloom threshold 0.8 intensity 2 with lens dirt 5, lift/gamma/gain slight warm. (Its vignette 0.4/0.2 is overridden.) |
| `Tonemapping` | 1 | `_Project/Settings/OfficeTonemapping.asset` | Neutral, post exposure +0.4 |
| `ColourGrade` | 2 | `_Project/Settings/OfficeGrade.asset` | Shadows (0.95, 1.0, 1.08), highlights (1.04, 1.0, 0.95); film grain Thin1 0.2, response 0.8; chromatic aberration 0.06; vignette 0.3, smoothness 0.5, black, not rounded |

## Renderer, pipeline, camera

| | Value |
| --- | --- |
| URP asset (PC) | HDR on, MSAA off, shadow distance 50, 4 cascades, main and additional shadow maps 4096, soft shadows |
| SSAO (`PC_Renderer`) | Depth normals source, intensity 1.0, radius 0.6, direct lighting strength 0.3, falloff 100 |
| Camera (`IsoCamera`) | Orthographic, post-processing on, SMAA High |

## Flashlight (`Player/Flashlight`, `Flashlight` component)

| Setting | Value |
| --- | --- |
| Intensity / range | 90 / 14 m |
| Beam angle / inner angle | 60 / 26 degrees |
| Temperature / tint | 6,500 K / white |
| Shadow strength / softness | **1** / Soft High |
| Hold offset / tilt down | (0.2, 1.3, 0.3) / 24 degrees |
| Wall clearance | 0.32 m |
| Close dimming | On, full bright distance 1.5 m, speed 12 |
| Visible beam | On, strength 0.6 (cone stops at the first wall, door or floor) |

## Doors

Shadow-only blocker on each solid door leaf: leaf mesh bounds plus 0.16 m wide and 0.1 m tall, swings with the door.
Glass and stall doors are left alone.

## Performance on the dev Mac (Editor, Game view)

Night about 450 fps, day about 350 fps, minimum 221 fps across 8 spots in the smoke test.
