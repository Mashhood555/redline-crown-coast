Shader "REDLINE/Road"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Colour", 2D) = "grey" {}
        [NoScaleOffset] _BumpMap ("Normal", 2D) = "bump" {}
        [NoScaleOffset] _RoughMap ("Roughness", 2D) = "white" {}
        [NoScaleOffset] _PatchMap ("Patch colour", 2D) = "grey" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Tile ("Metres per tile", Float) = 4
        _Smoothness ("Smoothness scale", Range(0, 1.5)) = 1
        _Patches ("Repair patches", Range(0, 1)) = 0
        _Cracks ("Cracks", Range(0, 1)) = 0
        _Wear ("Large scale wear", Range(0, 1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include_with_pragmas "RedlineForward.hlsl"
            #include "RedlineRoad.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #define REDLINE_SHADOW
            #include "RedlineRoad.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #define REDLINE_DEPTHONLY
            #include "RedlineRoad.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _WRITE_SMOOTHNESS
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #define REDLINE_DEPTH
            #include "RedlineRoad.hlsl"
            ENDHLSL
        }
    }
}
