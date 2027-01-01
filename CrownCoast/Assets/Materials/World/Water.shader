// Sea: two sizes of moving ripple, colour by depth, surf where it meets the shore and reflections of the
// sky and surroundings. Depth for the colour is baked into vertex red; the surf uses the scene depth.
Shader "REDLINE/Water"
{
    Properties
    {
        _Shallow ("Shallow", Color) = (0.07, 0.36, 0.36, 1)
        _Deep ("Deep", Color) = (0.008, 0.075, 0.13, 1)
        _Foam ("Foam", Color) = (0.85, 0.9, 0.9, 1)
        _Ripple ("Ripple strength", Range(0, 1)) = 0.2
    }
    SubShader
    {
        // Drawn after the opaque world so that world is in the depth texture to compare against.
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC
            #pragma multi_compile _ _EXPOSURE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep, _Foam;
                half _Ripple;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half depth : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.depth = input.color.r;
                return o;
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                float4 h = frac(sin(float4(dot(i, float2(127.1, 311.7)), dot(i + float2(1, 0), float2(127.1, 311.7)),
                    dot(i + float2(0, 1), float2(127.1, 311.7)), dot(i + 1, float2(127.1, 311.7)))) * 43758.5453);
                return lerp(lerp(h.x, h.y, f.x), lerp(h.z, h.w, f.x), f.y);
            }

            // Slope of a travelling sine wave.
            float2 Wave(float2 p, float2 direction, float length, float speed)
            {
                float k = 6.2831853 / length;
                return direction * cos(dot(p, direction) * k + _Time.y * speed);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.positionWS.xz;
                // Bend the wave crests so they do not read as straight stripes.
                float2 q = p + 3.5 * sin(p.yx * float2(0.061, 0.047)) + 1.7 * sin(p.yx * float2(0.17, 0.13) + 1.3);
                float2 slope = Wave(q, float2(0.92, 0.39), 9.3, 1.6) + Wave(q, float2(-0.45, 0.89), 5.7, 2.1)
                             + Wave(q, float2(0.17, -0.98), 27.0, 0.9) + Wave(q, float2(-0.81, -0.58), 3.1, 2.7) * 0.6;
                float distanceToCamera = distance(input.positionWS, _WorldSpaceCameraPos);
                // Choppy detail from noise, fading with distance so the horizon does not shimmer.
                float2 a = p * 0.55 + _Time.y * float2(0.35, 0.21), b = p * 0.19 - _Time.y * float2(0.12, 0.17);
                float2 chop = float2(Noise(a + float2(0.3, 0)) - Noise(a - float2(0.3, 0)), Noise(a + float2(0, 0.3)) - Noise(a - float2(0, 0.3))) * 2.2
                            + float2(Noise(b + float2(0.3, 0)) - Noise(b - float2(0.3, 0)), Noise(b + float2(0, 0.3)) - Noise(b - float2(0, 0.3))) * 2.6;
                slope = (slope * 0.6 * saturate(1.0 - distanceToCamera / 350.0) + chop * saturate(1.0 - distanceToCamera / 900.0)) * _Ripple;
                float3 normal = normalize(float3(-slope.x, 1.0, -slope.y));

                float3 view = normalize(_WorldSpaceCameraPos - input.positionWS);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 bed = ComputeWorldSpacePosition(screenUV, SampleSceneDepth(screenUV), UNITY_MATRIX_I_VP);
                float water = max(input.positionWS.y - bed.y, 0.0);

                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 ambient = SampleSH(float3(0, 1, 0));
                half deep = saturate(max(smoothstep(0.05, 0.9, input.depth), 1.0 - exp(-water * 0.25)));
                half3 body = lerp(_Shallow.rgb, _Deep.rgb, deep);
                body *= ambient + sun.color * saturate(sun.direction.y) * 0.55 * sun.shadowAttenuation;

                float3 mirrored = reflect(-view, normal);
                mirrored.y = abs(mirrored.y);
                half3 reflection = GlossyEnvironmentReflection(mirrored, input.positionWS, 0.08, 1.0, screenUV);
                // Rough water never becomes a perfect mirror, even at the horizon.
                half fresnel = 0.02 + 0.55 * pow(1.0 - saturate(dot(normal, view)), 5.0);
                half3 color = lerp(body, reflection, fresnel);
                float glint = pow(saturate(dot(reflect(-sun.direction, normal), view)), 500.0);
                color += sun.color * glint * 3.0 * sun.shadowAttenuation;

                // Surf: lines that roll toward the shore, broken up by noise, and a solid rim at the edge.
                float broken = Noise(p * 0.7 + _Time.y * 0.2) * 0.65 + Noise(p * 2.3 - _Time.y * 0.3) * 0.35;
                float rolling = smoothstep(0.55, 1.0, sin(water * 4.5 + _Time.y * 1.4 + Noise(p * 0.11) * 6.0));
                float foam = saturate(rolling * smoothstep(2.2, 0.2, water) + smoothstep(0.45, 0.0, water))
                           * smoothstep(0.35, 0.65, broken);
                color = lerp(color, _Foam.rgb * (ambient + sun.color * 0.45), foam);

                half alpha = saturate(max(water * 1.4, foam));
                color = ClampExposed(GetPreExposureMultiplier() * BlendDistanceFog(color, input.positionCS));
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
