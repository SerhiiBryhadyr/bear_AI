using UnityEngine;
using UnityEngine.Rendering;

// =====================================================================
// LightingSwitcher — перемикає сцену між пресетами день / ніч (D-87, 1.12).
// Кнопки — в Inspector (Editor/LightingSwitcherEditor) і меню Tools → Lighting.
// У Play клавіша N перемикає день ↔ ніч — порівняти видимість під час тесту.
// Що змінює: Directional Light (поворот, колір, сила, тіні), налаштування
// сцени (небо, заповнююче світло, відблиски, туман) і профіль Global Volume.
// Ведмідь світла не «бачить» — на AI це не впливає.
// Ставити на порожній об'єкт Lighting; без цього компонента все як було.
// =====================================================================
public class LightingSwitcher : MonoBehaviour
{
    [Header("Що перемикаємо")]
    [Tooltip("Сонце / місяць")]
    public Light sun;
    [Tooltip("Global Volume для постобробки; «Створити пресети» створить свій, якщо порожньо")]
    public Volume volume;

    [Header("Пресети")]
    public LightingPreset day;
    public LightingPreset night;

    [Header("Play")]
    [Tooltip("Клавіша в Play: день ↔ ніч")]
    public KeyCode toggleKey = KeyCode.N;

    [Tooltip("Останній застосований пресет (лише показ)")]
    public LightingPreset current;

    // ===== Play: день ↔ ніч клавішею =====
    void Update()
    {
        if (Input.GetKeyDown(toggleKey))
        {
            LightingPreset next = (current == night) ? day : night;
            Apply(next);
            if (next != null)
                Debug.Log("[Lighting] " + next.name);
        }
    }

    // ===== Застосувати пресет до сцени =====
    public void Apply(LightingPreset p)
    {
        if (p == null)
        {
            Debug.LogWarning("[Lighting] preset slot is empty");
            return;
        }

        // Світло
        if (sun != null)
        {
            sun.transform.rotation = Quaternion.Euler(p.lightRotation);
            sun.color = p.lightColor;
            sun.intensity = p.lightIntensity;
            sun.bounceIntensity = p.indirectMultiplier;
            sun.shadows = p.shadowType;
            sun.shadowStrength = p.shadowStrength;
            RenderSettings.sun = sun;        // Sun Source у вікні Lighting
        }

        // Небо й заповнююче світло
        RenderSettings.skybox = p.skybox;
        RenderSettings.ambientMode = p.ambientMode;
        RenderSettings.ambientIntensity = p.ambientIntensity;
        RenderSettings.ambientSkyColor = p.ambientSky;
        RenderSettings.ambientEquatorColor = p.ambientEquator;
        RenderSettings.ambientGroundColor = p.ambientGround;
        RenderSettings.reflectionIntensity = p.reflectionIntensity;

        // Туман
        RenderSettings.fog = p.fog;
        RenderSettings.fogColor = p.fogColor;
        RenderSettings.fogMode = p.fogMode;
        RenderSettings.fogDensity = p.fogDensity;
        RenderSettings.fogStartDistance = p.fogStart;
        RenderSettings.fogEndDistance = p.fogEnd;

        // Постобробка: sharedProfile — сам файл профілю, без копії
        if (volume != null)
        {
            volume.sharedProfile = p.volumeProfile;
            volume.enabled = p.volumeProfile != null;
        }

        DynamicGI.UpdateEnvironment();       // перерахувати заповнення з нового неба
        current = p;
    }

    // ===== Записати те, що зараз у сцені, у пресет =====
    // Налаштував руками → записав; пресет потім відтворює це одним кліком.
    public void Capture(LightingPreset p)
    {
        if (p == null)
            return;

        if (sun != null)
        {
            p.lightRotation = sun.transform.eulerAngles;
            p.lightColor = sun.color;
            p.lightIntensity = sun.intensity;
            p.indirectMultiplier = sun.bounceIntensity;
            p.shadowType = sun.shadows;
            p.shadowStrength = sun.shadowStrength;
        }

        p.skybox = RenderSettings.skybox;
        p.ambientMode = RenderSettings.ambientMode;
        p.ambientIntensity = RenderSettings.ambientIntensity;
        p.ambientSky = RenderSettings.ambientSkyColor;
        p.ambientEquator = RenderSettings.ambientEquatorColor;
        p.ambientGround = RenderSettings.ambientGroundColor;
        p.reflectionIntensity = RenderSettings.reflectionIntensity;

        p.fog = RenderSettings.fog;
        p.fogColor = RenderSettings.fogColor;
        p.fogMode = RenderSettings.fogMode;
        p.fogDensity = RenderSettings.fogDensity;
        p.fogStart = RenderSettings.fogStartDistance;
        p.fogEnd = RenderSettings.fogEndDistance;

        p.volumeProfile = (volume != null && volume.enabled) ? volume.sharedProfile : null;
        current = p;
    }
}
