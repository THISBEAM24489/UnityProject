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

        // Pass 1: top-down outline of the same shapes (1 inside), over the fog's world rectangle.
        Pass
        {
            Name "Footprint"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 _FogFootParams;
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 vert(Attributes i) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                float2 uv = (ws.xz - _FogFootParams.xy) * _FogFootParams.zw;
                #if UNITY_UV_STARTS_AT_TOP
                    return float4(uv.x * 2 - 1, 1 - uv.y * 2, 0.5, 1);
                #else
                    return float4(uv.x * 2 - 1, uv.y * 2 - 1, 0.5, 1);
                #endif
            }
            half frag() : SV_Target { return 1; }
            ENDHLSL
        }

        // Pass 2: remembered area, one full-texture pass per storey (ping-pong).
        Pass
        {
            Name "Memory"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "FogCommon.hlsl"
            TEXTURE2D(_FogMemPrev);
            float4 _FogMemParams; // xy = origin, zw = 1 / size
            float _FogMemTexel;   // metres per texel
            float4 _MemPass;      // x = timer decay, y = recent decay, z = timer value when seen, w = 1 on the viewer's storey
            float4 _MemPass2;     // x = reveal step (dt / reveal time)
            float4 vert(uint id : SV_VertexID) : SV_POSITION
            {
                float2 p = float2((id << 1) & 2, id & 2);
                return float4(p * 2 - 1, 0.5, 1);
            }
            half4 frag(float4 pos : SV_POSITION) : SV_Target
            {
                int2 px = int2(pos.xy);
                float4 m = LOAD_TEXTURE2D(_FogMemPrev, px);
                float g = m.g - _MemPass.x;
                float r = g > 0 ? m.r : 0;
                g = max(g, 0);
                float b = max(m.b - _MemPass.y, 0);
                float a = 0;                                  // a = reveal ramp: 0 -> 1 after coming into sight
                if (_MemPass.w > 0.5)
                {
                    float2 xz = _FogMemParams.xy + (px + 0.5) * _FogMemTexel;
                    float dist, off;
                    float s = FogVis2D(xz, _FogMemTexel, 1e-3, dist, off);
                    float cov = saturate((s - 0.2) / 0.2);   // anti-aliased "seen" edge
                    r = max(r, cov);
                    if (cov > 0.5) g = _MemPass.z;
                    b = max(b, s);
                    a = s > 0.2 ? min(1, m.a + _MemPass2.x) : 0;
                }
                return half4(r, g, b, a);
            }
            ENDHLSL
        }
    }
}
