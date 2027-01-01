using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

// =====================================================================
// HutSound - the forest is quieter inside the hut (31.12).
//
//   on the threshold of an open door   - as outside
//   further in                         - quieter and quieter, evenly, down to
//                                        Far From Open Door at Fade Distance
//   deeper than that                   - does not change any more
//   all doors closed                   - very quiet and dull (Doors Closed)
// Both doors work the same; the nearer open one counts. The sound follows the
// leaf: while it closes, the forest goes down with it.
//
// How: the sounds of the forest and of the bear go through a mixer with two
// groups (volume + low pass). Only near the hut; further away they play as
// they always did. The player's own sounds are not touched.
// Nothing here is heard by the bear's AI.
// Tools -> Hut -> 4. Set Up Hut Sound puts it into the scene.
// =====================================================================
public class HutSound : MonoBehaviour
{
    [Tooltip("Off - the forest sounds in the hut exactly as outside (as before 31.12).")]
    public bool useHutSound = true;
    [Tooltip("The bear behind the wall is quieter too. Off - only the forest.")]
    public bool muffleBear = true;

    [Header("Loudness for the ear: 1 - as outside, 0.5 - half as loud")]
    [Tooltip("The door is open, the player is deep in the room.")]
    [Range(0.05f, 1f)] public float farFromOpenDoor = 0.5f;
    [Tooltip("All doors are closed.")]
    [Range(0.02f, 1f)] public float doorsClosed = 0.2f;
    [Tooltip("From the threshold to this distance it gets quieter evenly (m).")]
    public float fadeDistance = 2.5f;
    [Tooltip("The bear when all doors are closed: louder than the forest, a roar must come through.")]
    [Range(0.02f, 1f)] public float bearDoorsClosed = 0.45f;

    [Header("How dull it is (Hz, 22000 - not at all)")]
    public float cutoffFar = 6000f;
    public float cutoffClosed = 900f;

    [Header("Set by Tools -> Hut -> 4")]
    public AudioMixerGroup forestGroup;
    public AudioMixerGroup bearGroup;
    public Door[] doors;
    [Tooltip("The room in the axes of this object (m).")]
    public Vector3 roomCenter;
    public Vector3 roomSize;

    private const float OpenAngle = 35f;            // the leaf turned this far lets all the sound in (degrees)
    private const float NearHut = 15f;              // the mixer is used only this close (m)
    private const float Clear = 22000f;             // no low pass

    private readonly List<AudioSource> forestSources = new List<AudioSource>();
    private readonly List<AudioSource> bearSources = new List<AudioSource>();
    private AudioListener ears;
    private ForestAmbience forest;
    private BearVoice bear;
    private float nextLook;
    private bool routed;
    private float open = 1f;                        // 1 - as outside, 0 - all doors closed (smoothed)
    private float far;                              // 0 - on the threshold, 1 - fadeDistance and more (smoothed)
    private string lastState = "";

    private void Update()
    {
        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + 0.5f;
            LookAround();
        }
        if (!routed)
            return;

