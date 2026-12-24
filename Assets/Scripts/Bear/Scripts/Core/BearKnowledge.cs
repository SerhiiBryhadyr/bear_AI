using System;
using UnityEngine;

// What the bear knows about the player right now.
public enum KnowledgeMode
{
    Unknown,    // no exact position: only clues (last point, distant sound)
    Knows       // exact position: sees the player or heard him very close
}

// Where the last contact came from.
public enum ContactSource
{
    None,
    Vision,
    Sound
}

// =====================================================================
// BearKnowledge - the bear's memory about the player. The ONLY place
// that decides the mode "knows / does not know where the player is".
//
// Rule "the bear does not cheat": states read the player's position
// only from here, never from the player object itself. In mode Unknown
// that position is only the last known point.
//
// 1. Vision: every frame asks BearVision. Sees -> contact (Knows).
//    While seeing, it also remembers where the player was, how he moved
//    and where he looked - only then the bear can know it.
// 2. Sound (from BearHearing):
//    - while the bear SEES the player, sounds add nothing;
//    - closer than closeSoundRadius -> exact contact (Knows), even if
//                       the player is hidden behind a rock (D-19);
//    - mode Knows    -> the contact goes on, but the bear knows only an
//                       AREA around the sound: a random point in a circle
//                       that grows with distance (chase by ear, D-20);
//    - farther       -> only a clue: event SoundClue, BearBrain decides
//                       whether to investigate.
// 3. Losing the player: no sight AND no sound for loseContactTime
//    seconds -> Unknown. A state may ask for a longer memory (stalking
//    hidden behind bushes, D-44). Last point and movement direction
//    are kept.
// 4. Opinion "the player has noticed me" (D-16, D-42, D-43): changes
//    only while the bear SEES the player - only then it sees where he
//    looks. The player must look STRAIGHT at the bear (a glance with
//    the corner of the eye does not count) long enough, and the bear
//    must not be fully hidden from him. The opinion fades after
//    noticedForgetTime seconds without such a look: the bear decides it
//    was not seen after all. Reset when the player is lost. It is only
//    a guess and can be wrong.
// 5. Estimate (D-44): without sight - where the player probably is
//    now: a fresh sound, or the last seen point + last seen velocity.
// 6. Letting him go (D-52): Release() - the bear ignores the player for
//    releaseTime seconds (sight and sounds give no contact), the mode
//    becomes Unknown at once and BearBrain sends the bear on patrol,
//    not to search. MarkNoticed() - a state that is SURE it was seen
//    (close behind on a path) sets the opinion directly.
//
// 7. Close encounter (D-75): UnseenBeforeSight - how long the bear had
//    not seen him when this sight began (a long gap = it is startled);
//    the SightStarted event fires when the bear starts seeing him.
//    StopIgnoring() - the player crossed the boundary while the bear was
//    letting him go (BearBoundaries): the ignoring ends at once.
//
// Mode changes are announced by the ModeChanged event (BearBrain
// listens). Runs after BearAI / BearStateMachine and before the states,
// so states read fresh data every frame.
// =====================================================================
[DefaultExecutionOrder(-50)]
public class BearKnowledge : MonoBehaviour
{
    [Header("Close sound (D-19)")]
    [Tooltip("A heard player sound closer than this (m) = the bear knows exactly where the player is.")]
    public float closeSoundRadius = 5f;

    [Header("Chase by ear (D-20)")]
    [Tooltip("Mode Knows, not seeing: a sound farther than closeSoundRadius gives only an area. Radius = distance x this.")]
    public float soundAreaPerMeter = 0.2f;
    public float soundAreaMin = 1.5f;
    public float soundAreaMax = 8f;
    [Tooltip("A new random point in the area at most this often (s). Steps come 2-3 per second.")]
    public float soundAreaRepickTime = 1.5f;

    [Header("Bush rustle (09_Bushes.md p. 5, D-102)")]
    [Tooltip("Mode Knows: a bush rustle gives an area by how CLEARLY it is heard (clarity = 1 - distance / rustle radius): close -> rustleAreaMin, on the edge of hearing -> rustleAreaMax. Off - the same area as for steps (D-20, before 9.12).")]
    public bool rustleAreaByClarity = true;
    public float rustleAreaMin = 1f;
    public float rustleAreaMax = 8f;

