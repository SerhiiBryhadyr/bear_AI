using System.Collections.Generic;
using System.Text;
using UnityEngine;

// =====================================================================
// DrawDistances — що і до якої відстані малює камера + туман, який ховає
// цю межу (оптимізація, 23.12).
// ---------------------------------------------------------------------
// Навіщо: відеочип малював повні моделі трави й кущів до 450 м, хоча
// далі ~100 м їх майже не видно. Тут — своя дальність для кожного типу:
//   дрібна рослинність (трава, папороть, квіти) — найближча;
//   кущі (шари Foliage, BushSparse) — середня;
//   усе решта (дерева, будинки, terrain) — до кінця туману.
//
// Працює ЛИШЕ в Play і нічого не змінює у файлах: після Stop усе як було.
// Ведмедя не змінює: колайдери, шелест, укриття й NavMesh ті самі.
// Дрібній рослинності без колайдера на час Play дається окремий шар —
// промені й фізика її не бачили й раніше.
//
// Знята галочка Use Draw Distances (або клавіша K у Play) — рівно стара
// картинка: зручно стати на місце, натиснути K і порівняти FPS.
// Ставити на Main Camera.
// =====================================================================
[RequireComponent(typeof(Camera))]
public class DrawDistances : MonoBehaviour
{
    [Header("Перемикач")]
    [Tooltip("Знято — стара поведінка: усе до Far камери, туман із пресета")]
    public bool useDrawDistances = true;
    [Tooltip("Клавіша в Play: увімкнути / вимкнути, щоб порівняти на тому самому місці")]
    public KeyCode toggleKey = KeyCode.K;

    [Header("Дальність (м)")]
    [Tooltip("Трава, папороть, квіти, верес — об'єкти без колайдера")]
    [Min(10f)] public float smallPlants = 100f;
    [Tooltip("Кущі — шари Foliage і BushSparse")]
    [Min(10f)] public float bushes = 150f;
    [Tooltip("Скільки ще метрів малювати за кінцем туману (Far камери = кінець туману + запас)")]
    [Min(0f)] public float beyondFog = 30f;

    [Header("Туман")]
    [Tooltip("Знято — туман лишається з пресета світла, Far камери не змінюється")]
    public bool useFog = true;
    [Tooltip("Ближче — туману немає (м)")]
    [Min(0f)] public float fogStart = 50f;
    [Tooltip("Далі — суцільний туман (м)")]
    [Min(20f)] public float fogEnd = 200f;
    [Tooltip("Колір туману вдень: у пресеті Day туману немає. Уночі колір — з пресета Night")]
    public Color dayFogColor = new Color(0.62f, 0.67f, 0.72f);

    [Header("Небо в кінці туману")]
    [Tooltip("Небо біля горизонту — точно того кольору, що й туман: край карти не видно темним силуетом. Лише для неба з серпанком (ніч)")]
    public bool matchSky = true;
    [Tooltip("До цієї висоти (градуси над горизонтом) небо повністю кольору туману. Далі плавно відкривається до Haze Height неба (34)")]
    [Range(1f, 25f)] public float skyFogHeight = 8f;
    [Tooltip("У долині серпанок сам піднімається до верхівок дерев на схилах навколо (D-113). Знято — завжди Sky Fog Height")]
    public bool followHills = true;
    [Tooltip("Найвище, куди може піднятися суцільний серпанок (градуси): вище — туман з'їсть місяць і зорі")]
    [Range(8f, 45f)] public float highestSkyFog = 28f;
    [Tooltip("Висота дерев на гребенях (м), яку додаємо до рельєфу")]
    [Min(0f)] public float treeTop = 25f;

    [Header("Що вважати дрібною рослинністю")]
    [Tooltip("Частина назви об'єкта або меша. Об'єкти з колайдером не беруться ніколи")]
    public string[] smallNames = { "Grass", "Fern", "Heather", "Shrub", "Plant", "Dandelion", "Flower", "Twig" };
    [Tooltip("Більше за цей розмір (м) — не дрібне")]
    [Min(0.5f)] public float smallMaxSize = 5f;
    [Tooltip("Вільний шар без назви, на який дрібне переходить на час Play")]
    [Range(8, 30)] public int smallLayer = 29;

    // ===== Стан =====
    Camera cam;
    bool applied;                                   // нова поведінка зараз увімкнена
    readonly List<GameObject> small = new List<GameObject>();

    // Що було до нас — щоб вимкнення повернуло рівно те саме
    float oldFar;
    float[] oldLayerDistances;
    bool oldSpherical;
    bool oldFog;
    Color oldFogColor;
    FogMode oldFogMode;
    float oldFogStart, oldFogEnd;
    bool fogTaken;
    Material oldSky;                                // небо з пресета (файл не змінюємо)
    Material ourSky;                                // його копія на час Play
    float skyFogNow = -1f;                          // суцільний серпанок зараз (градуси), рухається плавно
    float skyFogWanted;                             // куди рухається
    float nextLook;                                 // коли знову міряти схили

    // Останні застосовані числа: зміна в Inspector під час Play діє одразу
    float usedSmall, usedBushes, usedBeyond, usedFogEnd;
    bool usedUseFog;

