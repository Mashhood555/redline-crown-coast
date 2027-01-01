// Latitude-longitude HDRI sky with rotation, exposure and a ceiling on the sun disc,
// so the sun is not counted twice (once by the directional light, once by sky ambient).
Shader "REDLINE/Sky"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("HDRI (lat-long)", 2D) = "grey" {}
        _Exposure ("Exposure", Float) = 1
        _Rotation ("Rotation", Range(0, 360)) = 0
        _Ceiling ("Brightest value", Float) = 16
        _Tint ("Tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _EXPOSURE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _Exposure, _Rotation, _Ceiling;
            float4 _Tint;

            struct V { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };

            V Vert(float4 positionOS : POSITION)
            {
                V o;
                o.positionCS = TransformObjectToHClip(positionOS.xyz);
                float s, c;
                sincos(radians(_Rotation), s, c);
                float3 d = positionOS.xyz;
                o.direction = float3(c * d.x - s * d.z, d.y, s * d.x + c * d.z);
                return o;
            }

            half4 Frag(V input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float2 uv = float2(0.5 - atan2(d.z, d.x) / TWO_PI, 1.0 - acos(clamp(d.y, -1, 1)) / PI);
                // Explicit lod: the atan2 seam would otherwise pick the smallest mip in one column.
                float3 color = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb;
                color = min(color * _Exposure * _Tint.rgb, _Ceiling);
                return half4(ClampExposed(GetPreExposureMultiplier() * color), 1);
            }
            ENDHLSL
        }
    }
}
