using UnityEngine;

// ---------------------------------------------------------------
// Using things with the left mouse button (29.12). On the Player.
// The point in the middle of the screen:
//   nothing to use within showDistance - no point at all;
//   something is near                  - a faint point;
//   the player looks right at it       - a bright point, a click works.
// So it does not disturb in the forest or when the bear hunts.
// ---------------------------------------------------------------
public class PlayerInteraction : MonoBehaviour
{
    [Tooltip("Off - no point and no clicks, as before 29.12.")]
    public bool useInteraction = true;
    public KeyCode useKey = KeyCode.Mouse0;

    [Header("Distances (m)")]
    [Tooltip("A thing closer than this lights up the point.")]
    public float showDistance = 3f;
    [Tooltip("From how far the click works, measured from the eyes.")]
    public float useDistance = 2.5f;

    [Header("The point")]
    [Tooltip("Diameter in pixels on a 1080p screen; when he looks at the thing - x1.6.")]
    public float pointSize = 7f;
    public Color pointColor = new Color(1f, 1f, 1f, 1f);
    [Range(0f, 1f)] public float nearAlpha = 0.35f;
    [Range(0f, 1f)] public float aimedAlpha = 0.95f;
    public float fadeTime = 0.15f;

    // What the player looks at now, null - nothing (for other systems).
    public Interactable Aimed { get; private set; }

    private Camera eyes;
    private Texture2D circle;
    private float alpha;
    private float size = 1f;

    private void Awake()
    {
        eyes = GetComponentInChildren<Camera>();
        if (eyes == null)
            eyes = Camera.main;
        circle = MakeCircle(32);
    }

    private void OnDestroy()
    {
        Destroy(circle);
    }

    private void Update()
    {
        if (!useInteraction || eyes == null)
        {
            Aimed = null;
            alpha = 0f;
            return;
        }

        bool near = SomethingNear();
        Aimed = near ? LookedAt() : null;

        float step = Time.deltaTime / Mathf.Max(0.01f, fadeTime);
        alpha = Mathf.MoveTowards(alpha, Aimed != null ? aimedAlpha : near ? nearAlpha : 0f, step);
        size = Mathf.MoveTowards(size, Aimed != null ? 1.6f : 1f, step);

        if (Aimed != null && Input.GetKeyDown(useKey))
            Aimed.Use(transform);
    }

    private bool SomethingNear()
    {
        Vector3 eye = eyes.transform.position;
        foreach (Interactable thing in Interactable.All)
            if (thing.CanUse && (thing.Middle - eye).sqrMagnitude < showDistance * showDistance)
                return true;
        return false;
    }

    // The first solid thing in the middle of the screen; a wall between - no.
    // The ray starts inside the player's own capsule, so it does not hit it.
    private Interactable LookedAt()
    {
        if (!Physics.Raycast(eyes.transform.position, eyes.transform.forward, out RaycastHit hit, useDistance, ~0, QueryTriggerInteraction.Ignore))
            return null;
        Interactable thing = hit.collider.GetComponentInParent<Interactable>();
        return thing != null && thing.CanUse ? thing : null;
    }

    private void OnGUI()
    {
        if (alpha <= 0.001f || Event.current.type != EventType.Repaint)
            return;

        float d = Mathf.Max(3f, pointSize * size * Screen.height / 1080f);
        Color old = GUI.color;
        GUI.color = new Color(pointColor.r, pointColor.g, pointColor.b, pointColor.a * alpha);
        GUI.DrawTexture(new Rect((Screen.width - d) * 0.5f, (Screen.height - d) * 0.5f, d, d), circle);
        GUI.color = old;
    }

    // A soft white circle, drawn once.
    private static Texture2D MakeCircle(int side)
    {
        Texture2D picture = new Texture2D(side, side, TextureFormat.RGBA32, false);
        picture.hideFlags = HideFlags.HideAndDontSave;
        float middle = (side - 1) * 0.5f;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float r = new Vector2(x - middle, y - middle).magnitude / middle;
                picture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01((1f - r) * 6f)));
            }
        picture.Apply();
        return picture;
    }
}
