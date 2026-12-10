using UnityEngine;

// =====================================================================
// BearBrain - decisions on the border of the modes.
// Listens to BearKnowledge and says which state to enable:
//
//   Unknown -> Knows      : knowsEntryState  (Stalk: the bear first
//                           follows hidden and reads the player, D-15 /
//                           D-35; Stalk itself hands over to the
//                           Encounter (Tracking) when spotted close)
//   Knows   -> Unknown    : lostEntryState   (SearchLastKnown)
//   let go (D-52)         : releasedEntryState (Patrol - it does not
//                           search for the one it has let go)
//   distant sound (Unknown): InvestigateSound
//                           (later: reaction variants of D-12)
//   first sight close by  : BearCloseEncounterState (D-75) - it decides
//                           itself whether it applies (distance,
//                           startled). Also when the bear heard him very
//                           close (D-19) and SAW him within
//                           heardThenSawWindow: still a surprise.
//   Knows while Chase / FaceOff run: those states keep going (the
//                           contact came back because BearBoundaries
//                           ended the ignoring, D-75).
//
// Transitions INSIDE a mode (Idle <-> Patrol, X -> Y -> Z -> Patrol,
// Stalk <-> Tracking <-> Chase) stay in the states themselves - they
// are the states' own business.
//
// New sources of decisions (BearDirector D-22, mood D-13) will be
// added here, the states and sensors stay as they are.
// =====================================================================
[DefaultExecutionOrder(-40)]
public class BearBrain : MonoBehaviour
{
    [Header("Mode transitions")]
    [Tooltip("State the bear switches to when it learns exactly where the player is. Stalk = follow hidden first (D-35).")]
    public BearState knowsEntryState = BearState.Stalk;

    [Tooltip("State the bear switches to when it loses the player.")]
    public BearState lostEntryState = BearState.SearchLastKnown;

    [Tooltip("State after the bear LET the player go (D-52, BearKnowledge.Release): it does not search for him.")]
    public BearState releasedEntryState = BearState.Patrol;

    [Header("Sound clues (mode Unknown)")]
    [Tooltip("While investigating, a new sound re-targets the search only if it is at least this far from the last clue (m).")]
    public float retargetMinDistance = 6f;

    [Tooltip("And only if at least this many seconds passed since the last clue.")]
    public float retargetCooldown = 2f;

    [Header("Bush rustle in calm (09_Bushes.md p. 6, D-102)")]
    [Tooltip("09_Bushes p. 6: a bush rustle in calm (Patrol / Idle) - first it stops and listens, then goes to check. After losing him (SearchLastKnown) or already checking (InvestigateSound) - at once; Angry - at once. Off - like any sound: goes to check at once (before 9.12).")]
    public bool rustleReaction = true;
    [Tooltip("Good: goes to check after this many seconds of rustle in a row (s)...")]
    public float goodListenTime = 2.5f;
    [Tooltip("Medium (pencil, until Medium is described in 07): ...after this many (s).")]
    public float mediumListenTime = 1.2f;
    [Tooltip("...or on this hearing. A new hearing = rustle again after a pause of at least rustleGap s.")]
    public int checkOnHearing = 2;
    public float rustleGap = 1f;
    [Tooltip("This many seconds without rustle -> the bear forgets the hearings.")]
    public float rustleForgetTime = 10f;

    [Header("Interest scale for a rustle (09_Bushes p. 6, D-105, 10.12)")]
    [Tooltip("09 p. 6 (10.12): points decide what the bear does about a bush rustle in mode Unknown - 1: stands and listens, 2: goes to check walking, 3+: light trot; a rustle that goes on during a check -> it recognises a man by ear -> stalking. Off - the 9.12 rule above (listens, checks on the 2nd hearing or after Good Listen Time).")]
    public bool interestScale = true;
    [Tooltip("A rustle this long (s) without a pause counts 2 instead of 1.")]
    public float longRustle = 1f;
    [Tooltip("A pause longer than this (s) = a new hearing.")]
    public float hearingGap = 0.5f;
    [Tooltip("+1: again from about the same place - closer than this (m) to the last hearing...")]
    public float samePlaceDistance = 10f;
    [Tooltip("...and within this many seconds.")]
    public float samePlaceTime = 10f;
    [Tooltip("Paces of the check (m/s). Walk = the bear's normal speed.")]
    public float fastWalkPace = 2.8f;
    public float trotPace = 5.5f;
    [Tooltip("Recognises a man by ear (-> stalking): this many hearings during one check...")]
    public int recogniseHearings = 3;
    [Tooltip("...or the rustle has moved this far (m) from the first one of the check.")]
    public float recogniseDistance = 10f;
    public bool logInterest = true;

