using UnityEngine;

// =====================================================================
// BearFillLight — ледь помітна підсвітка ведмедя вночі (D-90, 2.12).
//
// Навіщо: уночі ведмідь — суцільна чорна пляма, мову тіла (задні лапи,
// удар лапами, загроза D-76) не прочитати. Підсвітка вмикається лише
// тоді, коли гравець справді стежить за ведмедем. Коли ведмідь ховається
// або підкрадається непоміченим — гра «на боці ведмедя», світла немає.
//
// Як працює:
//  1. Увага гравця (0..1) росте, лише коли ВСЕ разом: гравець помітив
//     ведмедя (PlayerSightOfBear, D-16), ведмідь близько до центру
//     погляду (не краєм ока), не схований у кущах і ближче maxDistance.
//     Інакше — спадає. Як очі, що звикають до темряви: що довше
//     дивишся — то більше розрізняєш.
//  2. Яскравість іде за увагою по м'якій кривій (повільний старт і
//     повільний кінець) — без помітного «увімкнення».
//  3. Місяць: промінь від грудей ведмедя до місяця. Закрито (дерево,
//     схил) — ведмідь у тіні, повна підсвітка; чисто — під місяцем,
//     слабша, щоб не засвітити.
//  4. Контур (Rim): світло стоїть ЗА ведмедем відносно камери — освітлює
//     краї силуету, а не середину. Fixed — світло там, де його поставили.
//  5. Лише вночі (пресет Night у LightingSwitcher); вдень — 0.
//
// Налаштування: світло (Point Light) має світити ЛИШЕ шар Bear (Rendering
// Layers), інакше освітить траву навколо; ведмідь — Default + Bear.
// Ведмідь світла не «бачить» — на AI це не впливає; протестований код не
// змінено, лише читаються PlayerSightOfBear і LightingSwitcher.
// Use Fill знято — інтенсивність 0, усе як до 2.12.
//
// Порівняння (2.12, після першого тесту): клавіша L у Play — Auto → Off
// (без підсвітки) → On (повна підсвітка одразу) → Auto. У On зручно
// підбирати seenIntensity, у Off — бачити звичайного ведмедя.
// Без мерехтіння: «перестав стежити» — лише коли умови не виконуються
// stopDelay поспіль; тінь / місяць — лише після moonConfirmChecks
// однакових перевірок (тест 2.12: точка тіла ховалась за травою чи
// стовбуром на мить, і стан скакав кілька разів на секунду).
// Розташування (2.12, другий тест — у Rim різниці не видно навіть на 10):
// Rim — за ведмедем, світить бік, якого гравець не бачить; Front — перед
// ведмедем з боку камери, згори; Side — збоку й трохи позаду, згори.
// Точкове світло слабшає з відстанню (~1/d²): на 3 м доходить ~1/10.
// Третій тест (3.12): Front 0.04 — добре, але світло біля спини, а коли
// ведмідь стає на задні лапи, голова підходить до світла й «загоряється»;
// колір теплий. Тепер: висота — від землі (не від грудей), відстань 4.5 м
// (рівніше світло), яскравість сама підсилюється з відстанню
// (seenIntensity — як для світла на referenceDistance), Range — сам,
// колір — як у місяця.
// =====================================================================
[RequireComponent(typeof(Light))]
public class BearFillLight : MonoBehaviour
{
    public enum Placement { Rim, Fixed, Front, Side }   // нові — в кінці, щоб збережене в сцені не зсунулось
    public enum CompareMode { Auto, Off, On }

    [Header("Перемикач")]
    [Tooltip("Знято — підсвітки немає (як до 2.12)")]
    public bool useFill = true;

    [Header("Посилання (порожні — знайде сам)")]
    public PlayerSightOfBear playerSight;
    public BearBodyPoints bear;
    public LightingSwitcher lighting;

    [Header("Коли гравець стежить за ведмедем")]
    [Tooltip("Далі цієї відстані — не підсвічує, м")]
    public float maxDistance = 40f;
    [Tooltip("Кут від центру погляду до грудей ведмедя, градуси. Більше — «краєм ока»")]
    public float maxViewAngle = 25f;
    [Tooltip("На скільки градусів більше треба відвести погляд, щоб перестати стежити (без мерехтіння на межі)")]
    public float viewAngleHysteresis = 5f;
    [Tooltip("Скільки ведмедя має бути видно: 1 — увесь, кущ лишає 0.5 на точку. Менше — він «у кущах»")]
    [Range(0f, 1f)] public float minVisibleShare = 0.6f;
    [Tooltip("Коли вже стежить — поріг нижчий, щоб трава чи гілка на мить не обривали стеження")]
    [Range(0f, 1f)] public float keepVisibleShare = 0.4f;
    [Tooltip("Скільки секунд умови мають не виконуватися поспіль, щоб гравець «перестав стежити»")]
    public float stopDelay = 0.75f;

