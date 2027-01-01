Shader "REDLINE/Terrain"
{
    Properties
    {
        [HideInInspector] _Control ("Control", 2D) = "red" {}
        _Grass ("Grass", 2D) = "grey" {}
        _Dry ("Dry grass", 2D) = "grey" {}
        _Rock ("Rock", 2D) = "grey" {}
        _Sand ("Sand", 2D) = "grey" {}
        _GrassNormal ("Grass normal", 2D) = "bump" {}
        _DryNormal ("Dry normal", 2D) = "bump" {}
        _RockNormal ("Rock normal", 2D) = "bump" {}
        _SandNormal ("Sand normal", 2D) = "bump" {}
        _GrassTint ("Grass tint", Color) = (1, 1, 1, 1)
        _DryTint ("Dry tint", Color) = (1, 1, 1, 1)
        _RockTint ("Rock tint", Color) = (1, 1, 1, 1)
        _SandTint ("Sand tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry-100" "TerrainCompatible" = "True" }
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
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #include "RedlineTerrain.hlsl"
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
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #define REDLINE_SHADOW
            #include "RedlineTerrain.hlsl"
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
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #define REDLINE_DEPTHONLY
            #include "RedlineTerrain.hlsl"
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
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #define REDLINE_DEPTH
            #include "RedlineTerrain.hlsl"
            ENDHLSL
        }
    }
}
