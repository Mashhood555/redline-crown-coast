// Car glass: a faint tint, sharp sky reflections seen from outside, and almost none from the seat,
// where a mirrored surroundings map only reads as fog on the windscreen.
Shader "REDLINE/Glass"
{
    Properties
    {
        _BaseColor ("Tint (alpha = darkness)", Color) = (0.02, 0.03, 0.04, 0.18)
        _Reflection ("Reflection strength", Range(0, 2)) = 1.2
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC
            #pragma multi_compile _ _EXPOSURE
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Reflection;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float3 normal = normalize(input.normalWS);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;
                // Panes within arm's reach of the camera are being looked through from inside.
                half outside = smoothstep(1.7, 2.3, distance(input.positionWS, _WorldSpaceCameraPos));

                half fresnel = 0.04 + 0.96 * pow(1.0 - saturate(dot(normal, view)), 5.0);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                half3 mirrored = GlossyEnvironmentReflection(reflect(-view, normal), input.positionWS, 0.02, 1.0, screenUV);
                Light sun = GetMainLight();
                half glint = pow(saturate(dot(reflect(-sun.direction, normal), view)), 900.0) * 6.0;

                half alpha = lerp(0.04, saturate(_BaseColor.a + fresnel * 0.4), outside);
                half3 color = _BaseColor.rgb * alpha + (mirrored * fresnel * _Reflection + sun.color * glint) * outside;
                return half4(ClampExposed(GetPreExposureMultiplier() * color), alpha);
            }
            ENDHLSL
        }
    }
}
