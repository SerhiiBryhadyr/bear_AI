using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// PlayerBushes - what a bush does to the player (09_Bushes.md, D-102,
// 9.12). One component on the player; every part has its own switch in
// the Inspector (off = as before 9.12).
//
// 1. DEPTH 0..1 (p. 2): how deep the player stands in a bush. A bush =
//    a TRIGGER collider on the Foliage layer (Scatter or by hand). Seen
//    from above: the edge 0, the middle 1, smoothly - an ellipse inside
//    the collider's rectangle (the corners are already "edge"). Height
//    does not matter. Box - exactly, other colliders - by their bounds.
//    Several bushes overlap -> the DEEPEST one. Solid (non-trigger)
//    bushes, Paint Trees, details and grass do nothing.
// 2. SLOW DOWN (p. 3): speed x (1 - 0.5 x depth) for every way of
//    moving (run 8 -> 4, walk 4 -> 2, crouch 1.8 -> 0.9 in the middle),
//    smoothly ~0.2 s. Given to PlayerController.SpeedMultiplier.
// 3. RUSTLE FOR THE BEAR (p. 4): only while he moves. Every 0.25 s a
//    SoundEvent Rustle goes to every bear; its radius = the radius of his
//    way of moving x depth (run 80, walk 40, back 25, careful step 10,
//    crouch 3 m). The edge of a bush (depth < 0.1) is silent.
//    10.12 (09 p. 4): radii 100 / 60 / 35 / 15 / 5 m (right-click the
//    component -> "Rustle radii 10.12" puts them into the scene) and x
//    (0.4 + 0.6 x depth) instead of x depth (softDepth): passing a bush
//    near its edge is heard too (walk at depth 0.4: ~38 m, not 16). Footsteps
//    (PlayerFootsteps) stay as they are - the rustle comes on top.
//    11.12 (09 p. 4, replaces 10.12): radii 90 / 50 / 30 / 12 / 4 m - the
//    middle between 10.12 and 7.12 (right-click -> "Rustle radii 11.12":
//    marks the scene changed; does nothing in Play). The radii in use are
//    logged once at the start of Play.
//    What the bear makes of it: BearHearing (no state multiplier),
//    BearKnowledge (area by clarity), BearBrain (listens in calm).
// 4. SOUND FOR THE PLAYER (p. 7): rustle clips one after another while he
//    moves in a bush, each from a random moment and crossfaded into the
//    next (two AudioSources - no hard joins); volume from depth (edge
//    quieter, middle full) x how fast he WANTS to go (the bush's own slow
//    down does not make it quieter); smooth fade in, longer fade out
//    (9.12, test: starts and ends were too sharp, too quiet in the middle).
// Log [Bush]: into / out of the bushes and every 2 s while rustling.
// =====================================================================
[DefaultExecutionOrder(-10)]        // before PlayerController: the slow down works in the same frame
[RequireComponent(typeof(PlayerController))]
public class PlayerBushes : MonoBehaviour
{
    [Header("Bushes")]
    [Tooltip("Bush triggers live on this layer (Foliage, D-17). Nothing chosen = Foliage.")]
    public LayerMask bushLayers;

    [Header("1. Slow down (09_Bushes p. 3)")]
    [Tooltip("Off - normal speed in bushes (before 9.12).")]
    public bool slowDown = true;
    [Tooltip("In the middle of a bush: speed x (1 - this). 0.5 -> x0.5; on the edge x1.")]
    [Range(0f, 0.9f)] public float slowAtCenter = 0.5f;
    [Tooltip("How long the full change takes (s) - no jerk on the edge of a bush.")]
    public float slowChangeTime = 0.2f;