    [Header("Losing the player (D-20)")]
    [Tooltip("Knows -> Unknown after this many seconds without seeing AND without hearing the player. A state may ask for longer (stalking, D-44).")]
    public float loseContactTime = 3f;

    [Header("Letting the player go (D-52)")]
    [Tooltip("After Release() the bear ignores the player this long (s, random between x and y): sight and sounds give no contact, it patrols.")]
    public Vector2 releaseTime = new Vector2(60f, 90f);

    [Header("Opinion 'the player has noticed me' (D-16, D-42, D-43)")]
    [Tooltip("The player's look must point at the bear within this angle (deg). A glance with the corner of the eye does not count.")]
    public float noticedLookAngle = 20f;
    [Tooltip("...for this long (s), plus noticedLookTimePerMeter for every meter of distance.")]
    public float noticedLookTime = 1f;
    public float noticedLookTimePerMeter = 0.03f;
    [Tooltip("This many seconds without such a look -> the bear decides it was not seen after all (D-43).")]
    public float noticedForgetTime = 10f;
    [Tooltip("07 'noticed from afar' (29.11): beyond this distance (m) every meter adds noticedFarPerMeter instead - far away he must look much longer (40 m -> 3.6 s).")]
    public float noticedNearDistance = 20f;
    public float noticedFarPerMeter = 0.1f;
    [Tooltip("The bear is partly hidden from him (less than this share visible) -> he must look noticedHiddenFactor times longer.")]
    [Range(0f, 1f)] public float noticedPartlyHidden = 0.6f;
    public float noticedHiddenFactor = 1.5f;
    [Tooltip("07 p. 1 (29.11): he backs away facing the bear (within noticedReactAngle) this long (s), or stops right after moving and faces it - he reacts to it: noticed at once.")]
    public float noticedReactTime = 0.7f;
    public float noticedReactAngle = 45f;
    [Tooltip("5.12 (D-94, 07 'noticed from afar', replaces 29.11): a reaction counts at once only closer than noticedNearDistance; farther it must last as long as a look would (same scale). Off - at once at any distance, as before 5.12.")]
    public bool reactInstantOnlyNear = true;
    [Tooltip("23.12 (D-123, 07 'noticed from afar'): a trunk or a bush hid him for a moment - his look is counted on from where it stopped, not from zero. He turns away - zero, as before. Off - every blink starts it from zero, as before 23.12.")]
    public bool pauseLookOnBlink = true;
    [Tooltip("...a break longer than this (s) - from zero.")]
    public float lookBlinkTime = 3f;

    [Header("Debug")]
    [Tooltip("Log every sound contact (2-3 per second while chasing).")]
    public bool logSoundContacts = false;

    // --- What other scripts read ---
    public KnowledgeMode Mode { get; private set; } = KnowledgeMode.Unknown;
    public bool IsSeeingPlayer { get; private set; }

    // While the bear sees the player this is his current position,
    // otherwise the last place he was seen or heard.
    public bool HasLastKnownPosition { get; private set; }
    public Vector3 LastKnownPosition { get; private set; }

    // Player velocity at the last moment he was SEEN (sound gives no direction).
    public Vector3 LastKnownVelocity { get; private set; }

    public ContactSource LastContactSource { get; private set; } = ContactSource.None;

    // The last moment the bear SAW the player: where he stood and where
    // he looked (flat direction of his body).
    public Vector3 LastSeenPosition { get; private set; }
    public Vector3 PlayerLookDirection { get; private set; }
    public float TimeSinceSeen => hasSeen ? Time.time - lastSeenTime : float.PositiveInfinity;

    // D-75: how long the bear had NOT seen him when the current (or the
    // last) sight began; time spent letting him go does not count.
    // Never seen before = infinity.
    public float UnseenBeforeSight { get; private set; } = float.PositiveInfinity;

    // D-16 / D-42: the bear's OPINION "the player has noticed me" - not
    // the truth (that is PlayerSightOfBear on the player).
    public bool BelievesNoticed { get; private set; }
    public int NoticedCount { get; private set; }       // how many times the opinion turned on
    public float TimeSinceNoticed => NoticedCount > 0 ? Time.time - lastNoticedTime : float.PositiveInfinity;

