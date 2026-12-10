using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// BearCalmLife - the calm bear is alive (08_Bear_Head p. 5, D-79,
// D-91, D-109; 10.12). Only in calm: Patrol and Idle (the bear does not
// know about the player). Three parts, independent of each other:
//
//   1. Looks on the move: every 5-15 s a chain of 1-3 looks to the
//      sides without going back to straight between them
//      (left 30 -> right 40 -> straight). Only the head (BearHeadLook),
//      the bear walks on. The eyes go with the head (BearVision).
//   2. Stops: every 15-25 s of walking the patrol pauses (the route is
//      kept) and the bear does 1-2 actions; it stands as long as they
//      last. At a patrol point (Idle) - the same, one action.
//      Actions by weight (08 p. 5.5): look aside, look around
//      (left -> right -> straight), sniff the air (clip + sound), head
//      to the ground (clip), shake the head, yawn (clip + sound).
//      Every 2-4 min - on the hind legs instead: up, looks around, down.
//   3. Sounds: snorts / sniffs on their own timer - on the move, while
//      looking, standing. Not tied to the looks.
//
// What ends it:
//   - a sound (BearKnowledge turns the head with GlanceAt): the action
//     stops at once, the head goes to the sound; the hind legs finish.
//   - the calm ends (it sees / hears the player -> another state):
//     clips go back to walking at once; on the hind legs - the normal
//     way down, a little faster (exitDownSpeed), and it stands until the
//     paws are on the ground (07: it does not walk on the hind legs).
//     Only starting to rise (front paws still down) -> straight back.
//   - ~30 s of patrol after any non-calm state: no stops, no hind legs
//     (the looks on the move go on).
//
// Needs: BearHeadLook (the visible head), the "Calm" group in the
// Animator and the sounds (Tools -> Bear -> Setup Calm). No group ->
// only looks and sounds (sniff / head down / yawn become a look aside).
// Off (the component or Use Calm) -> the patrol exactly as before.
// =====================================================================
[DefaultExecutionOrder(50)]                 // after the states: their MoveTo this frame is already done
[RequireComponent(typeof(BearMovement))]
public class BearCalmLife : MonoBehaviour
{
    [Header("On / off (G-13)")]
    [Tooltip("Off = the patrol exactly as before 10.12.")]
    public bool useCalm = true;
    [Tooltip("For a test: stops every 6-10 s, the hind legs at least every 30-45 s - all of it in ~5 min. Untick after the test.")]
    public bool showcase = false;

    [Header("Looks on the move")]
    [Tooltip("A chain of looks every this many seconds of walking (s, random).")]
    public Vector2 walkLookEvery = new Vector2(5f, 15f);
    [Tooltip("Chance of a chain of 2 looks.")]
    [Range(0f, 1f)] public float chainOf2 = 0.35f;
    [Tooltip("Chance of a chain of 3 looks. The rest - one look.")]
    [Range(0f, 1f)] public float chainOf3 = 0.15f;
    [Tooltip("The next look in a chain goes to the other side; else - the same side, another angle.")]
    [Range(0f, 1f)] public float otherSideChance = 0.65f;
    [Tooltip("How far to the side (deg from the body, random). BearVision.maxHeadTurn is the limit.")]
    public Vector2 lookAngle = new Vector2(5f, 75f);
    [Tooltip("One look alone lasts (s, random).")]
    public Vector2 lookTime = new Vector2(1f, 3f);
    [Tooltip("Each look of a chain lasts (s, random).")]
    public Vector2 chainLookTime = new Vector2(1f, 2.5f);

    [Header("Stops")]
    [Tooltip("A stop after this many seconds of walking (random).")]
    public Vector2 stopEvery = new Vector2(15f, 25f);
    [Tooltip("Chance of a second action at the same stop.")]
    [Range(0f, 1f)] public float secondAction = 0.4f;
    [Tooltip("At a patrol point (Idle): chance of an action.")]
    [Range(0f, 1f)] public float idleActionChance = 0.7f;
    [Tooltip("After the actions it stands this long before walking on (s).")]
    public float pauseAfter = 0.8f;
    [Tooltip("Weights (08 p. 5.5): look aside, look around, sniff the air, head to the ground, shake, yawn.")]
    public float weightAside = 35f, weightAround = 15f, weightSniff = 10f, weightGround = 15f, weightShake = 15f, weightYawn = 10f;
    [Tooltip("On the hind legs at a stop every this many seconds (random).")]
    public Vector2 hindLegsEvery = new Vector2(120f, 240f);
    [Tooltip("After any non-calm state (search, a sound, knows about him): this many seconds of patrol without stops and hind legs (08 p. 5.1).")]
    public float afterAlarm = 30f;

