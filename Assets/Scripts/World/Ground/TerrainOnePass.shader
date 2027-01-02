// =====================================================================
// The ground of a terrain with many layers in ONE pass (1.01.2027, FPS).
// WHY. Terrain/Lit draws four layers at a time: 28 layers - the whole ground is drawn and lit 7 times,
// the flashlight and its picture too. Here a pixel looks at all the paint maps, takes only the layers
// that are really there (one to four) and is lit once. Pictures, tiling, colours, bumps are those of
// the same TerrainLayers, nothing is baked: the component GroundOnePass hands them over.
// Made for up to 32 layers; up to 6 different normal maps and 4 mask maps.
// The list of the layers is written by a script: Map_Tools/plans/ground_one_pass.py
// =====================================================================
Shader "Bear/Terrain One Pass"
{
    Properties
    {
        [HideInInspector] _Control ("Control (RGBA)", 2D) = "red" {}
        [HideInInspector] _Splat0 ("Layer 0", 2D) = "grey" {}
        [HideInInspector] _MainTex ("BaseMap (RGB)", 2D) = "grey" {}
        [HideInInspector] _BaseColor ("Main Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _TerrainHolesTexture ("Holes Map (RGB)", 2D) = "white" {}
        [ToggleUI] _EnableInstancedPerPixelNormal ("Enable Instanced per-pixel normal", Float) = 1.0
    }

    HLSLINCLUDE
    #pragma multi_compile_fragment __ _ALPHATEST_ON
    ENDHLSL

    SubShader
    {
        Tags { "Queue" = "Geometry-100" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" "IgnoreProjector" = "False" "TerrainCompatible" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SplatmapVert
            #pragma fragment OnePass

            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1
            #define _NORMALMAP 1

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #pragma shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"

            SAMPLER(sampler_A0);
            SAMPLER(sampler_C0);
            TEXTURE2D(_A0);
            TEXTURE2D(_A1);
            TEXTURE2D(_A2);
            TEXTURE2D(_A3);
            TEXTURE2D(_A4);
            TEXTURE2D(_A5);
            TEXTURE2D(_A6);
            TEXTURE2D(_A7);
            TEXTURE2D(_A8);
            TEXTURE2D(_A9);
            TEXTURE2D(_A10);
            TEXTURE2D(_A11);
            TEXTURE2D(_A12);
            TEXTURE2D(_A13);
            TEXTURE2D(_A14);
            TEXTURE2D(_A15);
            TEXTURE2D(_A16);
            TEXTURE2D(_A17);
            TEXTURE2D(_A18);
            TEXTURE2D(_A19);
            TEXTURE2D(_A20);
            TEXTURE2D(_A21);
            TEXTURE2D(_A22);
            TEXTURE2D(_A23);
            TEXTURE2D(_A24);
            TEXTURE2D(_A25);
            TEXTURE2D(_A26);
            TEXTURE2D(_A27);
            TEXTURE2D(_A28);
            TEXTURE2D(_A29);
            TEXTURE2D(_A30);
            TEXTURE2D(_A31);
            TEXTURE2D(_C0);
            TEXTURE2D(_C1);
            TEXTURE2D(_C2);
            TEXTURE2D(_C3);
            TEXTURE2D(_C4);
            TEXTURE2D(_C5);
            TEXTURE2D(_C6);
            TEXTURE2D(_C7);
            TEXTURE2D(_N0);
            TEXTURE2D(_N1);
            TEXTURE2D(_N2);
            TEXTURE2D(_N3);
            TEXTURE2D(_N4);
            TEXTURE2D(_N5);
            TEXTURE2D(_M0);
            TEXTURE2D(_M1);
            TEXTURE2D(_M2);
            TEXTURE2D(_M3);
            float4 _C0_TexelSize;
            float _LayerCount;
            float4 _LayerST[32];        // tiling and offset for the whole terrain
            float4 _LayerTint[32];      // rgb - colour, a - metallic
            float4 _LayerInfo[32];      // x - its normal map (0 - none), y - its mask map (0 - none), z - strength of the bumps, w - smoothness
            float4 _LayerMaskMin[32];
            float4 _LayerMaskMax[32];

            half4 Bumps(int i, float2 uv, float2 dx, float2 dy)
            {
                [branch] if (i == 1) return SAMPLE_TEXTURE2D_GRAD(_N1, sampler_A0, uv, dx, dy);
                [branch] if (i == 2) return SAMPLE_TEXTURE2D_GRAD(_N2, sampler_A0, uv, dx, dy);
                [branch] if (i == 3) return SAMPLE_TEXTURE2D_GRAD(_N3, sampler_A0, uv, dx, dy);
                [branch] if (i == 4) return SAMPLE_TEXTURE2D_GRAD(_N4, sampler_A0, uv, dx, dy);
                [branch] if (i == 5) return SAMPLE_TEXTURE2D_GRAD(_N5, sampler_A0, uv, dx, dy);
                return SAMPLE_TEXTURE2D_GRAD(_N0, sampler_A0, uv, dx, dy);
            }

            half4 Mask(int i, float2 uv, float2 dx, float2 dy)
            {
                [branch] if (i == 1) return SAMPLE_TEXTURE2D_GRAD(_M1, sampler_A0, uv, dx, dy);
                [branch] if (i == 2) return SAMPLE_TEXTURE2D_GRAD(_M2, sampler_A0, uv, dx, dy);
                [branch] if (i == 3) return SAMPLE_TEXTURE2D_GRAD(_M3, sampler_A0, uv, dx, dy);
                return SAMPLE_TEXTURE2D_GRAD(_M0, sampler_A0, uv, dx, dy);
            }

            struct Ground { half3 albedo; half3 normal; half metal, smooth, shade, weight; };

            void Add(inout Ground g, int i, half w, half3 colour, float2 uv, float2 dx, float2 dy)
            {
                float4 info = _LayerInfo[i];
                g.weight += w;
                g.albedo += colour * _LayerTint[i].rgb * w;
                [branch] if (info.x > 0.5) g.normal += UnpackNormalScale(Bumps((int)info.x - 1, uv, dx, dy), info.z) * w;
                else g.normal.z += w;
                half4 m = half4(_LayerTint[i].a, _LayerMaskMin[i].g + _LayerMaskMax[i].g, 0, info.w);
                [branch] if (info.y > 0.5) m = Mask((int)info.y - 1, uv, dx, dy) * _LayerMaskMax[i] + _LayerMaskMin[i];
                g.metal += m.r * w;
                g.shade += m.g * w;
                g.smooth += m.a * w;
            }

            #define LAYER(I, W) [branch] if (W > 0.004) { float2 uv = p * _LayerST[I].xy + _LayerST[I].zw, dx = px * _LayerST[I].xy, dy = py * _LayerST[I].xy; Add(g, I, W, SAMPLE_TEXTURE2D_GRAD(_A##I, sampler_A0, uv, dx, dy).rgb, uv, dx, dy); }

            half4 OnePass(Varyings IN) : SV_Target0
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                #ifdef _ALPHATEST_ON
                    ClipHoles(IN.uvMainAndLM.xy);
                #endif
                float2 p = IN.uvMainAndLM.xy, px = ddx(p), py = ddy(p);
                float2 at = (p * (_C0_TexelSize.zw - 1.0) + 0.5) * _C0_TexelSize.xy;
                Ground g = (Ground)0;
                [branch] if (_LayerCount > 0)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C0, sampler_C0, at);
                    LAYER(0, c.r)
                    LAYER(1, c.g)
                    LAYER(2, c.b)
                    LAYER(3, c.a)
                }
                [branch] if (_LayerCount > 4)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C1, sampler_C0, at);
                    LAYER(4, c.r)
                    LAYER(5, c.g)
                    LAYER(6, c.b)
                    LAYER(7, c.a)
                }
                [branch] if (_LayerCount > 8)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C2, sampler_C0, at);
                    LAYER(8, c.r)
                    LAYER(9, c.g)
                    LAYER(10, c.b)
                    LAYER(11, c.a)
                }
                [branch] if (_LayerCount > 12)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C3, sampler_C0, at);
                    LAYER(12, c.r)
                    LAYER(13, c.g)
                    LAYER(14, c.b)
                    LAYER(15, c.a)
                }
                [branch] if (_LayerCount > 16)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C4, sampler_C0, at);
                    LAYER(16, c.r)
                    LAYER(17, c.g)
                    LAYER(18, c.b)
                    LAYER(19, c.a)
                }
                [branch] if (_LayerCount > 20)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C5, sampler_C0, at);
                    LAYER(20, c.r)
                    LAYER(21, c.g)
                    LAYER(22, c.b)
                    LAYER(23, c.a)
                }
                [branch] if (_LayerCount > 24)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C6, sampler_C0, at);
                    LAYER(24, c.r)
                    LAYER(25, c.g)
                    LAYER(26, c.b)
                    LAYER(27, c.a)
                }
                [branch] if (_LayerCount > 28)
                {
                    half4 c = SAMPLE_TEXTURE2D(_C7, sampler_C0, at);
                    LAYER(28, c.r)
                    LAYER(29, c.g)
                    LAYER(30, c.b)
                    LAYER(31, c.a)
                }
                half one = 1.0 / max(g.weight, 0.001);
                half3 normalTS = g.normal * one;
                normalTS.z += 1e-5;
                InputData inputData;
                InitializeInputData(IN, normalTS, inputData);
                half4 color = UniversalFragmentPBR(inputData, g.albedo * one, g.metal * one, half3(0, 0, 0), g.smooth * one, g.shade * one, half3(0, 0, 0), 1);
                SplatmapFinalColor(color, inputData.fogCoord);
                return half4(color.rgb, 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Terrain/Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Terrain/Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Terrain/Lit/DEPTHNORMALS"
    }
    Dependency "BaseMapShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)"
    Dependency "BaseMapGenShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)"
}
