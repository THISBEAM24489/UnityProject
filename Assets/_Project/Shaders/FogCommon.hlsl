// Shared fog-of-war visibility (Survival.Fog.FogOfWar). Included by FogLit and FogVision.
//
// Flat (2D) visibility, as in top-down tactical games: whether a spot is in sight depends only on
// its position on the floor plan, never on its height, so a floor spot and everything above it share
// one value and walls never show slanted shadows. The floor is visible up to the nearest wall
// (vision map); a wall the eye looks at is lit as one solid block, found with the top-down outline map.
#ifndef SURVIVAL_FOG_COMMON_INCLUDED
#define SURVIVAL_FOG_COMMON_INCLUDED

TEXTURE2D_FLOAT(_FogRays);
TEXTURE2D_FLOAT(_FogFaces);  // vision map: 4 faces x N, horizontal distance to the nearest wall
TEXTURE2D(_FogFoot);         // top-down outline of everything that blocks sight (1 inside)
SAMPLER(sampler_FogFoot);
float4 _FogVision;     // x = face resolution, y = 1 when the GPU vision map is used, z = max range
float4 _FogFootParams; // xy = origin, zw = 1 / size
float4 _FogEye;        // xyz = eye position, w = facing angle (radians, atan2(z, x))
float4 _FogCone;       // x = half cone (rad), y = cone range, z = half peripheral (rad), w = peripheral range
float4 _FogCone2;      // x = awareness radius, y = peripheral level, z = cone edge width (rad), w = ray count
float4 _FogEdge;       // x = range edge width (m), y = wall margin (m), z = viewer floor height

// Distance to the nearest wall at eye height in direction a (atan2(z, x)).
float FogWallHit(float a)
{
    if (_FogVision.y > 0.5)
    {
        float q = round(a / (0.5 * PI));
        float th = a - q * 0.5 * PI;
        q = q < 0 ? q + 4 : (q >= 4 ? q - 4 : q);
        float res = _FogVision.x;
        float u = (tan(th) * 0.5 + 0.5) * res - 0.5;
        float i0 = clamp(floor(u), 0, res - 1);
        float i1 = min(i0 + 1, res - 1);
        float t = saturate(u - i0);
        float h0 = min(LOAD_TEXTURE2D(_FogFaces, int2(q * res + i0, 0)).r, _FogVision.z);
        float h1 = min(LOAD_TEXTURE2D(_FogFaces, int2(q * res + i1, 0)).r, _FogVision.z);
        return abs(h0 - h1) > 0.25 ? (t < 0.5 ? h0 : h1) : lerp(h0, h1, t); // no wedge past corners
    }
    float n = _FogCone2.w;
    float u2 = (a + PI) / (2.0 * PI) * n - 0.5;
    float r0 = floor(u2);
    float t2 = u2 - r0;
    r0 = r0 < 0 ? r0 + n : r0;
    float r1 = r0 + 1 >= n ? 0 : r0 + 1;
    float g0 = LOAD_TEXTURE2D(_FogRays, int2(r0, 0)).r, g1 = LOAD_TEXTURE2D(_FogRays, int2(r1, 0)).r;
    return abs(g0 - g1) > 0.25 ? (t2 < 0.5 ? g0 : g1) : lerp(g0, g1, t2);
}

// Vision shape: main cone, dimmer peripheral, close awareness circle. off = angle from facing.
float FogShape(float dist, float off, float aaDist, float aaAng)
{
    float cone = saturate((_FogCone.x - off) / aaAng + 0.5) * saturate((_FogCone.y - dist) / _FogEdge.x + 0.5);
    float peri = saturate((_FogCone.z - off) / aaAng + 0.5) * saturate((_FogCone.w - dist) / _FogEdge.x + 0.5) * _FogCone2.y;
    float near = saturate((_FogCone2.x - dist) / (aaDist + 0.05) + 0.5);
    return max(cone, max(peri, near));
}

float FogFoot(float2 xz)
{
    float2 uv = (xz - _FogFootParams.xy) * _FogFootParams.zw;
    return SAMPLE_TEXTURE2D_LOD(_FogFoot, sampler_FogFoot, uv, 0).r;
}

// Flat line of sight: floor up to the wall; past it only the wall itself, as long as the way back
// to where the sight line hit it stays inside the wall's outline (so the next wall stays dark).
float FogLos2D(float2 xz, float2 d, float dist, float a, float aaDist)
{
    float hit = FogWallHit(a);
    float ground = saturate((hit + 0.02 - dist) / aaDist + 0.5);
    if (ground >= 1.0 || dist - hit > 1.5) return ground;
    if (FogFoot(xz) < 0.4) return ground;
    float2 dir = d / max(dist, 1e-4);
    [unroll] for (int k = 1; k <= 5; k++)
    {
        float s = hit + (dist - hit) * (k / 6.0);
        if (FogFoot(_FogEye.xz + dir * s) < 0.4) return ground;
    }
    return 1.0;
}

// 0..1 in sight at a floor-plan position (peripheral gives _FogCone2.y).
float FogVis2D(float2 xz, float aaDist, float aaAngExtra, out float dist, out float off)
{
    float2 d = xz - _FogEye.xz;
    dist = length(d);
    float a = atan2(d.y, d.x);
    off = abs(atan2(sin(a - _FogEye.w), cos(a - _FogEye.w)));
    float los = FogLos2D(xz, d, dist, a, aaDist);
    return los * FogShape(dist, off, aaDist, aaAngExtra + _FogCone2.z);
}
#endif
