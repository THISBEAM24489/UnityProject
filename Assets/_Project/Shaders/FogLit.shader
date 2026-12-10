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
        [Toggle] _NoCut ("Never fade", Float) = 0
        [HideInInspector] _Fade ("Occluder fade", Range(0, 1)) = 0
        [HideInInspector] _Dissolve ("Storey dissolve", Range(0, 1)) = 0
        [HideInInspector] _FogOverride ("Building exterior fog (-1 = per pixel)", Float) = -1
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
            float _NoCut;
            float _Fade;         // 0..1, set per renderer by OccluderFader when it hides the player
            float _Dissolve;     // 0..1, set per renderer by LevelVisibility when a storey or roof is cut away
            float _FogOverride;  // >= 0: whole-building exterior value from BuildingExterior (1 lit, 0.3 remembered, 0 dark)
        CBUFFER_END

        float _CutEnabled;
        float4 _CutCenter;   // xyz = player position
        float4 _CutParams;   // xy = camera forward (XZ, normalized), z = fade radius, w = keep height

        // Soft see-through for occluders: a screen-space dither removes a growing share of pixels
        // near the player, so the wall reads as a ghost instead of being cut with a hard edge.
        void ApplyOccluderFade(float3 positionWS, float4 positionCS)
        {
            const float bayer[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            uint2 px = uint2(positionCS.xy) % 4;
            float threshold = (bayer[px.y * 4 + px.x] + 0.5) / 16.0;
            clip(threshold - _Dissolve - 1e-4 + step(_Dissolve, 0.0)); // storey cut-away (dithered dissolve)
            if (_CutEnabled < 0.5 || _NoCut > 0.5 || _Fade <= 0.001) return;

            float2 d = positionWS.xz - _CutCenter.xz;
            float along = dot(d, _CutParams.xy);              // < 0 = camera side of the player
            float side = length(d - along * _CutParams.xy);
            float heightMask = smoothstep(_CutCenter.y + _CutParams.w, _CutCenter.y + _CutParams.w + 0.4, positionWS.y);
            float radialMask = 1.0 - smoothstep(_CutParams.z * 0.6, _CutParams.z, side);
            float frontMask = 1.0 - smoothstep(0.2, 0.8, along);
            float amount = _Fade * heightMask * radialMask * frontMask;
            clip(threshold - amount);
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

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
            };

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

                float3 n = normalize(i.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlRef = dot(n, light.direction) * 0.5 + 0.5;
                // Reference shading (independent of the lighting) for the grey look of unseen and remembered areas.
                half3 refLit = _BaseColor.rgb * (0.35 + 0.75 * ndlRef * ndlRef);

                // Real lighting: sky ambient + sun (with shadows) + room lights (with local shadows).
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                half aoDirect = 1, aoIndirect = 1;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(screenUV);
                aoDirect = ao.directAmbientOcclusion; aoIndirect = ao.indirectAmbientOcclusion;
                #endif
                half ndl = saturate(dot(n, light.direction));
                half3 incoming = SampleSH(n) * aoIndirect
                               + light.color * (ndl * light.shadowAttenuation * light.distanceAttenuation * aoDirect);
                #if defined(_ADDITIONAL_LIGHTS) || defined(_FORWARD_PLUS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = screenUV;
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    incoming += l.color * (l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction)) * aoDirect);
                LIGHT_LOOP_END
                #endif
                half3 lit = _BaseColor.rgb * incoming;

                if (_FogEnabled > 0.5)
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
                        sight = FogVis2D(xz, aaD, aaA, dist, off);
                        float2 muv = (xz - _FogMemParams.xy) * _FogMemParams.zw;
                        half4 mem = SAMPLE_TEXTURE2D(_FogMem, sampler_FogMem, muv);
                        if (any(muv < 0.0) || any(muv > 1.0)) mem = 0;
                        float mW = max(fwidth(mem.r), 0.02);
                        explored = smoothstep(0.5 - mW, 0.5 + mW, mem.r) * saturate(mem.g);
                        // Ground that just left sight fades out over a moment (visual only).
                        sight = max(sight, mem.b * mem.b * (3.0 - 2.0 * mem.b));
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

                    half e = max(_FogExplored, 0.01);
                    lit = f < e
                        ? lerp(unseen, memory, f / e)
                        : lerp(memory, lit, saturate((f - e) / (1.0 - e)));
                }
                return half4(lit, _BaseColor.a);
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
    }
}