    void Start()
    {
        cam = GetComponent<Camera>();
        FindSmallPlants();
        if (useDrawDistances)
            TurnOn();
        else
            Debug.Log("[Draw] off - old picture");
    }

    void Update()
    {
        if (Input.GetKeyDown(toggleKey))
            useDrawDistances = !useDrawDistances;

        if (useDrawDistances && !applied) TurnOn();
        else if (!useDrawDistances && applied) TurnOff();
    }

    // Після всіх Update: клавіша N (день / ніч) могла поставити туман пресета
    void LateUpdate()
    {
        if (!applied)
            return;
        if (NumbersChanged())
            ApplyDistances();
        KeepFog();
    }

    void OnDisable()
    {
        if (applied)
            TurnOff();
    }

    // ===== Увімкнути =====
    void TurnOn()
    {
        oldFar = cam.farClipPlane;
        oldLayerDistances = cam.layerCullDistances;
        oldSpherical = cam.layerCullSpherical;

        foreach (GameObject plant in small)
            if (plant != null) plant.layer = smallLayer;

        applied = true;
        ApplyDistances();
        KeepFog();
        Debug.Log($"[Draw] ON: small plants {smallPlants:0} m ({small.Count} objects), bushes {bushes:0} m, " +
                  $"far {cam.farClipPlane:0} m, fog {(useFog ? $"{fogStart:0}-{fogEnd:0} m" : "from the preset")}");
    }

    // ===== Вимкнути: повернути все, як було =====
    void TurnOff()
    {
        applied = false;
        foreach (GameObject plant in small)
            if (plant != null) plant.layer = 0;             // беремо лише об'єкти з шару Default

        if (cam != null)
        {
            cam.farClipPlane = oldFar;
            cam.layerCullDistances = oldLayerDistances;
            cam.layerCullSpherical = oldSpherical;
        }
        GiveFogBack();
        Debug.Log($"[Draw] OFF: old picture, far {oldFar:0} m");
    }

    // ===== Дальність для кожного шару =====
    void ApplyDistances()
    {
        float[] distances = new float[32];                  // 0 = до Far камери
        distances[smallLayer] = smallPlants;
        SetByName(distances, "Foliage", bushes);
        SetByName(distances, "BushSparse", bushes);
        cam.layerCullDistances = distances;
        cam.layerCullSpherical = true;                      // межа — коло: поворот камери нічого не «вмикає»
        cam.farClipPlane = useFog ? Mathf.Max(fogEnd + beyondFog, 50f) : oldFar;

        if (!useFog)
            GiveFogBack();
        usedSmall = smallPlants; usedBushes = bushes; usedBeyond = beyondFog;
        usedFogEnd = fogEnd; usedUseFog = useFog;
    }

    static void SetByName(float[] distances, string layerName, float distance)
    {
        int layer = LayerMask.NameToLayer(layerName);
        if (layer >= 0)
            distances[layer] = distance;
    }

    bool NumbersChanged()
    {
        return usedSmall != smallPlants || usedBushes != bushes || usedBeyond != beyondFog
            || usedFogEnd != fogEnd || usedUseFog != useFog;
    }

    // ===== Туман: наш лінійний замість пресета =====
    // Якщо туман у сцені не наш (старт або щойно натиснули N) — запам'ятати
    // його, щоб повернути, і поставити свій. Колір уночі лишається з пресета,
    // тому серпанок неба (Panoramic Haze) збігається з туманом.
    void KeepFog()
    {
        if (!useFog)
            return;

        bool ours = fogTaken && RenderSettings.fog && RenderSettings.fogMode == FogMode.Linear;
        if (!ours)
        {
            oldFog = RenderSettings.fog;
            oldFogColor = RenderSettings.fogColor;
            oldFogMode = RenderSettings.fogMode;
            oldFogStart = RenderSettings.fogStartDistance;
            oldFogEnd = RenderSettings.fogEndDistance;
            fogTaken = true;
        }

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogStartDistance = Mathf.Min(fogStart, fogEnd - 1f);
        RenderSettings.fogEndDistance = fogEnd;
        RenderSettings.fogColor = SkyFog(oldFog ? oldFogColor : dayFogColor);
    }

    // ===== Небо біля горизонту = туман =====
    // Серпанок неба яскравіший за туман у Haze Brightness разів, тому далека
    // земля, повністю в тумані, стояла темним силуетом на світлішому небі.
    // Робимо туман таким самим яскравим, як серпанок, а в копії неба —
    // множник 1 і суцільний серпанок до Sky Fog Height. Файл неба не чіпаємо.
    static readonly int HazeBrightness = Shader.PropertyToID("_HazeBrightness");
    static readonly int HazeFull = Shader.PropertyToID("_HazeFull");
    static readonly int HazeHeight = Shader.PropertyToID("_HazeHeight");