    public float TimeSinceContact =>
        HasLastKnownPosition ? Time.time - lastContactTime : float.PositiveInfinity;

    // D-52: the bear let the player go and ignores him for a while.
    public bool IsIgnoringPlayer => Time.time < ignoreUntil;

    // The last player sound the bear heard. Loudness = hearing radius
    // in m (walk 10, run 20, back 7, slow back 4, crouch 2.5).
    public float LastHeardLoudness { get; private set; }
    public float TimeSinceHeard => Time.time - lastHeardTime;

    // Lose time now: the normal one or the one a state asked for.
    public float CurrentLoseContactTime => loseContactOverride > 0f ? loseContactOverride : loseContactTime;

    // The player object itself - for components like PlayerDominance,
    // NOT for reading his position.
    public Transform Player => vision != null ? vision.player : null;

    // --- Events (BearBrain listens) ---
    public event Action<KnowledgeMode, KnowledgeMode> ModeChanged;  // (old, new)
    public event Action<SoundEvent> SoundClue;                      // distant sound in mode Unknown
    public event Action SightStarted;                               // D-75: the bear starts seeing him (after the mode change)

    private BearVision vision;
    private PlayerAwareness playerAwareness;
    private PlayerSightOfBear playerSight;
    private BearPlayerReaction reaction;    // 07 p. 1: reads how he reacts to it (29.11)
    private float lastMovingSeenAt = -999f;
    private float lastContactTime;
    private Vector3 lastAreaCenter;
    private float lastAreaPickTime = -999f;

    private bool hasSeen;
    private float lastSeenTime;
    private float lastNoticedTime;
    private float lookTimer;
    private float lastLookTime = -999f;         // the last moment lookTimer grew (D-123)
    private float loseContactOverride;
    private float ignoreUntil = -999f;
    private float lastHeardTime = -999f;
    private Vector2 rustleSide;                 // 09_Bushes p. 5: where in the area (unit circle), re-picked not too often
    private float lastRustlePickTime = -999f;

    private void Awake()
    {
        vision = GetComponent<BearVision>();

        if (vision == null)
            Debug.LogError("BearKnowledge: BearVision is missing on the bear.");
    }

    // ---------------------------------------------------------------
    // Every frame: vision first, then the opinion, then "is the player
    // lost?".
    // ---------------------------------------------------------------
    private void Update()
    {
        bool wasSeeing = IsSeeingPlayer;
        IsSeeingPlayer = !IsIgnoringPlayer && vision != null && vision.CanSeePlayer();
        bool sightStarted = IsSeeingPlayer && !wasSeeing;

        // D-75: measured before this frame counts as "seen". While it was
        // letting him go it knew he was there - that time is no gap (a bear
        // is not startled by the one it has just let go, test 24.11).
        if (sightStarted)
            UnseenBeforeSight = Mathf.Min(TimeSinceSeen, Time.time - ignoreUntil);

        if (IsSeeingPlayer)
        {
            ReadSight();
        }
        else if (!LookOnlyPaused())                         // 23.12 (D-123): a short blink - a pause, not zero
        {
            lookTimer = 0f;
        }

        FadeNoticedBelief();

        // After the mode change (BearBrain has already chosen a state).
        if (sightStarted)
            SightStarted?.Invoke();

        if (!IsSeeingPlayer && Mode == KnowledgeMode.Knows && TimeSinceContact >= CurrentLoseContactTime)
        {
            SetMode(KnowledgeMode.Unknown,
                "lost: no sight and no sound for " + CurrentLoseContactTime + " s, last point " + LastKnownPosition);
        }
    }

    // What the eyes give while the bear sees him: where he is, how he
    // moves, where he looks; the contact and the opinion D-16.
    private void ReadSight()
    {
        LastKnownVelocity = ReadPlayerVelocity();
        LastSeenPosition = vision.player.position;
        PlayerLookDirection = Flat(vision.player.forward).normalized;
        lastSeenTime = Time.time;
        hasSeen = true;

        RegisterContact(vision.player.position, ContactSource.Vision);
        UpdateNoticedBelief();
    }

