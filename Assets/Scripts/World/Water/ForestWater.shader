// =====================================================================
// Water of a small forest stream and of the dark pool at its end (1.01.2027, path 7).
// WHY not the stylised water of the package: it lifts the points of the mesh in waves (a stream
// 5 cm deep went under the ground and came back), its waves run to one side of the world and not
// along the bed, and it is blue. Here the surface stands still, only the light on it moves.
// What the mesh carries:
//   normal  x,z - where the water flows, its length 0..0.9 - how fast (0 - a pool: only ripples)
//   uv.x    how deep it looks, m (0 - the shore: the water melts into the ground)
//   uv.y    1 - whole, 0 - gone (the stream melts into the pool)
// =====================================================================
Shader "Bear/Forest Water"
{
    Properties
    {
        [Normal] _Ripple ("Ripples", 2D) = "bump" {}
        [NoScaleOffset] _Sky ("What stands around (prop_cube)", Cube) = "black" {}
        _Shallow ("Colour at the shore", Color) = (0.17, 0.15, 0.09, 1)
        _Deep ("Colour of the deep", Color) = (0.050, 0.056, 0.034, 1)
        _Thick ("How fast the bottom is lost, 1/m", Range(1, 30)) = 7
        _Speed ("Flow, m/s", Range(0, 2)) = 0.45
        _Stream ("Ripples of the stream", Range(0, 2)) = 0.55
        _Pool ("Ripples of the pool", Range(0, 2)) = 0.12
        _Size ("Size of a ripple, m", Range(0.2, 4)) = 1.1
        _Mirror ("Reflection of the sky", Range(0, 4)) = 1.6
        _Grey ("How grey the reflection is", Range(0, 1)) = 0.6
        _Foam ("Light flecks that run with the stream", Range(0, 1)) = 0.5
        _Shine ("Glint of the lights", Range(0, 4)) = 1.2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-10" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Ripple); SAMPLER(sampler_Ripple);
            TEXTURECUBE(_Sky); SAMPLER(sampler_Sky);
            CBUFFER_START(UnityPerMaterial)
                float4 _Ripple_ST;
                half4 _Shallow, _Deep;
                float _Thick, _Speed, _Stream, _Pool, _Size, _Mirror, _Grey, _Shine, _Foam;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float4 flow : TEXCOORD1; half fog : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.flow = float4(TransformObjectToWorldDir(v.normalOS, false).xz, v.uv);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float2 Wave(float2 p) { return UnpackNormal(SAMPLE_TEXTURE2D(_Ripple, sampler_Ripple, p)).xy; }

            // The picture goes with the water for two seconds and starts again; two such pictures,
            // half a turn apart, hide each other's start, so the flow has no seam on a bend.
            float2 Ripples(float2 p, float2 flow, float fast, out float fleck)
            {
                float2 way = flow * _Speed * 2.0;
                float a = frac(_Time.y * 0.5), b = frac(_Time.y * 0.5 + 0.5), big = _Size * 0.5, small = _Size * 0.19;
                float2 one = Wave((p - way * (a - 0.5)) / big) + 0.7 * Wave((p - way * 1.3 * (a - 0.5)) / small + 0.37);
                float2 two = Wave((p - way * (b - 0.5)) / big + 0.5) + 0.7 * Wave((p - way * 1.3 * (b - 0.5)) / small + 0.81);
                float2 run = lerp(one, two, abs(1.0 - 2.0 * a));
                fleck = smoothstep(0.45, 1.25, run.x + 0.6 * run.y) * fast;       // the steep side of a ripple breaks
                float2 still = Wave(p / (_Size * 1.7) + _Time.y * float2(0.013, 0.009)) + Wave(p / (_Size * 1.1) - _Time.y * float2(0.011, 0.016));
                return lerp(still * _Pool, run * _Stream, fast);
            }

            half3 Lit(Light l, half3 n, half3 v, half3 body)
            {
                half3 c = l.color * (l.distanceAttenuation * l.shadowAttenuation);
                half3 h = SafeNormalize(l.direction + v);
                half glint = pow(saturate(dot(n, h)), 120.0) * _Shine * (0.12 + 0.88 * Pow4(1.0 - saturate(dot(l.direction, h))));
                return min(body * c * (0.35 + 0.65 * saturate(dot(n, l.direction))) + c * glint, 3.0);     // a flashlight near by must not burn a hole
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float fast = saturate(length(i.flow.xy) / 0.9);
                float fleck;
                float2 r = Ripples(i.positionWS.xz, i.flow.xy / 0.9, fast, fleck);
                fleck *= _Foam * saturate(i.flow.z * 8.0);
                half3 n = normalize(half3(r.x, 1.0, r.y));
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half lost = 1.0 - exp(-max(i.flow.z, 0.0) * _Thick);
                half3 body = lerp(lerp(_Shallow.rgb, _Deep.rgb, lost), half3(0.42, 0.43, 0.38), fleck);

                half3 c = body * SampleSH(n);
                c += Lit(GetMainLight(TransformWorldToShadowCoord(i.positionWS), i.positionWS, half4(1, 1, 1, 1)), n, v, body);
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = i.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        c += Lit(GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1)), n, v, body);
                    LIGHT_LOOP_END
                #endif

                half edge = 0.06 + 0.94 * pow(1.0 - saturate(dot(n, v)), 3.0);
                half3 to = reflect(-v, n);
                half3 sky = SAMPLE_TEXTURECUBE_LOD(_Sky, sampler_Sky, half3(to.x, abs(to.y) + 0.02, to.z), 1.0).rgb;
                sky = lerp(sky, dot(sky, half3(0.3, 0.59, 0.11)).xxx, _Grey) * _Mirror;
                half alpha = saturate(max(max(lost, fleck), edge * saturate(i.flow.z * 20.0))) * i.flow.w;
                c = MixFog(c + sky * edge, i.fog);
                return half4(c, alpha);
            }
            ENDHLSL
        }
    }
}