    [Header("2. Rustle the bear hears (09_Bushes p. 4)")]
    [Tooltip("Off - bushes are silent for the bear (before 9.12).")]
    public bool rustle = true;
    [Tooltip("Hearing radius (m) in the middle of a bush, x depth. 11.12: 90 / 50 / 30 / 12 / 4 (right-click the component -> Rustle radii 11.12, outside Play, then save the scene).")]
    public float runRustle = 90f;
    public float walkRustle = 50f;
    public float backWalkRustle = 30f;      // S
    public float backStepRustle = 12f;      // S + Shift, A / D + Shift
    public float crouchRustle = 4f;
    [Tooltip("10.12 (09 p. 4): radius x (depthFloor + (1 - depthFloor) x depth) - the edge of a bush is heard too. Off - radius x depth (before 10.12).")]
    public bool softDepth = true;
    [Range(0f, 1f)] public float depthFloor = 0.4f;
    [Tooltip("Shallower than this = the edge of a bush: silent.")]
    [Range(0f, 0.5f)] public float silentDepth = 0.1f;
    [Tooltip("One rustle event every this many seconds while he moves in a bush.")]
    public float rustleInterval = 0.25f;
    [Tooltip("Slower than this (m/s) = he stands: no rustle, even in the middle of a bush.")]
    public float minMoveSpeed = 0.3f;

    [Header("3. Sound for the player (09_Bushes p. 7)")]
    [Tooltip("Off - no rustle sound for the player.")]
    public bool playerSound = true;
    [Tooltip("Rustle clips, played one after another (for the first test - BushBrush_01-04).")]
    public AudioClip[] rustleClips;
    [Range(0f, 1f)] public float maxVolume = 0.7f;
    [Tooltip("At this speed (m/s, his own speed without the bush's slow down) the volume is full: walk 4 -> full, crouch 1.8 -> ~half.")]
    public float fullVolumeSpeed = 4f;
    [Tooltip("Volume on the very edge of a bush, as a share of the middle (0..1).")]
    [Range(0f, 1f)] public float edgeVolume = 0.35f;
    [Tooltip("Fade in when he starts (s).")]
    public float fadeInTime = 0.35f;
    [Tooltip("Fade out when he stops or leaves the bush (s) - longer: the branches settle.")]
    public float fadeOutTime = 0.8f;
    [Tooltip("09_Bushes p. 7 (9.12): a bush this low (m) or lower sounds lowBushVolume times...")]
    public float lowBushHeight = 0.6f;
    [Tooltip("...from this height (m) - full volume; between - smoothly.")]
    public float tallBushHeight = 1.3f;
    [Range(0f, 1f)] public float lowBushVolume = 0.5f;
    [Tooltip("Crossfade between two clips (s).")]
    public float crossfadeTime = 0.5f;
    [Tooltip("Each clip starts from a random moment in its first part (0..this share of its length) - no repeated attack.")]
    [Range(0f, 0.8f)] public float randomStart = 0.4f;

    [Header("Bear in another scene")]
    [Tooltip("No bear at the start (build: its scene loads later) - look again every second. Off - as before 25.12.")]
    public bool keepLookingForBear = true;

    [Header("Debug")]
    public bool logBushes = true;
    [Tooltip("Scene view: green circle - how far the last rustle was heard (0.3 s).")]
    public bool drawRustleRadius = true;

    // --- What other scripts may read ---
    public float Depth { get; private set; }                // 0 - not in a bush, 1 - in the middle
    public float BushHeight { get; private set; }           // height of the deepest bush (m)
    public float SpeedMultiplier { get; private set; } = 1f;
    public float RustleRadius { get; private set; }         // now (0 - silent)
    public bool IsRustling => RustleRadius > 0f;

    private PlayerController player;
    private CharacterController controller;
    private BearHearing[] bears;
    private float bearSearchTimer;
    private readonly AudioSource[] sources = new AudioSource[2];   // two - for the crossfade
    private readonly float[] clipGain = new float[2];               // crossfade share of each (0..1)
    private int current;                                            // the source playing the newest clip
    private float envelope;                                         // fade in / out (0..1)
    private float envelopeSpeed;                                    // for SmoothDamp
    private float loudness;                                         // depth x speed share, smoothed
    private readonly Collider[] hits = new Collider[16];
    private readonly Dictionary<int, float> visualHeights = new Dictionary<int, float>();   // collider id -> bush mesh height (m)

    private Vector3 lastPosition;
    private float speed;                    // real horizontal speed (m/s), smoothed a little
    private float rustleTimer;
    private string bushName = "";
    private int lastClip = -1;

    private bool loggedIn;                  // the log said "IN" and not yet "OUT"
    private float outTimer;
    private float logTimer;

    private Vector3 lastRustlePosition;
    private float lastRustleRadius;
    private float lastRustleTime = -999f;

