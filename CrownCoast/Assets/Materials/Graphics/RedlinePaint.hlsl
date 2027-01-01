// Road markings: paint with worn and chipped areas.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "RedlinePBR.hlsl"

float4 _BaseColor;
float _Wear;

void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS)
{
    normalWS = TransformObjectToWorldNormal(input.normalOS);
}

float RedlineSmoothness(Varyings input) { return lerp(0.3, 0.75, _RL_Wetness); }

void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS)
{
    float2 p = input.positionWS.xz;
    float grain = ValueNoise(p * 38.0);
    float worn = ValueNoise(p * 0.7) * 0.55 + ValueNoise(p * 5.0) * 0.45;
    float bare = smoothstep(0.62, 0.8, worn + grain * 0.18) * _Wear;
    float3 paint = _BaseColor.rgb * (0.82 + grain * 0.18) * (0.86 + ValueNoise(p * 0.15) * 0.14);
    surface.albedo = lerp(paint, float3(0.055, 0.055, 0.06), bare);
    surface.albedo *= lerp(1.0, 0.75, _RL_Wetness);
    surface.smoothness = RedlineSmoothness(input);
}
