using UnityEngine;

// ---------------------------------------------------------------
// A door on hinges (29.12). This object stands on the hinge line,
// its blue arrow (forward) looks outside the house; "leaf" is the part
// that turns. A click opens the door AWAY from the player, so the leaf
// never swings into him; the next click closes it.
// While the leaf moves, its collider only watches (trigger). Opening is fast
// at first, so he can run straight through. Closing waits if he stands in the
// way: the leaf never pushes him and never locks him inside itself.
// ---------------------------------------------------------------
public class Door : Interactable
{
    [Header("Parts")]
    [Tooltip("The part that turns. Its zero point is on the hinges.")]
    public Transform leaf;
    [Tooltip("The collider of the leaf (on the leaf itself).")]
    public BoxCollider leafCollider;

    // The player is 1 m wide, the doorway almost the same. So the walls leave
    // a wider way than one sees: the closed leaf covers all of it, the open one
    // has no collider near the hinges - he does not catch on it.
    [Header("Collider of the leaf (set by the builder)")]
    public Vector3 closedCenter;
    public Vector3 closedSize;
    public Vector3 openCenter;
    public Vector3 openSize;

    [Header("Movement")]
    [Tooltip("How far it opens to the outside (degrees).")]
    public float outwardAngle = 100f;
    [Tooltip("How far it opens into the house (degrees). More than 90 goes into the frame.")]
    public float inwardAngle = 90f;
    [Tooltip("Time from closed to open (s).")]
    public float moveTime = 0.7f;

    [Header("Sound (may be empty)")]
    public AudioClip openSound;
    public AudioClip closeSound;
    [Range(0f, 1f)] public float volume = 0.7f;

    public bool IsOpen { get; private set; }

    private bool moving;
    private float from;             // degrees
    private float to;
    private float progress;         // 0..1
    private CharacterController body;

    public override bool CanUse
    {
        get { return !moving && leaf != null; }
    }

    public override Vector3 Middle
    {
        get { return leaf != null ? leaf.TransformPoint(openCenter) : transform.position; }
    }

    public override void Use(Transform player)
    {
        if (!CanUse)
            return;

        body = player.GetComponentInChildren<CharacterController>();
        from = to;                                          // where it stands now
        to = IsOpen ? 0f : OpenAngle(player.position);
        IsOpen = !IsOpen;
        progress = 0f;
        moving = true;
        if (leafCollider != null)
        {
            leafCollider.isTrigger = true;
            leafCollider.center = openCenter;
            leafCollider.size = openSize;
        }

        AudioClip sound = IsOpen ? openSound : closeSound;
        if (sound != null)
            AudioSource.PlayClipAtPoint(sound, Middle, volume);
    }

    // The player is outside - it opens into the house, and the other way round.
    private float OpenAngle(Vector3 player)
    {
        bool playerOutside = Vector3.Dot(player - transform.position, transform.forward) > 0f;
        float leafSide = openCenter.x < 0f ? -1f : 1f;
        return playerOutside ? leafSide * inwardAngle : -leafSide * outwardAngle;
    }

    private void Update()
    {
        Advance(Time.deltaTime);
    }

    // One step of the movement (the editor test in HutInteriorBuilder calls it too).
    public void Advance(float seconds)
    {
        if (!moving)
            return;

        float next = Mathf.Min(1f, progress + seconds / Mathf.Max(0.05f, moveTime));
        float part = IsOpen ? Mathf.Sin(next * Mathf.PI * 0.5f) : Mathf.SmoothStep(0f, 1f, next);
        Quaternion turn = Quaternion.Euler(0f, Mathf.Lerp(from, to, part), 0f);
        if (!IsOpen && TouchesPlayer(turn))
            return;                                         // closing: waits until he steps aside

        leaf.localRotation = turn;
        progress = next;
        if (progress < 1f || TouchesPlayer(turn))
            return;                                         // solid again only when he is out of it

        moving = false;
        if (leafCollider != null)
        {
            leafCollider.center = IsOpen ? openCenter : closedCenter;
            leafCollider.size = IsOpen ? openSize : closedSize;
            leafCollider.isTrigger = false;
        }
    }

    private bool TouchesPlayer(Quaternion turn)
    {
        if (body == null || leafCollider == null)
            return false;
        Quaternion rotation = leaf.parent != null ? leaf.parent.rotation * turn : turn;
        return Physics.ComputePenetration(leafCollider, leaf.position, rotation,
                                          body, body.transform.position, body.transform.rotation, out _, out _);
    }
}