    // ---------------------------------------------------------------
    // Setup.
    // ---------------------------------------------------------------
    private void Awake()
    {
        player = GetComponent<PlayerController>();
        controller = player.controller != null ? player.controller : GetComponent<CharacterController>();

        if (bushLayers.value == 0)
            bushLayers = LayerMask.GetMask("Foliage");

        // Own AudioSources on a child object - other scripts on the player
        // that ask GetComponent<AudioSource>() keep getting theirs.
        GameObject audioObject = new GameObject("BushRustleAudio");
        audioObject.transform.SetParent(transform, false);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource s = audioObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = false;
            s.spatialBlend = 0f;            // his own sound, in both ears
            s.volume = 0f;
            sources[i] = s;
        }
    }

    private void Start()
    {
        bears = FindObjectsByType<BearHearing>(FindObjectsSortMode.None);
        lastPosition = transform.position;
        rustleTimer = rustleInterval;

        if (bushLayers.value == 0)
            Debug.LogWarning("[Bush] no Foliage layer - bushes do nothing. Choose Bush Layers on PlayerBushes.");
        if (bears.Length == 0)
            Debug.LogWarning("[Bush] no BearHearing in the scene - nobody hears the rustle.");
        if (playerSound && (rustleClips == null || rustleClips.Length == 0))
            Debug.LogWarning("[Bush] Rustle Clips are empty - no rustle sound for the player (drag BushBrush_01-04).");

        // 11.12: which radii this Play really uses (the scene may keep old ones).
        Debug.Log("[Bush] radii in use: run " + runRustle + ", walk " + walkRustle + ", back " + backWalkRustle +
                  ", careful " + backStepRustle + ", crouch " + crouchRustle + " m" +
                  (softDepth ? " x (" + depthFloor + " + " + (1f - depthFloor) + " x depth)" : " x depth") +
                  (rustle ? "" : " - RUSTLE IS OFF"));
    }

    private void OnDisable()
    {
        if (player != null)
            player.SpeedMultiplier = 1f;    // nothing slows him any more
        SpeedMultiplier = 1f;
        RustleRadius = 0f;

        envelope = 0f;
        foreach (AudioSource s in sources)
        {
            if (s == null)
                continue;
            s.Stop();
            s.volume = 0f;
        }
    }

    // ---------------------------------------------------------------
    // Every frame: real speed -> depth -> slow down -> rustle -> sound.
    // ---------------------------------------------------------------
    private void Update()
    {
        float dt = Time.deltaTime;

        if (keepLookingForBear && bears.Length == 0)
            RetryFindBears();

        Vector3 delta = transform.position - lastPosition;
        delta.y = 0f;                       // only horizontal movement counts
        lastPosition = transform.position;
        if (dt > 0f)
            speed = Mathf.Lerp(speed, delta.magnitude / dt, Mathf.Clamp01(dt * 10f));

        Depth = MeasureDepth();

        UpdateSlowDown(dt);
        UpdateRustle(dt);
        UpdateSound(dt);
        UpdateLog(dt);
    }

    // ---------------------------------------------------------------
    // 25.12: in the build the bear's scene loads after the map, so Start
    // may find no bear. Then look again every second (the same way as
    // PlayerBehaviorTracker). A bear found in Start -> never called.
    // ---------------------------------------------------------------
    private void RetryFindBears()
    {
        bearSearchTimer -= Time.deltaTime;
        if (bearSearchTimer > 0f)
            return;

        bearSearchTimer = 1f;
        bears = FindObjectsByType<BearHearing>(FindObjectsSortMode.None);

        if (bears.Length > 0)
            Debug.Log("[Bush] bear found later - it hears the rustle now.");
    }

    // ---------------------------------------------------------------
    // 1. Depth: all bush triggers the player's capsule touches; the
    //    deepest one wins (not a sum).
    // ---------------------------------------------------------------
    private float MeasureDepth()
    {
        if (controller == null || bushLayers.value == 0)
            return 0f;

        Vector3 center = transform.TransformPoint(controller.center);
        float half = Mathf.Max(controller.height * 0.5f - controller.radius, 0f);
        Vector3 up = Vector3.up * half;

        int count = Physics.OverlapCapsuleNonAlloc(center - up, center + up, controller.radius,
                                                   hits, bushLayers, QueryTriggerInteraction.Collide);

        float deepest = 0f;
        float height = 0f;
        for (int i = 0; i < count; i++)
        {
            Collider bush = hits[i];
            if (bush == null || !bush.isTrigger)
                continue;                   // solid bushes do nothing (09_Bushes p. 2)

            float depth = DepthIn(bush, transform.position);
            if (depth > deepest)
            {
                deepest = depth;
                bushName = bush.name;
                height = VisualHeight(bush);
            }
        }

        BushHeight = height;
        return deepest;
    }

    // How tall the bush LOOKS (m): its meshes, not the trigger - test 9.12:
    // triggers were 3-6 m high even on low bushes. Measured once per bush.
    private float VisualHeight(Collider bush)
    {
        int id = bush.GetInstanceID();
        if (visualHeights.TryGetValue(id, out float known))
            return known;

        Transform root = bush.transform;
        LODGroup lod = bush.GetComponentInParent<LODGroup>();
        if (lod != null)
            root = lod.transform;                   // the whole bush with its LODs

        float top = float.MinValue;
        float bottom = float.MaxValue;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer)
                continue;
            top = Mathf.Max(top, r.bounds.max.y);
            bottom = Mathf.Min(bottom, r.bounds.min.y);
        }

        float height = top > bottom ? top - bottom : bush.bounds.size.y;   // no mesh found - the trigger
        visualHeights[id] = height;
        return height;
    }

    // Where the point is inside the bush, seen from above:
    // edge 0 .. middle 1, an ellipse in the collider's rectangle.
    private static float DepthIn(Collider bush, Vector3 point)
    {
        float nx;
        float nz;

        if (bush is BoxCollider box)
        {
            // In the box's own space - a turned or scaled bush is still exact.
            // Height must not matter: the point is first moved to the height
            // of the box's middle, so the box's "up" axis gives ~0 whichever
            // axis it is (models from Blender often have Z up: a bush lower
            // than ~1 m was silent - test 9.12).
            Vector3 middle = box.transform.TransformPoint(box.center);
            point.y = middle.y;
            Vector3 local = box.transform.InverseTransformPoint(point) - box.center;
            float sum = Share(local.x, box.size.x) + Share(local.y, box.size.y) + Share(local.z, box.size.z);
            return 1f - Mathf.Clamp01(Mathf.Sqrt(sum));
        }
        else
        {
            Bounds b = bush.bounds;         // sphere, capsule, mesh - by their bounds
            if (b.extents.x < 0.01f || b.extents.z < 0.01f)
                return 0f;
            nx = (point.x - b.center.x) / b.extents.x;
            nz = (point.z - b.center.z) / b.extents.z;
        }

        return 1f - Mathf.Clamp01(Mathf.Sqrt(nx * nx + nz * nz));
    }

    // (offset / half size)^2 along one axis of a box; a flat axis counts as 0.
    private static float Share(float offset, float size)
    {
        float half = Mathf.Abs(size) * 0.5f;
        if (half < 0.01f)
            return 0f;
        float n = offset / half;
        return n * n;
    }

    // ---------------------------------------------------------------
    // 2. Slow down: x(1 - 0.5 x depth), changed smoothly.
    // ---------------------------------------------------------------
    private void UpdateSlowDown(float dt)
    {
        float target = slowDown ? 1f - slowAtCenter * Depth : 1f;
        float rate = slowChangeTime > 0f ? Mathf.Max(slowAtCenter, 0.01f) / slowChangeTime : 999f;

        SpeedMultiplier = Mathf.MoveTowards(SpeedMultiplier, target, rate * dt);
        player.SpeedMultiplier = SpeedMultiplier;
    }

    // ---------------------------------------------------------------
    // 3. Rustle: while he moves deeper than the edge - an event for the
    //    bears every rustleInterval s, radius = his way of moving x depth.
    // ---------------------------------------------------------------
    private void UpdateRustle(float dt)
    {
        bool moving = player.IsMoving && speed >= minMoveSpeed;
        RustleRadius = moving && Depth >= silentDepth ? ModeRadius(player.CurrentMode) * DepthFactor() : 0f;

        if (!rustle || !IsRustling)
        {
            rustleTimer = rustleInterval;   // the first rustle comes at once when he starts again
            return;
        }

        rustleTimer += dt;
        if (rustleTimer < rustleInterval)
            return;
        rustleTimer = 0f;

        SoundEvent sound = new SoundEvent(transform.position, SoundType.Rustle, RustleRadius);

        foreach (BearHearing bear in bears)
        {
            if (bear != null)
                bear.HearSound(sound);
        }

        lastRustlePosition = transform.position;
        lastRustleRadius = RustleRadius;
        lastRustleTime = Time.time;
    }

    // 10.12: x (0.4 + 0.6 x depth); off - x depth, as before.
    private float DepthFactor()
    {
        return softDepth ? depthFloor + (1f - depthFloor) * Depth : Depth;
    }

    // Right-click the component in the Inspector: the 10.12 radii into the scene
    // (the scene keeps the old numbers - new defaults in the code do not reach it).
    [ContextMenu("Rustle radii 10.12")]
    private void SetRadii1012()
    {
        runRustle = 100f;
        walkRustle = 60f;
        backWalkRustle = 35f;
        backStepRustle = 15f;
        crouchRustle = 5f;
        softDepth = true;
        depthFloor = 0.4f;
        Debug.Log("[Bush] rustle radii 10.12: run 100, walk 60, back 35, careful 15, crouch 5 m, x (0.4 + 0.6 x depth). Save the scene.");
    }

    // 11.12 (09 p. 4, replaces 10.12): the middle between 10.12 and 7.12.
    // Unlike the 10.12 menu it marks the scene as changed (*): the 10.12 one
    // did not, Cmd+S saved nothing and the old numbers came back. In Play it
    // does nothing - values changed in Play are lost after Stop.
    [ContextMenu("Rustle radii 11.12")]
    private void SetRadii1112()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[Bush] Rustle radii 11.12: not in Play - values set in Play are lost after Stop. Stop Play and run it again.");
            return;
        }