    [Header("Плавність, с")]
    [Tooltip("За скільки увага росте від 0 до 1")]
    public float riseTime = 4f;
    [Tooltip("За скільки увага спадає від 1 до 0")]
    public float fallTime = 4f;

    [Header("Яскравість")]
    [Tooltip("Повна підсвітка: гравець стежить, ведмідь у тіні")]
    public float seenIntensity = 0.35f;
    [Tooltip("Множник, коли ведмідь під місяцем")]
    [Range(0f, 1f)] public float moonlitMultiplier = 0.4f;
    [Tooltip("Коли гравець не стежить. 0 — ведмідь темний")]
    public float hiddenIntensity = 0f;

    [Header("Місяць")]
    [Tooltip("Що закриває місяць (тригери й кущі не рахуються)")]
    public LayerMask moonBlockers = ~0;
    [Tooltip("Як часто перевіряти тінь, с")]
    public float moonCheckInterval = 0.25f;
    [Tooltip("Скільки однакових перевірок поспіль треба, щоб змінити тінь ↔ місяць")]
    public int moonConfirmChecks = 2;
    [Tooltip("За скільки перейти тінь ↔ місяць, с")]
    public float moonBlendTime = 1.5f;
    [Tooltip("Довжина променя до місяця, м")]
    public float moonRayLength = 80f;

    [Header("Розташування світла")]
    [Tooltip("Rim — за ведмедем (контур); Front — перед ним з боку камери; Side — збоку; Fixed — де поставили")]
    public Placement placement = Placement.Rim;
    [Tooltip("Front / Side: відстань від грудей по горизонталі, м. Далі — рівніше світло: голова на задніх лапах не «загоряється»")]
    public float distanceFromBear = 4.5f;
    [Tooltip("Висота світла над землею під ведмедем, м. Від землі, а не від грудей — коли ведмідь стає на задні лапи, світло не їде вгору")]
    public float heightAboveGround = 2.6f;
    [Tooltip("Rim: скільки метрів за грудьми ведмедя (дивлячись від камери)")]
    public float rimBehind = 2.5f;
    [Tooltip("Rim / Front: зсув убік, м (+ праворуч від камери)")]
    public float rimSide = 0f;
    [Tooltip("Range = відстань до грудей + цей запас, м")]
    public float rangeMargin = 4f;
    [Tooltip("seenIntensity задано як для світла на цій відстані від грудей; далі — скрипт сам підсилює ×(d / ref)², тож відстань можна міняти без перекалібрування")]
    public float referenceDistance = 2f;

    [Header("Колір")]
    [Tooltip("Колір як у місяця (яскравість кольору вирівняна) — підсвітка не «жовтить» і зливається з ніччю. Знято — колір самого світла")]
    public bool matchMoonColor = true;

    [Header("Debug")]
    public bool logChanges = true;

    [Header("Порівняння в Play")]
    [Tooltip("Клавіша: Auto → Off → On → Auto")]
    public KeyCode compareKey = KeyCode.L;
    [Tooltip("Auto — за увагою гравця; Off — без підсвітки; On — повна підсвітка одразу (порівняти й підібрати яскравість)")]
    public CompareMode mode = CompareMode.Auto;

    [Header("Лише показ (Play)")]
    public bool followingNow;
    public bool inMoonShadeNow;
    [Range(0f, 1f)] public float attentionNow;
    public float intensityNow;
    [Tooltip("Справжня Intensity світла — з підсиленням за відстанню")]
    public float lightIntensityNow;

    private Light fill;
    private Camera cam;
    private float attention;              // 0..1 — наскільки гравець «роздивився» ведмедя
    private float shade = 1f;             // 1 — у тіні, 0 — під місяцем (плавно)
    private float shadeTarget = 1f;
    private float moonTimer;
    private float findTimer;
    private float lastGoodTime = -999f;  // коли востаннє всі умови «стежить» виконувались
    private int moonVotes;                // скільки перевірок поспіль кажуть «змінилось»
    private readonly RaycastHit[] hits = new RaycastHit[16];

    // ---------------------------------------------------------------
    // Підготовка: світло без тіней і з нулем, пошук посилань.
    // ---------------------------------------------------------------
    private void Awake()
    {
        fill = GetComponent<Light>();
        fill.shadows = LightShadows.None;   // тіні від точкового світла дорогі й тут не потрібні
        fill.intensity = 0f;
        inMoonShadeNow = true;              // старт — «у тіні», як shade = 1
    }

