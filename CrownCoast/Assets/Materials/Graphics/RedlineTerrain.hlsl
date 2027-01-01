// Ground painted by the terrain's four layers (grass, dry grass, rock, sand), sampled in world space
// at two scales so the repeat does not show, with rock taking over on steep faces.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "RedlinePBR.hlsl"

TEXTURE2D(_Control); SAMPLER(sampler_Control);
TEXTURE2D(_Grass); SAMPLER(sampler_Grass);
TEXTURE2D(_Dry); TEXTURE2D(_Rock); TEXTURE2D(_Sand);
TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
TEXTURE2D(_DryNormal); TEXTURE2D(_RockNormal); TEXTURE2D(_SandNormal);
float4 _GrassTint, _DryTint, _RockTint, _SandTint;

#ifdef UNITY_INSTANCING_ENABLED
TEXTURE2D(_TerrainHeightmapTexture);
TEXTURE2D(_TerrainNormalmapTexture);
float4 _TerrainHeightmapRecipSize;
float4 _TerrainHeightmapScale;
#endif

UNITY_INSTANCING_BUFFER_START(Terrain)
    UNITY_DEFINE_INSTANCED_PROP(float4, _TerrainPatchInstanceData)
UNITY_INSTANCING_BUFFER_END(Terrain)

void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS)
{
    float3 positionOS = input.positionOS.xyz;
    float3 normalOS = input.normalOS;
#ifdef UNITY_INSTANCING_ENABLED
    float4 data = UNITY_ACCESS_INSTANCED_PROP(Terrain, _TerrainPatchInstanceData);
    float2 sampleCoords = (positionOS.xy + data.xy) * data.z;
    float height = UnpackHeightmap(_TerrainHeightmapTexture.Load(int3(sampleCoords, 0)));
    positionOS.xz = sampleCoords * _TerrainHeightmapScale.xz;
    positionOS.y = height * _TerrainHeightmapScale.y;
    normalOS = _TerrainNormalmapTexture.Load(int3(sampleCoords, 0)).rgb * 2 - 1;
    input.uv = sampleCoords * _TerrainHeightmapRecipSize.zw;
#endif
    positionWS = TransformObjectToWorld(positionOS);
    normalWS = TransformObjectToWorldNormal(normalOS);
}

float RedlineSmoothness(Varyings input) { return 0.1; }

struct Layer { float3 albedo; float3 normalTS; };

// Near tile, plus a larger turned copy that fades in by noise and takes over with distance.
Layer SampleLayer(TEXTURE2D_PARAM(map, samp), TEXTURE2D_PARAM(normal, nsamp), float2 p, float tile,
                  float3 tint, float blend, float far)
{
    Layer l;
    float2 uv = p / tile;
    float2 wide = float2(uv.y, -uv.x) * 0.21 + 0.43;
    float mixer = saturate(blend * 0.8 + far * 0.9);
    l.albedo = lerp(SAMPLE_TEXTURE2D(map, samp, uv).rgb, SAMPLE_TEXTURE2D(map, samp, wide).rgb, mixer) * tint;
    l.normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(normal, nsamp, uv), 1.0 - far * 0.7);
    return l;
}

void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS)
{
    float2 p = input.positionWS.xz;
    float3 n = normalize(input.normalWS);
    float4 w = SAMPLE_TEXTURE2D(_Control, sampler_Control, input.uv);
    w /= max(w.r + w.g + w.b + w.a, 1e-3);

    // Steep ground is rock whatever was painted; the edge is broken up with noise.
    float steep = smoothstep(0.83, 0.66, n.y + (ValueNoise(p * 0.21) - 0.5) * 0.14);
    w = lerp(w, float4(0, 0, 1, 0), steep);

    float blend = smoothstep(0.3, 0.7, ValueNoise(p * 0.11) * 0.65 + ValueNoise(p * 0.37) * 0.35);
    float far = saturate((distance(_WorldSpaceCameraPos, input.positionWS) - 25.0) / 160.0);

    Layer grass = SampleLayer(TEXTURE2D_ARGS(_Grass, sampler_Grass), TEXTURE2D_ARGS(_GrassNormal, sampler_GrassNormal), p, 3.0, _GrassTint.rgb, blend, far);
    Layer dry = SampleLayer(TEXTURE2D_ARGS(_Dry, sampler_Grass), TEXTURE2D_ARGS(_DryNormal, sampler_GrassNormal), p, 3.5, _DryTint.rgb, blend, far);
    Layer sand = SampleLayer(TEXTURE2D_ARGS(_Sand, sampler_Grass), TEXTURE2D_ARGS(_SandNormal, sampler_GrassNormal), p, 4.0, _SandTint.rgb, blend, far);

    // Rock is projected from three sides so cliffs do not stretch.
    float3 tw = TriplanarWeights(n);
    float3 rp = input.positionWS / 7.0;
    float3 rock = TRIPLANAR(_Rock, sampler_Grass, rp, tw).rgb;
    float3 rockWide = TRIPLANAR(_Rock, sampler_Grass, rp * 0.19 + 0.31, tw).rgb;
    rock = lerp(rock, rockWide, saturate(blend * 0.7 + far)) * _RockTint.rgb;
    float3 rockNormal = TriplanarNormal(TEXTURE2D_ARGS(_RockNormal, sampler_GrassNormal), rp, n, tw, 1.0);

    // Bare, dry patches inside the grass, so no meadow or forest floor is one even carpet.
    float bare = smoothstep(0.52, 0.72, ValueNoise(p * 0.085 + 41.0) * 0.65 + ValueNoise(p * 0.33) * 0.35);
    w.g += w.r * bare * 0.7;
    w.r *= 1.0 - bare * 0.7;

    // Height blend: where two layers meet, the brighter grain of each pokes through.
    float4 h = float4(dot(grass.albedo, 0.33), dot(dry.albedo, 0.33), dot(rock, 0.33), dot(sand.albedo, 0.33));
    float4 b = w * (0.6 + h * 1.6);
    b = max(b - (max(max(b.r, b.g), max(b.b, b.a)) - 0.22), 0.0) * step(0.001, w);
    b /= max(b.r + b.g + b.b + b.a, 1e-4);

    float3 albedo = grass.albedo * b.r + dry.albedo * b.g + rock * b.b + sand.albedo * b.a;
    float3 flatNormal = grass.normalTS * b.r + dry.normalTS * b.g + sand.normalTS * b.a + float3(0, 0, b.b);

    // Broad patches of lighter, darker and yellower ground.
    float macro = ValueNoise(p * 0.012) * 0.6 + ValueNoise(p * 0.047 + 5.0) * 0.4;
    albedo *= 0.78 + macro * 0.45;
    albedo *= lerp(float3(1, 1, 1), float3(1.07, 1.02, 0.86), smoothstep(0.5, 0.75, ValueNoise(p * 0.028 + 19.0)) * (b.r + b.g));

    float3 ground = TopDownNormal(float3(flatNormal.xy, max(flatNormal.z, 0.05)), n);
    normalWS = normalize(lerp(ground, rockNormal, b.b));

    surface.albedo = albedo * lerp(1.0, 0.8, _RL_Wetness);
    surface.smoothness = lerp(0.08, 0.3, _RL_Wetness * b.a);
}
