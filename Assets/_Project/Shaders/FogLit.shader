// Greybox surface shader for the interior demo (URP).
// - Simple half-lambert main light + flat ambient (no baking needed).
// - Fog of war: samples the global _FogTex written by Survival.Fog.FogOfWar using world XZ.
//   0 = never seen (near black), _FogExplored = remembered (dim, desaturated), 1 = in sight.
// - Wall cut-away: geometry above _CutParams.w near the player, on the camera side, is clipped
//   so tall walls never hide the player (driven by Survival.CameraRig.IsoCameraFollow).
Shader "Survival/FogLit"
{
    Properties
    {
        _BaseColor ("Color", Color) = (0.75, 0.75, 0.75, 1)
        [Toggle] _NoCut ("Ignore cut-away", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float _NoCut;
        CBUFFER_END

        float _CutEnabled;
        float4 _CutCenter;   // xyz = player position
        float4 _CutParams;   // xy = camera forward (XZ, normalized), z = radius, w = height

        void ApplyCutAway(float3 positionWS)
        {
            if (_CutEnabled > 0.5 && _NoCut < 0.5 && positionWS.y > _CutCenter.y + _CutParams.w)
            {
                float2 d = positionWS.xz - _CutCenter.xz;
                float along = dot(d, _CutParams.xy);           // < 0 means between camera and player
                float2 side = d - along * _CutParams.xy;
                if (along < 0.4 && along > -_CutParams.z * 2.0 && length(side) < _CutParams.z)
                    clip(-1);
            }
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_FogTex);
            SAMPLER(sampler_FogTex);
            float4 _FogParams;   // xy = origin, zw = 1 / size
            float _FogEnabled;
            float _FogExplored;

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
                ApplyCutAway(i.positionWS);

                float3 n = normalize(i.normalWS);
                Light light = GetMainLight();
                half ndl = dot(n, light.direction) * 0.5 + 0.5;
                half3 lit = _BaseColor.rgb * (0.35 + 0.75 * ndl * ndl * light.color);

                if (_FogEnabled > 0.5)
                {
                    float2 uv = (i.positionWS.xz - _FogParams.xy) * _FogParams.zw;
                    half f = SAMPLE_TEXTURE2D(_FogTex, sampler_FogTex, uv).r;
                    if (any(uv < 0.0) || any(uv > 1.0)) f = 0;

                    // Wall tops keep a faint outline so the floor plan stays readable.
                    half top = step(0.9, n.y) * step(1.5, i.positionWS.y);
                    half3 unseen = half3(0.015, 0.016, 0.022) + top * half3(0.07, 0.075, 0.09);
                    half grey = dot(lit, half3(0.299, 0.587, 0.114));
                    half3 memory = lerp(lit, grey.xxx * half3(0.85, 0.9, 1.05), 0.7) * 0.32;

                    half e = max(_FogExplored, 0.01);
                    lit = f < e
                        ? lerp(unseen, memory, f / e)
                        : lerp(memory, lit, saturate((f - e) / (1.0 - e)));
                }
                return half4(lit, 1);
            }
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
            half frag(Varyings i) : SV_Target { ApplyCutAway(i.positionWS); return 0; }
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
                ApplyCutAway(i.positionWS);
                return half4(normalize(i.normalWS), 0);
            }
            ENDHLSL
        }
    }
}
