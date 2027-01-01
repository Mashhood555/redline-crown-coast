// Shared passes for the REDLINE surface shaders. URP does the lighting (shadows, GTAO, SSR, probes, GI, fog);
// each shader only describes its surface.
//
// A shader defines, before including a pass:
//   void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS);
//   float RedlineSmoothness(Varyings input);                 (depth-normals pass, for SSR)
//   void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS);
//   optional: #define REDLINE_CLIP and void RedlineClip(Varyings input);
#ifndef REDLINE_PBR_INCLUDED
#define REDLINE_PBR_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/PackNormalsTexture.hlsl"
#if defined(LOD_FADE_CROSSFADE)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif

// Set by Atmosphere at runtime.
float _RL_Wetness;      // 0 dry, 1 wet road
float _RL_Night;        // 0 day, 1 night
float4 _RL_Wind;        // xz direction, strength (m), time scale

float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float ValueNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
}

// Trunks, branches and leaves bend with the same field, so a tree never comes apart.
float3 WindOffset(float3 positionWS, float3 originWS, float sway)
{
    float height = saturate((positionWS.y - originWS.y) / 9.0);
    float phase = originWS.x * 0.21 + originWS.z * 0.17;
    float t = _Time.y * _RL_Wind.w;
    float gust = sin(t + phase) * 0.7 + sin(t * 2.3 + phase * 1.7) * 0.3;
    return float3(_RL_Wind.x, 0, _RL_Wind.y) * (gust * _RL_Wind.z * sway * height * height);
}

// Turns a top-down tangent-space normal onto a surface. On an upright face facing +x or -x the x axis
// has nothing left in the plane, so z is used there (a zero vector would normalise to NaN).
float3 TopDownNormal(float3 normalTS, float3 n)
{
    float3 axis = abs(n.x) < 0.9 ? float3(1, 0, 0) : float3(0, 0, 1);
    float3 t = normalize(axis - n * dot(axis, n));
    float3 b = cross(t, n);
    return normalize(t * normalTS.x + b * normalTS.y + n * normalTS.z);
}

// Three world-space projections of one texture. Weights are sharpened so faces do not smear.
float3 TriplanarWeights(float3 n)
{
    float3 w = pow(abs(n), 4.0);
    return w / (w.x + w.y + w.z);
}

#define TRIPLANAR(tex, samp, p, w) \
    (SAMPLE_TEXTURE2D(tex, samp, (p).zy) * (w).x + SAMPLE_TEXTURE2D(tex, samp, (p).xz) * (w).y + SAMPLE_TEXTURE2D(tex, samp, (p).xy) * (w).z)

// Whiteout blend of tangent-space normals into world space, one per projection.
float3 TriplanarNormal(TEXTURE2D_PARAM(tex, samp), float3 p, float3 n, float3 w, float strength)
{
    float3 x = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, p.zy), strength);
    float3 y = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, p.xz), strength);
    float3 z = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, p.xy), strength);
    x = float3(x.xy + n.zy, abs(x.z) * n.x);
    y = float3(y.xy + n.xz, abs(y.z) * n.y);
    z = float3(z.xy + n.xy, abs(z.z) * n.z);
    return normalize(x.zyx * w.x + y.xzy * w.y + z.xyz * w.z);
}

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    float2 uv : TEXCOORD0;
    half4 color : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
    float4 tangentWS : TEXCOORD2;
    float2 uv : TEXCOORD3;
    float3 originWS : TEXCOORD4;    // object pivot, for per-object variation
    float fog : TEXCOORD5;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

float3 _LightDirection;
float3 _LightPosition;

// Supplied by the shader that includes this file.
void RedlineVertex(inout Attributes input, inout float3 positionWS, inout float3 normalWS);
void RedlineSurface(Varyings input, inout SurfaceData surface, inout float3 normalWS);
float RedlineSmoothness(Varyings input);
#if defined(REDLINE_CLIP)
void RedlineClip(Varyings input);
#endif

