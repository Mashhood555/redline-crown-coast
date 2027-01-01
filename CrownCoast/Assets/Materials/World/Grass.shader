// Terrain detail grass: coloured from foot to tip, lit like the ground, and sinking into it with distance.
Shader "REDLINE/Grass"
{
    Properties
    {
        _BaseColor ("Foot", Color) = (0.4, 0.4, 0.2, 1)
        _TipColor ("Tip", Color) = (0.5, 0.5, 0.25, 1)
        _FadeStart ("Full height up to (m)", Float) = 30
        _FadeEnd ("Flat from (m)", Float) = 68
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _TipColor;
                float _FadeStart;
                float _FadeEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;      // x: 0 at the foot, 1 at the tip
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half tip : TEXCOORD1;
                half fog : TEXCOORD2;
                half patchiness : TEXCOORD3;
            };

            float4 _RL_Wind;

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                float4 h = frac(sin(float4(dot(i, float2(127.1, 311.7)), dot(i + float2(1, 0), float2(127.1, 311.7)),
                    dot(i + float2(0, 1), float2(127.1, 311.7)), dot(i + 1, float2(127.1, 311.7)))) * 43758.5453);
                return lerp(lerp(h.x, h.y, f.x), lerp(h.z, h.w, f.x), f.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 foot = TransformObjectToWorld(float3(input.position.x, 0, input.position.z));
                float keep = 1 - saturate((distance(foot.xz, _WorldSpaceCameraPos.xz) - _FadeStart) / (_FadeEnd - _FadeStart));
                float3 position = input.position.xyz;
                position.y = lerp(-0.05, position.y, keep);
                o.positionWS = TransformObjectToWorld(position);
                // Tips lean and tremble with the wind; the foot stays put.
                float t = _Time.y * _RL_Wind.w * 1.8 + dot(o.positionWS.xz, float2(0.35, 0.29));
                o.positionWS.xz += _RL_Wind.xy * ((sin(t) + 0.4 * sin(t * 3.1)) * _RL_Wind.z * input.uv.x * keep);
                o.patchiness = Noise(o.positionWS.xz * 0.12);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.tip = input.uv.x;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 up = half3(0, 1, 0);
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 light = SampleSH(up) + sun.color * (saturate(dot(up, sun.direction)) * sun.shadowAttenuation);
                half3 colour = lerp(_BaseColor.rgb, _TipColor.rgb, input.tip);
                // Some clumps fresh and green, others sun-dried.
                colour *= lerp(half3(0.72, 0.92, 0.7), half3(1.22, 1.05, 0.8), smoothstep(0.25, 0.75, input.patchiness));
                colour *= light;
                return half4(MixFog(colour, input.fog), 1);
            }
            ENDHLSL
        }
    }
}
