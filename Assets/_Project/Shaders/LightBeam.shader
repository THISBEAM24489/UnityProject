// Soft additive light shaft for LightBeam.cs: fades with distance from the source, toward the silhouette
// edges, and where the beam meets the scene (depth fade), with slow drifting dust noise.
Shader "Survival/LightBeam"
{
    Properties
    {
        _BeamColor ("Colour", Color) = (1,1,1,1)
        _SoftDepth ("Depth fade distance", Float) = 0.6
        _EdgePower ("Edge softness", Float) = 2.4
        _LengthPower ("Length falloff", Float) = 1.4
        _Dust ("Dust amount", Range(0,1)) = 0.35
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Name "Beam"
            Blend One One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BeamColor;
                float _SoftDepth, _EdgePower, _LengthPower, _Dust;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; float2 uv : TEXCOORD2; float4 screenPos : TEXCOORD3; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv; o.screenPos = ComputeScreenPos(p.positionCS);
                return o;
            }

            float hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float noise3(float3 x)
            {
                float3 i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash(i), hash(i + float3(1,0,0)), f.x), lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x), lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            half4 frag (Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 N = normalize(i.normalWS) * (front ? 1 : -1);
                float edge = pow(saturate(abs(dot(N, V))), _EdgePower);
                float along = pow(saturate(1.0 - i.uv.y), _LengthPower) * saturate(i.uv.y * 12.0);

                float2 suv = i.screenPos.xy / i.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                float fragEye = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                if (unity_OrthoParams.w > 0.5)
                {
                    // Orthographic: depth is linear between the clip planes.
                    float raw = SampleSceneDepth(suv);
                    #if UNITY_REVERSED_Z
                        raw = 1.0 - raw;
                    #endif
                    float fz = i.positionCS.z;
                    #if UNITY_REVERSED_Z
                        fz = 1.0 - fz;
                    #endif
                    sceneEye = lerp(_ProjectionParams.y, _ProjectionParams.z, raw);
                    fragEye = lerp(_ProjectionParams.y, _ProjectionParams.z, fz);
                }
                float soft = saturate((sceneEye - fragEye) / _SoftDepth);

                float dust = lerp(1.0, 0.55 + 0.9 * noise3(i.positionWS * 2.2 + float3(0, _Time.y * 0.15, _Time.y * 0.08)), _Dust);
                float a = edge * along * soft * dust * 0.5;
                return half4(_BeamColor.rgb * a, 0);
            }
            ENDHLSL
        }
    }
}