    // ---------------------------------------------------------------
    // Called by BearHearing for every sound the bear actually heard.
    // ---------------------------------------------------------------
    public void ReceiveSound(SoundEvent soundEvent, float distance)
    {
        if (IsIgnoringPlayer)
            return;                                         // let go (D-52): does not listen for him

        LastHeardLoudness = soundEvent.Loudness;
        lastHeardTime = Time.time;

        // Sees the player -> the exact position already comes from the eyes.
        if (IsSeeingPlayer)
            return;

        // First turns its head to the sound (25.11) - may see the player.
        if (vision != null)
            vision.GlanceAt(soundEvent.Position);

        // Very close -> exact position in any mode (D-19).
        if (distance <= closeSoundRadius)
        {
            if (logSoundContacts)
                Debug.Log("[Knowledge] close sound: exact, " + distance.ToString("F1") + " m");

            RegisterContact(soundEvent.Position, ContactSource.Sound);
            return;
        }

        // Chasing by ear -> only an area around the sound (D-20).
        if (Mode == KnowledgeMode.Knows)
        {
            if (rustleAreaByClarity && soundEvent.Type == SoundType.Rustle)
                RegisterRustleArea(soundEvent.Position, distance, soundEvent.Loudness);   // 09_Bushes p. 5 (9.12)
            else
                RegisterSoundArea(soundEvent.Position, distance);
            return;
        }

        SoundClue?.Invoke(soundEvent);
    }

    // ---------------------------------------------------------------
    // Stalking (D-44): the bear follows hidden behind bushes, so it may
    // go longer without seeing the player. The state that asks must
    // reset it when it ends.
    // ---------------------------------------------------------------
    public void SetLoseContactTime(float seconds)
    {
        loseContactOverride = seconds;
    }

    public void ResetLoseContactTime()
    {
        loseContactOverride = 0f;
    }

    // ---------------------------------------------------------------
    // D-52: the bear lets the player go. For releaseTime seconds sight
    // and sounds give no contact; the mode becomes Unknown at once and
    // BearBrain sends the bear on patrol (not to search - why look for
    // the one it has just let go). Later the director (D-22) brings it
    // back onto the player's way.
    // ---------------------------------------------------------------
    // seconds < 0 -> a random releaseTime. A short time (pattern 1 forgets
    // him after the search, 11.11) only makes BearBrain choose patrol.
    public void Release(string reason, float seconds = -1f)
    {
        if (seconds < 0f)
            seconds = UnityEngine.Random.Range(releaseTime.x, releaseTime.y);
        ignoreUntil = Time.time + seconds;
        IsSeeingPlayer = false;
        lookTimer = 0f;
        BelievesNoticed = false;

        string text = "released: " + reason + " - ignores the player " + seconds.ToString("F0") + " s";

        if (Mode == KnowledgeMode.Knows)
            SetMode(KnowledgeMode.Unknown, text);
        else
            Debug.Log("[Knowledge] " + text);
    }

    // D-75: the player walked at the bear while it was letting him go
    // (BearBoundaries). The ignoring ends at once. The caller has ALREADY
    // switched the state (attack / face-off); if the bear sees him, the
    // contact starts in this same frame (BearBrain keeps that state).
    public void StopIgnoring(string reason)
    {
        if (!IsIgnoringPlayer)
            return;

        ignoreUntil = -999f;
        Debug.Log("[Knowledge] stops ignoring the player: " + reason);

        if (vision != null && vision.CanSeePlayer())
        {
            IsSeeingPlayer = true;      // next frame is not a "new sight"
            ReadSight();
        }
    }

    // D-52: close behind on a path the bear is SURE the player saw it
    // (a look back is enough). The state decides; the opinion is set
    // here, so the other states know it too (it fades as usual, D-43).
    public void MarkNoticed(string reason)
    {
        lastNoticedTime = Time.time;

        if (BelievesNoticed)
            return;

        BelievesNoticed = true;
        NoticedCount++;
        Debug.Log("[Knowledge] bear believes it is NOTICED: " + reason);
    }

