// Buildings and props: a real material projected in world space (the kit has no consistent UVs for it),
// tinted per material and varied per object.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "RedlinePBR.hlsl"

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
TEXTURE2D(_RoughMap); SAMPLER(sampler_RoughMap);
float4 _BaseColor, _Glow;
float _Tile, _Smoothness, _Metallic, _NormalStrength, _Variation, _Recolour, _Detail, _NightGlow;

void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS)
{
    normalWS = TransformObjectToWorldNormal(input.normalOS);
}

float RedlineSmoothness(Varyings input)
{
    float3 p = input.positionWS / _Tile;
    float3 w = TriplanarWeights(normalize(input.normalWS));
    return saturate((1.0 - TRIPLANAR(_RoughMap, sampler_RoughMap, p, w).r) * _Smoothness);
}

void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS)
{
    float3 p = input.positionWS / _Tile;
    float3 n = normalize(input.normalWS);
    float3 w = TriplanarWeights(n);
    float3 map = TRIPLANAR(_BaseMap, sampler_BaseMap, p, w).rgb;

    // Recolour keeps the grain of the photograph and replaces its hue with the material colour.
    float average = max(dot(SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, float2(0.5, 0.5), 11).rgb, 0.333), 0.02);
    float grain = lerp(1.0, dot(map, 0.333) / average, _Detail);
    float3 albedo = lerp(map, grain.xxx, _Recolour) * _BaseColor.rgb;

    float h = Hash21(floor(input.originWS.xz * 0.37));
    albedo *= 1.0 + (h - 0.5) * _Variation;
    albedo *= lerp(float3(1, 1, 1), float3(1.05, 1.0, 0.93), Hash21(input.originWS.xz * 0.11) * _Variation * 3.0);

    // Rain streaks and grime near the ground of upright faces.
    float streak = ValueNoise(float2((input.positionWS.x + input.positionWS.z) * 1.3, input.positionWS.y * 0.12));
    albedo *= 1.0 - smoothstep(0.55, 0.85, streak) * 0.16 * saturate(1.0 - abs(n.y) * 2.0);

    normalWS = TriplanarNormal(TEXTURE2D_ARGS(_BumpMap, sampler_BumpMap), p, n, w, _NormalStrength);
    surface.albedo = albedo;
    surface.smoothness = RedlineSmoothness(input);
    surface.metallic = _Metallic;
    surface.emission = _Glow.rgb * lerp(_NightGlow > 0.5 ? 0.0 : 1.0, 1.0, _RL_Night);
}