    [Header("Close encounter (D-75)")]
    [Tooltip("Heard him very close (D-19) and SAW him within this many seconds -> still a first sight for the close encounter.")]
    public float heardThenSawWindow = 1.5f;

    [Header("Debug")]
    public bool logIgnoredClues = false;

    private BearAI bearAI;
    private BearKnowledge knowledge;
    private BearInvestigationSystem investigationSystem;
    private BearInvestigateSoundState investigateSoundState;
    private BearCloseEncounterState closeEncounter;

    private float knowsSince = -999f;   // when the mode last became Knows
    private bool knowsBySound;          // ...and it was a sound, not the eyes

    private Vector3 lastCluePosition;
    private float lastClueTime = -999f;

    // 09_Bushes p. 6: hearings of a bush rustle in calm.
    private BearMood mood;
    private int rustleHearings;
    private float rustleHearingStart;
    private float lastRustleTime = -999f;
    private bool listenLogged;

    // 09_Bushes p. 6 (10.12): the interest scale.
    private int interestHearings;                       // hearings in this episode (~10 s of silence ends it)
    private float lastRustleEvent = -999f;
    private float hearingStart;
    private Vector3 hearingPosition;                    // where the current hearing began
    private int repeatBonus;                            // +1: the same place again
    private bool hearingListened;                       // this hearing already made it listen
    private bool checking;                              // InvestigateSound because of a rustle
    private int checkStartScore;
    private int checkHearings;                          // new hearings during the check
    private Vector3 checkFirstPosition;
    private float rustlePace = -1f;                     // for HandleSoundClue: the pace of the check

    // 08_Bear_Head p. 5.1 (10.12): it stands and listens to a rustle - BearCalmLife may rear up.
    public event System.Action<Vector3> ListensToRustle;

    // ---------------------------------------------------------------
    // Setup: find components, subscribe to BearKnowledge events.
    // ---------------------------------------------------------------
    private void Awake()
    {
        bearAI = GetComponent<BearAI>();
        knowledge = GetComponent<BearKnowledge>();
        investigationSystem = GetComponent<BearInvestigationSystem>();
        investigateSoundState = GetComponent<BearInvestigateSoundState>();
        closeEncounter = GetComponent<BearCloseEncounterState>();
        mood = GetComponent<BearMood>();
    }

    // Scene check: the value saved in the scene wins over the code.
    private void Start()
    {
        bool hasStalk = GetComponent<BearStalkState>() != null;

        if (knowsEntryState == BearState.Stalk && !hasStalk)
            Debug.LogError("BearBrain: Knows Entry State = Stalk, but BearStalkState is missing on the bear. Add the component.");
        else if (knowsEntryState != BearState.Stalk && hasStalk)
            Debug.LogWarning("BearBrain: Knows Entry State = " + knowsEntryState +
                             " - stalking (D-35) is skipped on first contact. Set it to Stalk in the Inspector.");

        if (closeEncounter == null)
            Debug.LogWarning("BearBrain: BearCloseEncounterState is missing on the bear - close encounters (D-75) are off.");
    }

    private void OnEnable()
    {
        if (knowledge == null)
            return;

        knowledge.ModeChanged += HandleModeChanged;
        knowledge.SoundClue += HandleSoundClue;
        knowledge.SightStarted += HandleSightStarted;
    }

    private void OnDisable()
    {
        if (knowledge == null)
            return;

        knowledge.ModeChanged -= HandleModeChanged;
        knowledge.SoundClue -= HandleSoundClue;
        knowledge.SightStarted -= HandleSightStarted;
    }

