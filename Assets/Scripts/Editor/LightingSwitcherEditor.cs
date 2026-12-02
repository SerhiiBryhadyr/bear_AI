using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// =====================================================================
// LightingSwitcherEditor — кнопки для LightingSwitcher (D-87, 1.12).
//   «Створити пресети»        — один раз: Day (з поточної сцени, без туману
//                               й постобробки), Night (стартові числа ночі),
//                               Sky_Night, Night_Volume і свій Global Volume.
//                               Наявні файли не перезаписує.
//   «День» / «Ніч»            — застосувати пресет до сцени (Cmd+S зберігає).
//   «Записати поточне → …»    — забрати те, що зараз у сцені, у пресет
//                               (з підтвердженням, 1.12).
// Меню: Tools → Lighting → День / Ніч.
// Файли — Assets/Scripts/World/Lighting/Presets/.
// =====================================================================
[CustomEditor(typeof(LightingSwitcher))]
public class LightingSwitcherEditor : Editor
{
    const string Parent = "Assets/Scripts/World/Lighting";
    const string Folder = Parent + "/Presets";

    // ===== Inspector: поля + кнопки =====
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        LightingSwitcher s = (LightingSwitcher)target;

        EditorGUILayout.Space();
        if (s.day == null || s.night == null)
        {
            if (GUILayout.Button("Створити пресети (Day, Night, Volume)", GUILayout.Height(26)))
                Setup(s);
            EditorGUILayout.Space();
        }

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = s.day != null;
        if (GUILayout.Button("День", GUILayout.Height(26))) ApplyWithUndo(s, s.day);
        GUI.enabled = s.night != null;
        if (GUILayout.Button("Ніч", GUILayout.Height(26))) ApplyWithUndo(s, s.night);
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = s.day != null;
        if (GUILayout.Button("Записати поточне → День")) CaptureToAsset(s, s.day);
        GUI.enabled = s.night != null;
        if (GUILayout.Button("Записати поточне → Ніч")) CaptureToAsset(s, s.night);
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();
    }

    // ===== Меню Tools → Lighting =====
    [MenuItem("Tools/Lighting/День")]
    static void MenuDay()
    {
        LightingSwitcher s = FindSwitcher();
        if (s != null) ApplyWithUndo(s, s.day);
    }

    [MenuItem("Tools/Lighting/Ніч")]
    static void MenuNight()
    {
        LightingSwitcher s = FindSwitcher();
        if (s != null) ApplyWithUndo(s, s.night);
    }

    static LightingSwitcher FindSwitcher()
    {
        LightingSwitcher s = Object.FindObjectOfType<LightingSwitcher>();
        if (s == null)
            Debug.LogWarning("[Lighting] У сцені немає LightingSwitcher — додай компонент на порожній об'єкт Lighting.");
        return s;
    }

    // ===== Застосувати (з Undo для світла й Volume) =====
    // Undo повертає світло і Volume; небо й туман — повторною кнопкою «День» / «Ніч».
    static void ApplyWithUndo(LightingSwitcher s, LightingPreset p)
    {
        if (p == null)
            return;

        List<Object> objs = new List<Object> { s };
        if (s.sun != null) { objs.Add(s.sun); objs.Add(s.sun.transform); }
        if (s.volume != null) objs.Add(s.volume);
        Undo.RecordObjects(objs.ToArray(), "Lighting: " + p.name);

        s.Apply(p);

        if (!Application.isPlaying)
            EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
        SceneView.RepaintAll();
    }

    // ===== Записати поточну сцену у файл пресета =====
    static void CaptureToAsset(LightingSwitcher s, LightingPreset p)
    {
        if (p == null)
            return;

        // Підтвердження: випадковий клік не перезапише пресет (1.12)
        string msg = "Записати поточну сцену в «" + p.name + "»?\nСтарі значення пресета зникнуть (повернути — лише з git).";
        if (Application.isPlaying)
            msg += "\n\nЗараз Play: запишеться те, що в сцені зараз; пресет після Stop лишиться.";
        if (!EditorUtility.DisplayDialog("Перезаписати пресет?", msg, "Записати", "Скасувати"))
            return;

        Undo.RecordObject(p, "Capture lighting → " + p.name);
        s.Capture(p);
        EditorUtility.SetDirty(p);
        AssetDatabase.SaveAssets();
        Debug.Log("[Lighting] Поточну сцену записано в " + p.name);
    }

    // ===== Один раз: створити Day, Night, нічне небо, профіль і Volume =====
    static void Setup(LightingSwitcher s)
    {
        Undo.RecordObject(s, "Lighting setup");
        EnsureFolder();

        // Світло: Sun Source сцени або перший Directional Light
        if (s.sun == null)
            s.sun = RenderSettings.sun;
        if (s.sun == null)
        {
            foreach (Light l in Object.FindObjectsOfType<Light>())
            {
                if (l.type == LightType.Directional) { s.sun = l; break; }
            }
        }

        // Свій Global Volume під Lighting (чужі Volume не чіпаємо)
        if (s.volume == null)
        {
            foreach (Volume other in Object.FindObjectsOfType<Volume>())
                Debug.LogWarning("[Lighting] У сцені вже є Volume «" + other.name + "» — його ефекти змішуються з нічними.");

            GameObject go = new GameObject("Global Volume");
            Undo.RegisterCreatedObjectUndo(go, "Create Global Volume");
            go.transform.SetParent(s.transform, false);
            Volume v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.enabled = false;                 // вдень вимкнений
            s.volume = v;
        }

        // Day — поточна сцена, але без туману й постобробки (день — для карти)
        if (s.day == null)
        {
            s.day = LoadOrCreate(Folder + "/Day.asset", out bool isNew);
            if (isNew)
            {
                s.Capture(s.day);
                s.day.fog = false;
                s.day.volumeProfile = null;
                EditorUtility.SetDirty(s.day);
            }
        }

        // Night — стартові числа ночі (далі калібруємо й «Записати → Ніч»)
        if (s.night == null)
        {
            s.night = LoadOrCreate(Folder + "/Night.asset", out bool isNew);
            if (isNew)
            {
                FillNight(s, s.night);
                EditorUtility.SetDirty(s.night);
            }
        }

        s.current = null;
        AssetDatabase.SaveAssets();
        EditorUtility.SetDirty(s);
        EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
        WarnIfNoPostProcessing();
        Debug.Log("[Lighting] Пресети готові (" + Folder + "). Натисни «Ніч», щоб побачити ніч.");
    }

    // ===== Стартові числа ночі (олівцем, D-87): «кіно-ніч» =====
    static void FillNight(LightingSwitcher s, LightingPreset n)
    {
        float y = (s.sun != null) ? s.sun.transform.eulerAngles.y : -30f;
        n.lightRotation = new Vector3(30f, y, 0f);   // місяць низько — довгі тіні
        n.lightColor = Hex("A0B4FF");                // холодне місячне світло
        n.lightIntensity = 0.5f;
        n.indirectMultiplier = 1f;
        n.shadowType = LightShadows.Soft;
        n.shadowStrength = 0.7f;

        n.skybox = NightSky();
        n.ambientMode = AmbientMode.Trilight;        // Gradient: небо світліше за землю
        n.ambientIntensity = 1f;
        n.ambientSky = Hex("1B2A4A");
        n.ambientEquator = Hex("101A2C");
        n.ambientGround = Hex("05080D");
        n.reflectionIntensity = 0.5f;

        n.fog = true;                                // ~15% на 40 м, ~60% на 100 м
        n.fogColor = Hex("1A2333");
        n.fogMode = FogMode.ExponentialSquared;
        n.fogDensity = 0.01f;

        n.volumeProfile = NightVolume();
    }

    // ===== Нічне небо: Skybox/Procedural, «сонце» = місяць =====
    static Material NightSky()
    {
        string path = Folder + "/Sky_Night.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null)
            return m;

        Shader sh = Shader.Find("Skybox/Procedural");
        if (sh == null)
        {
            Debug.LogWarning("[Lighting] Немає шейдера Skybox/Procedural — небо для ночі не створено.");
            return null;
        }

        m = new Material(sh);
        m.SetFloat("_SunDisk", 1f);                  // Simple
        m.DisableKeyword("_SUNDISK_NONE");
        m.DisableKeyword("_SUNDISK_HIGH_QUALITY");
        m.EnableKeyword("_SUNDISK_SIMPLE");
        m.SetFloat("_SunSize", 0.02f);
        m.SetFloat("_SunSizeConvergence", 10f);
        m.SetFloat("_AtmosphereThickness", 0.4f);
        m.SetColor("_SkyTint", Hex("2A3A66"));
        m.SetColor("_GroundColor", Hex("0A0D14"));
        m.SetFloat("_Exposure", 0.25f);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // ===== Нічна постобробка: ACES, експозиція, холодний відтінок, слабкий bloom =====
    static VolumeProfile NightVolume()
    {
        string path = Folder + "/Night_Volume.asset";
        VolumeProfile prof = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
        if (prof != null)
            return prof;

        prof = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(prof, path);

        Tonemapping tone = AddOverride<Tonemapping>(prof);
        tone.mode.Override(TonemappingMode.ACES);

        ColorAdjustments color = AddOverride<ColorAdjustments>(prof);
        color.postExposure.Override(0.5f);          // головна ручка яскравості
        color.saturation.Override(-25f);
        color.colorFilter.Override(Hex("D8E4FF"));

        Bloom bloom = AddOverride<Bloom>(prof);      // під ліхтар у майбутньому
        bloom.threshold.Override(1.1f);
        bloom.intensity.Override(0.2f);

        EditorUtility.SetDirty(prof);
        return prof;
    }

    static T AddOverride<T>(VolumeProfile prof) where T : VolumeComponent
    {
        T c = prof.Add<T>();
        c.name = typeof(T).Name;
        c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
        AssetDatabase.AddObjectToAsset(c, prof);
        return c;
    }

    // ===== Допоміжне =====
    static LightingPreset LoadOrCreate(string path, out bool isNew)
    {
        LightingPreset p = AssetDatabase.LoadAssetAtPath<LightingPreset>(path);
        isNew = p == null;
        if (isNew)
        {
            p = ScriptableObject.CreateInstance<LightingPreset>();
            AssetDatabase.CreateAsset(p, path);
        }
        return p;
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder(Parent))
            AssetDatabase.CreateFolder("Assets/Scripts/World", "Lighting");
        if (!AssetDatabase.IsValidFolder(Folder))
            AssetDatabase.CreateFolder(Parent, "Presets");
    }

    static void WarnIfNoPostProcessing()
    {
        foreach (Camera cam in Object.FindObjectsOfType<Camera>())
        {
            UniversalAdditionalCameraData data = cam.GetComponent<UniversalAdditionalCameraData>();
            if (data != null && !data.renderPostProcessing)
                Debug.LogWarning("[Lighting] Камера «" + cam.name + "»: вимкнено Post Processing — нічної постобробки на ній не буде видно (Camera → Rendering → Post Processing).");
        }
    }

    static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out Color c);
        return c;
    }
}