    private void Start()
    {
        FindReferences();
    }

    private void FindReferences()
    {
        if (playerSight == null)
            playerSight = FindFirstObjectByType<PlayerSightOfBear>();

        if (bear == null)
        {
            BearAI ai = GetComponentInParent<BearAI>();
            if (ai == null)
                ai = FindFirstObjectByType<BearAI>();
            if (ai != null)
                bear = ai.GetComponent<BearBodyPoints>();
        }

        if (lighting == null)
            lighting = FindFirstObjectByType<LightingSwitcher>();

        // Камера гравця — як у PlayerSightOfBear: спершу під гравцем, потім головна.
        if (cam == null && playerSight != null)
            cam = playerSight.GetComponentInChildren<Camera>();
        if (cam == null)
            cam = Camera.main;
    }

    // ---------------------------------------------------------------
    // Щокадру: стежить гравець? → увага → тінь / місяць → яскравість.
    // ---------------------------------------------------------------
    private void Update()
    {
        // Посилання могли з'явитися пізніше (PlayerSightOfBear додається сам) — шукаємо раз на секунду.
        if (playerSight == null || bear == null || cam == null)
        {
            findTimer -= Time.deltaTime;
            if (findTimer <= 0f)
            {
                findTimer = 1f;
                FindReferences();
            }
        }

        // Порівняння: L — Auto → Off → On.
        if (Input.GetKeyDown(compareKey))
        {
            mode = (CompareMode)(((int)mode + 1) % 3);
            Debug.Log("[Fill] compare: " + ModeText());
        }

        // Вимкнено або день — світла немає, увага скидається.
        if (!useFill || !IsNight() || bear == null)
        {
            attention = 0f;
            SetIntensity(0f);
            return;
        }

        // 1. Увага: росте, поки гравець стежить, інакше спадає.
        bool following = IsFollowing();
        if (following != followingNow && logChanges)
            LogFollowing(following);
        followingNow = following;

        float rate = following ? 1f / Mathf.Max(0.01f, riseTime) : -1f / Mathf.Max(0.01f, fallTime);
        attention = Mathf.Clamp01(attention + rate * Time.deltaTime);
        attentionNow = attention;

        // 2. Тінь чи місяць — перевірка кілька разів на секунду, перехід плавний.
        moonTimer -= Time.deltaTime;
        if (moonTimer <= 0f)
        {
            moonTimer = moonCheckInterval;
            bool inShade = InMoonShade();
            if (inShade != inMoonShadeNow)
            {
                // Міняємо лише після кількох однакових перевірок — гілка на мить не перемикає.
                moonVotes++;
                if (moonVotes >= Mathf.Max(1, moonConfirmChecks))
                {
                    moonVotes = 0;
                    inMoonShadeNow = inShade;
                    shadeTarget = inShade ? 1f : 0f;
                    if (logChanges)
                        Debug.Log(inShade ? "[Fill] bear in moon SHADE" : "[Fill] bear under the MOON");
                }
            }
            else
                moonVotes = 0;
        }
        shade = Mathf.MoveTowards(shade, shadeTarget, Time.deltaTime / Mathf.Max(0.01f, moonBlendTime));

        // 3. Яскравість: від «не стежить» до «стежить» по м'якій кривій.
        //    Off / On — для порівняння: одразу без підсвітки / одразу повна.
        float seen = seenIntensity * Mathf.Lerp(moonlitMultiplier, 1f, shade);
        if (mode == CompareMode.Off)
            SetIntensity(0f);
        else if (mode == CompareMode.On)
            SetIntensity(seen);
        else
            SetIntensity(Mathf.Lerp(hiddenIntensity, seen, Smoother(attention)));
    }

    // ---------------------------------------------------------------
    // Світло ставиться відносно камери (Rim / Front / Side) — після анімації кадру.
    // ---------------------------------------------------------------
    private void LateUpdate()
    {
        if (bear == null || cam == null)
        {
            ApplyLight(1f);
            return;
        }

        Vector3 chest = bear.GetPoint(1);

        if (placement != Placement.Fixed)
        {
            Vector3 away = chest - cam.transform.position;      // від камери крізь ведмедя
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f)
                away = bear.transform.forward;
            away.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, away);     // праворуч від камери

