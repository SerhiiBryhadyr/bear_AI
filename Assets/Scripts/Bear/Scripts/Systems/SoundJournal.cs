using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// SoundJournal - which sound played when (27.11), to mark bad ones by
// ear. Every bear and forest sound writes a line:
//   [Snd] 123.4 s  Bear_RoarAttack_02 (voice, 2.6 s)
// In Play: B - "the sound I just heard is BAD", G - "this one is GOOD,
// keep it". The mark names every sound that still plays or ended less
// than markWindow s ago, the newest first:
//   [SoundMark] BAD at 125.0 s <- Bear_RoarAttack_02 (voice, playing ...)
// Editor and development builds only; nothing to add to the scene - the
// object that reads the keys is made on Play.
// =====================================================================
public class SoundJournal : MonoBehaviour
{
    public static bool logEverySound = true;    // a [Snd] line for every sound
    public const float markWindow = 1.5f;       // a mark also names sounds that ended this recently (s)
    public const KeyCode badKey = KeyCode.B;
    public const KeyCode goodKey = KeyCode.G;

    private struct Entry
    {
        public float time;
        public float length;
        public string clip;
        public string who;
    }

    private static readonly List<Entry> recent = new List<Entry>();

    // Call when a sound starts. who - where it comes from (voice, breath, forest...).
    public static void Played(AudioClip clip, string who, float pitch = 1f)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (clip == null)
            return;

        float length = clip.length / Mathf.Max(0.01f, pitch);
        recent.Add(new Entry { time = Time.time, length = length, clip = clip.name, who = who });
        if (recent.Count > 40)
            recent.RemoveAt(0);

        if (logEverySound)
            Debug.Log("[Snd] " + Time.time.ToString("F1") + " s  " + clip.name + " (" + who + ", " + length.ToString("F1") + " s)");
#endif
    }

    // The mark: every sound that plays now or ended within markWindow, the newest first.
    private static void Mark(bool bad)
    {
        float now = Time.time;
        List<string> parts = new List<string>();
        for (int i = recent.Count - 1; i >= 0; i--)
        {
            Entry e = recent[i];
            float end = e.time + e.length;
            if (end + markWindow < now)
                continue;

            string when = now <= end
                ? "playing, started " + (now - e.time).ToString("F1") + " s ago"
                : "ended " + (now - end).ToString("F1") + " s ago";
            parts.Add(e.clip + " (" + e.who + ", " + when + ")");
        }

        Debug.Log("[SoundMark] " + (bad ? "BAD" : "GOOD") + " at " + now.ToString("F1") + " s <- " +
                  (parts.Count > 0 ? string.Join(" | ", parts) : "no sound in the last " + markWindow + " s"));
    }

    // Made on Play: reads the keys.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        recent.Clear();
        GameObject go = new GameObject("SoundJournal (B - bad, G - good)");
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        go.AddComponent<SoundJournal>();
        Debug.Log("[SoundMark] ready: B - the sound I just heard is BAD, G - GOOD (keep it)");
#endif
    }

    private void Update()
    {
        if (Input.GetKeyDown(badKey))
            Mark(true);
        else if (Input.GetKeyDown(goodKey))
            Mark(false);
    }
}
