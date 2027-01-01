// Leaves and bark of the kit's trees and bushes: wind, colour that differs from tree to tree,
// light through the leaves, and no glossy sky rim on the leaf cards.
#define _ENVIRONMENTREFLECTIONS_OFF
#define REDLINE_CLIP
#define REDLINE_NO_FLIP
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "RedlinePBR.hlsl"

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
float4 _BaseColor;
float _Cutoff, _Sway, _Flutter, _Translucency, _Variation, _Grooves;

void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS)
{
    normalWS = TransformObjectToWorldNormal(input.normalOS);
    float3 origin = TransformObjectToWorld(float3(0, 0, 0));
    positionWS += WindOffset(positionWS, origin, _Sway);
    float t = _Time.y * 5.0 + dot(positionWS, float3(2.1, 1.3, 1.7));
    positionWS += float3(sin(t), sin(t * 1.31) * 0.6, cos(t * 0.87)) * (_Flutter * _RL_Wind.z * 0.25);
}

void RedlineClip(Varyings input)
{
    clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a - _Cutoff);
}

float RedlineSmoothness(Varyings input) { return 0.05; }

void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS)
{
    float3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb * _BaseColor.rgb;
    float h = Hash21(floor(input.originWS.xz * 0.61));
    float h2 = Hash21(floor(input.originWS.xz * 0.43) + 7.0);
    albedo *= lerp(float3(1, 1, 1), lerp(float3(1.18, 1.06, 0.72), float3(0.82, 0.98, 1.04), h), _Variation);
    albedo *= 1.0 + (h2 - 0.5) * _Variation * 0.8;
    // Clumps of darker and lighter foliage within one crown.
    float clump = ValueNoise(input.positionWS.xz * 1.1 + input.positionWS.y * 0.9);
    albedo *= 1.0 + (clump - 0.5) * _Variation * 0.9;
    // Deep furrows and mossy foot for bark.
    float groove = ValueNoise(float2((input.positionWS.x - input.positionWS.z) * 16.0, input.positionWS.y * 2.5));
    albedo *= 1.0 - _Grooves * smoothstep(0.45, 0.8, groove) * 0.55;

    // Leaf cards are lit as parts of a rounded crown rather than as flat boards.
    normalWS = normalize(lerp(input.normalWS, float3(0, 1, 0), 0.35 * step(0.5, _Translucency)));

    Light sun = GetMainLight();
    float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
    float through = pow(saturate(dot(view, -sun.direction)), 3.0) * 0.6 + saturate(-dot(normalWS, sun.direction)) * 0.25;
    surface.emission = albedo * float3(1.1, 1.15, 0.6) * sun.color * through * _Translucency * 0.35;
    surface.albedo = albedo;
    surface.smoothness = 0.05;
    surface.occlusion = lerp(0.75, 1.0, saturate((input.positionWS.y - input.originWS.y) * 0.25));
}