            Vector3 offset;
            switch (placement)
            {
                case Placement.Front:   // між камерою і ведмедем, згори — світить видимий бік
                    offset = -away * distanceFromBear + side * rimSide;
                    break;
                case Placement.Side:    // збоку й трохи позаду — пів тіла в світлі, край силуету
                    offset = side * distanceFromBear + away * (distanceFromBear * 0.3f);
                    break;
                default:                // Rim: за ведмедем — краї силуету
                    offset = away * rimBehind + side * rimSide;
                    break;
            }

            // По горизонталі — від грудей, по висоті — від землі під ведмедем.
            Vector3 basePoint = new Vector3(chest.x, bear.transform.position.y + heightAboveGround, chest.z);
            transform.position = basePoint + offset;
        }

        // Range і підсилення — за відстанню до грудей (для всіх розташувань).
        float d = Vector3.Distance(transform.position, chest);
        fill.range = d + rangeMargin;
        float k = d / Mathf.Max(0.1f, referenceDistance);
        ApplyLight(k * k);
    }

    // Справжня яскравість світла = потрібна (intensityNow) × підсилення за відстанню; колір — місяця.
    private void ApplyLight(float distanceFactor)
    {
        lightIntensityNow = intensityNow * distanceFactor;
        fill.intensity = lightIntensityNow;

        if (matchMoonColor && RenderSettings.sun != null)
        {
            Color c = RenderSettings.sun.color;
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            if (max > 0.001f)
                fill.color = new Color(c.r / max, c.g / max, c.b / max);
        }
    }

    // Гравець стежить: умови виконуються зараз, або перестали щойно (< stopDelay) —
    // мить за травою чи гілкою стеження не обриває.
    private bool IsFollowing()
    {
        bool good = ConditionsMet();
        if (good)
            lastGoodTime = Time.time;
        return good || (followingNow && Time.time - lastGoodTime < stopDelay);
    }

    // Помітив, ведмідь видно (не в кущах), близько, у центрі погляду.
    private bool ConditionsMet()
    {
        if (playerSight == null || !playerSight.HasBear || cam == null)
            return false;
        if (!playerSight.HasNoticedBear)
            return false;
        if (playerSight.DistanceToBear > maxDistance)
            return false;
        float share = followingNow ? keepVisibleShare : minVisibleShare;
        if (playerSight.VisibleShare < share)
            return false;

        // Межа кута з запасом: щоб перестати стежити, треба відвести погляд трохи далі.
        float limit = followingNow ? maxViewAngle + viewAngleHysteresis : maxViewAngle;
        return ViewAngle() <= limit;
    }

    private float ViewAngle()
    {
        Vector3 toBear = bear.GetPoint(1) - cam.transform.position;
        return Vector3.Angle(cam.transform.forward, toBear);
    }

    // Промінь від грудей до місяця: щось тверде (не ведмідь, не гравець) — тінь.
    private bool InMoonShade()
    {
        Light moon = RenderSettings.sun;
        if (moon == null || moon.type != LightType.Directional)
            return true;    // місяця немає — рахуємо тінню (повна підсвітка)

        Vector3 origin = bear.GetPoint(1);
        Vector3 toMoon = -moon.transform.forward;
        int count = Physics.RaycastNonAlloc(origin, toMoon, hits, moonRayLength, moonBlockers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Transform t = hits[i].collider.transform;
            if (t.IsChildOf(bear.transform))
                continue;
            if (playerSight != null && t.IsChildOf(playerSight.transform))
                continue;
            return true;
        }
        return false;
    }

    // Ніч — коли активний пресет Night; без LightingSwitcher — завжди ніч.
    private bool IsNight()
    {
        if (lighting == null || lighting.night == null)
            return true;
        return lighting.current == lighting.night;
    }

    private string ModeText()
    {
        switch (mode)
        {
            case CompareMode.Off: return "OFF - the bear without the fill";
            case CompareMode.On:  return "ON - full fill now (" + seenIntensity.ToString("0.00") + ", moon x" + moonlitMultiplier.ToString("0.0") + ")";
            default:              return "AUTO - by the player's attention";
        }
    }

    // Потрібна яскравість (як для світла на referenceDistance); на світло її ставить LateUpdate → ApplyLight.
    private void SetIntensity(float value)
    {
        intensityNow = value;
    }

    // Крива 0..1 з повільним стартом і кінцем (smootherstep).
    private static float Smoother(float t)
    {
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }

    private void LogFollowing(bool following)
    {
        if (following)
            Debug.Log("[Fill] player FOLLOWS the bear: " + playerSight.DistanceToBear.ToString("0.0") + " m, visible "
                      + (playerSight.VisibleShare * 100f).ToString("0") + "%, angle " + ViewAngle().ToString("0") + "°");
        else
            Debug.Log("[Fill] player stopped following the bear");
    }
}