        Measure(ears.transform.position, out float wantOpen, out float wantFar);
        float step = 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.08f);        // no clicks, but at once for the ear
        open = Mathf.Lerp(open, wantOpen, step);
        far = Mathf.Lerp(far, wantFar, step);

        Apply(forestGroup, "Forest", doorsClosed);
        if (muffleBear)
            Apply(bearGroup, "Bear", bearDoorsClosed);
        Report(wantOpen, wantFar);
    }

    // ---------------------------------------------------------------
    // Where the player is: outside -> open 1, far 0. Inside -> the best open door.
    // ---------------------------------------------------------------
    public void Measure(Vector3 point, out float openShare, out float farShare)
    {
        openShare = 1f;
        farShare = 0f;
        if (!Inside(point))
            return;

        openShare = 0f;
        farShare = 1f;
        float best = -1f;
        foreach (Door door in doors)
        {
            float leaf = Openness(door);
            if (leaf <= 0f)
                continue;
            Vector3 way = point - Doorway(door);
            way.y = 0f;
            float distance = Mathf.Clamp01(way.magnitude / Mathf.Max(0.1f, fadeDistance));
            float loud = leaf * Mathf.Lerp(1f, farFromOpenDoor, distance);
            if (loud <= best)
                continue;
            best = loud;
            openShare = leaf;
            farShare = distance;
        }
    }

    public bool Inside(Vector3 point)
    {
        Vector3 p = transform.InverseTransformPoint(point) - roomCenter;
        return Mathf.Abs(p.x) <= roomSize.x * 0.5f && Mathf.Abs(p.y) <= roomSize.y * 0.5f && Mathf.Abs(p.z) <= roomSize.z * 0.5f;
    }

    private static float Openness(Door door)
    {
        if (door == null || door.leaf == null)
            return 0f;
        return Mathf.SmoothStep(0f, 1f, Quaternion.Angle(Quaternion.identity, door.leaf.localRotation) / OpenAngle);
    }

    // The middle of the doorway: where the closed leaf stands.
    private static Vector3 Doorway(Door door)
    {
        return door.transform.TransformPoint(door.closedCenter);
    }

    // ---------------------------------------------------------------
    // Loudness for the ear -> decibels: half as loud = -10 dB.
    // ---------------------------------------------------------------
    private void Apply(AudioMixerGroup group, string name, float closed)
    {
        if (group == null)
            return;
        float inOpen = Mathf.Lerp(1f, farFromOpenDoor, far);
        float loud = Mathf.Lerp(closed, inOpen, open);
        float cutoffOpen = Mathf.Exp(Mathf.Lerp(Mathf.Log(Clear), Mathf.Log(cutoffFar), far));
        float cutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(cutoffClosed), Mathf.Log(cutoffOpen), open));
        group.audioMixer.SetFloat(name + "Volume", 33.2f * Mathf.Log10(Mathf.Max(0.001f, loud)));
        group.audioMixer.SetFloat(name + "Cutoff", cutoff);
    }

    // ---------------------------------------------------------------
    // Twice a second: is the player near, are there new sound sources (the bear
    // makes some of them only when he needs them).
    // ---------------------------------------------------------------
    private void LookAround()
    {
        if (ears == null || !ears.isActiveAndEnabled)
            ears = FindObjectOfType<AudioListener>();
        if (forest == null)
            forest = FindObjectOfType<ForestAmbience>();
        if (bear == null)
            bear = FindObjectOfType<BearVoice>();

        bool near = useHutSound && ears != null && forestGroup != null && doors != null && doors.Length > 0
                    && (ears.transform.position - transform.TransformPoint(roomCenter)).magnitude < NearHut;
        if (!near && !routed)
            return;

        if (near && !routed)
        {
            open = 1f;                              // starts as outside: nobody hears the change
            far = 0f;
        }
        routed = near;
        Collect();
        Route(forestSources, near ? forestGroup : null);
        Route(bearSources, near && muffleBear ? bearGroup : null);
    }

    private void Collect()
    {
        forestSources.Clear();
        if (forest != null)
            forest.AddSourcesTo(forestSources);
        bearSources.Clear();
        if (bear != null)
            bear.GetComponentsInChildren(true, bearSources);
    }

    private static void Route(List<AudioSource> sources, AudioMixerGroup group)
    {
        foreach (AudioSource s in sources)
            if (s != null && s.outputAudioMixerGroup != group)
                s.outputAudioMixerGroup = group;
    }

    private void OnDisable()
    {
        routed = false;
        Collect();
        Route(forestSources, null);
        Route(bearSources, null);
    }

    private void Report(float wantOpen, float wantFar)
    {
        string state = !Inside(ears.transform.position) ? "outside" : wantOpen < 0.05f ? "inside, doors closed"
                     : wantFar < 1f ? "inside, near the open door" : "inside, far from the open door";
        if (state == lastState)
            return;
        lastState = state;
        Debug.Log("[HutSound] " + state);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.9f);
        Gizmos.DrawWireCube(roomCenter, roomSize);
        Gizmos.matrix = Matrix4x4.identity;
        if (doors == null)
            return;
        Gizmos.color = Color.yellow;
        foreach (Door door in doors)
            if (door != null)
                Gizmos.DrawWireSphere(Doorway(door), fadeDistance);
    }
}
