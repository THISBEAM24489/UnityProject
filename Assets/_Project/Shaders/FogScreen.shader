// Fog of war as a full-screen pass over the finished (pre post-processing) image, so it works with
// any material: Synty's shader graphs, URP Lit, decals. Drawn by a Full Screen Pass renderer feature
// before transparents (glass, light beams, sound rings and last-seen ghosts draw on top).
//
// Each pixel's world position comes from the depth texture and its normal from the normals texture;
// the in-sight and remembered tests are the same as in Survival/FogLit (FogCommon.hlsl, GPU vision map
// and smooth memory texture from Survival.Fog.FogOfWar). Only the tactical map look is drawn:
// - in sight: the scene unchanged;
// - remembered: a faded, cooler, darker copy of the scene with light wall-top outlines;
// - never seen: a slowly drifting mist with a hint of the layout.
// Off (scene unchanged) unless a FogOfWar with screenSpace on sets _FogScreen.
Shader "Hidden/Survival/FogScreen"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Blend Off Cull Off

        Pass
        {
            Name "FogScreen"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"
            #include "FogCommon.hlsl"

            float _FogScreen;            // 1 = draw the fog
            float _FogClearOn;           // 1 = leave surfaces above _FogClearY inside _FogClearRect unfogged (a roof seen from outside)
            float _FogClearY;
            float4 _FogClearRect;        // xy = min xz, zw = max xz
            float4 _FogScreenLook;       // x = remembered brightness, y = never-seen scene brightness, z = wall-top outline strength, w = wall height above the floor
            TEXTURE2D(_FogMem); SAMPLER(sampler_FogMem);
            float4 _FogMemParams;        // xy = origin, zw = 1 / size
            float _FogExplored;
            float4 _FogMap2;             // x = how much of the dimmed scene shows through never-seen mist
            float4 _FogMap;              // x = remembered colour kept, y = remembered brightness, z = mist variation
            float4 _FogMist;             // rgb = mist colour, a = drift speed
            float4 _FogOutline;          // rgb = wall-top outline colour, a = soft edge width (m)

            float MistHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float MistNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(MistHash(i), MistHash(i + float2(1, 0)), f.x),
                            lerp(MistHash(i + float2(0, 1)), MistHash(i + float2(1, 1)), f.x), f.y);
            }
            float Mist(float2 xz)
            {
                float t = _Time.y * _FogMist.a;
                float a = MistNoise(xz / 5.0 + float2(t, t * 0.4) / 5.0);
                float b = MistNoise(xz / 2.2 - float2(t * 0.6, -t) / 2.2 + 17.3);
                return a * 0.65 + b * 0.35;
            }

            // Flat line of sight as in FogCommon's FogLos2D, with two limits for the screen pass:
            // - a wall seen from this side is lit as a block only through its own thickness (maxBlock m past
            //   where the sight line hits it), so props stuck to its far side (balloons, bunting) stay hidden;
            // - a vertical face turned away from the eye is never lit that way, so the far face of the wall
            //   next to you stays dark like the room behind it.
            float LosScreen(float2 xz, float2 d, float dist, float a, float aaDist, bool solidOk)
            {
                const float maxBlock = 0.45;
                float hit = FogWallHit(a);
                // Surfaces turned toward the eye get 15 cm of slack, so a wall face stays lit behind
                // something thin hanging on it; far faces get none.
                float slack = solidOk ? 0.15 : 0.02;
                float ground = saturate((hit + slack - dist) / aaDist + 0.5);
                if (!solidOk || ground >= 1.0 || dist - hit > maxBlock) return ground;
                if (FogFoot(xz) < 0.4) return ground;
                float2 dir = d / max(dist, 1e-4);
                [unroll] for (int k = 1; k <= 5; k++)
                {
                    float s = hit + (dist - hit) * (k / 6.0);
                    if (FogFoot(_FogEye.xz + dir * s) < 0.4) return ground;
                }
                return 1.0;
            }

            // Line of sight with a soft penumbra at the sides of wall shadows (as in FogLit's tactical map).
            float FogVisSoft(float2 xz, float aaDist, float aaAng, bool solidOk, out float losOut)
            {
                float2 d = xz - _FogEye.xz;
                float dist = length(d);
                float a = atan2(d.y, d.x);
                float off = abs(atan2(sin(a - _FogEye.w), cos(a - _FogEye.w)));
                float los = LosScreen(xz, d, dist, a, aaDist, solidOk);
                if (_FogOutline.a > 0.001 && dist > 0.3)
                {
                    float da = min(_FogOutline.a * 0.5 / dist, 0.25);
                    float2 dl = float2(cos(a - da), sin(a - da)) * dist, dr = float2(cos(a + da), sin(a + da)) * dist;
                    float l = LosScreen(_FogEye.xz + dl, dl, dist, a - da, aaDist, solidOk);
                    float r = LosScreen(_FogEye.xz + dr, dr, dist, a + da, aaDist, solidOk);
                    los = los * 0.5 + (l + r) * 0.25;
                    los = los * los * (3.0 - 2.0 * los);
                }
                losOut = los;
                return los * FogShape(dist, off, aaDist, aaAng + _FogCone2.z);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                if (_FogScreen < 0.5) return col;

                float depth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                bool sky = depth <= 1e-6;
                #else
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                bool sky = depth >= 1.0 - 1e-6;
                #endif
                float3 pos = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float3 nRaw = SampleSceneNormals(uv);
                float3 n = dot(nRaw, nRaw) > 1e-4 ? normalize(nRaw) : float3(0, 1, 0);   // background has no normal
                float2 xz = pos.xz;
                if (_FogClearOn > 0.5 && !sky && pos.y > _FogClearY && all(xz >= _FogClearRect.xy) && all(xz <= _FogClearRect.zw))
                    return col;   // the building's roof from outside: shown as it is

                // In sight now (flat 2D visibility, as in FogLit's GPU path).
                float2 dd = xz - _FogEye.xz;
                float dist0 = length(dd);
                float off0 = abs(atan2(sin(atan2(dd.y, dd.x) - _FogEye.w), cos(atan2(dd.y, dd.x) - _FogEye.w)));
                float aaD = clamp(fwidth(dist0), 0.005, 0.08);   // capped: depth edges make the derivative jump
                float aaA = clamp(fwidth(off0), 1e-4, 0.05);
                // Tops and faces turned toward the eye may be lit across a wall's thickness; far faces may not.
                float2 toEye = _FogEye.xz - xz;
                bool solidOk = n.y > 0.7 || dot(n.xz, toEye) > 0.0;
                float los = 0;
                half sight = sky ? 0 : FogVisSoft(xz, aaD, aaA, solidOk, los);

                // Remembered, from the smooth memory texture; newly seen ground fades in, ground leaving sight fades out.
                float2 muv = (xz - _FogMemParams.xy) * _FogMemParams.zw;
                half4 mem = SAMPLE_TEXTURE2D_LOD(_FogMem, sampler_FogMem, muv, 0);
                if (sky || any(muv < 0.0) || any(muv > 1.0)) mem = 0;
                half explored = smoothstep(0.35, 0.65, mem.r) * saturate(mem.g);
                half reveal = mem.a * mem.a * (3.0 - 2.0 * mem.a);
                // The fade-out after leaving sight comes from the memory texture, which lights whole wall
                // outlines; it only applies where the line of sight is open, so far wall faces and props
                // behind a wall never borrow it (turning still fades smoothly).
                sight = max(min(sight, reveal), min(mem.b * mem.b * (3.0 - 2.0 * mem.b), los));
                half peri = max(_FogCone2.y, 0.05);
                sight = saturate(sight / peri) * lerp(0.9, 1.0, saturate((sight - peri) / max(1.0 - peri, 1e-3)));

                half e = max(_FogExplored, 0.01);
                half f = max(sight, explored * e);
                if (f >= 0.999) return col;

                half3 scene = col.rgb;
                half grey = dot(scene, half3(0.299, 0.587, 0.114));
                half wallSide = 1.0 - abs(n.y);
                half wallTop = sky ? 0 : step(0.9, n.y) * step(_FogEdge.z + 1.2, pos.y) * step(pos.y, _FogEdge.z + _FogScreenLook.w + 0.3);

                // Remembered: faded colours, a little cooler and darker, walls darker than floors, light wall-top outlines.
                half3 faded = lerp(grey.xxx, scene, _FogMap.x) * _FogScreenLook.x * lerp(1.0, 0.7, wallSide) * half3(0.86, 0.94, 1.1);
                half3 memory = lerp(faded, _FogOutline.rgb, wallTop * _FogScreenLook.z);

                // Never seen: drifting mist with a hint of the layout; wall caps stay faintly readable.
                half mist = sky ? 0.5 : Mist(xz);
                half3 mistCol = _FogMist.rgb * (1.0 + _FogMap.z * (mist * 2.0 - 1.0));
                half3 unseen = lerp(mistCol, grey.xxx * half3(0.86, 0.94, 1.1) * _FogScreenLook.y, _FogMap2.x);
                unseen = lerp(unseen, _FogOutline.rgb * 0.6, wallTop * _FogScreenLook.z * 0.5);

                half3 o = f < e ? lerp(unseen, memory, f / e) : lerp(memory, scene, saturate((f - e) / (1.0 - e)));
                if (any(!isfinite(o))) return col;   // never let a bad sample reach bloom
                return half4(max(o, 0), col.a);
            }
            ENDHLSL
        }
    }
}
