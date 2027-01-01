Shader "REDLINE/Surface"
{
    Properties
    {
        _BaseMap ("Colour", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _RoughMap ("Roughness", 2D) = "gray" {}
        _BaseColor ("Colour / tint", Color) = (1, 1, 1, 1)
        _Tile ("Metres per tile", Float) = 3
        _Smoothness ("Smoothness scale", Range(0, 2)) = 1
        _Metallic ("Metallic", Range(0, 1)) = 0
        _NormalStrength ("Normal strength", Range(0, 2)) = 1
        _Variation ("Variation between objects", Range(0, 0.6)) = 0.15
        _Recolour ("Use material colour instead of photo hue", Range(0, 1)) = 0
        _Detail ("Grain strength when recoloured", Range(0, 1.5)) = 0.6
        [HDR] _Glow ("Glow", Color) = (0, 0, 0, 1)
        _NightGlow ("Glow only at night", Float) = 1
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
            #include "RedlineSurface.hlsl"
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
            #include "RedlineSurface.hlsl"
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
            #include "RedlineSurface.hlsl"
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
            #include "RedlineSurface.hlsl"
            ENDHLSL
        }
    }
}