    [Header("Shake the head")]
    [Tooltip("Amplitude (deg, random).")]
    public Vector2 shakeAngle = new Vector2(10f, 20f);
    [Tooltip("One move of the shake (s); three moves.")]
    public float shakeStep = 0.3f;
    [Tooltip("Chance a shake comes with a snort.")]
    [Range(0f, 1f)] public float shakeSnort = 0.5f;

    [Header("Leaving calm on the hind legs")]
    [Tooltip("The way down plays this much faster (1.1-1.2; 1.5+ looks like fast-forward).")]
    [Range(1f, 1.5f)] public float exitDownSpeed = 1.15f;
    [Tooltip("Rising clip: before this point (s of the clip) the front paws are still on the ground -> straight back to the stance.")]
    public float riseAbortBefore = 1.4f;
    [Tooltip("Way-down clip: the front paws are on the ground from this point (s of the clip) - from here it may move.")]
    public float landedAt = 1.2f;

    [Header("Sounds (Tools -> Bear -> Setup Calm)")]
    [Tooltip("Snorts / sniffs on their own timer (Bear_Sniff_01, Bear_Blow_01).")]
    public AudioClip[] snortClips;
    [Tooltip("Sniffing the air (Bear_Sniff_01).")]
    public AudioClip[] sniffClips;
    [Tooltip("Yawn (Bear_Yawn_01).")]
    public AudioClip[] yawnClips;
    [Tooltip("A snort every this many seconds (random).")]
    public Vector2 snortEvery = new Vector2(15f, 35f);
    [Range(0f, 1f)] public float snortVolume = 0.5f;
    [Range(0f, 1f)] public float actionVolume = 0.7f;
    [Tooltip("Full volume closer than this (m).")]
    public float soundMinDistance = 2f;
    [Tooltip("Silent farther than this (m): calm sounds only up to ~25 m (07).")]
    public float soundMaxDistance = 25f;

    [Header("Debug")]
    [Tooltip("[Calm] lines: stops, looks, hind legs, interruptions.")]
    public bool log = true;

    // State names in the "Calm" group (BearCalmSetup builds them).
    public const string Sniff = "CalmSniff";
    public const string Ground = "CalmGround";
    public const string HindUp = "CalmHindUp";
    public const string HindLook = "CalmHindLook";
    public const string HindDown = "CalmHindDown";
    public const string SpeedParam = "CalmSpeed";

    private const float Blend = 0.3f;                       // crossfade into a calm clip and back (s)
    private static readonly Vector2 ShowcaseStops = new Vector2(6f, 10f);
    private static readonly Vector2 ShowcaseHind = new Vector2(30f, 45f);

    private enum Act { Aside, Around, SniffAir, HeadDown, Shake, Yawn, HindLegs }

    private BearAI bearAI;
    private BearMovement movement;
    private BearVision vision;
    private BearVoice voice;
    private Animator animator;
    private AudioSource source;

    // Animator
    private bool hasGroup;
    private bool hasSpeed;
    private int hSniff, hGround, hHindUp, hHindLook, hHindDown, hLocomotion, speedId;
    private readonly HashSet<int> calmStates = new HashSet<int>();
    private bool toLocomotionAsked;

    // What runs now
    private Coroutine routine;                              // a chain of looks on the move, or a stop
    private bool routineIsStop;
    private Act currentAct;
    private bool actRunning;
    private bool pausedByUs;                                // we paused the patrol (its route is kept)
    private bool holding;                                   // left calm on the hind legs: stands until landed
    private float holdStart;

