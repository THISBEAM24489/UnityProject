// Vision map for Survival.Fog.FogOfWar ("vision shadow map").
// Draws occluder collider shapes as seen from the viewer's eye into a 1-pixel-high slice at eye
// height: four 90° faces side by side, each pixel holding the horizontal distance to the nearest
// wall in that direction. Clip space is built by hand: x = tan(angle within the face), a near-flat
// vertical slice around eye height, and an infinite projection so the depth test keeps the nearest wall.
Shader "Hidden/Survival/FogVision"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 _VisEye;    // xyz = eye position
            float4 _VisFace;   // xy = face direction (XZ)

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                float3 d = ws - _VisEye.xyz;
                float along = d.x * _VisFace.x + d.z * _VisFace.y;   // forward
                float side = -d.x * _VisFace.y + d.z * _VisFace.x;   // counter-clockwise
                const float nearPlane = 0.02;
                #if UNITY_REVERSED_Z
                    float z = nearPlane;                 // depth = near / w: 1 at near, 0 at infinity
                #else
                    float z = along - 2.0 * nearPlane;   // depth = 1 - 2 near / w
                #endif
                o.positionCS = float4(side, d.y * 200.0, z, along);
                o.positionWS = ws;
                return o;
            }

            float frag(Varyings i) : SV_Target
            {
                return length(i.positionWS.xz - _VisEye.xz);
            }
            ENDHLSL
        }
    }
}
