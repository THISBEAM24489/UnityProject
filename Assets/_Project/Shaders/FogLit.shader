// Greybox surface shader for the interior demo (URP).
// - Real lighting: sky ambient (with SSAO where enabled), sun with shadows, room lights with local
//   shadows. Unseen and remembered areas use a fixed reference shading, so the fog look does not
//   depend on the lighting.
// - Fog of war (data from Survival.Fog.FogOfWar):
//   * In sight is computed per pixel from the GPU vision map (_FogFaces; CPU rays _FogRays as a
//     fallback) and the vision cone,
//     so the beam edge is crisp like a flashlight and wall shadows follow the geometry.
//   * Explored memory comes from a grid (_FogTex); its bilinear sample is turned into a smooth
//     contour so never-seen edges are rounded, not stair-stepped.
//   Never seen = near black, explored = dim and desaturated, in sight = full colour.
// - Occluder fade: walls that hide the player (found by Survival.CameraRig.OccluderFader) get a
//   dithered see-through fade near the player. Visual only: colliders are untouched.
Shader "Survival/FogLit"
{
    Properties
    {
        _BaseColor ("Color", Color) = (0.75, 0.75, 0.75, 1)
        _BaseMap ("Texture (Synty atlas; white = flat colour)", 2D) = "white" {}
        [Toggle] _NoCut ("Never fade", Float) = 0
        [Toggle] _NoOutline ("No wall-top outline (props)", Float) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.1
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Grime ("Grime (dirt and debris specks)", Range(0, 1)) = 0
        [Toggle] _Outdoor ("Outdoor ground (snow and wet patches at night)", Float) = 0
        [Normal] _BumpMap ("Normal map", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        [HideInInspector] _Fade ("Occluder fade", Range(0, 1)) = 0
        [HideInInspector] _Dissolve ("Storey dissolve", Range(0, 1)) = 0
        [HideInInspector] _FogOverride ("Building exterior fog (-1 = per pixel)", Float) = -1
        [HideInInspector] _SeeThrough ("See-through copy (set by OccluderFader)", Float) = 0
        _RimColor ("Rim light (characters; a = strength)", Color) = (1, 1, 1, 0)
        [Toggle] _FogIgnore ("Keep out of the fog grade (characters)", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src blend (glass: SrcAlpha)", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst blend (glass: OneMinusSrcAlpha)", Float) = 0
        [Toggle] _ZWrite ("Depth write (off for glass)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float4 _BaseMap_ST;
            float _NoCut;
            float _NoOutline;
            float _Smoothness;
            float _Metallic;
            float _Grime;
            float _Outdoor;
            float _BumpScale;
            float _Fade;         // 0..1, set per renderer by OccluderFader when it hides the player
            float _Dissolve;     // 0..1, set per renderer by LevelVisibility when a storey or roof is cut away
            float _FogOverride;  // >= 0: whole-building exterior value from BuildingExterior (1 lit, 0.3 remembered, 0 dark)
            float _SeeThrough;
            half4 _RimColor;     // rim light so characters stand out (a = strength, 0 = off)
            float _FogIgnore;    // 1 = characters: never graded by the fog (they are hidden by FogHideable instead)   // 1 on the transparent copy OccluderFader swaps in: fade with alpha instead of dither
        CBUFFER_END

        float _CutEnabled;
        float4 _CutCenter;   // xyz = player position
        float4 _CutParams;   // xy = camera forward (XZ, normalized), z = fade radius, w = keep height

        // Soft see-through for occluders near the player. On the transparent copy (_SeeThrough) the
        // returned amount becomes alpha (smooth); on the normal material it is a screen-space dither.
        float ApplyOccluderFade(float3 positionWS, float4 positionCS)
        {
            const float bayer[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            uint2 px = uint2(positionCS.xy) % 4;
            float threshold = (bayer[px.y * 4 + px.x] + 0.5) / 16.0;
            clip(threshold - _Dissolve - 1e-4 + step(_Dissolve, 0.0)); // storey cut-away (dithered dissolve)
            if (_CutEnabled < 0.5 || _NoCut > 0.5 || _Fade <= 0.001) return 0;

            float2 d = positionWS.xz - _CutCenter.xz;
            float along = dot(d, _CutParams.xy);              // < 0 = camera side of the player
            float side = length(d - along * _CutParams.xy);
            float heightMask = smoothstep(_CutCenter.y + _CutParams.w, _CutCenter.y + _CutParams.w + 0.4, positionWS.y);
            float radialMask = 1.0 - smoothstep(_CutParams.z * 0.6, _CutParams.z, side);
            float frontMask = 1.0 - smoothstep(0.2, 0.8, along);
            float amount = _Fade * heightMask * radialMask * frontMask;
            if (_SeeThrough < 0.5) clip(threshold - amount);
            return amount;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #include "FogCommon.hlsl"

            TEXTURE2D(_FogTex);
            SAMPLER(sampler_FogTex);
            TEXTURE2D(_FogRecent);       // CPU fallback: recently in sight, viewer's storey
            TEXTURE2D(_FogMem);          // GPU path: r = seen (smooth edge), g = memory timer, b = recently in sight
            SAMPLER(sampler_FogMem);
            float4 _FogMemParams;        // xy = origin, zw = 1 / size
            float4 _FogParams;   // xy = origin, zw = 1 / size (explored grid, CPU fallback)
            float _FogEnabled;
            float _FogExplored;
            float4 _FogLook;     // x = memory brightness, y = memory desaturation, z = memory wall brightness, w = unseen wall-top outline
            float4 _FogUnseen;   // rgb = never-seen tint, a = never-seen brightness
            float4 _FogHaze;     // rgb = haze colour, a = 1 when unseen/remembered areas are drawn as haze
            float4 _FogHaze2;    // x = remembered detail through the haze, y = never-seen detail

            // CPU fallback (3D eye-height shadows):
            // 0..1 how much of this point is in sight right now (peripheral gives _FogCone2.y).
            // margin: how far (m) past the ray hit distance a surface still counts as in sight.
            float SightAt(float3 positionWS, float margin)
            {
                float2 d = positionWS.xz - _FogEye.xz;
                float dist = length(d);
                float a = atan2(d.y, d.x);

                float hit = FogWallHit(a);
                float aaDist = max(fwidth(dist), 0.01);
                float los = saturate((hit + margin - dist) / aaDist + 0.5);

                // Cone shape, with a thin anti-aliased edge (flashlight look).
                float off = abs(atan2(sin(a - _FogEye.w), cos(a - _FogEye.w)));
                float aaAng = max(fwidth(off), 1e-4) + _FogCone2.z;
                float cone = saturate((_FogCone.x - off) / aaAng + 0.5)
                           * saturate((_FogCone.y - dist) / _FogEdge.x + 0.5);
                float peri = saturate((_FogCone.z - off) / aaAng + 0.5)
                           * saturate((_FogCone.w - dist) / _FogEdge.x + 0.5) * _FogCone2.y;
                float near = saturate((_FogCone2.x - dist) / (aaDist + 0.05) + 0.5);
                return los * max(cone, max(peri, near));
            }

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float2 uv : TEXCOORD0; float2 lmUV : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;   // for blueprint edge lines on box shapes
                float3 scaleOS    : TEXCOORD3;
                float2 uv         : TEXCOORD4;
                float2 lmUV       : TEXCOORD5;   // baked lightmap (static walls, floors, roofs, ground)
                float4 tangentWS  : TEXCOORD6;   // xyz tangent, w sign (normal maps)
            };
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.tangentWS = float4(TransformObjectToWorldDir(i.tangentOS.xyz), i.tangentOS.w * GetOddNegativeScale());
                o.positionOS = i.positionOS.xyz;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.lmUV = i.lmUV * unity_LightmapST.xy + unity_LightmapST.zw;
                o.scaleOS = float3(length(UNITY_MATRIX_M._m00_m10_m20), length(UNITY_MATRIX_M._m01_m11_m21), length(UNITY_MATRIX_M._m02_m12_m22));
                return o;
            }

            float4 _FogBlue;     // rgb = blueprint paper colour, w = 1 blueprint style
            float4 _FogBlue2;    // rgb = line colour, w = map grid strength

            // Blueprint lines: box edges (unit-cube meshes; other shapes get none), plus a 1 m floor grid.
            // Returns 0..1 coverage of the edge line and of the grid separately.
            float2 BlueprintLines(Varyings i, float3 n)
            {
                float edge = 0;
                float3 p = i.positionOS;
                if (all(abs(p) < 0.51))
                {
                    float3 d = (0.5 - abs(p)) * i.scaleOS;          // metres to each pair of faces
                    // On a face one axis is ~0; the edge distance is the smaller of the other two.
                    float3 m = d;
                    float lo = min(m.x, min(m.y, m.z));
                    float hi = max(m.x, max(m.y, m.z));
                    float mid = m.x + m.y + m.z - lo - hi;
                    float w = max(fwidth(mid), 1e-4);
                    edge = 1.0 - saturate((mid - 0.012) / w);      // ~1.5 px line plus 1.2 cm
                }
                float2 g = abs(frac(i.positionWS.xz + 0.5) - 0.5) / max(fwidth(i.positionWS.xz), 1e-4);
                float grid = (1.0 - saturate(min(g.x, g.y) - 0.5)) * step(0.9, n.y) * step(i.positionWS.y, _FogEdge.z + 0.15);   // floors only
                return float2(edge, grid);
            }

            float4 _FogMap2;     // x = how much of the real (dimmed) scene shows through never-seen mist
            float4 _FogMap;      // x = remembered colour kept, y = remembered brightness, z = mist variation, w = 1 tactical map style
            float4 _FogMist;     // rgb = mist colour, a = drift speed
            float4 _FogOutline;  // rgb = remembered wall-top outline colour, a = soft edge width (m)

            float MistHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float MistNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(MistHash(i), MistHash(i + float2(1, 0)), f.x),
                            lerp(MistHash(i + float2(0, 1)), MistHash(i + float2(1, 1)), f.x), f.y);
            }
            // Slowly drifting cloudy mist, 0..1 (two layers moving in different directions).
            float Mist(float2 xz)
            {
                float t = _Time.y * _FogMist.a;
                float a = MistNoise(xz / 5.0 + float2(t, t * 0.4) / 5.0);
                float b = MistNoise(xz / 2.2 - float2(t * 0.6, -t) / 2.2 + 17.3);
                return a * 0.65 + b * 0.35;
            }
            // Line of sight with a soft penumbra at the sides of wall shadows (doorways, corners):
            // the floor-plan test is averaged over three directions about _FogOutline.a apart. Walls
            // still block straight on, so nothing behind a wall lights up. Visual only.
            float FogVisSoft(float2 xz, float aaDist, float aaAng, out float dist, out float off)
            {
                float2 d = xz - _FogEye.xz;
                dist = length(d);
                float a = atan2(d.y, d.x);
                off = abs(atan2(sin(a - _FogEye.w), cos(a - _FogEye.w)));
                float los = FogLos2D(xz, d, dist, a, aaDist);
                if (_FogOutline.a > 0.001 && dist > 0.3)
                {
                    float da = min(_FogOutline.a * 0.5 / dist, 0.25);
                    float2 dl = float2(cos(a - da), sin(a - da)) * dist, dr = float2(cos(a + da), sin(a + da)) * dist;
                    float l = FogLos2D(_FogEye.xz + dl, dl, dist, a - da, aaDist);
                    float r = FogLos2D(_FogEye.xz + dr, dr, dist, a + da, aaDist);
                    los = los * 0.5 + (l + r) * 0.25;
                    los = los * los * (3.0 - 2.0 * los);
                }
                return los * FogShape(dist, off, aaDist, aaAng + _FogCone2.z);
            }

            float4 _Night;   // global (NightMode): x = indirect/baked light dimming, y = snow cover, z = wet ground

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float VNoise(float2 p)
            {
                float2 i0 = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash21(i0), Hash21(i0 + float2(1, 0)), f.x), lerp(Hash21(i0 + float2(0, 1)), Hash21(i0 + 1), f.x), f.y);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float seeFade = ApplyOccluderFade(i.positionWS, i.positionCS);

                float3 n = normalize(i.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlRef = dot(n, light.direction) * 0.5 + 0.5;
                // Reference shading (independent of the lighting) for the grey look of unseen and remembered areas.
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                half smooth = _Smoothness;
                float2 wp = i.positionWS.xz;
                // Grime: dark specks (debris, dirt) and large stains, in world space so tiles don't repeat.
                if (_Grime > 0.001)
                {
                    half specks = saturate((VNoise(wp * 9.0) * 0.55 + VNoise(wp * 37.0) * 0.45 - 0.6) * 7.0);
                    half stains = saturate((VNoise(wp * 0.7 + 13.1) - 0.45) * 2.5);
                    albedo *= 1 - _Grime * (specks * 0.6 + stains * 0.3);
                }
                // Night weather on outdoor ground: snow patches on upward faces, wet shiny ground between them.
                if (_Outdoor > 0.5 && (_Night.y + _Night.z) > 0.001)
                {
                    half up = saturate(n.y * 2 - 1);
                    half cover = VNoise(wp * 0.33) * 0.7 + VNoise(wp * 2.3) * 0.3;
                    half snow = saturate((cover - (1 - _Night.y * 0.55)) * 6.0) * up;
                    albedo = lerp(albedo, half3(0.8, 0.82, 0.86), snow);
                    half wet = (1 - snow) * up * _Night.z * saturate((VNoise(wp * 0.9 + 7.7) - 0.3) * 3.0);
                    albedo *= 1 - wet * 0.45;
                    smooth = lerp(smooth, 0.85, wet);
                }
                half3 refLit = albedo * (0.35 + 0.75 * ndlRef * ndlRef);

                // Real lighting: URP's physically based model (the same BRDF as URP Lit): sun with
                // shadows, room lights with local shadows, baked lightmap or light probes for bounce
                // light, reflection probes, SSAO. Normal maps bend the shading normal only; the fog
                // below keeps using the geometric normal n.
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                float sgn = i.tangentWS.w;
                half3 bitangent = sgn * cross(n, i.tangentWS.xyz);
                half3 nLit = normalize(TransformTangentToWorld(normalTS, half3x3(i.tangentWS.xyz, bitangent, n)));
                if (!all(isfinite(nLit))) nLit = n;

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = nLit;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.normalizedScreenSpaceUV = screenUV;
                #if defined(SHADOWS_SHADOWMASK) && defined(LIGHTMAP_ON)
                inputData.shadowMask = SAMPLE_SHADOWMASK(i.lmUV);   // baked sun shadows of static geometry
                #elif !defined(LIGHTMAP_ON)
                inputData.shadowMask = unity_ProbesOcclusion;
                #else
                inputData.shadowMask = half4(1, 1, 1, 1);
                #endif
                #if defined(LIGHTMAP_ON)
                inputData.bakedGI = SampleLightmap(i.lmUV, float2(0, 0), nLit);
                #else
                inputData.bakedGI = SampleSH(nLit);
                #endif

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = _Metallic;
                surface.smoothness = smooth;
                surface.normalTS = normalTS;
                surface.occlusion = 1 - _Night.x;   // night: the baked daytime bounce and probe light fade out
                surface.alpha = 1;
                half3 lit = UniversalFragmentPBR(inputData, surface).rgb;

                if (_FogEnabled > 0.5 && _FogIgnore < 0.5)
                {
                    half sight, explored;
                    if (_FogVision.y > 0.5)
                    {
                        // Flat (2D) visibility: depends only on the floor-plan position, so every height
                        // at a spot shares one value. Memory comes from the smooth high-res texture.
                        float2 xz = i.positionWS.xz;
                        float dist0 = length(xz - _FogEye.xz);
                        float2 dd = xz - _FogEye.xz;
                        float off0 = abs(atan2(sin(atan2(dd.y, dd.x) - _FogEye.w), cos(atan2(dd.y, dd.x) - _FogEye.w)));
                        float aaD = max(fwidth(dist0), 0.005);
                        float aaA = max(fwidth(off0), 1e-4);
                        float dist, off;
                        if (_FogMap.w > 0.5) sight = FogVisSoft(xz, aaD, aaA, dist, off);
                        else sight = FogVis2D(xz, aaD, aaA, dist, off);
                        float2 muv = (xz - _FogMemParams.xy) * _FogMemParams.zw;
                        half4 mem = SAMPLE_TEXTURE2D(_FogMem, sampler_FogMem, muv);
                        if (any(muv < 0.0) || any(muv > 1.0)) mem = 0;
                        float mW = max(fwidth(mem.r), _FogMap.w > 0.5 ? 0.15 : 0.02);
                        explored = smoothstep(0.5 - mW, 0.5 + mW, mem.r) * saturate(mem.g);
                        // Newly seen ground fades in (mem.a) and ground that just left sight fades out (mem.b),
                        // so turning and crouching never pop or flicker. Visual only.
                        half reveal = mem.a * mem.a * (3.0 - 2.0 * mem.a);
                        sight = max(min(sight, reveal), mem.b * mem.b * (3.0 - 2.0 * mem.b));
                        // The visible area is the normal scene: peripheral vision is shown almost fully lit
                        // (gameplay still uses its lower level).
                        half peri = max(_FogCone2.y, 0.05);
                        sight = saturate(sight / peri) * lerp(0.9, 1.0, saturate((sight - peri) / max(1.0 - peri, 1e-3)));
                    }
                    else
                    {
                        float2 uv = (i.positionWS.xz - _FogParams.xy) * _FogParams.zw;
                        float ex = SAMPLE_TEXTURE2D(_FogTex, sampler_FogTex, uv).r;
                        if (any(uv < 0.0) || any(uv > 1.0)) ex = 0;
                        // Smooth contour of the explored mask instead of visible grid cells.
                        float exW = max(fwidth(ex), 0.04);
                        explored = smoothstep(0.5 - exW, 0.5 + exW, ex);

                        // How far past the ray hit a surface may be and still count as in sight:
                        // - wall faces: a face the rays hit sits right at the hit distance, so only 1.5 cm plus
                        //   one pixel of slack, and only when the face points toward the eye. A larger margin made jambs, wall ends and the far
                        //   side of thin walls glow behind closed doors and corners, worst when standing close.
                        // - raised tops (walls, tall props): the full wall margin, so a top is lit across the
                        //   wall's thickness.
                        // - ground: none, so the ground just outside a wall stays dark.
                        float2 toEye = normalize(_FogEye.xz - i.positionWS.xz + 1e-5);
                        float sideLen = length(n.xz);
                        float eyeDist = length(_FogEye.xz - i.positionWS.xz);
                        float margin = sideLen > 0.3
                            ? step(0.0, dot(n.xz / sideLen, toEye)) * (0.015 + fwidth(eyeDist))
                            : step(_FogEdge.z + 0.5, i.positionWS.y) * _FogEdge.y;
                        sight = SightAt(i.positionWS, margin);
                        // Ground that just left sight fades out over a moment instead of snapping (visual only).
                        half recent = SAMPLE_TEXTURE2D(_FogRecent, sampler_FogTex, uv).r;
                        if (any(uv < 0.0) || any(uv > 1.0)) recent = 0;
                        sight = max(sight, recent * recent * (3.0 - 2.0 * recent));

                    }
                    half f = max(sight, explored * _FogExplored);
                    if (_FogOverride >= 0.0) f = _FogOverride;   // building exterior shown as one piece

                    // Never-seen and remembered areas share one look (grey, walls darker than floors);
                    // only the brightness differs. Wall tops keep an optional faint outline.
                    half grey = dot(refLit, half3(0.299, 0.587, 0.114));
                    half3 dimmed = lerp(refLit, grey.xxx * half3(0.85, 0.9, 1.05), _FogLook.y);
                    dimmed *= lerp(1.0, _FogLook.z, 1.0 - abs(n.y));
                    half3 memory = dimmed * _FogLook.x;
                    half top = step(0.9, n.y) * step(1.5, i.positionWS.y);
                    half3 unseen = _FogUnseen.rgb + dimmed * _FogUnseen.a + top * _FogLook.w * half3(0.875, 0.94, 1.125);
                    if (_FogHaze.a > 0.5)
                    {
                        // Cloudy-day look: a light grey haze; remembered areas show more of the level through it.
                        half3 detail = dimmed * 0.55;   // grey level layout, a bit darker than in sight
                        memory = lerp(_FogHaze.rgb, detail, _FogHaze2.x);
                        unseen = lerp(_FogHaze.rgb, detail, _FogHaze2.y);
                    }

                    if (_FogMap.w > 0.5)
                    {
                        // Tactical map: remembered = faded real colours with light wall-top outlines;
                        // never seen = a dark, slowly drifting mist with only a hint of the layout.
                        half wallSide = 1.0 - abs(n.y);
                        // Remembered: a washed-out, cool daylight version of the scene.
                        half3 faded = lerp(grey.xxx, refLit, _FogMap.x) * _FogMap.y * lerp(1.0, 0.7, wallSide) * half3(0.86, 0.94, 1.1);
                        half wallTop = step(0.9, n.y) * step(_FogEdge.z + 1.2, i.positionWS.y) * step(i.positionWS.y, _FogEdge.z + 2.6) * (1 - _NoOutline); // wall tops of this storey only
                        memory = lerp(faded, _FogOutline.rgb, wallTop * 0.85);
                        half mist = Mist(i.positionWS.xz);
                        half3 mistCol = _FogMist.rgb * (1.0 + _FogMap.z * (mist * 2.0 - 1.0));
                        // Never seen: light daytime haze (darker than remembered); wall caps stay readable.
                        // Daytime haze: a light blue-grey veil with a faint hint of the layout.
                        unseen = lerp(mistCol, dimmed * 0.75, _FogMap2.x);
                        unseen = lerp(unseen, _FogOutline.rgb * 0.75, wallTop * 0.7);
                    }

                    if (_FogBlue.w > 0.5)
                    {
                        // Blueprint: blue paper with light line work. Remembered = clear lines and lighter
                        // tops; never seen = darker paper with faint lines and the grid only.
                        float2 bl = BlueprintLines(i, n);
                        half shade = n.y > 0.9 ? 1.0 : (abs(n.x) > abs(n.z) ? 0.86 : 0.76);   // tops, then two wall sides
                        half wallTop = step(0.9, n.y) * step(_FogEdge.z + 1.2, i.positionWS.y) * step(i.positionWS.y, _FogEdge.z + 2.6) * (1 - _NoOutline);
                        half raised = step(0.9, n.y) * step(_FogEdge.z + 0.25, i.positionWS.y);
                        half3 paper = _FogBlue.rgb * shade * (1.0 + 0.35 * raised);
                        memory = lerp(paper, _FogBlue2.rgb, saturate(max(bl.x * 0.9, wallTop * 0.85) + bl.y * _FogBlue2.w));
                        half3 dark = _FogBlue.rgb * 0.55 * shade;
                        unseen = lerp(dark, _FogBlue2.rgb, saturate(bl.x * 0.18 + wallTop * 0.15 + bl.y * _FogBlue2.w * 0.35));
                    }

                    half e = max(_FogExplored, 0.01);
                    lit = f < e
                        ? lerp(unseen, memory, f / e)
                        : lerp(memory, lit, saturate((f - e) / (1.0 - e)));
                }
                if (_RimColor.a > 0.001)
                {
                    half rim = 1.0 - saturate(dot(n, GetWorldSpaceNormalizeViewDir(i.positionWS)));
                    lit += _RimColor.rgb * (_RimColor.a * rim * rim * rim);
                }
                return half4(lit, _SeeThrough > 0.5 ? 1.0 - seeFade : _BaseColor.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(i.positionOS.xyz);
                float3 nWS = TransformObjectToWorldNormal(i.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 toLight = normalize(_LightPosition - posWS);
                #else
                float3 toLight = _LightDirection;
                #endif
                float4 cs = TransformWorldToHClip(ApplyShadowBias(posWS, nWS, toLight));
                #if UNITY_REVERSED_Z
                cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
                #else
                cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = cs;
                return o;
            }
            // Cut-away storeys and roofs keep casting shadows, so interiors stay shaded under them.
            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                return o;
            }
            half frag(Varyings i) : SV_Target { ApplyOccluderFade(i.positionWS, i.positionCS); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                ApplyOccluderFade(i.positionWS, i.positionCS);
                return half4(normalize(i.normalWS), 0);
            }
            ENDHLSL
        }
        // Lightmap baking: tells the baker each surface's colour so bounced light picks it up.
        Pass
        {
            Name "Meta"
            Tags { "LightMode" = "Meta" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vertMeta
            #pragma fragment fragMeta
            #pragma shader_feature EDITOR_VISUALIZATION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MetaInput.hlsl"
            struct AttributesMeta { float4 positionOS : POSITION; float2 uv0 : TEXCOORD0; float2 uv1 : TEXCOORD1; float2 uv2 : TEXCOORD2; };
            struct VaryingsMeta { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            VaryingsMeta vertMeta(AttributesMeta i)
            {
                VaryingsMeta o;
                o.positionCS = UnityMetaVertexPosition(i.positionOS.xyz, i.uv1, i.uv2, unity_LightmapST, unity_DynamicLightmapST);
                o.uv = TRANSFORM_TEX(i.uv0, _BaseMap);
                return o;
            }
            half4 fragMeta(VaryingsMeta i) : SV_Target
            {
                UnityMetaInput m = (UnityMetaInput)0;
                m.Albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                m.Emission = 0;
                return UnityMetaFragment(m);
            }
            ENDHLSL
        }
    }
}