    // When
    private bool wasCalm;
    private bool everAlarmed;                               // a non-calm state has been
    private float calmSince = -999f;
    private BearState lastState;
    private bool idleHandled;
    private float walked;
    private float stopAfter;
    private float nextWalkLook;
    private float nextHind;
    private float nextSnort;
    private float quietUntil;                               // after a sound: nothing new until then
    private float soundUntil;                               // our own sound still plays
    private Vector3 lastLook;                               // the point we gave BearVision last

    private Vector2 StopEvery => showcase ? ShowcaseStops : stopEvery;
    private Vector2 HindEvery => showcase ? ShowcaseHind : hindLegsEvery;

    // ---------------------------------------------------------------
    // Setup: the bear's parts, our own quiet sound source, the Animator.
    // ---------------------------------------------------------------
    private void Start()
    {
        bearAI = GetComponent<BearAI>();
        movement = GetComponent<BearMovement>();
        vision = GetComponent<BearVision>();
        voice = BearVoice.On(gameObject);
        animator = GetComponentInChildren<Animator>();

        if (bearAI == null || vision == null)
        {
            Debug.LogWarning("BearCalmLife: BearAI or BearVision is missing - off.");
            enabled = false;
            return;
        }

        source = gameObject.AddComponent<AudioSource>();    // its own: never cuts the breathing or a roar
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = soundMinDistance;
        source.maxDistance = soundMaxDistance;

        SetupAnimator();

        stopAfter = Range(StopEvery);
        nextWalkLook = Time.time + Range(walkLookEvery);
        nextHind = Time.time + Range(HindEvery);
        nextSnort = Time.time + Range(snortEvery);
    }

