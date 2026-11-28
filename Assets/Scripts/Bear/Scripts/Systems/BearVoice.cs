using UnityEngine;

// =====================================================================
// BearVoice - one place that plays the bear's sounds (D-75): huff,
// fear, roars. A 3D AudioSource on the bear: from its side, louder
// close by, heard up to maxDistance.
// No scene setup: the first script that needs it adds it (On()).
// Pattern 1 plays its roar here too (27.11).
// Its OWN AudioSource (27.11): it used to take the first one on the bear -
// the breathing one (BearPresenceSounds), which drops its volume to 0
// while a breath plays: roars were cut off and heard only within 15 m.
// =====================================================================
public class BearVoice : MonoBehaviour
{
    [Tooltip("Full volume closer than this (m).")]
    public float minDistance = 5f;
    [Tooltip("Silent farther than this (m).")]
    public float maxDistance = 60f;

    private AudioSource source;

    // Until when its sounds play (28.11): the breathing waits for it.
    public float BusyUntil { get; private set; }

    // The bear's voice: the existing one or a new one.
    public static BearVoice On(GameObject bear)
    {
        BearVoice voice = bear.GetComponent<BearVoice>();
        return voice != null ? voice : bear.AddComponent<BearVoice>();
    }

    public void Play(AudioClip clip, float volume)
    {
        if (clip == null)
            return;

        if (source == null)
            Setup();

        source.PlayOneShot(clip, volume);
        BusyUntil = Mathf.Max(BusyUntil, Time.time + clip.length);
        SoundJournal.Played(clip, "voice");
    }

    // Its own 3D AudioSource - never shared (27.11).
    private void Setup()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
    }
}
