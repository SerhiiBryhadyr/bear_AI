using UnityEngine;

// -------------------------------------------------------------------
// BearHearing - the bear's ears. Answers only one question:
// "did the bear hear this sound?"
//
// A sound is heard if the bear is closer than its Loudness
// (Loudness = hearing radius in metres, set by the sound source),
// x baseRange (how good its ears are - one knob for all sounds, 25.11)
// x RangeMultiplier while a state asks the bear to listen harder
// (D-52, 11.11: it has just lost the player and listens for him).
// Heard -> passed to BearKnowledge, which decides what it means
// (exact contact or only a clue). What to DO about it is decided by
// BearBrain, not here.
// -------------------------------------------------------------------
public class BearHearing : MonoBehaviour
{
    [Header("Ears")]
    [Tooltip("How good the ears are: every sound's radius x this (1 = as the sound says: crouch 2.5, slow back 4, back 7, walk 10, run 20 m). Later - x the ground under the player.")]
    public float baseRange = 1f;

    [Header("Bush rustle (09_Bushes.md, D-102)")]
    [Tooltip("09_Bushes p. 4: a state's 'listen harder' (x2.5 in the search) does not apply to a bush rustle - it is loud anyway. Off - as for any sound (before 9.12).")]
    public bool rustleIgnoresStateMultiplier = true;
    [Tooltip("09_Bushes p. 4 (10.12, D-111): a hill between the bear and a bush rustle - the radius x hillFactor (one ray, only to the ground relief: terrain). Bushes and trees do not muffle it - the sound goes round them. Off - as before 10.12.")]
    public bool hillsMuffleRustle = true;
    [Range(0.1f, 1f)] public float hillFactor = 0.5f;
    [Tooltip("[Hearing] a line each time a hill muffles a rustle the bear would hear otherwise.")]
    public bool logHills = true;

    [Header("Debug")]
    public bool logHeardSounds = false;     // every heard sound (2-3 per second while walking)
    public bool logIgnoredSounds = false;   // sounds that were too far

    // 1 = normal ears. Set by a state, reset by the same state.
    public float RangeMultiplier { get; private set; } = 1f;

    private BearKnowledge knowledge;

    private void Awake()
    {
        knowledge = GetComponent<BearKnowledge>();

        if (knowledge == null)
            Debug.LogError("BearHearing: BearKnowledge is missing on the bear.");
    }

    // Listens harder (x multiplier) until ResetRangeMultiplier().
    public void SetRangeMultiplier(float multiplier)
    {
        RangeMultiplier = Mathf.Max(0.1f, multiplier);
    }

    public void ResetRangeMultiplier()
    {
        RangeMultiplier = 1f;
    }

    // 10.12: one ray from the sound (1 m up) to the bear's head (1.5 m up):
    // does the ground relief (a terrain) stand between them?
    private readonly RaycastHit[] hillHits = new RaycastHit[16];
    private float lastHillLog = -999f;

    private bool HillBetween(Vector3 soundPosition)
    {
        Vector3 from = soundPosition + Vector3.up * 1f;
        Vector3 to = transform.position + Vector3.up * 1.5f;
        Vector3 line = to - from;
        int count = Physics.RaycastNonAlloc(from, line.normalized, hillHits, line.magnitude, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (hillHits[i].collider is TerrainCollider)
                return true;
        return false;
    }

    public void HearSound(SoundEvent soundEvent)
    {
        float distance = Vector3.Distance(transform.position, soundEvent.Position);
        float stateMultiplier = RangeMultiplier;
        if (rustleIgnoresStateMultiplier && soundEvent.Type == SoundType.Rustle)
            stateMultiplier = 1f;                           // 09_Bushes p. 4 (9.12)

        float radius = soundEvent.Loudness * baseRange * stateMultiplier;

        // 10.12 (09 p. 4): a hill between - a rustle is heard only half as far.
        if (hillsMuffleRustle && soundEvent.Type == SoundType.Rustle &&
            distance <= radius && distance > radius * hillFactor && HillBetween(soundEvent.Position))
        {
            if (logHills && Time.time - lastHillLog > 2f)     // not every 0.25 s
            {
                lastHillLog = Time.time;
                Debug.Log("[Hearing] a hill muffles the rustle: " + distance.ToString("F0") + " m, radius " +
                          radius.ToString("F0") + " -> " + (radius * hillFactor).ToString("F0") + " m - not heard");
            }
            radius *= hillFactor;
        }

        if (distance > radius)
        {
            if (logIgnoredSounds)
                Debug.Log("[Hearing] not heard " + soundEvent.Type +
                          ": distance " + distance.ToString("F1") +
                          " m > radius " + radius.ToString("F1") + " m");
            return;
        }

        if (logHeardSounds)
            Debug.Log("[Hearing] heard " + soundEvent.Type +
                      ", distance " + distance.ToString("F1") +
                      " m, loudness " + soundEvent.Loudness + " m");

        if (knowledge != null)
            knowledge.ReceiveSound(soundEvent, distance);
    }
}