#if UNITY_EDITOR
        UnityEditor.Undo.RecordObject(this, "Rustle radii 11.12");
#endif
        runRustle = 90f;
        walkRustle = 50f;
        backWalkRustle = 30f;
        backStepRustle = 12f;
        crouchRustle = 4f;
        softDepth = true;
        depthFloor = 0.4f;
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
        UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
        if (gameObject.scene.IsValid())
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
#endif
        Debug.Log("[Bush] rustle radii 11.12: run 90, walk 50, back 30, careful 12, crouch 4 m, x (0.4 + 0.6 x depth). The scene is marked changed (*) - save it (Cmd+S).");
    }

    private float ModeRadius(MoveMode mode)
    {
        switch (mode)
        {
            case MoveMode.Run:      return runRustle;
            case MoveMode.Walk:     return walkRustle;
            case MoveMode.BackWalk: return backWalkRustle;
            case MoveMode.BackStep: return backStepRustle;
            case MoveMode.Crouch:   return crouchRustle;
            default:                return 0f;  // Idle
        }
    }

    // ---------------------------------------------------------------
    // 4. Sound for the player.
    //    envelope - fade in (fadeInTime) / out (fadeOutTime), smooth;
    //    loudness - depth (edge edgeVolume .. middle 1) x his own speed
    //               share (speed / bush slow down / fullVolumeSpeed);
    //    clips    - one after another from a random moment; crossfadeTime
    //               before a clip ends the next starts on the other
    //               source and they cross.
    // ---------------------------------------------------------------
    private void UpdateSound(float dt)
    {
        bool hasClips = playerSound && rustleClips != null && rustleClips.Length > 0;
        bool sounding = hasClips && IsRustling;

        // Loudness follows while he rustles; when he stops it keeps the last
        // value, so the fade out starts from what he heard.
        if (sounding)
        {
            float ownSpeed = speed / Mathf.Max(SpeedMultiplier, 0.1f);          // the bush's slow down does not make it quieter
            float speedShare = Mathf.Clamp01(ownSpeed / Mathf.Max(fullVolumeSpeed, 0.1f));
            float depthShare = Mathf.Lerp(edgeVolume, 1f, Mathf.InverseLerp(silentDepth, 1f, Depth));
            float heightShare = Mathf.Lerp(lowBushVolume, 1f, Mathf.InverseLerp(lowBushHeight, tallBushHeight, BushHeight));
            loudness = Mathf.MoveTowards(loudness, depthShare * speedShare * heightShare, 2f * dt);
        }

        float fade = sounding ? fadeInTime : fadeOutTime;
        envelope = Mathf.SmoothDamp(envelope, sounding ? 1f : 0f, ref envelopeSpeed, Mathf.Max(fade, 0.01f) * 0.5f);

        if (envelope <= 0.002f && !sounding)
        {
            envelope = 0f;
            foreach (AudioSource s in sources)
            {
                if (s.isPlaying)
                    s.Stop();
                s.volume = 0f;
            }
            return;
        }

        if (!hasClips)
            return;

        // Nothing plays yet -> start; the newest clip ends soon -> the next one crosses in.
        AudioSource now = sources[current];
        bool endsSoon = now.isPlaying && now.clip != null && now.clip.length - now.time <= crossfadeTime;
        if (!now.isPlaying)
        {
            StartClip(current, 1f);                 // the envelope makes the start smooth
        }
        else if (endsSoon && sounding)
        {
            current = 1 - current;
            StartClip(current, 0f);                 // crosses in from 0
        }

        // Crossfade: the newest clip up to 1, the other down to 0.
        float rate = 1f / Mathf.Max(crossfadeTime, 0.05f);
        for (int i = 0; i < sources.Length; i++)
        {
            clipGain[i] = Mathf.MoveTowards(clipGain[i], i == current ? 1f : 0f, rate * dt);
            sources[i].volume = maxVolume * loudness * envelope * clipGain[i];
            if (i != current && clipGain[i] <= 0f && sources[i].isPlaying)
                sources[i].Stop();
        }
    }

    // A random clip (not the same one twice in a row) from a random moment.
    private void StartClip(int index, float gain)
    {
        int i = Random.Range(0, rustleClips.Length);
        if (rustleClips.Length > 1 && i == lastClip)
            i = (i + 1) % rustleClips.Length;
        lastClip = i;

        AudioClip clip = rustleClips[i];
        if (clip == null)
            return;

        AudioSource s = sources[index];
        s.clip = clip;
        s.time = Random.Range(0f, clip.length * randomStart);
        s.Play();
        clipGain[index] = gain;
    }

    // ---------------------------------------------------------------
    // Log [Bush]: IN when he goes deeper than the edge, OUT after 0.5 s
    // outside (no spam on the edge), every 2 s while rustling.
    // ---------------------------------------------------------------
    private void UpdateLog(float dt)
    {
        if (!logBushes)
            return;

        bool inBush = Depth >= silentDepth;

        if (inBush)
        {
            outTimer = 0f;
            if (!loggedIn)
            {
                loggedIn = true;
                logTimer = 2f;
                Debug.Log("[Bush] IN " + bushName + " (" + BushHeight.ToString("F1") + " m high): depth " + Depth.ToString("F2") +
                          (slowDown ? ", speed x" + (1f - slowAtCenter * Depth).ToString("F2") : ", Slow Down off"));
            }
        }
        else if (loggedIn)
        {
            outTimer += dt;
            if (outTimer >= 0.5f)
            {
                loggedIn = false;
                Debug.Log("[Bush] OUT of the bushes");
            }
        }

        logTimer -= dt;
        if (inBush && IsRustling && logTimer <= 0f)
        {
            logTimer = 2f;
            Debug.Log("[Bush] " + bushName + ": depth " + Depth.ToString("F2") + ", speed x" + SpeedMultiplier.ToString("F2") +
                      " (" + speed.ToString("F1") + " m/s, " + player.CurrentMode + ") - rustle " + RustleRadius.ToString("F0") + " m" +
                      (rustle ? "" : " (Rustle off - the bear hears nothing)"));
        }
    }

    // Scene view only: green circle = how far the last rustle was heard.
    private void OnDrawGizmos()
    {
        if (!drawRustleRadius || Time.time - lastRustleTime > 0.3f)
            return;

        Gizmos.color = new Color(0.4f, 1f, 0.4f);
        Gizmos.DrawWireSphere(lastRustlePosition, lastRustleRadius);
    }
}
