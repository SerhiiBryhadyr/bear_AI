using UnityEngine;

// =====================================================================
// PlayerStamina - how long the player can run (Bear_Hunt.md p. 11, D-06;
// 9.12). Strict, as in most games of this kind: the game is about the
// atmosphere, not action, and the map must not be crossed at a run.
//
// 1. Running (Shift + W) drains it: full -> empty in runTime s.
// 2. recoverDelay s after running it comes back: walking - empty -> full
//    in walkRecoverTime s, standing or crouching - in restRecoverTime s.
// 3. Empty -> out of breath: Shift does not run (he walks) until it is
//    back to runAgainAt (no "clicking" the run on a few percent).
// 4. The bar (bottom left corner): fades in while he runs, stays while it
//    is not full, fades out when full; red while out of breath.
// The bear's code is not touched: it simply sees him walk instead of run.
// Dash (D-06) - later.
// Log [Stamina]: out of breath / can run again.
// =====================================================================
[DefaultExecutionOrder(-10)]        // before PlayerController: CanRun works in the same frame
[RequireComponent(typeof(PlayerController))]
public class PlayerStamina : MonoBehaviour
{
    [Header("Stamina (Bear_Hunt.md p. 11, pencil)")]
    [Tooltip("Off - unlimited running, no bar (before 9.12).")]
    public bool useStamina = true;
    [Tooltip("Full -> empty while running (s).")]
    public float runTime = 9f;
    [Tooltip("Empty -> full while walking (s).")]
    public float walkRecoverTime = 12f;
    [Tooltip("Empty -> full while standing or crouching (s).")]
    public float restRecoverTime = 9f;
    [Tooltip("It starts coming back this long after he stops running (s).")]
    public float recoverDelay = 1f;
    [Tooltip("Out of breath: he can run again only from this level (0..1).")]
    [Range(0f, 1f)] public float runAgainAt = 0.3f;

    [Header("Bar")]
    public bool showBar = true;
    [Tooltip("Size and distance from the bottom left corner, in pixels at 1080p (scaled with the screen).")]
    public Vector2 barSize = new Vector2(220f, 6f);
    public Vector2 barMargin = new Vector2(40f, 40f);
    [Tooltip("Fade in when he starts running (s).")]
    public float fadeInTime = 0.6f;
    [Tooltip("Fade out once it is full (s).")]
    public float fadeOutTime = 1.2f;
    public Color fillColor = new Color(0.92f, 0.9f, 0.85f, 0.8f);
    public Color tiredColor = new Color(0.8f, 0.3f, 0.25f, 0.8f);
    public Color backColor = new Color(0f, 0f, 0f, 0.4f);

    [Header("Debug")]
    public bool logStamina = true;

    // --- What other scripts may read ---
    public float Stamina { get; private set; } = 1f;     // 0..1
    public bool OutOfBreath { get; private set; }

    private PlayerController player;
    private float sinceRun = 999f;
    private float alpha;                                  // bar visibility 0..1

    private void Awake()
    {
        player = GetComponent<PlayerController>();
    }

    private void OnDisable()
    {
        if (player != null)
            player.CanRun = true;                         // nothing limits him any more
    }

    // ---------------------------------------------------------------
    // Every frame: drain or recover -> out of breath? -> the bar.
    // IsRunning is from the last frame (this runs before the controller).
    // ---------------------------------------------------------------
    private void Update()
    {
        float dt = Time.deltaTime;

        if (!useStamina)
        {
            Stamina = 1f;
            OutOfBreath = false;
            player.CanRun = true;
            alpha = 0f;
            return;
        }

        if (player.IsRunning)
        {
            Stamina -= dt / Mathf.Max(runTime, 0.1f);
            sinceRun = 0f;
        }
        else
        {
            sinceRun += dt;
            if (sinceRun >= recoverDelay)
            {
                bool resting = !player.IsMoving || player.IsCrouching;
                Stamina += dt / Mathf.Max(resting ? restRecoverTime : walkRecoverTime, 0.1f);
            }
        }

        Stamina = Mathf.Clamp01(Stamina);

        if (!OutOfBreath && Stamina <= 0f)
        {
            OutOfBreath = true;
            if (logStamina)
                Debug.Log("[Stamina] OUT OF BREATH - cannot run until " + Mathf.RoundToInt(runAgainAt * 100f) + "%");
        }
        else if (OutOfBreath && Stamina >= runAgainAt)
        {
            OutOfBreath = false;
            if (logStamina)
                Debug.Log("[Stamina] can run again (" + Mathf.RoundToInt(Stamina * 100f) + "%)");
        }

        player.CanRun = !OutOfBreath;

        // The bar: shown while he runs or it is not full.
        bool show = showBar && (player.IsRunning || Stamina < 0.999f);
        float fade = show ? fadeInTime : fadeOutTime;
        alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, dt / Mathf.Max(fade, 0.01f));
    }

    // Thin bar in the bottom left corner; smooth fade both ways.
    private void OnGUI()
    {
        if (alpha <= 0.001f)
            return;

        float a = Mathf.SmoothStep(0f, 1f, alpha);
        float scale = Screen.height / 1080f;
        float w = barSize.x * scale;
        float h = Mathf.Max(2f, barSize.y * scale);
        Rect back = new Rect(barMargin.x * scale, Screen.height - barMargin.y * scale - h, w, h);

        Color old = GUI.color;

        GUI.color = new Color(backColor.r, backColor.g, backColor.b, backColor.a * a);
        GUI.DrawTexture(back, Texture2D.whiteTexture);

        Color fill = OutOfBreath ? tiredColor : fillColor;
        GUI.color = new Color(fill.r, fill.g, fill.b, fill.a * a);
        GUI.DrawTexture(new Rect(back.x, back.y, w * Stamina, h), Texture2D.whiteTexture);

        GUI.color = old;
    }
}