    // ---------------------------------------------------------------
    // Mode changed -> the entry state of the new mode.
    // ---------------------------------------------------------------
    private void HandleModeChanged(KnowledgeMode oldMode, KnowledgeMode newMode)
    {
        if (newMode == KnowledgeMode.Knows)
        {
            knowsSince = Time.time;
            knowsBySound = !knowledge.IsSeeingPlayer;

            // Attack / face-off already deal with him: the contact came
            // back because the ignoring ended (BearBoundaries, D-75).
            BearState current = bearAI.StateMachine.CurrentState;
            if (current == BearState.Chase || current == BearState.FaceOff)
            {
                Debug.Log("[Brain] mode Knows -> stays in " + current);
                return;
            }

            // First sight close by -> the close encounter (D-75).
            if (knowledge.IsSeeingPlayer && closeEncounter != null && closeEncounter.TryStart("first sight"))
                return;
        }

        BearState next = newMode == KnowledgeMode.Knows ? knowsEntryState
                       : knowledge.IsIgnoringPlayer ? releasedEntryState
                       : lostEntryState;

        Debug.Log("[Brain] mode " + newMode + " -> " + next);
        bearAI.StateMachine.ChangeState(next);
    }

    // ---------------------------------------------------------------
    // D-75: heard him very close (D-19 -> Knows, stalking) and a moment
    // later SAW him - that is the same surprise, nothing has changed for
    // the bear. Later sights are not first sights (BearBoundaries).
    // ---------------------------------------------------------------
    private void HandleSightStarted()
    {
        if (closeEncounter == null || knowledge.Mode != KnowledgeMode.Knows)
            return;

        if (!knowsBySound || Time.time - knowsSince > heardThenSawWindow)
            return;

        if (bearAI.StateMachine.CurrentState != knowsEntryState)
            return;     // another state already deals with him

        closeEncounter.TryStart("heard him close, then saw him");
    }

    // ---------------------------------------------------------------
    // Distant sound in mode Unknown -> go check the area.
    // Anti-spam: footsteps come 2-3 times per second; while already
    // investigating, a new sound re-targets only for a new place and
    // not too often (otherwise every step restarts X / Y / Z).
    // ---------------------------------------------------------------
    private void HandleSoundClue(SoundEvent soundEvent)
    {
        if (investigationSystem == null || investigateSoundState == null)
            return;

        // 09_Bushes p. 6: a bush rustle - 10.12 the interest scale; off - the 9.12 rule.
        rustlePace = -1f;
        if (rustleReaction && soundEvent.Type == SoundType.Rustle)
        {
            if (interestScale)
            {
                if (!RustleInterest(soundEvent))
                    return;
            }
            else if (!RustleMakesItGo(soundEvent))
                return;
        }

        if (bearAI.StateMachine.CurrentState == BearState.InvestigateSound)
        {
            bool tooSoon = Time.time - lastClueTime < retargetCooldown;
            bool sameArea = Vector3.Distance(soundEvent.Position, lastCluePosition) < retargetMinDistance;

            if (tooSoon || sameArea)
            {
                if (logIgnoredClues)
                    Debug.Log("[Brain] sound clue ignored: already investigating this area");
                return;
            }
        }

        if (!investigationSystem.TryGetInvestigationPoint(soundEvent.Position, out Vector3 point))
        {
            Debug.Log("[Brain] sound clue: no walkable investigation point found");
            return;
        }

        lastCluePosition = soundEvent.Position;
        lastClueTime = Time.time;

        Debug.Log("[Brain] sound clue (" + soundEvent.Type + ") -> InvestigateSound, point X " + point);

        // Order matters: OnEnable of the state resets its points,
        // so the point is given after the switch.
        bearAI.StateMachine.ChangeState(BearState.InvestigateSound);
        investigateSoundState.SetInvestigationPoint(point);
        if (rustlePace >= 0f)
            investigateSoundState.SetPace(rustlePace);      // 09_Bushes p. 6 (10.12)
    }

