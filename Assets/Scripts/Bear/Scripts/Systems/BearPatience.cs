using UnityEngine;

// =====================================================================
// BearPatience - how many mistakes the Good bear has already forgiven
// (25.12, D-130; canon - 07 p. 8). ONE job: count the mistakes and say
// whether this one ends in a real attack.
//
// No timer: the count only grows while the mood is Good, so the end of
// Good comes close to the start of Medium. Another mood - from zero.
//
// Now one mistake is counted: he backs away with S instead of S + Shift
// (BearFaceOffState.GoodBluff). Later others may come with their own
// weight (he runs, he comes back by the same path) - a heavier mistake
// moves the bear along the same table faster.
// =====================================================================
public class BearPatience : MonoBehaviour
{
    [Tooltip("Off - as before 25.12: S always ends in a bluff charge.")]
    public bool usePatience = true;
    [Tooltip("Test: the count begins here (7 - every S has the highest chance). For the game - 0.")]
    [Min(0f)] public float startMistakes = 0f;
    [Tooltip("Chance of a real attack for mistake 1, 2, 3... The last number is for all further ones.")]
    [Range(0f, 1f)] public float[] attackChance = { 0f, 0f, 0f, 0.15f, 0.25f, 0.35f, 0.5f };

    public float Mistakes { get; private set; }

    private BearMood mood;
    private BearMoodLevel lastLevel;

    private void Awake()
    {
        mood = GetComponent<BearMood>();
        lastLevel = Level;
        Mistakes = startMistakes;
        Debug.Log("[Patience] " + (usePatience ? "on, starts with " + Mistakes.ToString("F0") + " mistakes" : "OFF - S always ends in a bluff charge"));
    }

    // The mood has changed -> the bear counts from zero.
    private void Update()
    {
        if (Level == lastLevel)
            return;

        lastLevel = Level;
        Mistakes = 0f;
        Debug.Log("[Patience] the mood is " + lastLevel + " now - counts from zero");
    }

    // ---------------------------------------------------------------
    // He made a mistake: remember it, then one roll. True = the bear has
    // had enough and attacks for real; false = it forgives (the bluff).
    // ---------------------------------------------------------------
    public bool MistakeEndsInAttack(string what, float weight = 1f)
    {
        if (!usePatience || Level != BearMoodLevel.Good)
            return false;

        Mistakes += weight;

        float chance = ChanceNow();
        float roll = Random.value;                          // 0..1; below the chance = attack
        bool attacks = roll < chance;

        Debug.Log("[Patience] mistake " + Mistakes.ToString("0.#") + " (" + what + "): attack " + Mathf.RoundToInt(chance * 100f) +
                  "%, rolled " + Mathf.RoundToInt(roll * 100f) + " -> " + (attacks ? "ATTACKS" : "forgives, a bluff"));
        return attacks;
    }

    // Mistake 1 -> the first number of the table, past the end -> the last one.
    private float ChanceNow()
    {
        if (attackChance == null || attackChance.Length == 0)
            return 0f;

        int index = Mathf.Clamp(Mathf.FloorToInt(Mistakes) - 1, 0, attackChance.Length - 1);
        return attackChance[index];
    }

    private BearMoodLevel Level => mood != null ? mood.Level : BearMoodLevel.Good;
}