    // 24.12 (D-127): how long ago the bear last saw him look at it (or react to it).
    public float TimeSinceHisLook => Time.time - lastLookTime;

    // 24.12 (D-127, 07 p. 4): after a face-off the old "noticed" is over, his next
    // look counts as a new one (BearStalkState decides when).
    public void ForgetNotice(string reason)
    {
        lookTimer = 0f;
        if (!BelievesNoticed)
            return;

        BelievesNoticed = false;
        Debug.Log("[Knowledge] the old 'noticed' is over: " + reason);
    }

    // ---------------------------------------------------------------
    // Where the player probably is now (D-44). Seeing -> exactly.
    // A sound newer than the last sight -> the sound point / area.
    // Otherwise -> the last seen point moved by the last seen velocity,
    // but not longer than maxPredictionTime (an old guess gets worse,
    // so the bear has to go and check).
    // ---------------------------------------------------------------
    public Vector3 EstimatePlayerPosition(float maxPredictionTime)
    {
        if (IsSeeingPlayer || !hasSeen || LastContactSource == ContactSource.Sound)
            return LastKnownPosition;

        return LastSeenPosition + LastKnownVelocity * Mathf.Min(TimeSinceSeen, maxPredictionTime);
    }

    // ---------------------------------------------------------------
    // Chase by ear (D-20): the contact goes on, but the bear knows only
    // the area. The radius grows with distance. A new random point is
    // picked not more often than soundAreaRepickTime (otherwise every
    // step would make the bear zigzag) or when the sound left the area.
    // ---------------------------------------------------------------
    private void RegisterSoundArea(Vector3 soundPosition, float distance)
    {
        float radius = Mathf.Clamp(distance * soundAreaPerMeter, soundAreaMin, soundAreaMax);

        bool timeToRepick = Time.time - lastAreaPickTime >= soundAreaRepickTime;
        bool soundLeftArea = Vector3.Distance(soundPosition, lastAreaCenter) > radius;
        bool firstSoundAfterSight = LastContactSource != ContactSource.Sound;

        if (timeToRepick || soundLeftArea || firstSoundAfterSight)
        {
            Vector2 offset = UnityEngine.Random.insideUnitCircle * radius;
            LastKnownPosition = soundPosition + new Vector3(offset.x, 0f, offset.y);
            lastAreaCenter = soundPosition;
            lastAreaPickTime = Time.time;

            if (logSoundContacts)
                Debug.Log("[Knowledge] sound area: " + distance.ToString("F1") + " m, radius " + radius.ToString("F1") + " m");
        }

        HasLastKnownPosition = true;
        LastContactSource = ContactSource.Sound;
        lastContactTime = Time.time;
    }

    // ---------------------------------------------------------------
    // 09_Bushes p. 5 (D-102, 9.12): a bush rustle in mode Knows. The
    // contact goes on (like D-20), but the area depends on how CLEARLY
    // the bear hears it: clarity = 1 - distance / rustle radius (the
    // radius is the sound's Loudness). Clear (close) -> ~1 m, on the
    // edge of hearing -> ~8 m. The area moves with every rustle (each
    // 0.25 s) - the bear "leads" him by ear while he pushes through;
    // the side inside the area is re-picked not more often than
    // soundAreaRepickTime, so the guess does not zigzag.
    // ---------------------------------------------------------------
    private void RegisterRustleArea(Vector3 soundPosition, float distance, float loudness)
    {
        float clarity = loudness > 0.01f ? Mathf.Clamp01(1f - distance / loudness) : 0f;
        float radius = Mathf.Lerp(rustleAreaMax, rustleAreaMin, clarity);

        bool firstSoundAfterSight = LastContactSource != ContactSource.Sound;
        if (firstSoundAfterSight || Time.time - lastRustlePickTime >= soundAreaRepickTime)
        {
            rustleSide = UnityEngine.Random.insideUnitCircle;
            lastRustlePickTime = Time.time;

            if (logSoundContacts)
                Debug.Log("[Knowledge] rustle area: " + distance.ToString("F1") + " m, clarity " + clarity.ToString("F2") +
                          ", radius " + radius.ToString("F1") + " m (09_Bushes p. 5)");
        }

        LastKnownPosition = soundPosition + new Vector3(rustleSide.x, 0f, rustleSide.y) * radius;
        lastAreaCenter = soundPosition;
        HasLastKnownPosition = true;
        LastContactSource = ContactSource.Sound;
        lastContactTime = Time.time;
    }

