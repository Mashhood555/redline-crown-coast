// Lightweight sea: two moving ripple layers computed in the shader, turquoise shallows to deep blue
// (depth is baked into vertex red), sky reflection at grazing angles, sun glint and fog.
Shader "REDLINE/Water"
{
    Properties
    {
        _Shallow ("Shallow", Color) = (0.10, 0.62, 0.62, 1)
        _Deep ("Deep", Color) = (0.02, 0.19, 0.37, 1)
        _Sky ("Reflection", Color) = (0.62, 0.76, 0.90, 1)
        _Ripple ("Ripple strength", Range(0, 1)) = 0.16
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep, _Sky;
                half _Ripple;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half depth : TEXCOORD1; float fog : TEXCOORD2; };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.depth = input.color.r;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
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
                p += 3.5 * sin(p.yx * float2(0.061, 0.047)) + 1.7 * sin(p.yx * float2(0.17, 0.13) + 1.3);
                float2 slope = Wave(p, float2(0.92, 0.39), 9.3, 1.6) + Wave(p, float2(-0.45, 0.89), 5.7, 2.1)
                             + Wave(p, float2(0.17, -0.98), 17.0, 1.1) + Wave(p, float2(-0.81, -0.58), 3.1, 2.7) * 0.6;
                float distanceToCamera = distance(input.positionWS, _WorldSpaceCameraPos);
                slope *= _Ripple * saturate(1.0 - distanceToCamera / 400.0);   // no shimmer far away
                float3 normal = normalize(float3(-slope.x * 0.5, 1.0, -slope.y * 0.5));

                float3 view = normalize(_WorldSpaceCameraPos - input.positionWS);
                Light sun = GetMainLight();
                half3 base = lerp(_Shallow.rgb, _Deep.rgb, smoothstep(0.05, 0.9, input.depth));
                base *= 0.55 + 0.45 * saturate(dot(normal, sun.direction) + 0.35);
                half fresnel = pow(1.0 - saturate(dot(normal, view)), 4.0);
                half3 color = lerp(base, _Sky.rgb, saturate(fresnel * 0.85 + 0.03));
                color += sun.color * pow(saturate(dot(reflect(-sun.direction, normal), view)), 180.0) * 0.7;
                color = MixFog(color, input.fog);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