Varyings RedlineTransform(Attributes input)
{
    Varyings o = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
    float3 normalWS = float3(0, 1, 0);
    RedlineVertex(input, positionWS, normalWS);
    o.originWS = TransformObjectToWorld(float3(0, 0, 0));
    o.positionWS = positionWS;
    o.positionCS = TransformWorldToHClip(positionWS);
    o.normalWS = normalWS;
    o.tangentWS = float4(TransformObjectToWorldDir(input.tangentOS.xyz), input.tangentOS.w * GetOddNegativeScale());
    o.uv = input.uv;
    o.fog = ComputeFogFactor(o.positionCS.z);
    return o;
}

float3 MappedNormal(Varyings input, float3 normalTS)
{
    float3 n = normalize(input.normalWS);
    float3 bitangent = input.tangentWS.w * cross(n, input.tangentWS.xyz);
    return normalize(normalTS.x * input.tangentWS.xyz + normalTS.y * bitangent + normalTS.z * n);
}

#if defined(REDLINE_FORWARD)
Varyings Vert(Attributes input) { return RedlineTransform(input); }

half4 Frag(Varyings input, half facing : VFACE) : SV_Target0
{
    UNITY_SETUP_INSTANCE_ID(input);
    #if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
    #endif
    #if defined(REDLINE_CLIP)
    RedlineClip(input);
    #endif
    #if defined(REDLINE_NO_FLIP)
    input.normalWS = normalize(input.normalWS);
    #else
    input.normalWS = normalize(input.normalWS) * (facing >= 0 ? 1.0 : -1.0);
    #endif

    SurfaceData surface = (SurfaceData)0;
    surface.albedo = 0.5;
    surface.occlusion = 1;
    surface.alpha = 1;
    surface.smoothness = 0.2;
    float3 normalWS = input.normalWS;
    RedlineSurface(input, surface, normalWS);

    InputData data = (InputData)0;
    data.positionWS = input.positionWS;
    data.positionCS = input.positionCS;
    data.normalWS = normalize(normalWS);
    data.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
    data.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
    data.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    data.preExposureMultiplier = GetPreExposureMultiplier();

    GIParams gi = (GIParams)0;
    gi.positionWS = data.positionWS;
    gi.normalWS = data.normalWS;
    gi.viewDirWS = data.viewDirectionWS;
    gi.positionSS = input.positionCS.xy;
    #if !defined(_SCREEN_SPACE_IRRADIANCE)
    gi.vertexSH = SampleSHVertex(data.normalWS);
    #endif
    InitializeBakedGI(gi, data.bakedGI, data.shadowMask);

    half4 color = UniversalFragmentPBR(data, surface);
    color.rgb = ClampExposed(data.preExposureMultiplier * BlendDistanceFog(color.rgb, input.positionCS));
    return half4(color.rgb, 1);
}
#endif

#if defined(REDLINE_DEPTHONLY)
Varyings Vert(Attributes input) { return RedlineTransform(input); }
half Frag(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    #if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
    #endif
    #if defined(REDLINE_CLIP)
    RedlineClip(input);
    #endif
    return input.positionCS.z;
}
#endif

#if defined(REDLINE_SHADOW)
Varyings Vert(Attributes input)
{
    Varyings o = RedlineTransform(input);
    #if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 direction = normalize(_LightPosition - o.positionWS);
    #else
    float3 direction = _LightDirection;
    #endif
    o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, o.normalWS, direction)));
    return o;
}
half4 Frag(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    #if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
    #endif
    #if defined(REDLINE_CLIP)
    RedlineClip(input);
    #endif
    return 0;
}
#endif

#if defined(REDLINE_DEPTH)
Varyings Vert(Attributes input) { return RedlineTransform(input); }
half4 Frag(Varyings input, half facing : VFACE) : SV_Target0
{
    UNITY_SETUP_INSTANCE_ID(input);
    #if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
    #endif
    #if defined(REDLINE_CLIP)
    RedlineClip(input);
    #endif
    float3 n = normalize(input.normalWS) * (facing >= 0 ? 1.0 : -1.0);
    half smoothness = 0;
    #if defined(_WRITE_SMOOTHNESS)
    smoothness = RedlineSmoothness(input);
    #endif
    return half4(PackNormalWSToTexture(n), smoothness);
}
#endif

#endif