    // ---------------------------------------------------------------
    // 09_Bushes p. 6 (10.12, D-105): the INTEREST SCALE for a bush
    // rustle in mode Unknown. The points add up, so the bear is alive,
    // not scripted - the more "for", the faster it goes to look:
    //   rustle < 1 s - 1, 1 s and longer without pauses - 2;
    //   again from the same place (<= 10 m, <= 10 s) - +1;
    //   it searches the player (SearchLastKnown) - +2;
    //   already checking a rustle - +1 for each new hearing;
    //   Medium / Angry - +1 / +2.
    //   1 -> stands and listens (Idle, the head to the sound);
    //   2 -> checks walking; 3+ -> light trot (while checking: walk ->
    //   fast walk -> trot). During a check the 3rd hearing, or the
    //   rustle moving 10 m away from the first one -> it is a man:
    //   recognised by ear -> mode Knows (area only) -> stalking.
    // ~10 s of silence -> it forgets. true = go / re-target the check.
    // ---------------------------------------------------------------
    private bool RustleInterest(SoundEvent soundEvent)
    {
        float now = Time.time;
        BearState current = bearAI.StateMachine.CurrentState;

        if (now - lastRustleEvent > rustleForgetTime)
        {
            interestHearings = 0;                           // a new episode
            checking = false;
        }
        if (checking && current != BearState.InvestigateSound)
            checking = false;                               // the check is over (or another state took over)

        // A new hearing: after a pause.
        if (now - lastRustleEvent > hearingGap)
        {
            bool samePlace = interestHearings > 0 && now - hearingStart <= samePlaceTime &&
                             Vector3.Distance(soundEvent.Position, hearingPosition) <= samePlaceDistance;
            repeatBonus = samePlace ? 1 : 0;
            interestHearings++;
            hearingStart = now;
            hearingPosition = soundEvent.Position;
            hearingListened = false;

            if (checking)
            {
                checkHearings++;
                float pace = PaceFor(checkStartScore + checkHearings, true);
                investigateSoundState.SetPace(pace);
                Interest("+1 new hearing while checking -> " + (checkStartScore + checkHearings) + ": " + PaceName(pace), soundEvent);
            }
        }
        lastRustleEvent = now;

        float distance = Vector3.Distance(transform.position, soundEvent.Position);

        // Checking: a man? (3rd hearing of the check, or the rustle moved 10 m.)
        if (checking)
        {
            float moved = Vector3.Distance(soundEvent.Position, checkFirstPosition);
            string why = 1 + checkHearings >= recogniseHearings ? "hearing #" + (1 + checkHearings) + " during the check"
                       : moved >= recogniseDistance ? "the rustle moved " + moved.ToString("F0") + " m"
                       : null;
            if (why != null)
            {
                Interest("RECOGNISED a man by ear (" + why + ") -> stalking", soundEvent);
                checking = false;
                interestHearings = 0;
                knowledge.KnowByRustle(soundEvent.Position, distance, soundEvent.Loudness, why);
                return false;
            }

            rustlePace = PaceFor(checkStartScore + checkHearings, true);
            return true;                                    // re-target (HandleSoundClue: not too often)
        }

        // Not checking yet: the points of this hearing.
        float heardFor = now - hearingStart;
        int score = (heardFor >= longRustle ? 2 : 1) + repeatBonus;
        if (current == BearState.SearchLastKnown)
            score += 2;
        BearMoodLevel level = mood != null ? mood.Level : BearMoodLevel.Good;
        if (level == BearMoodLevel.Medium) score += 1;
        if (level == BearMoodLevel.Angry) score += 2;

        if (score <= 1)
        {
            // Listens: stands, the head to the sound (BearKnowledge turned it).
            if (current == BearState.Patrol)
                bearAI.StateMachine.ChangeState(BearState.Idle);
            if (!hearingListened)
            {
                hearingListened = true;
                Interest("1 (short) - LISTENS, " + distance.ToString("F0") + " m", soundEvent);
                if (current == BearState.Patrol || current == BearState.Idle)
                    ListensToRustle?.Invoke(soundEvent.Position);
            }
            return false;
        }

        checking = true;
        checkStartScore = score;
        checkHearings = 0;
        checkFirstPosition = soundEvent.Position;
        rustlePace = PaceFor(score, false);
        Interest(score + " (" + (heardFor >= longRustle ? "long" : "short") + (repeatBonus > 0 ? ", same place" : "") +
                 (current == BearState.SearchLastKnown ? ", searching" : "") + (level != BearMoodLevel.Good ? ", " + level : "") +
                 ") - goes to check: " + PaceName(rustlePace) + ", " + distance.ToString("F0") + " m", soundEvent);
        return true;
    }

