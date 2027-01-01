// Building fronts: the kit's window layout from UVs, photographed plaster on the wall in world space,
// and behind each pane a shallow room that shifts with the view and lights up at night.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "RedlinePBR.hlsl"

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
TEXTURE2D(_WallMap); SAMPLER(sampler_WallMap);
TEXTURE2D(_WallNormal); SAMPLER(sampler_WallNormal);
float4 _BaseColor, _Cells;
float _WallTile, _WallDetail, _Variation, _LitShare, _GlassMetal;

void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS)
{
    normalWS = TransformObjectToWorldNormal(input.normalOS);
}

float GlassMask(float2 uv, out float4 mask)
{
    mask = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uv);
    return smoothstep(0.55, 0.72, mask.a);
}

float RedlineSmoothness(Varyings input)
{
    float4 mask;
    return lerp(0.18, 0.93, GlassMask(input.uv, mask));
}

// Ray from the pane into a box-shaped room 3.2 m wide, 3 m high and 3 m deep, laid out in wall space.
float3 Room(float3 positionWS, float3 n, float3 view, out float3 cell)
{
    float3 t = abs(n.y) < 0.95 ? normalize(cross(float3(0, 1, 0), n)) : float3(1, 0, 0);
    float3 size = float3(3.2, 3.0, 3.0);
    float2 wall = float2(dot(positionWS, t), positionWS.y);
    cell = float3(floor(wall / size.xy), dot(n.xz, float2(17.0, 31.0)));
    float3 origin = float3(frac(wall / size.xy) * size.xy, 0.0);
    float3 ray = float3(dot(view, t), view.y, max(-dot(view, n), 0.05));
    ray.xy = -ray.xy;
    ray.x = abs(ray.x) < 1e-4 ? 1e-4 : ray.x;
    ray.y = abs(ray.y) < 1e-4 ? 1e-4 : ray.y;
    ray.x = -ray.x;
    float3 far = float3(ray.x > 0 ? size.x : 0, ray.y > 0 ? size.y : 0, size.z);
    float3 hit = (far - origin) / ray;
    float d = min(hit.x, min(hit.y, hit.z));
    float3 q = (origin + ray * d) / size;
    float shade = d == hit.z ? 0.75 : d == hit.y ? (ray.y > 0 ? 1.0 : 0.45) : 0.55;
    // A dark doorway or cupboard on the back wall breaks the empty box.
    if (d == hit.z) shade *= 1.0 - 0.5 * step(abs(q.x - 0.3 - 0.4 * Hash21(cell.xy)), 0.13) * step(q.y, 0.68);
    return shade * (1.0 - q.z * 0.45);
}

void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS)
{
    float3 n = normalize(input.normalWS);
    float4 mask;
    float glass = GlassMask(input.uv, mask);
    float4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
    float3 albedo = base.rgb * _BaseColor.rgb;

    float3 p = input.positionWS / _WallTile;
    float3 w = TriplanarWeights(n);
    float3 wall = TRIPLANAR(_WallMap, sampler_WallMap, p, w).rgb;
    float average = max(dot(SAMPLE_TEXTURE2D_LOD(_WallMap, sampler_WallMap, float2(0.5, 0.5), 11).rgb, 0.333), 0.02);
    float grain = lerp(1.0, dot(wall, 0.333) / average, _WallDetail);
    float h = Hash21(floor(input.originWS.xz * 0.37));
    float3 tint = lerp(float3(1.04, 0.98, 0.9), float3(0.93, 0.98, 1.06), h) * (1.0 + (Hash21(input.originWS.xz * 0.19) - 0.5) * _Variation);
    float3 wallColour = albedo * grain * tint;

    float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
    float upright = step(abs(n.y), 0.5);
    float3 cell;
    float3 room = Room(input.positionWS, n, view, cell);
    float3 roomColour = lerp(float3(0.55, 0.46, 0.36), float3(0.36, 0.42, 0.48), Hash21(cell.xy + cell.z));
    float3 glassColour = albedo * 0.55 + roomColour * room * 0.09 * upright;

    float3 wallNormal = TriplanarNormal(TEXTURE2D_ARGS(_WallNormal, sampler_WallNormal), p, n, w, 0.7);
    // Panes are never perfectly flat: a slight random tilt each, so the reflection breaks from window to window.
    float2 pane = floor(input.uv * _Cells.xy);
    float3 tilt = float3(Hash21(pane + input.originWS.xz) - 0.5, Hash21(pane + 7.3) - 0.5, Hash21(pane + 2.9) - 0.5) * 0.05;
    normalWS = normalize(lerp(wallNormal, n + tilt, glass));

    surface.albedo = lerp(wallColour, glassColour, glass);
    surface.smoothness = RedlineSmoothness(input);
    surface.metallic = glass * _GlassMetal;

    float chance = Hash21(pane * 1.37 + input.originWS.xz * 0.73 + floor(input.uv) * 5.1);
    float lit = step(1.0 - _LitShare, chance) * glass * _RL_Night;
    float3 light = lerp(float3(1.0, 0.66, 0.36), float3(0.82, 0.9, 1.0), step(0.8, frac(chance * 13.0)));
    // Kept below white, so the room behind each pane still reads; shop fronts are dimmest near the floor.
    surface.emission = light * lit * (0.06 + room * room * 0.6) * (0.35 + 0.75 * frac(chance * 7.0));
}
