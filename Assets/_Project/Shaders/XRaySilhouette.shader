// Outline of a character drawn only where something hides it (depth test Greater), so the player
// stays readable behind walls and furniture. Used as a second material on the player's body.
// Also used, with other settings, for last-seen enemy ghosts and for sound ripples drawn on top.
Shader "Survival/XRaySilhouette"
{
    Properties
    {
        _Color ("Colour (a = strength)", Color) = (0.45, 0.75, 1, 0.75)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Z test (Greater = only where hidden; LessEqual = ghost)", Float) = 5
        _Fill ("Inner fill (0 = rim only)", Range(0, 1)) = 0.25
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+50" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "XRay"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZTest [_ZTest]
            ZWrite Off
            Cull Back
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Fill;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.viewWS = GetWorldSpaceNormalizeViewDir(p.positionWS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half rim = 1.0 - saturate(dot(normalize(i.normalWS), normalize(i.viewWS)));
                half a = _Fill >= 0.999 ? _Color.a : _Color.a * (_Fill + (1.0 - _Fill) * rim * rim);   // fill 1 = flat (lines without normals)
                return half4(_Color.rgb, a);
            }
            ENDHLSL
        }
    }
}