    // Good (09 p. 6): 2 - walk, 3+ - light trot; while checking: walk -> fast walk -> trot.
    // Medium / Angry - the same table with their extra points (pencil, until 07 describes them).
    private float PaceFor(int score, bool whileChecking)
    {
        if (score <= 2)
            return 0f;
        if (whileChecking && score == 3)
            return fastWalkPace;
        return trotPace;
    }

    private string PaceName(float pace)
    {
        return pace <= 0f ? "walk" : pace < trotPace ? "fast walk " + pace.ToString("F1") + " m/s" : "light trot " + pace.ToString("F1") + " m/s";
    }

    private void Interest(string text, SoundEvent soundEvent)
    {
        if (logInterest)
            Debug.Log("[Brain] rustle interest " + text + " (radius " + soundEvent.Loudness.ToString("F0") + " m, 09_Bushes p. 6)");
    }

    // ---------------------------------------------------------------
    // 09_Bushes p. 6 (D-102, 9.12): a bush rustle in mode Unknown.
    // A rustle that goes on and on is a man (no animal pushes through
    // bushes like that), but not from the first sound: the bear first
    // stops and listens (Idle, the head turns to the sound - BearKnowledge
    // calls GlanceAt), then goes to check (the old path below in
    // HandleSoundClue - InvestigateSound).
    //   already alert (SearchLastKnown, InvestigateSound) -> at once;
    //   Angry -> at once;
    //   Good  -> 2nd hearing or goodListenTime of rustle in a row;
    //   Medium -> 2nd hearing or mediumListenTime (pencil).
    // A hearing = rustle after a pause of rustleGap s; rustleForgetTime
    // of silence -> the count starts again.
    // true = go and check, false = only listens.
    // ---------------------------------------------------------------
    private bool RustleMakesItGo(SoundEvent soundEvent)
    {
        float now = Time.time;

        if (now - lastRustleTime > rustleForgetTime)
            rustleHearings = 0;

        if (now - lastRustleTime > rustleGap)
        {
            rustleHearings++;                               // a new hearing
            rustleHearingStart = now;
            listenLogged = false;
        }

        lastRustleTime = now;

        BearState current = bearAI.StateMachine.CurrentState;
        BearMoodLevel level = mood != null ? mood.Level : BearMoodLevel.Good;
        float heardFor = now - rustleHearingStart;
        float listenTime = level == BearMoodLevel.Medium ? mediumListenTime : goodListenTime;

        string why = null;
        if (current == BearState.SearchLastKnown || current == BearState.InvestigateSound)
            why = "already alert (" + current + ")";
        else if (level == BearMoodLevel.Angry)
            why = "angry - every sound";
        else if (rustleHearings >= checkOnHearing)
            why = "hearing #" + rustleHearings;
        else if (heardFor >= listenTime)
            why = heardFor.ToString("F1") + " s of rustle";

        if (why != null)
        {
            if (current == BearState.Idle || current == BearState.Patrol)
                Debug.Log("[Brain] rustle: " + level + " goes to check - " + why + " (09_Bushes p. 6)");

            rustleHearings = 0;                             // the next calm starts counting again
            return true;
        }

        // Listens: stands still, the head turns to the sound.
        if (current == BearState.Patrol)
            bearAI.StateMachine.ChangeState(BearState.Idle);

        if (!listenLogged)
        {
            listenLogged = true;
            Debug.Log("[Brain] rustle: " + level + " LISTENS - hearing #" + rustleHearings + ", " +
                      Vector3.Distance(transform.position, soundEvent.Position).ToString("F0") +
                      " m, radius " + soundEvent.Loudness.ToString("F0") + " m - stands, head to the sound (09_Bushes p. 6)");
        }

        return false;
    }
}
