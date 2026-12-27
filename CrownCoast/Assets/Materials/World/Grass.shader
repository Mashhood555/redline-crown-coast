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
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 foot = TransformObjectToWorld(float3(input.position.x, 0, input.position.z));
                float keep = 1 - saturate((distance(foot.xz, _WorldSpaceCameraPos.xz) - _FadeStart) / (_FadeEnd - _FadeStart));
                float3 position = input.position.xyz;
                position.y = lerp(-0.05, position.y, keep);
                o.positionWS = TransformObjectToWorld(position);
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
                half3 colour = lerp(_BaseColor.rgb, _TipColor.rgb, input.tip) * light;
                return half4(MixFog(colour, input.fog), 1);
            }
            ENDHLSL
        }
    }
}
