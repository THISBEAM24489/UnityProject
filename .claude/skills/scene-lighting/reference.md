# Reference values from the URP 3D Sample (Unity 6000.0, URP 17)

All values were read from the sample project on 2026-12-11. Figures: https://claude.ai/artifact/DKNY2D4s5Gk3ouTdyPJnew

## The four scenes side by side

| | Garden | Terminal | Oasis | Cockpit |
| --- | --- | --- | --- | --- |
| Mood | Dusk, warm lamps vs cool sky | Bright day, white concrete | Sunset desert | Stylised space |
| Lights | 81 | 138 | 1 | 1 |
| Sun | Baked, 0.4, #D6F8FF | Mixed, 5, 5,500 K, X 61 | Mixed, 2.5, #FFC37C, X 13 | Realtime, 2, #FFD2AE, no shadows |
| Ambient | Skybox x1 | Skybox x1.7 | Gradient sky #4172B7, equator #E1F9FF, ground black | Gradient sky #3672EC, equator #1D2022, ground #209036 |
| Reflections | Skybox 0.5, 1 bounce | Skybox 1, 3 bounces | Skybox 1, 2 bounces | None |
| Fog | Linear #314957, 10 to 150 | Linear #EDF9FF, 20 to 500 | Linear #F57A55, 0 to 300, plus height fog | Exponential grey 0.001 |
| Bake | Shadowmask, 24 texels, 512/1024/256 samples | Shadowmask, 10 texels, 32/128/128 | Shadowmask, 8 texels, 64/256/64 | Off |
| Max lightmap / compression | 2048 / None | 1024 / Normal | 2048 / Normal | - |
| Albedo boost / AO | 2 / 0.5 m (0.5, 0.5) | 1 / 0.5 m (0, 0.1) | 2 / off | - |
| Reflection probes | 8 x 128 px | 7 x 256 px | 3 x 128 px | None |
| Light probes | 475 | 480 | 368 | None |
| Grade | WB -16/-20, gamma +0.1/+0.15, bloom | Rooms +2 exposure, sat +13.7 | Tent +3 exposure, height fog | Bloom 0.7, vignette 0.3, no tonemap |
| Camera FOV | 60 | 60 | 40 | 60 |

All bakes: Progressive GPU, 4 bounces (Cockpit off), Advanced filtering with OpenImageDenoise.

## Light recipes

| Light | Type and mode | Intensity | Colour | Size / range | Notes |
| --- | --- | --- | --- | --- | --- |
| Hanging lantern glow | Point, Baked | 3.5 | 4,000 K | range 10 | Pair with the spot below |
| Hanging lantern floor pool | Spot, Baked or Mixed, down | 20 | 4,000 K | range 5, angle 90, inner 60 | Soft shadows |
| Big ceiling lantern | Point Baked 10 + Spot Mixed 80 | | 3,500 K | range 4 / 5, angle 120 | |
| Stone lantern | Point with cookie, Mixed | 5 | 2,200 K | range 4 | Plus a Realtime core, 3, range 0.1 |
| Small path or paper lantern | Point, Mixed | 1 | 2,750 to 4,000 K | range 1.5 to 4 | |
| Tube light | Area rectangle, Baked | 200 | 15,000 K | 0.075 x 1.8 m, range 10 | Faces down |
| Screen | Area rectangle, Baked | 0.8 to 2 | 4,000 to 4,500 K | same size as the screen, range 15 | Faces the same way as the screen |
| Fake skylight in a room | Area rectangle, Baked, down | 3 | 9,000 K | 13.4 x 3.2 m | Cool fill |
| Lit window (distant building) | Area rectangle, Baked | 10 | #FFA353 | 2 to 8 x 0.5 to 0.75 m, range 7 | Faces out |
| Eave light | Area rectangle, Baked | 1 to 15 | #FFA353 | | |
| Atrium ceiling spot | Spot, Baked | 80 | 4,500 K | range 12, angle 130 | Soft shadows |
| Doorway light | Spot, Mixed, down | 1.3 | 7,095 K | range 2, angle 158 | Lights moving objects at doors |
| Accent uplight | Spot, Realtime, no shadows | 15 to 60 | 5,000 K | range 3 to 9 | |

## Volumes

| Volume | Priority | Blend | Overrides |
| --- | --- | --- | --- |
| Garden outdoor | 1 | 0 | Exposure +1, WB -16 / tint +10, bloom 0.6 / 1 / 0.5, gamma +0.1 |
| Garden indoor (x3) | 2 | 2 m | Exposure 0, WB -20, bloom 1 / 0.75 / 0.5, gamma +0.15 |
| Terminal room (x3) | 2 | 4 to 5 m | Exposure +2, saturation +13.7, bloom 1 / 0.25 |
| Terminal dark area | 1 | 3 m | Exposure +0.75 |
| Oasis outdoor | 1 | 4 m | Exposure +0.25, bloom 0.5, height fog 0.005 |
| Oasis tent | 2 | 2 m | Exposure +3, bloom 0.8 / scatter 0.8 |
| Cockpit | 0 | 0 | Bloom 1 / 0.7, exposure +0.5, vignette 0.3, tonemapping None |

## URP quality levels

| Level | HDR | Scale | Cascades | Main shadow | Soft | Extra-light shadows |
| --- | --- | --- | --- | --- | --- | --- |
| PC High | On | 1.0 | 4 | 2048 | On | On |
| PC Low | On | 0.8 | 1 | 2048 | Off | On |
| Mobile High | On | 0.8 | 1 | 1024 | Off | Off |
| Mobile Low | Off | 0.8 | 1 | 512 | Off | On |

Renderer: Forward+, SSAO and Decal features, depth priming Forced on PC and Disabled on mobile. MSAA off, TAA on the camera.

## Our current values (BakedLightingSetup.cs, commit 1e0b25d)

Shadowmask, Progressive GPU, 20 texels, direct 32 / indirect 512, 4 bounces, albedo 1.5. Ceiling panels: Area 1.2 x 1.2, intensity 2.2. Window lights: Area sized to the window, intensity 2.6. Reflection probes 64 px, one per room. Indoor grade: WB +8, exposure 0.6, contrast 10, saturation 10, bloom 0.85 / 0.6 / 0.65.