    Color SkyFog(Color fog)
    {
        if (!matchSky)
        {
            GiveSkyBack();
            return fog;
        }
        Material sky = RenderSettings.skybox;
        if (sky != ourSky || ourSky == null)        // старт або N поставила небо іншого пресета
        {
            if (sky == null || !sky.HasProperty(HazeBrightness))
                return fog;                         // небо без серпанку (день)
            if (ourSky != null)
                Destroy(ourSky);
            oldSky = sky;
            ourSky = new Material(sky);
            ourSky.SetFloat(HazeBrightness, 1f);
            RenderSettings.skybox = ourSky;
        }
        FollowHills();
        ourSky.SetFloat(HazeFull, skyFogNow);
        // Перехід до чистого неба лишається таким самим широким (~26°)
        ourSky.SetFloat(HazeHeight, Mathf.Max(oldSky.GetFloat(HazeHeight), skyFogNow + 26f));
        float brighter = oldSky.GetFloat(HazeBrightness);
        Color linear = fog.linear;
        return new Color(linear.r * brighter, linear.g * brighter, linear.b * brighter, 1f).gamma;
    }

    // ===== Серпанок за рельєфом (D-113) =====
    // Двічі на секунду дивимось навколо на відстані, де туман уже густий
    // (3/4 і весь Fog End): під яким кутом видно верхівки дерев на схилах.
    // Найвищий кут — до нього небо має бути кольору туману. На рівному це
    // ~8-10°, унизу долини — більше. Зміна плавна, за кілька секунд.
    void FollowHills()
    {
        if (!followHills)
        {
            skyFogNow = skyFogHeight;
            return;
        }
        if (Time.time >= nextLook)
        {
            nextLook = Time.time + 0.5f;
            Vector3 eye = cam.transform.position;
            float highest = skyFogHeight;
            for (int side = 0; side < 24; side++)
            {
                float turn = side * 15f * Mathf.Deg2Rad;
                for (int step = 0; step < 2; step++)
                {
                    float distance = fogEnd * (step == 0 ? 0.75f : 1f);
                    var place = new Vector3(eye.x + Mathf.Sin(turn) * distance, 0f, eye.z + Mathf.Cos(turn) * distance);
                    if (GroundAt(place, out float ground))
                        highest = Mathf.Max(highest, Mathf.Atan2(ground + treeTop - eye.y, distance) * Mathf.Rad2Deg);
                }
            }
            skyFogWanted = Mathf.Min(highest, highestSkyFog);
        }
        skyFogNow = skyFogNow < 0f
            ? skyFogWanted                          // старт — одразу
            : Mathf.Lerp(skyFogNow, skyFogWanted, 1f - Mathf.Exp(-0.7f * Time.deltaTime));
    }

    static bool GroundAt(Vector3 place, out float height)
    {
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain.terrainData == null)
                continue;
            Vector3 corner = terrain.transform.position, size = terrain.terrainData.size;
            if (place.x < corner.x || place.z < corner.z || place.x > corner.x + size.x || place.z > corner.z + size.z)
                continue;
            height = corner.y + terrain.SampleHeight(place);
            return true;
        }
        height = 0f;
        return false;
    }

    void GiveSkyBack()
    {
        if (ourSky == null)
            return;
        if (RenderSettings.skybox == ourSky)
            RenderSettings.skybox = oldSky;
        Destroy(ourSky);
        ourSky = null;
    }

    void GiveFogBack()
    {
        GiveSkyBack();
        if (!fogTaken)
            return;
        fogTaken = false;
        RenderSettings.fog = oldFog;
        RenderSettings.fogColor = oldFogColor;
        RenderSettings.fogMode = oldFogMode;
        RenderSettings.fogStartDistance = oldFogStart;
        RenderSettings.fogEndDistance = oldFogEnd;
    }

    // ===== Знайти дрібну рослинність (один раз на старті) =====
    // Умови разом: шар Default, жодного колайдера на об'єкті, назва зі списку,
    // розмір до Small Max Size. Дочірні об'єкти шару не успадковують.
    void FindSmallPlants()
    {
        small.Clear();
        var perMesh = new Dictionary<string, int>();
        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            GameObject thing = r.gameObject;
            if (thing.layer != 0)
                continue;
            MeshFilter filter = r.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                continue;
            string meshName = mesh.name;
            if (!NameFits(meshName) && !NameFits(thing.name))
                continue;
            Vector3 size = r.bounds.size;
            if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) > smallMaxSize)
                continue;
            if (r.GetComponent<Collider>() != null)
                continue;

            small.Add(thing);
            perMesh.TryGetValue(meshName, out int count);
            perMesh[meshName] = count + 1;
        }

        // Що саме взяли — у лог: перевірити, чи не потрапило зайве
        var names = new List<KeyValuePair<string, int>>(perMesh);
        names.Sort((a, b) => b.Value.CompareTo(a.Value));
        var line = new StringBuilder("[Draw] small plants: ");
        for (int i = 0; i < names.Count && i < 25; i++)
            line.Append(names[i].Key).Append(" x").Append(names[i].Value).Append(", ");
        line.Append("total ").Append(small.Count);
        Debug.Log(line.ToString());
    }

    bool NameFits(string text)
    {
        foreach (string part in smallNames)
            if (!string.IsNullOrEmpty(part) && text.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }
}
