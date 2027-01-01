// Asphalt, gravel and concrete road surfaces, mapped from world position so no seam or stretch shows.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "RedlinePBR.hlsl"

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
TEXTURE2D(_RoughMap); SAMPLER(sampler_RoughMap);
TEXTURE2D(_PatchMap);
float4 _BaseColor;
float _Tile, _Smoothness, _Patches, _Cracks, _Wear;

void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS)
{
    normalWS = TransformObjectToWorldNormal(input.normalOS);
}

// Rectangles of newer or older asphalt, a few per hundred metres.
float PatchMask(float2 p, out float shade)
{
    float2 cell = floor(p / float2(7.0, 11.0));
    float2 f = p / float2(7.0, 11.0) - cell;
    float h = Hash21(cell);
    shade = Hash21(cell + 17.0) > 0.7 ? 1.08 : 0.76;
    float2 centre = float2(Hash21(cell + 3.1), Hash21(cell + 9.7)) * 0.4 + 0.3;
    float2 size = float2(Hash21(cell + 5.3) * 0.12 + 0.1, Hash21(cell + 1.9) * 0.15 + 0.08);
    float2 d = abs(f - centre) - size;
    // Saw-cut edges are straight but never crisp: fray them by a few centimetres.
    float edge = max(d.x * 7.0, d.y * 11.0) + (ValueNoise(p * 9.0) - 0.5) * 0.12;
    return step(0.9, h) * smoothstep(0.04, -0.04, edge) * 0.85;
}

// Thin wandering lines: the edges of a warped noise field.
float CrackMask(float2 p)
{
    float2 warp = float2(ValueNoise(p * 1.7), ValueNoise(p * 1.7 + 31.0)) * 0.55;
    float n = ValueNoise(p * 0.45 + warp);
    float pixel = fwidth(n) + 1e-4;
    float line_ = 1.0 - saturate(abs(n - 0.5) / max(0.006, pixel));
    return line_ * smoothstep(0.52, 0.72, ValueNoise(p * 0.11 + 7.0)) * saturate(0.012 / pixel);
}

// Roads are seen from above; the upright sides of concrete pieces are mapped along the wall instead.
float2 RoadCoordinates(Varyings input)
{
    return abs(input.normalWS.y) < 0.5 ? float2(input.positionWS.x + input.positionWS.z, input.positionWS.y) : input.positionWS.xz;
}

float Puddle(float2 p) { return smoothstep(0.55, 0.72, ValueNoise(p * 0.09) * 0.7 + ValueNoise(p * 0.31) * 0.3); }

float RedlineSmoothness(Varyings input)
{
    float2 p = RoadCoordinates(input);
    float rough = SAMPLE_TEXTURE2D(_RoughMap, sampler_RoughMap, p / _Tile).r;
    float dry = saturate((1.0 - rough) * _Smoothness);
    return lerp(dry, lerp(0.6, 0.94, Puddle(p)), _RL_Wetness);
}

void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS)
{
    float2 p = RoadCoordinates(input);
    float2 uv = p / _Tile;
    float3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
    float3 normalTS = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv));

    // A second, turned and enlarged copy breaks up the repeat of the first.
    float2 wide = float2(uv.y, -uv.x) * 0.23 + 0.37;
    float3 other = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, wide).rgb;
    float mixer = smoothstep(0.35, 0.65, ValueNoise(p * 0.13));
    albedo = lerp(albedo, other, mixer * 0.5);

    float macro = ValueNoise(p * 0.045) * 0.6 + ValueNoise(p * 0.21 + 11.0) * 0.4;
    albedo *= 1.0 + (macro - 0.5) * _Wear * 0.7;

    float shade;
    float patch_ = PatchMask(p, shade) * _Patches;
    albedo = lerp(albedo, SAMPLE_TEXTURE2D(_PatchMap, sampler_BaseMap, uv * 1.6).rgb * shade, patch_);

    float crack = CrackMask(p) * _Cracks * (1.0 - patch_);
    albedo *= 1.0 - crack * 0.75;

    float smoothness = RedlineSmoothness(input);
    float puddle = Puddle(p) * _RL_Wetness * step(0.5, input.normalWS.y);
    albedo *= lerp(1.0, lerp(0.6, 0.4, puddle), _RL_Wetness);
    normalTS = normalize(lerp(normalTS, float3(0, 0, 1), saturate(puddle + _RL_Wetness * 0.45)));

    normalWS = TopDownNormal(normalTS, normalize(input.normalWS));

    surface.albedo = albedo * _BaseColor.rgb;
    surface.smoothness = smoothness;
    surface.specular = 0;
    surface.metallic = 0;
    surface.normalTS = float3(0, 0, 1);
}