    // ---------------------------------------------------------------
    // 09_Bushes p. 6 (10.12, D-105): the bear RECOGNISED a man by ear -
    // a rustle that goes on through the forest (BearBrain decides when).
    // It knows only the area (p. 5), not the point -> mode Knows, and
    // BearBrain sends it stalking. A rustle never makes it attack.
    // ---------------------------------------------------------------
    public void KnowByRustle(Vector3 soundPosition, float distance, float loudness, string reason)
    {
        if (IsIgnoringPlayer || Mode == KnowledgeMode.Knows)
            return;

        RegisterRustleArea(soundPosition, distance, loudness);
        SetMode(KnowledgeMode.Knows, "recognised by ear: " + reason);
    }

    // ---------------------------------------------------------------
    // The bear SEES the player moving away from it faster than minSpeed
    // (canon 03: "the player runs from the bear -> chase").
    // ---------------------------------------------------------------
    public bool IsPlayerFleeing(Vector3 bearPosition, float minSpeed)
    {
        if (!IsSeeingPlayer || LastKnownVelocity.magnitude < minSpeed)
            return false;

        Vector3 away = LastKnownPosition - bearPosition;
        away.y = 0f;
        return Vector3.Dot(LastKnownVelocity, away) > 0f;
    }

    // ---------------------------------------------------------------
    // Contact = the bear knows exactly where the player is right now.
    // ---------------------------------------------------------------
    private void RegisterContact(Vector3 position, ContactSource source)
    {
        LastKnownPosition = position;
        HasLastKnownPosition = true;
        LastContactSource = source;
        lastContactTime = Time.time;

        if (Mode != KnowledgeMode.Knows)
            SetMode(KnowledgeMode.Knows, source.ToString().ToLower());
    }

    private void SetMode(KnowledgeMode newMode, string reason)
    {
        KnowledgeMode oldMode = Mode;
        Mode = newMode;

        Debug.Log("[Knowledge] " + oldMode + " -> " + newMode + " (" + reason + ")");

        // Lost the player -> he no longer knows where the bear is either.
        if (newMode == KnowledgeMode.Unknown)
        {
            lookTimer = 0f;

            if (BelievesNoticed)
            {
                BelievesNoticed = false;
                Debug.Log("[Knowledge] belief reset: the bear lost the player");
            }
        }

        ModeChanged?.Invoke(oldMode, newMode);
    }

    // ---------------------------------------------------------------
    // Opinion (D-16, D-42). Called only while the bear SEES the player.
    // The player looks straight at the bear long enough -> "he has
    // noticed me". Every such moment refreshes the opinion, so it lasts
    // while he keeps looking.
    // ---------------------------------------------------------------
    private void UpdateNoticedBelief()
    {
        string reacts = PlayerReactsToMe();
        if (reacts == null && !IsPlayerLookingAtBear())
        {
            // 23.12 (D-123): he still faces it, only a trunk hides the bear from him - a pause.
            if (!PlayerFacesBear() || !LookOnlyPaused())
                lookTimer = 0f;
            return;
        }

        lookTimer += Time.deltaTime;
        lastLookTime = Time.time;

        // 07 'noticed from afar' (29.11): far away a look must last much longer; partly hidden - longer still.
        float distance = Flat(transform.position - vision.player.position).magnitude;
        float needed = noticedLookTime + noticedLookTimePerMeter * Mathf.Min(distance, noticedNearDistance) +
                       noticedFarPerMeter * Mathf.Max(0f, distance - noticedNearDistance);
        if (playerSight != null && playerSight.VisibleShare < noticedPartlyHidden)
            needed *= noticedHiddenFactor;
        if (reacts != null)
            needed = ReactNeeded(distance, needed);         // he reacts to it - he has seen it (07 p. 1)

        if (lookTimer < needed)
            return;

        lastNoticedTime = Time.time;

        if (BelievesNoticed)
            return;

        BelievesNoticed = true;
        NoticedCount++;
        Debug.Log("[Knowledge] bear believes it is NOTICED: " + (reacts ?? "the player looks straight at it") + " (" +
                  needed.ToString("F1") + " s, " + distance.ToString("F1") + " m)");
    }

