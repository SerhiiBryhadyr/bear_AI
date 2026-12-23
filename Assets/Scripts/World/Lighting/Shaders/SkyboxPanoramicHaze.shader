// =====================================================================
// Skybox/Panoramic Haze — нічне небо з серпанком біля горизонту (D-87, 2.12).
//
// Те саме, що вбудований Skybox/Panoramic (HDRI 360°, Exposure, Rotation,
// Tint — назви ті самі, тож значення переходять при зміні шейдера), плюс:
//   1. Серпанок: від горизонту до Haze Height (градуси) небо плавно
//      переходить у колір туману з вікна Lighting (Fog → Color). Туман
//      ніби піднімається над верхівками дерев — без різкого шва
//      «туманні дерева → чисте небо».
//   2. Яскраві плями (місяць і його ореол на фото): усе, що яскравіше
//      за Highlight Knee, м'яко стискається до Highlight Max. Небо можна
//      висвітлити Exposure, а місяць не сліпитиме.
//   3. Haze Full (24.12): 0 — вимкнено, все як раніше.
// Use Lighting Fog Color вимкнено — колір серпанку береться з Haze Color.
// Нижче горизонту — повністю колір серпанку (землю й так закриває рельєф).
// =====================================================================
Shader "Skybox/Panoramic Haze"
{
    Properties
    {
        _Tint ("Tint Color", Color) = (.5, .5, .5, .5)
        [Gamma] _Exposure ("Exposure", Range(0, 8)) = 1.0
        _Rotation ("Rotation", Range(0, 360)) = 0
        [NoScaleOffset] _MainTex ("Spherical (HDR)", 2D) = "grey" {}

        [Header(Haze near the horizon)]
        _HazeHeight ("Haze Height (degrees)", Range(1, 45)) = 12
        _HazeStrength ("Haze Strength", Range(0, 1)) = 1
        _HazeSoftness ("Haze Softness", Range(0.2, 4)) = 1.5
        _HazeBrightness ("Haze Brightness", Range(0, 3)) = 1
        _HazeFull ("Haze Full up to (degrees, 0 = off)", Range(0, 30)) = 0
        [Toggle] _UseFogColor ("Use Lighting Fog Color", Float) = 1
        _HazeColor ("Haze Color (if fog color is off)", Color) = (0.12, 0.16, 0.21, 1)

        [Header(Bright spots and moon)]
        _HighlightKnee ("Highlight Knee", Range(0.1, 4)) = 0.8
        _HighlightMax ("Highlight Max", Range(0.2, 8)) = 1.5
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            half4 _MainTex_HDR;
            half4 _Tint;
            half _Exposure;
            float _Rotation;
            float _HazeHeight, _HazeStrength, _HazeSoftness, _HazeBrightness, _UseFogColor, _HazeFull;
            half4 _HazeColor;
            float _HighlightKnee, _HighlightMax;

            // ===== Поворот неба навколо вертикалі (як у Panoramic) =====
            float3 RotateAroundYInDegrees (float3 vertex, float degrees)
            {
                float alpha = degrees * UNITY_PI / 180.0;
                float sina, cosa;
                sincos(alpha, sina, cosa);
                float2x2 m = float2x2(cosa, -sina, sina, cosa);
                return float3(mul(m, vertex.xz), vertex.y).xzy;
            }

            // ===== Напрямок погляду → координати на панорамі 360° =====
            inline float2 ToRadialCoords (float3 coords)
            {
                float3 n = normalize(coords);
                float latitude = acos(n.y);
                float longitude = atan2(n.z, n.x);
                float2 sphereCoords = float2(longitude, latitude) * float2(0.5 / UNITY_PI, 1.0 / UNITY_PI);
                return float2(0.5, 1.0) - sphereCoords;
            }

            struct appdata_t
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 texcoord : TEXCOORD0;     // напрямок погляду (висота над горизонтом — з .y)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 rotated = RotateAroundYInDegrees(v.vertex.xyz, _Rotation);
                o.vertex = UnityObjectToClipPos(rotated);
                o.texcoord = v.vertex.xyz;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 dir = normalize(i.texcoord);

                // Небо з HDRI (без mip — щоб не було шва на стику панорами)
                half4 tex = tex2Dlod(_MainTex, float4(ToRadialCoords(dir), 0, 0));
                half3 c = DecodeHDR(tex, _MainTex_HDR);
                c = c * _Tint.rgb * unity_ColorSpaceDouble.rgb * _Exposure;

                // 1. Яскраві плями: м'яко стискаємо все вище Knee до Max
                half peak = max(c.r, max(c.g, c.b));
                if (peak > _HighlightKnee)
                {
                    half range = max(_HighlightMax - _HighlightKnee, 0.001);
                    half over = peak - _HighlightKnee;
                    half newPeak = _HighlightKnee + over / (1.0 + over / range);
                    c *= newPeak / peak;
                }

                // 2. Серпанок: 1 на горизонті й нижче → 0 на висоті Haze Height
                float horizon = saturate(1.0 - dir.y / sin(radians(_HazeHeight)));
                float haze = pow(horizon, _HazeSoftness) * _HazeStrength;
                // Haze Full > 0 (DrawDistances, 24.12): до цієї висоти небо повністю
                // кольору туману — далекі гори зливаються з ним, — а далі плавно
                // з обох боків сходить до Haze Height, без видимої лінії
                if (_HazeFull > 0.0)
                {
                    float full = sin(radians(_HazeFull));
                    float top = max(sin(radians(_HazeHeight)), full + 0.05);
                    haze = (1.0 - smoothstep(full, top, dir.y)) * _HazeStrength;
                }
                half3 hazeColor = lerp(_HazeColor.rgb, unity_FogColor.rgb, _UseFogColor) * _HazeBrightness;
                c = lerp(c, hazeColor, haze);

                return half4(c, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
