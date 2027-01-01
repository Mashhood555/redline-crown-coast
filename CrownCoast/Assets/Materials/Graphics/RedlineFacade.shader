Shader "REDLINE/Facade"
{
    Properties
    {
        _BaseMap ("Facade colour", 2D) = "white" {}
        _BumpMap ("Facade normal", 2D) = "bump" {}
        _MaskMap ("Facade mask (alpha = glass)", 2D) = "black" {}
        _WallMap ("Wall photo", 2D) = "gray" {}
        _WallNormal ("Wall normal", 2D) = "bump" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _WallTile ("Metres per wall tile", Float) = 3
        _WallDetail ("Wall grain", Range(0, 1.5)) = 0.8
        _Variation ("Variation between buildings", Range(0, 0.6)) = 0.18
        _Cells ("Windows per texture (x, y)", Vector) = (4, 4, 0, 0)
        _LitShare ("Windows lit at night", Range(0, 1)) = 0.35
        _GlassMetal ("Glass mirror strength", Range(0, 1)) = 0.1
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
            #include "RedlineFacade.hlsl"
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
            #include "RedlineFacade.hlsl"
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
            #include "RedlineFacade.hlsl"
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
            #include "RedlineFacade.hlsl"
            ENDHLSL
        }
    }
}