    // D-123 (23.12): his look was broken only a moment ago (test 22.12: he
    // looked 27 s, a trunk blinked ~8 times and each time it began from zero).
    private bool LookOnlyPaused()
    {
        return pauseLookOnBlink && Time.time - lastLookTime <= lookBlinkTime;
    }

    // Only where his body points - not whether anything is in the way.
    private bool PlayerFacesBear()
    {
        Vector3 toBear = Flat(transform.position - vision.player.position);
        return PlayerLookDirection != Vector3.zero && Vector3.Angle(PlayerLookDirection, toBear) <= noticedLookAngle;
    }

    // 07 'noticed from afar' (5.12, D-94): how long a reaction must last.
    // Close (<= noticedNearDistance) - at once, as on 29.11. Farther - as
    // long as a straight look would (test 4.12: "noticed" at 45-53 m in
    // 0.0 s while he did not even see the bear). Toggle off - at once.
    private float ReactNeeded(float distance, float lookNeeded)
    {
        if (!reactInstantOnlyNear || distance <= noticedNearDistance)
            return 0f;
        return lookNeeded;
    }

    // The player's body faces the bear (within noticedLookAngle) and the
    // bear is not fully hidden from him - it knows whether it stands in
    // the open, behind a bush or behind a rock.
    private bool IsPlayerLookingAtBear()
    {
        Vector3 toBear = Flat(transform.position - vision.player.position);

        if (toBear.sqrMagnitude < 0.01f)
            return true;

        if (PlayerLookDirection == Vector3.zero || Vector3.Angle(PlayerLookDirection, toBear) > noticedLookAngle)
            return false;

        if (playerSight == null)
            playerSight = vision.player.GetComponent<PlayerSightOfBear>();

        return playerSight == null || playerSight.VisibleShare > 0f;
    }

    // 07 p. 1 (29.11): the bear reads him - he backs away facing it, or stops
    // right after moving and faces it, while it is visible to him -> he has
    // seen it. Null = no such reaction.
    private string PlayerReactsToMe()
    {
        if (reaction == null)
            reaction = GetComponent<BearPlayerReaction>();
        if (reaction == null || vision.player == null)
            return null;
        if (playerSight == null)
            playerSight = vision.player.GetComponent<PlayerSightOfBear>();
        if (playerSight != null && playerSight.VisibleShare <= 0.1f)
            return null;

        PlayerAction act = reaction.Current;
        float t = reaction.TimeInCurrent;
        if (act != PlayerAction.Stands && act != PlayerAction.Unknown)
            lastMovingSeenAt = Time.time;                   // "stopped" = stands right after moving
        if ((act == PlayerAction.BacksAway || act == PlayerAction.BacksAwaySlow) &&
            t >= noticedReactTime && reaction.FacingAngle <= noticedReactAngle)
            return "he backs away facing it";
        if (act == PlayerAction.Stands && t >= noticedReactTime && Time.time - lastMovingSeenAt <= noticedReactTime + 1.5f &&
            reaction.FacingAngle <= noticedLookAngle)
            return "he stopped and faces it";
        return null;
    }

    // D-43: no straight look for noticedForgetTime -> "he did not see me".
    private void FadeNoticedBelief()
    {
        if (!BelievesNoticed || Time.time - lastNoticedTime < noticedForgetTime)
            return;

        BelievesNoticed = false;
        Debug.Log("[Knowledge] belief faded: " + noticedForgetTime +
                  " s without the player looking at the bear - it thinks it was not seen (D-43)");
    }

    // The bear sees the player, so it may see how he moves.
    private Vector3 ReadPlayerVelocity()
    {
        if (playerAwareness == null && vision.player != null)
            playerAwareness = vision.player.GetComponent<PlayerAwareness>();

        if (playerAwareness == null)
            return Vector3.zero;

        Vector3 velocity = playerAwareness.Velocity;
        velocity.y = 0f;
        return velocity;
    }

    private static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }
}
