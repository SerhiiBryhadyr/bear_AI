using UnityEngine;
using UnityEngine.Rendering;

// =====================================================================
// LightingPreset — один «вигляд» сцени (D-87, 1.12).
//   Day   — для роботи з картою: без туману й стилізації.
//   Night — для тестів ведмедя: місяць, нічне небо, туман, постобробка.
// Лише дані, як ScatterPreset. Застосовує і записує їх LightingSwitcher.
// Створити: кнопка «Створити пресети» на LightingSwitcher (Day + Night разом)
// або Project → Create → World → Lighting Preset.
// =====================================================================
[CreateAssetMenu(menuName = "World/Lighting Preset", fileName = "LightingPreset")]
public class LightingPreset : ScriptableObject
{
    // ===== Світло: сонце вдень, місяць уночі =====
    [Header("Світло (Directional Light)")]
    [Tooltip("Поворот світла (градуси). X — висота над горизонтом: менше — довші тіні")]
    public Vector3 lightRotation = new Vector3(50f, -30f, 0f);
    public Color lightColor = Color.white;
    [Min(0f)] public float lightIntensity = 1f;
    [Tooltip("Indirect Multiplier — скільки світла відбивається від поверхонь")]
    [Min(0f)] public float indirectMultiplier = 1f;
    public LightShadows shadowType = LightShadows.Soft;
    [Range(0f, 1f)] public float shadowStrength = 1f;

    // ===== Небо й заповнююче світло =====
    [Header("Небо (Skybox)")]
    public Material skybox;

    [Header("Environment Lighting — заповнююче світло")]
    [Tooltip("Skybox — з неба; Trilight — три кольори (Gradient у вікні Lighting); Flat — один колір")]
    public AmbientMode ambientMode = AmbientMode.Skybox;
    [Tooltip("Лише для Skybox")]
    [Min(0f)] public float ambientIntensity = 1f;
    [Tooltip("Gradient: небо. Flat: єдиний колір")]
    public Color ambientSky = Color.gray;
    [Tooltip("Gradient: горизонт")]
    public Color ambientEquator = Color.gray;
    [Tooltip("Gradient: земля")]
    public Color ambientGround = Color.gray;

    [Header("Відблиски (Environment Reflections)")]
    [Range(0f, 1f)] public float reflectionIntensity = 1f;

    // ===== Туман (Lighting → Fog) =====
    [Header("Туман")]
    public bool fog = false;
    public Color fogColor = Color.gray;
    public FogMode fogMode = FogMode.ExponentialSquared;
    [Tooltip("Для Exponential і Exponential Squared")]
    [Min(0f)] public float fogDensity = 0.01f;
    [Tooltip("Лише для Linear: де туман починається (м)")]
    public float fogStart = 0f;
    [Tooltip("Лише для Linear: де туман закриває все (м)")]
    public float fogEnd = 300f;

    // ===== Постобробка =====
    [Header("Постобробка (Global Volume)")]
    [Tooltip("Профіль для Global Volume. Порожньо — Volume вимикається (день без стилізації)")]
    public VolumeProfile volumeProfile;
}