    private void SetupAnimator()
    {
        if (animator == null)
            return;

        string group = animator.GetLayerName(0) + ".Calm.";
        hSniff = Animator.StringToHash(group + Sniff);
        hGround = Animator.StringToHash(group + Ground);
        hHindUp = Animator.StringToHash(group + HindUp);
        hHindLook = Animator.StringToHash(group + HindLook);
        hHindDown = Animator.StringToHash(group + HindDown);
        hLocomotion = Animator.StringToHash(animator.GetLayerName(0) + ".Locomotion");
        calmStates.UnionWith(new[] { hSniff, hGround, hHindUp, hHindLook, hHindDown });

        hasGroup = animator.HasState(0, hSniff) && animator.HasState(0, hGround) &&
                   animator.HasState(0, hHindUp) && animator.HasState(0, hHindLook) &&
                   animator.HasState(0, hHindDown) && animator.HasState(0, hLocomotion);
        if (!hasGroup)
            Debug.LogWarning("[Calm] No 'Calm' group in the Animator - run Tools -> Bear -> Setup Calm. Only looks and sounds for now.");

        speedId = Animator.StringToHash(SpeedParam);
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.nameHash == speedId)
                hasSpeed = true;
    }

    // ---------------------------------------------------------------
    // Every frame: is it calm, did something interrupt, what is next.
    // ---------------------------------------------------------------
    private void Update()
    {
        BearState state = bearAI.StateMachine.CurrentState;
        bool calm = useCalm && (state == BearState.Patrol || state == BearState.Idle);

        if (calm != wasCalm)
        {
            if (calm)
                CalmStarts();
            else
                CalmEnds(state);
            wasCalm = calm;
        }
        if (state == BearState.Idle && lastState != BearState.Idle)
            idleHandled = false;                            // a new stand at a patrol point
        lastState = state;

        if (showcase && nextHind > Time.time + ShowcaseHind.y)
            nextHind = Time.time + Range(ShowcaseHind);    // showcase ticked in Play

        // Left calm on the hind legs: it stands until the paws are down.
        if (holding)
        {
            Hold();
            return;
        }

        if (!calm)
        {
            KeepAnimatorSafe();
            return;
        }

        // 1. A sound (or a state) took the head: stop, the head goes there.
        //    The hind legs finish - the head turns to the sound on top.
        if (SomeoneElseLooks())
        {
            quietUntil = Time.time + 3f;
            if (routine != null && !(actRunning && currentAct == Act.HindLegs))
                Interrupt("heard something");
        }

        // 2. Snorts - their own timer, whatever the head does.
        UpdateSnort();

        // 3. A chain or a stop is on.
        if (routine != null)
        {
            if (routineIsStop)
                KeepPaused(state);                          // Idle -> Patrol in the middle of an action
            return;
        }

        KeepAnimatorSafe();
        if (Time.time < quietUntil)
            return;

        bool resting = Time.time - calmSince < afterAlarm;   // just after an alarm (08 p. 5.1)

        // 4. At a patrol point (Idle): one action, now and then.
        if (state == BearState.Idle)
        {
            if (!idleHandled)
            {
                idleHandled = true;
                if (!resting && Random.value < idleActionChance)
                    StartStop("at a patrol point", 1);
            }
            return;
        }

        // 5. Walking (Patrol): a stop, or a chain of looks.
        if (!movement.IsMoving)
            return;

        walked += Time.deltaTime;
        if (!resting && walked >= stopAfter)
            StartStop("walked " + walked.ToString("F0") + " s", 0);
        else if (Time.time >= nextWalkLook)
            StartWalkLooks();
    }

    // ---------------------------------------------------------------
    // Calm begins / ends.
    // ---------------------------------------------------------------
    private void CalmStarts()
    {
        if (everAlarmed)
            calmSince = Time.time;                          // back from an alarm: ~30 s without stops
        walked = 0f;
        stopAfter = Range(StopEvery);
        nextWalkLook = Time.time + Range(walkLookEvery);
    }

    private void CalmEnds(BearState newState)
    {
        everAlarmed = true;
        bool wasStop = routine != null && routineIsStop;
        if (routine != null)
            StopCoroutine(routine);
        routine = null;
        actRunning = false;

        // Our pause off: the new state drives the movement now (as before 10.12).
        if (pausedByUs)
        {
            pausedByUs = false;
            movement.Resume();
        }

        if (!hasGroup)
            return;

        if (InState(hHindUp) && ClipSeconds() < riseAbortBefore)
        {
            ToLocomotion();                                 // the front paws were still on the ground
            Note("-> " + newState + " while only starting to rise: straight back to the stance");
        }
        else if (InState(hHindUp) || InState(hHindLook))
        {
            SetSpeed(exitDownSpeed);
            animator.CrossFadeInFixedTime(hHindDown, 0.35f, 0);
            StartHold();
            Note("-> " + newState + " on the hind legs: goes down (x" + exitDownSpeed.ToString("F2") + "), stands until landed");
        }
        else if (InState(hHindDown))
        {
            SetSpeed(exitDownSpeed);
            StartHold();
            Note("-> " + newState + " while going down: finishes it (x" + exitDownSpeed.ToString("F2") + "), stands until landed");
        }
        else if (InCalm())
        {
            ToLocomotion();
            Note("-> " + newState + (wasStop ? " in the middle of " + currentAct : "") + ": the clip goes back to walking");
        }
    }

    // ---------------------------------------------------------------
    // Leaving calm on the hind legs: stand until the paws are down.
    // ---------------------------------------------------------------
    private void StartHold()
    {
        holding = true;
        holdStart = Time.time;
        movement.Pause(true);
    }

    private void Hold()
    {
        movement.Pause(true);                               // the new state's MoveTo this frame - not yet

        bool landed = !InCalm()                             // the clip is over, or someone else took the Animator
                      || (InState(hHindDown) && ClipSeconds() >= landedAt)
                      || Time.time - holdStart > 5f;        // safety
        if (!landed)
            return;

        holding = false;
        movement.Resume();
        Note("landed after " + (Time.time - holdStart).ToString("F1") + " s - may move");
    }

    // ---------------------------------------------------------------
    // A stop: the patrol pauses, 1-2 actions (or the hind legs), on.
    // ---------------------------------------------------------------
    private void StartStop(string why, int actions)
    {
        walked = 0f;
        stopAfter = Range(StopEvery);
        routineIsStop = true;
        routine = StartCoroutine(StopRoutine(why, actions));
    }

    private IEnumerator StopRoutine(string why, int actions)
    {
        PauseWalk();

        float brake = Time.time + 1f;                       // let it stand first (at most 1 s)
        while (movement.CurrentSpeed > 0.15f && Time.time < brake)
            yield return null;

        var acts = new List<Act>();
        if (hasGroup && Time.time >= nextHind)
        {
            acts.Add(Act.HindLegs);
            nextHind = Time.time + Range(HindEvery);
        }
        else
        {
            int count = actions > 0 ? actions : (Random.value < secondAction ? 2 : 1);
            for (int i = 0; i < count; i++)
                acts.Add(PickAct());
        }
        Note("stop (" + why + "): " + string.Join(" + ", acts));

        foreach (Act act in acts)
        {
            currentAct = act;
            actRunning = true;
            IEnumerator step = Do(act);                     // the action runs inside this coroutine
            while (step.MoveNext())
                yield return step.Current;
            actRunning = false;
        }

        float end = Time.time + pauseAfter;
        while (Time.time < end)
            yield return null;

        FinishRoutine();
    }

    // Random by weight (08 p. 5.5).
    private Act PickAct()
    {
        float[] w = { weightAside, weightAround, weightSniff, weightGround, weightShake, weightYawn };
        float sum = 0f;
        foreach (float x in w)
            sum += Mathf.Max(0f, x);

        float r = Random.value * sum;
        for (int i = 0; i < w.Length; i++)
        {
            r -= Mathf.Max(0f, w[i]);
            if (r <= 0f)
                return (Act)i;
        }
        return Act.Aside;
    }

    private IEnumerator Do(Act act)
    {
        switch (act)
        {
            case Act.Around: return LookAround();
            case Act.SniffAir: return hasGroup ? PlayClip(hSniff, sniffClips, 1.5f, "sniffs the air") : Looks(1, lookTime);
            case Act.HeadDown: return hasGroup ? PlayClip(hGround, null, 0f, "head down") : Looks(1, lookTime);
            case Act.Shake: return Shake();
            case Act.Yawn: return hasGroup ? PlayClip(hSniff, yawnClips, 1.0f, "yawns") : YawnNoClip();
            case Act.HindLegs: return PlayHindLegs();
            default: return Looks(1, lookTime);
        }
    }

    // ---------------------------------------------------------------
    // Looks: a chain of 1-3 to the sides, without straight between.
    // ---------------------------------------------------------------
    private void StartWalkLooks()
    {
        float r = Random.value;
        int count = r < chainOf3 ? 3 : (r < chainOf3 + chainOf2 ? 2 : 1);
        routineIsStop = false;
        routine = StartCoroutine(WalkLooks(count));
    }

    private IEnumerator WalkLooks(int count)
    {
        IEnumerator looks = Looks(count, count == 1 ? lookTime : chainLookTime);
        while (looks.MoveNext())
            yield return looks.Current;
        FinishRoutine();
    }

    // Plans the whole chain first (for the log), then holds each look.
    private IEnumerator Looks(int count, Vector2 times)
    {
        var angles = new List<float>();
        float side = Random.value < 0.5f ? -1f : 1f;
        float angle = Random.Range(lookAngle.x, lookAngle.y);
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                if (Random.value < otherSideChance)
                {
                    side = -side;
                    angle = Random.Range(lookAngle.x, lookAngle.y);
                }
                else
                {
                    angle = OtherAngle(angle);
                }
            }
            angles.Add(side * angle);
        }

        Note("looks: " + Describe(angles) + " -> straight");
        foreach (float a in angles)
        {
            float end = Time.time + Random.Range(times.x, times.y);
            while (Time.time < end)
            {
                LookAt(a);
                yield return null;
            }
        }
    }

    // Look around (move 2): left -> right -> straight (or the other way).
    private IEnumerator LookAround()
    {
        float side = Random.value < 0.5f ? -1f : 1f;
        float[] angles =
        {
            side * Random.Range(30f, lookAngle.y),
            -side * Random.Range(30f, lookAngle.y),
            0f
        };
        Note("looks around: " + Describe(new List<float>(angles)));

        for (int i = 0; i < angles.Length; i++)
        {
            float end = Time.time + (i < 2 ? Random.Range(chainLookTime.x, chainLookTime.y) : 0.8f);
            while (Time.time < end)
            {
                LookAt(angles[i]);
                yield return null;
            }
        }
    }

    // The same side, another angle: at least 15 deg from the last one.
    private float OtherAngle(float last)
    {
        float angle = last;
        for (int i = 0; i < 6 && Mathf.Abs(angle - last) < 15f; i++)
            angle = Random.Range(lookAngle.x, lookAngle.y);
        return angle;
    }

    // Shake the head (move 6): three quick moves left-right, now and then a snort.
    private IEnumerator Shake()
    {
        float a = Random.Range(shakeAngle.x, shakeAngle.y);
        float side = Random.value < 0.5f ? -1f : 1f;
        Note("shakes its head +-" + Mathf.RoundToInt(a));
        if (Random.value < shakeSnort)
            PlaySound(snortClips, snortVolume, "calm shake");

        for (int i = 0; i < 3; i++)
        {
            float end = Time.time + shakeStep;
            while (Time.time < end)
            {
                LookAt(side * a);
                yield return null;
            }
            side = -side;
        }

        float back = Time.time + 0.4f;
        while (Time.time < back)
        {
            LookAt(0f);
            yield return null;
        }
    }

    // No Calm group: a yawn is only its sound and a look aside.
    private IEnumerator YawnNoClip()
    {
        PlaySound(yawnClips, actionVolume, "calm yawn");
        IEnumerator look = Looks(1, lookTime);
        while (look.MoveNext())
            yield return look.Current;
    }

    // Angle from the body, + = right. BearVision keeps the eyes there
    // for 0.2 s; called every frame, so the look follows the body.
    private void LookAt(float angle)
    {
        Vector3 body = transform.forward;
        body.y = 0f;
        if (body.sqrMagnitude < 0.0001f)
            return;

        Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * body.normalized;
        Vector3 eyes = vision.eyes != null ? vision.eyes.position : transform.position + Vector3.up * vision.eyeHeight;
        lastLook = eyes + direction * 10f;
        vision.GlanceFor(lastLook, 0.2f);
    }

    // The head holds a point that is not ours: a sound (GlanceAt) or a state.
    private bool SomeoneElseLooks()
    {
        return vision.HasLookPoint && (vision.LookPoint - lastLook).sqrMagnitude > 0.0001f;
    }

    // ---------------------------------------------------------------
    // Clips of the "Calm" group.
    // ---------------------------------------------------------------
    private IEnumerator PlayClip(int hash, AudioClip[] sounds, float soundAt, string what)
    {
        SetSpeed(1f);
        animator.CrossFadeInFixedTime(hash, Blend, 0);
        toLocomotionAsked = false;
        Note(what);

        float start = Time.time;
        bool played = sounds == null || sounds.Length == 0;
        yield return null;                                  // the Animator takes the request on its next update
        yield return null;

        while (InCalm() && Time.time - start < 20f)         // back to Locomotion by itself (the group's transitions)
        {
            if (!played && Time.time - start >= soundAt)
            {
                PlaySound(sounds, actionVolume, "calm " + what);
                played = true;
            }
            yield return null;
        }
    }

    private IEnumerator PlayHindLegs()
    {
        SetSpeed(1f);
        animator.CrossFadeInFixedTime(hHindUp, Blend, 0);
        toLocomotionAsked = false;
        Note("on the hind legs: up -> looks around -> down");

        float start = Time.time;
        yield return null;
        yield return null;
        while (InCalm() && Time.time - start < 30f)
            yield return null;

        Note("hind legs done in " + (Time.time - start).ToString("F1") + " s");
    }

    // ---------------------------------------------------------------
    // Ending a chain or a stop.
    // ---------------------------------------------------------------
    private void Interrupt(string why)
    {
        StopCoroutine(routine);
        routine = null;
        actRunning = false;

        if (InCalm() && !InHind())
            ToLocomotion();                                 // the sniff / head down ends at once

        Note(why + " - stops " + (routineIsStop ? currentAct.ToString() : "looking around"));
        ResumeWalk();
        nextWalkLook = Time.time + Range(walkLookEvery);
    }

    private void FinishRoutine()
    {
        routine = null;
        actRunning = false;
        ResumeWalk();
        nextWalkLook = Time.time + Range(walkLookEvery);
    }

    // ---------------------------------------------------------------
    // The patrol pause: only in Patrol, the route is kept.
    // ---------------------------------------------------------------
    private void PauseWalk()
    {
        if (bearAI.StateMachine.CurrentState != BearState.Patrol)
            return;                                         // Idle already stands
        movement.Pause();
        pausedByUs = true;
    }

    private void KeepPaused(BearState state)
    {
        if (state == BearState.Patrol && !movement.IsPaused)
        {
            movement.Pause();                               // Idle ended in the middle of an action
            pausedByUs = true;
        }
    }

    private void ResumeWalk()
    {
        if (!pausedByUs)
            return;
        pausedByUs = false;
        if (bearAI.StateMachine.CurrentState == BearState.Patrol)
            movement.Resume();
    }

    // ---------------------------------------------------------------
    // Animator helpers.
    // ---------------------------------------------------------------
    // Moving in a calm (standing) clip = sliding: back to walking, once.
    private void KeepAnimatorSafe()
    {
        if (!hasGroup)
            return;

        if (!InCalm())
        {
            toLocomotionAsked = false;
            return;
        }

        if (movement.CurrentSpeed > 0.4f && !toLocomotionAsked)
        {
            ToLocomotion();
            Note("moves in a calm clip - back to walking");
        }
    }

    private void ToLocomotion()
    {
        animator.CrossFadeInFixedTime(hLocomotion, Blend, 0);
        toLocomotionAsked = true;
    }

    private void SetSpeed(float speed)
    {
        if (hasSpeed)
            animator.SetFloat(speedId, speed);
    }

    // The state it is in - or, in a crossfade, the one it goes to.
    private int WhereHash()
    {
        return animator.IsInTransition(0)
            ? animator.GetNextAnimatorStateInfo(0).fullPathHash
            : animator.GetCurrentAnimatorStateInfo(0).fullPathHash;
    }

    private bool InCalm() => hasGroup && calmStates.Contains(WhereHash());
    private bool InState(int hash) => hasGroup && WhereHash() == hash;
    private bool InHind() => InState(hHindUp) || InState(hHindLook) || InState(hHindDown);

    // How far into its clip that state is (s of the clip).
    private float ClipSeconds()
    {
        bool next = animator.IsInTransition(0);
        AnimatorStateInfo info = next ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        AnimatorClipInfo[] clips = next ? animator.GetNextAnimatorClipInfo(0) : animator.GetCurrentAnimatorClipInfo(0);
        if (clips.Length == 0 || clips[0].clip == null)
            return 0f;
        return Mathf.Clamp01(info.normalizedTime) * clips[0].clip.length;
    }

    // ---------------------------------------------------------------
    // Sounds.
    // ---------------------------------------------------------------
    private void UpdateSnort()
    {
        if (Time.time < nextSnort)
            return;

        nextSnort = Time.time + Range(snortEvery);
        if (Time.time < soundUntil || Time.time < voice.BusyUntil)
            return;                                         // something plays - skip this one, no pile-up
        PlaySound(snortClips, snortVolume, "calm snort");
    }

    private void PlaySound(AudioClip[] clips, float volume, string who)
    {
        if (clips == null || clips.Length == 0 || source == null)
            return;

        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null)
            return;

        source.PlayOneShot(clip, volume);
        soundUntil = Mathf.Max(soundUntil, Time.time + clip.length);
        SoundJournal.Played(clip, who);
    }

    // ---------------------------------------------------------------
    // Small helpers.
    // ---------------------------------------------------------------
    private static float Range(Vector2 range)
    {
        return Random.Range(range.x, range.y);
    }

    private static string Describe(List<float> angles)
    {
        var parts = new List<string>();
        foreach (float a in angles)
            parts.Add(Mathf.Approximately(a, 0f) ? "straight" : (a < 0f ? "L" : "R") + Mathf.RoundToInt(Mathf.Abs(a)));
        return string.Join(" -> ", parts);
    }

    private void Note(string text)
    {
        if (log)
            Debug.Log("[Calm] " + text);
    }
}
