// Greybox surface shader for the interior demo (URP).
// - Ambient probe + main light (moon) + additional lights (the flashlight) with real shadows.
//   Unseen and remembered areas use a fixed reference shading instead, so they stay readable at night.
// - Fog of war (data from Survival.Fog.FogOfWar):
//   * In sight is computed per pixel from the ray hit distances (_FogRays) and the vision cone,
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_FogTex);
            SAMPLER(sampler_FogTex);
            TEXTURE2D_FLOAT(_FogRays);
            float4 _FogParams;   // xy = origin, zw = 1 / size (explored grid)
            float _FogEnabled;
            float _FogExplored;
            float4 _FogEye;      // xyz = eye position, w = facing angle (radians, atan2(z, x))
            float4 _FogCone;     // x = half cone (rad), y = cone range, z = half peripheral (rad), w = peripheral range
            float4 _FogCone2;    // x = awareness radius, y = peripheral level, z = cone edge width (rad), w = ray count
            float4 _FogEdge;     // x = range edge width (m), y = wall margin (m), z = viewer floor height
            float4 _FogLook;     // x = memory brightness, y = memory desaturation, z = memory wall brightness, w = unseen wall-top outline
            float4 _FogUnseen;   // rgb = never-seen tint, a = never-seen brightness
            float4 _FogTint;     // rgb = colour of unseen and remembered areas (cold blue-grey)

            // 0..1 how much of this point is in sight right now (peripheral gives _FogCone2.y).
            // margin: how far (m) past the ray hit distance a surface still counts as in sight.
            float SightAt(float3 positionWS, float margin)
            {
                float2 d = positionWS.xz - _FogEye.xz;
                float dist = length(d);
                float a = atan2(d.y, d.x);

                // Line of sight: interpolate the two nearest ray hit distances.
                float n = _FogCone2.w;
                float u = (a + PI) / (2.0 * PI) * n - 0.5;
                float r0 = floor(u);
                float t = u - r0;
                r0 = r0 < 0 ? r0 + n : r0;
                float r1 = r0 + 1 >= n ? 0 : r0 + 1;
                float hit = lerp(LOAD_TEXTURE2D(_FogRays, int2(r0, 0)).r, LOAD_TEXTURE2D(_FogRays, int2(r1, 0)).r, t);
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
                Light light = GetMainLight();
                half ndl = dot(n, light.direction) * 0.5 + 0.5;
                // Reference shading (light-independent) for the grey look of unseen and remembered areas.
                half3 refLit = _BaseColor.rgb * (0.35 + 0.75 * ndl * ndl);
                // Real lighting: ambient probe + moon + additional lights (flashlight) with their shadows.
                half3 incoming = SampleSH(n) + light.color * ndl * ndl;
                #if defined(_ADDITIONAL_LIGHTS) || defined(_FORWARD_PLUS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    incoming += l.color * (l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction)));
                LIGHT_LOOP_END
                #endif
                half3 lit = _BaseColor.rgb * incoming;

                if (_FogEnabled > 0.5)
                {
                    float2 uv = (i.positionWS.xz - _FogParams.xy) * _FogParams.zw;
                    float ex = SAMPLE_TEXTURE2D(_FogTex, sampler_FogTex, uv).r;
                    if (any(uv < 0.0) || any(uv > 1.0)) ex = 0;
                    // Smooth contour of the explored mask instead of visible grid cells.
                    float exW = max(fwidth(ex), 0.04);
                    float explored = smoothstep(0.5 - exW, 0.5 + exW, ex);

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
                    half sight = SightAt(i.positionWS, margin);
                    half f = max(sight, explored * _FogExplored);

                    // Never-seen and remembered areas share one look (grey, walls darker than floors);
                    // only the brightness differs. Wall tops keep an optional faint outline.
                    half grey = dot(refLit, half3(0.299, 0.587, 0.114));
                    half3 dimmed = lerp(refLit, grey.xxx * _FogTint.rgb, _FogLook.y);
                    dimmed *= lerp(1.0, _FogLook.z, 1.0 - abs(n.y));
                    half3 memory = dimmed * _FogLook.x;
                    half top = step(0.9, n.y) * step(1.5, i.positionWS.y);
                    half3 unseen = _FogUnseen.rgb + dimmed * _FogUnseen.a + top * _FogLook.w * half3(0.875, 0.94, 1.125);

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
            half4 frag(Varyings i) : SV_Target { clip(0.5 - _Dissolve); return 0; }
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
