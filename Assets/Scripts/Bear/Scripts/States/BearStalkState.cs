using System.Text;
using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearStalkState - mode Knows, branch "stalking" (D-15, D-35, D-44).
// The bear knows where the player is, the player does not know where
// the bear is. The bear follows him hidden, so BearPlayerAnalysis can
// read his behaviour (and later pick a pattern).
//
// 1. Hiding place (D-35): RANDOM points around the player, the best one
//    the bear found wins (it may miss the ideal spot - fair). Points go
//    to both sides of his route, more to the bear's own side (8.11:
//    14 / 10; before - 9 own, 3 anywhere, so the other side got ~1 and
//    the bear never found the bushes across the field), only
//    alongside-behind him (pointSector), nothing ahead.
//    The points are taken around the place where the player WILL be
//    when the bear gets there (his last seen velocity x travel time),
//    otherwise the bear always arrives where he used to be (tests 2.11:
//    places 16-43 m, the bear itself 50-65 m behind).
//    A good point: the player cannot see it (bush, out of his view;
//    3 rays - head, body, rear - so a trunk hides a third of the bear,
//    a bush half), the bear watches him from there FROM COVER (open
//    ground gets no bonus for watching), it is alongside-behind his
//    route, on the bear's own side of the route, at a comfortable
//    distance (closer behind cover, farther in the open). The bear
//    commits to it: a new choice only when the place went bad or after
//    repickTime - no twitching every second. Its own side gets a bonus:
//    it crosses only when the other side has clearly better cover, and
//    never right under the player's eyes. The side is "left / right of
//    his route": when the player turns more than sideTurnAngle, it is
//    read again from where the bear actually stands (8.11: after a
//    turn the old side sent the bear across the open field).
// 2. Rhythm: walks walkTime, stops pauseTime and turns to the player,
//    walks again - not a gliding ghost. It stops only in cover
//    (pauseMaxExposure); in the open it walks on (8.11: 9 of 25 pauses
//    were in the open). Speed follows the player.
//    Fallen behind (farther than the hiding ring, or far behind its own
//    chosen place) -> no pauses and faster, until it has caught up.
// 3. Head (D-32 logic): while walking its own way the bear turns its
//    head (BearVision) to where it thinks the player is. The visible
//    head turn comes with D-32.
// 4. The bear sees the player looking its way -> freezes. 07 p. 1 (29.11):
//    not longer than freezeLimit s - he still looks: cover within
//    gazeCoverDistance -> it walks there; none -> UNDER HIS GAZE it follows
//    him openly at his pace, not closer than 12 m (07 'under his gaze');
//    he looks away -> hidden stalking again. First sight (D-83): before
//    it hides it may stand 0 / 1 / 2 s (hideDelayChances), speed varies;
//    near cover - a walk, far - a run (not while he sees it); in cover it
//    reads him coverReadTime s.
// 5. Without sight (D-44): follows by ear and prediction
//    (BearKnowledge.EstimatePlayerPosition). No contact at all - no
//    sight AND no sound - for noContactPeekTime seconds -> it does not
//    wait, it peeks: steps out to a place with a view toward where the
//    player probably is (where it last knew him + a short way along his
//    route: he either stopped or walked on, the view cone covers both).
//    Not more often than peekInterval (dense bushes block its own view
//    all the time). Hears him -> knows where he is, no peek (8.11:
//    before - 10 s by sight only, the bear waited at the old spot while
//    the player quietly walked on, and lost him). Nothing there ->
//    BearKnowledge loses the player after stalkLoseContactTime ->
//    SearchLastKnown.
// 6. Spotted (D-42, simplified): close -> FACE-OFF by mood (24.11; was
//    the old Encounter - Tracking by dominance); far ->
//    stands and reads the player: he runs -> "he saw me" -> follows
//    faster and closer, still hidden; he walks on -> "he did not see
//    me". BearKnowledge forgets being spotted after ~10 s (D-43).
// 7. Pattern (D-03, D-52): BearPlayerAnalysis has made a fresh choice,
//    the bear does not believe it is spotted and saw the player a
//    moment ago -> hands over to the pattern's state (now only
//    RearPursuit). forcePattern says WHICH pattern, not WHEN: the bear
//    first stalks until the analysis chooses. Every choice is used
//    once; an unused one is still valid when the bear finds the player
//    again (D-38). A new pattern not sooner than patternCooldown after
//    the last one ended.
// 8. DEBUG LOGS - TEMPORARY (8.11, tuning the side rule): [Candidates]
//    on every choice, [StalkTick] every second, [Rhythm] on pauses and
//    arrivals. Behaviour does not depend on them. Remove when the
//    algorithm is approved.
// =====================================================================
public class BearStalkState : BearStateBehaviour
{
    public override BearState Id => BearState.Stalk;

    [Header("After a meeting 2+: the far phase (07 p. 8, 1.12) - off = as on 30.11")]
    [Tooltip("The far limit only stops it coming closer: he came closer himself - it holds its place, does not walk back; it follows when he is past the limit again.")]
    public bool farHoldNotRetreat = true;
    [Tooltip("The chosen place is kept until it gets there (unless the place became open to him).")]
    public bool farCommitToPlace = true;
    [Tooltip("He does not see it and his line will pass closer than farDodgeLine m within farDodgeLookAhead s -> it steps aside.")]
    public bool farDodge = true;
    [Tooltip("He stands and does not see it: it stays where it is - no long trips along the far ring, no peeks (test 1.12: it walked to a place 60 m off through his view).")]
    public bool farStayWhileHeStands = true;
    public float farDodgeLine = 10f;
    public float farDodgeLookAhead = 3f;
    [Tooltip("It steps aside this far from his line (m, random).")]
    public Vector2 farDodgeClear = new Vector2(15f, 20f);
    [Tooltip("Steps aside at a walk if he is farther than this (m), else at a trot.")]
    public float farDodgeWalkIfFarther = 20f;
    public float farDodgeWalkSpeed = 1.8f;
    public float farDodgeTrotSpeed = 4f;

    [Header("Hiding place (D-35)")]
    [Tooltip("Random points are taken in a ring around the player, from minDistance to searchRadius (m).")]
    public float minDistance = 12f;
    public float searchRadius = 50f;
    [Tooltip("Random points per choice on the bear's own side of the player's route. Side not known yet -> all points split half / half.")]
    public int ownSidePoints = 14;
    [Tooltip("Random points per choice on the other side - so it can find better cover there (crossing still needs the side bonus to pay off).")]
    public int otherSidePoints = 10;
    [Tooltip("Where the points go on each side, deg from the player's route: 40 = alongside-ahead, 180 = straight behind. Nothing straight ahead.")]
    public Vector2 pointSector = new Vector2(40f, 180f);
    [Tooltip("The player's route turned more than this (deg) since the bear's side was set -> the side is read again from where the bear actually stands.")]
    public float sideTurnAngle = 60f;
    [Tooltip("Preferred distance to the player behind cover (m).")]
    public float coverDistance = 20f;
    [Tooltip("Preferred distance in the open (m): nothing hides the bear, so farther.")]
    public float openDistance = 45f;
    [Tooltip("Best angle from the player's route (deg): 90 = alongside, 180 = straight behind.")]
    public float behindAngle = 130f;
    [Tooltip("A new hiding place not more often than this (s, random between x and y), unless the current one went bad.")]
    public Vector2 repickTime = new Vector2(5f, 8f);
    public float arriveDistance = 1.5f;
    [Tooltip("Places are picked around where the player WILL be when the bear gets there: his last seen velocity x travel time, at most this long (s).")]
    public float maxLeadTime = 5f;
    [Tooltip("Bonus for a place from which the bear sees the player FROM COVER (canon D-35): bigger the more hidden the place is, none in the open. Higher = the bear watches more.")]
    public float seeFromHereWeight = 1.5f;

    [Header("Rhythm (not a gliding ghost)")]
    public Vector2 walkTime = new Vector2(3f, 8f);
    public Vector2 pauseTime = new Vector2(1f, 3f);
    [Tooltip("Stops for a pause only where the player could see it less than this (visible x 1 in his view, x 0.5 out of it - the same rule as for hiding places). Otherwise walks on and checks again every 0.5 s.")]
    [Range(0f, 1f)]
    public float pauseMaxExposure = 0.5f;
    public float turnSpeed = 120f;

    [Header("Speed")]
    [Tooltip("Speed = the player's speed x speedFactor + speedBonus, clamped (m/s).")]
    public float speedFactor = 1.2f;
    public float speedBonus = 0.5f;
    public float minSpeed = 2f;
    public float maxSpeed = 9.5f;
    [Tooltip("Farther from the player than searchRadius + this (m) -> fallen behind: no pauses, faster.")]
    public float catchUpMargin = 5f;
    [Tooltip("Catching up: the player's speed + this (m/s), at most maxSpeed.")]
    public float catchUpSpeedBonus = 2.5f;
    [Tooltip("Not seen longer than this (s) -> the bear assumes the player walks on at assumedPlayerSpeed or faster, even if it last saw him standing.")]
    public float assumeMovingAfter = 2f;
    public float assumedPlayerSpeed = 4f;

    [Header("Freeze")]
    [Tooltip("The bear sees the player looking within this angle (deg) of it -> stands still.")]
    public float freezeViewAngle = 50f;
    [Tooltip("Sees him look away -> moves again after this (s).")]
    public float unfreezeDelay = 0.5f;
    [Tooltip("Lost sight of him while frozen -> it cannot know if he still looks, stays still this long after his last look (s). In bushes sight flickers; with 0.5 s it went stop-go-stop (25.11).")]
    public float unfreezeBlindDelay = 2f;
    [Tooltip("07 p. 1 (29.11): frozen under his look not longer than this (s, random) - then to cover close by, or after him openly.")]
    public Vector2 freezeLimit = new Vector2(2f, 4f);
    [Tooltip("...cover not farther than this (m) - it walks there; farther / none - it follows him openly at his pace.")]
    public float gazeCoverDistance = 12f;
    [Tooltip("Under his gaze it follows him not closer than this (m) - the 12 m boundary.")]
    public float gazeMinDistance = 12f;
    [Header("First sight (07 p. 1, 29.11)")]
    [Tooltip("Before it hides: chance it goes at once / after 1 s / after 2 s (the rest). Not always the same - 'unfair if it always runs off the same way'.")]
    public Vector2 hideDelayChances = new Vector2(0.5f, 0.3f);
    [Tooltip("Its speed to cover x this (random) - not the same every time.")]
    public Vector2 hideSpeedScale = new Vector2(0.85f, 1.15f);
    [Tooltip("Cover closer than this (m) - it walks there; farther - runs (only where he does not see it).")]
    public float hideWalkIfCloser = 12f;
    [Tooltip("In cover it reads him this long (s, random) before it decides.")]
    public Vector2 coverReadTime = new Vector2(3f, 5f);
    [Tooltip("07 p. 1d 'impatience' (29.11): it sees him stand still this long (s) - no endless staring: it steps out and starts the face-off itself.")]
    public float impatienceTime = 12f;

    [Header("Confident bear (D-83, 25.11)")]
    [Tooltip("Good: it believes he saw it closer than this (m) -> it does not slip away: stands its ground, face-off from a distance (harmless for him). Medium / Angry - encounterDistance as before.")]
    public float goodFaceOffDistance = 35f;
    [Tooltip("While it believes he can see it (in his view, not hidden): not faster than this (m/s) - a calm walk. Out of his sight - as before (trot).")]
    public float onShowMaxSpeed = 1.8f;
    [Tooltip("'He can see me' = at least this share of it is visible to him (0-1, broadside) and it is in his view.")]
    [Range(0f, 1f)] public float onShowVisible = 0.3f;
    [Tooltip("First sight (it was not in an encounter): first it goes to the nearest cover (BearCoverFinder), then stalks from there.")]
    public bool hideFirstOnSight = true;
    [Tooltip("Moving: the head is on him this long (s, random)...")]
    public Vector2 lookOnTime = new Vector2(2f, 4f);
    [Tooltip("...then looks ahead this long (s, random) - not glued to him. Standing - always on him.")]
    public Vector2 lookAwayTime = new Vector2(1f, 2f);

    [Header("Without sight (D-44)")]
    [Tooltip("No contact at all - no sight and no sound - this long (s) -> the bear peeks out to find the player again.")]
    public float noContactPeekTime = 4f;
    [Tooltip("A new peek not sooner than this after the last one (s): in dense bushes the bear loses sight all the time.")]
    public float peekInterval = 8f;
    [Tooltip("Where to look when peeking: the player may have walked on along his route for up to this long (s) - the bear looks halfway (stood still / walked on).")]
    public float peekLeadTime = 4f;
    [Tooltip("While stalking the player is lost only after this long without sight and sound (s). Normal - BearKnowledge.loseContactTime.")]
    public float stalkLoseContactTime = 15f;
    [Tooltip("The last seen velocity is used for prediction at most this long (s).")]
    public float maxPredictionTime = 6f;
    public float peekSearchRadius = 10f;
    [Tooltip("Looks from the peek point this long (s) before trying once more.")]
    public float peekLookTime = 2f;

    [Header("Spotted (D-42, simplified)")]
    [Tooltip("Spotted closer than this, or the player walks toward the bear this close -> face-off by mood (BearFaceOffState), m.")]
    public float encounterDistance = 20f;
    [Tooltip("While it believes it is spotted, hiding places are at least this far (m). Tracking lets the player go at 25 m.")]
    public float spottedMinDistance = 25f;
    [Tooltip("Stands and reads the player this long after being spotted (s).")]
    public float readTime = 2.5f;
    [Tooltip("The player is seen moving faster than this (m/s) -> 'he saw me, he runs'.")]
    public float playerRunSpeed = 6f;
    [Tooltip("'He saw me': distances x this (closer) for pursuitTime seconds.")]
    public float pursuitDistanceFactor = 0.6f;
    public float pursuitTime = 15f;

    public enum PatternPick { Auto, RearPursuit }

    [Header("Patterns (D-03, D-52)")]
    [Tooltip("Which pattern starts once the analysis has chosen. RearPursuit = always pattern 1 (the only one made). Auto = the analysis choice; a pattern not made yet -> keeps stalking. Changes WHICH, not WHEN.")]
    public PatternPick forcePattern = PatternPick.RearPursuit;
    [Tooltip("A new pattern not sooner than this after the previous one ended (s).")]
    public float patternCooldown = 60f;
    [Tooltip("The player looked the bear's way (FREEZE) -> no pattern starts for this long (s): he may have seen it (10.11).")]
    public float patternAfterLook = 5f;

    [Header("Checks")]
    [Tooltip("Height of the bear's body above a point when checking whether the player could see it (m). Used only without BearBodyPoints (13.11: taken from the bones).")]
    public float bodyHeight = 0.9f;
    [Tooltip("Half the bear's body length (m): head and rear points of the 3-ray check. Used only without BearBodyPoints (13.11: taken from the bones).")]
    public float bodyHalfLength = 0.9f;
    [Tooltip("The player's eye height above his feet, if he has no CharacterController (m).")]
    public float playerEyeHeight = 1.6f;

    [Header("Debug")]
    public bool logChoices = true;
    [Tooltip("TEMPORARY (8.11): every choice of a hiding place -> [Candidates]: the bear's side, how many points on each side, the best ones with every part of their score.")]
    public bool logCandidates = true;
    [Tooltip("How many of the best points [Candidates] lists.")]
    public int logCandidatesTop = 6;
    [Tooltip("TEMPORARY (8.11): every tickInterval s -> [StalkTick] (where the bear is against the REAL player), plus [Rhythm] on pauses and arrivals.")]
    public bool logTick = true;
    public float tickInterval = 1f;

    private enum Phase { Walk, Pause, Freeze, Read, Peek, UnderGaze }

    // Out of the player's view an open place is still risky: he may turn
    // (canon D-35: a bear right behind is caught by the first look back).
    private const float OutOfViewExposure = 0.5f;
    // Own side (or straight behind / ahead) gets this bonus: crossing must pay off.
    private const float SideBonus = 1.5f;
    // Keeping the current place gets a bonus - no switching for a tiny gain.
    private const float KeepBonus = 0.5f;
    // Exposure above this = the current place went bad.
    private const float GoodExposureLimit = 0.6f;
    // Farther from the player than its own place + this (m) = behind its plan: no pauses.
    private const float BehindPlanMargin = 10f;
    // A pattern starts only if the bear saw the player not longer ago than this (s).
    private const float PatternFreshSight = 3f;

    private BearVision vision;
    private BearPlayerAnalysis analysis;
    private BearRearPursuitState rearPursuit;
    private BearFaceOffState faceOff;
    private BearBodyPoints bodyPoints;
    private CharacterController playerBody;

    private Phase phase;
    private float phaseTimer;
    private float repickTimer;
    private float checkTimer;
    private int pauseSkips;             // pause checks skipped in the open during this walk

    private bool hasTarget;
    private bool arrived;
    private bool destinationSet;
    private Vector3 target;
    private bool lagging;

    private Vector3[] candidatePoints;
    private float[] candidateScores;
    private bool[] candidateOtherSide;

    // Debug (TEMPORARY, 8.11): what each candidate's score is made of.
    private struct CandidateParts
    {
        public int side;              // +1 right of the route, -1 left, 0 behind / ahead
        public float angle;           // deg from the player's route: 0 = ahead, 180 = straight behind
        public float distance;        // m from the anchor (where the player will be)
        public float ideal;           // preferred distance for this much cover (m)
        public float visible;         // 0..1: how much of the bear the player could see there
        public bool inView;           // inside the player's view cone (freezeViewAngle)
        public float hidden;          // score part: (1 - exposure) x 3
        public float distanceScore;   // score part: closeness to ideal x 1.5
        public float behind;          // score part: alongside-behind (0..1)
        public float watch;           // score part: sees him from cover x seeFromHereWeight
        public float trip;            // m from the bear (score part: -trip / 40, at most -1)
        public string rejected;       // why the point is out (-100), or null
    }

    private CandidateParts[] candidateParts;
    private float[] candidateFinal;       // score + side bonus
    private bool[] candidateIsCurrent;    // the current place (keep bonus)
    private float tickTimer;
    private Vector3 lastTickBear;
    private Vector3 lastTickPlayer;

    private Vector3 peekPoint;
    private Vector3 peekAim;            // where the bear looks from the peek point
    private bool peekArrived;
    private int peekAttempts;
    private float lastPeekTime = -999f;

    private Vector3 route;              // the player's movement direction (flat), last seen
    private int side;                   // +1 right of the route, -1 left, 0 unknown
    private Vector3 sideRoute;          // the player's route when "side" was set
    private int knownNoticedCount;
    private float pursuitUntil = -999f;

    private float usedChoiceTime = -999f;   // the analysis choice already used (kept between stalkings)
    private float patternPauseUntil = -999f; // D-75: no pattern until then (kept between stalkings)
    private float lastWatchedTime = -999f;  // the last moment the player looked the bear's way
    private BearMood mood;
    private BearCoverFinder cover;
    private float onShowCheckAt;            // D-83: "he can see me" is checked every 0.3 s
    private bool onShow;
    private float lookSwitchAt;             // D-83: head on him / ahead
    private bool lookingAhead;
    private bool hidingFirst;               // D-83: first sight - to the nearest cover first
    private Vector3 firstCover;
    private float hideFirstStart;
    private float encounterHandoffAt = -999f;   // an encounter sent it here (it has already hidden)
    private float freezeUntil;              // 07 p. 1 (29.11): the freeze limit
    private bool gazeToCover;               // under his gaze: walks to cover (true) or follows him (false)
    private Vector3 gazeCover;
    private float gazeKeep;                 // under his gaze: keeps this far from him (m)
    private float gazeRepathAt;
    private float hideDelayUntil;           // first sight: stands this long before it goes (0 / 1 / 2 s)
    private float hideScale = 1f;
    private float hideReadUntil = -1f;      // in cover: reads him until then
    private float peekStart;                // 29.11: the peek must not hang
    private float stillFor;                 // 07 p. 1d: it sees him stand still this long (s)
    private float farUntil = -999f;         // 07 p. 8 (30.11): after a meeting 2+ it keeps far until then
    private float farMin;
    private float farGrantedAt = -999f;     // when the far phase began (it governs the pause after that meeting)
    private bool farDodging;                // far phase: stepping aside from his line (1.12)
    private Vector3 farDodgeTarget;
    private float farDodgeUntil;
    private bool farHolding;                // far phase: after the step aside - stands until he is past the limit
    private PlayerSightOfBear farPlayerSight;
    private bool farStaying;                // far phase: he stands - it stays (log once)
    private float pendingFarSeconds = -1f;  // FarPhaseNext -> the next OnEnable
    private float pendingFarMin;
    private float pendingFarAt = -999f;
    private string pendingFarWhy = "";

    // ---------------------------------------------------------------
    // Setup / cleanup.
    // ---------------------------------------------------------------
    protected override void Awake()
    {
        base.Awake();
        vision = GetComponent<BearVision>();
        analysis = GetComponent<BearPlayerAnalysis>();
        rearPursuit = GetComponent<BearRearPursuitState>();
        bodyPoints = GetComponent<BearBodyPoints>();
        faceOff = GetComponent<BearFaceOffState>();
        mood = GetComponent<BearMood>();
        cover = GetComponent<BearCoverFinder>();
    }

    // ---------------------------------------------------------------
    // D-75: after a close encounter the bear stays near but does not
    // press - no pattern for this long (BearCloseEncounterState).
    // ---------------------------------------------------------------
    public void PausePatterns(float seconds, string reason)
    {
        patternPauseUntil = Mathf.Max(patternPauseUntil, Time.time + seconds);
        encounterHandoffAt = Time.time;     // called by an encounter right before it hands over
        Debug.Log("[Stalk] patterns wait " + seconds.ToString("F0") + " s (" + reason + ")");
    }

    // 07 p. 8 (30.11): a meeting 2+ is over and he is alive. The face-off asks
    // (directly or after a bluff charge): the next stalking keeps at least
    // keepAtLeast m from him for "seconds" s, and the patterns wait as long -
    // set, not added (the chase's 60 s after a bluff do not count here).
    public void FarPhaseNext(float seconds, float keepAtLeast, string reason)
    {
        pendingFarSeconds = seconds;
        pendingFarMin = keepAtLeast;
        pendingFarAt = Time.time;
        pendingFarWhy = reason;
        encounterHandoffAt = Time.time;     // it comes from a meeting: no "first sight - into cover"
    }

    private void OnEnable()
    {
        Knowledge.SetLoseContactTime(stalkLoseContactTime);
        Movement.SetSneak(true);      // crouched walk while stalking (BearAnimator, 14.11)
        // 29.11: it came here already believing he sees it (after fleeing he walked up and
        // stared 20 s) - that counts as "spotted" at once, not only a new look.
        // 07 p. 8 (1.12): after a meeting 2+ the old "noticed" does not count - only a new one (test 30.11: 8 meetings in a row).
        bool afterMeeting = pendingFarSeconds > 0f && Time.time - pendingFarAt < 30f;
        knownNoticedCount = !afterMeeting && Knowledge.BelievesNoticed && Knowledge.IsSeeingPlayer ? Knowledge.NoticedCount - 1 : Knowledge.NoticedCount;
        hasTarget = false;
        arrived = false;
        lagging = false;
        side = 0;
        sideRoute = Vector3.zero;
        peekAttempts = 0;
        lastPeekTime = -999f;
        stillFor = 0f;
        lookingAhead = false;
        lookSwitchAt = Time.time + Random.Range(lookOnTime.x, lookOnTime.y);
        StartWalk();

        // D-83: first sight - before stalking it disappears into the nearest
        // cover. After an encounter it has already hidden there.
        if (cover == null)
            cover = GetComponent<BearCoverFinder>();
        hidingFirst = false;
        bool fromEncounter = Time.time - encounterHandoffAt < 0.5f;
        if (hideFirstOnSight && !fromEncounter && cover != null && Knowledge.HasLastKnownPosition &&
            cover.Find(Knowledge.LastKnownPosition, out firstCover, 0.03f))
        {
            hidingFirst = true;
            hideFirstStart = Time.time;
            float roll = Random.value;
            float delay = roll < hideDelayChances.x ? 0f : roll < hideDelayChances.x + hideDelayChances.y ? 1f : 2f;
            hideDelayUntil = Time.time + delay;
            hideFirstStart += delay;
            hideScale = Random.Range(hideSpeedScale.x, hideSpeedScale.y);
            hideReadUntil = -1f;
            Debug.Log("[Stalk] first sight - first into the nearest cover, " +
                      FlatDistance(transform.position, firstCover).ToString("F0") + " m (D-83)" +
                      (delay > 0f ? ", after " + delay.ToString("F0") + " s standing (07 p. 1)" : ", at once"));
        }

        // 07 p. 8 (30.11): after a meeting 2+ - from afar first; the patterns wait as long.
        if (pendingFarSeconds > 0f && Time.time - pendingFarAt < 30f)
        {
            farUntil = Time.time + pendingFarSeconds;
            farMin = pendingFarMin;
            farGrantedAt = Time.time;
            patternPauseUntil = Time.time + pendingFarSeconds;
            Debug.Log("[Stalk] " + pendingFarWhy + ": keeps far (>= " + farMin.ToString("F0") + " m) for " +
                      pendingFarSeconds.ToString("F0") + " s, patterns wait as long (07 p. 8)");
        }
        pendingFarSeconds = -1f;
        farDodging = false;
        farHolding = false;
        farStaying = false;

        tickTimer = 0f;
        lastTickBear = transform.position;
        lastTickPlayer = Knowledge.Player != null ? Knowledge.Player.position : transform.position;

        Debug.Log("Bear entered STALKING (contact: " + Knowledge.LastContactSource + ")");
    }

    private void OnDisable()
    {
        if (vision != null)
            vision.ClearLookTarget();

        if (bearAI == null)
            return;

        if (Knowledge != null)
            Knowledge.ResetLoseContactTime();

        if (Movement != null)
        {
            Movement.SetSpeedMultiplier(1f);
            Movement.SetSneak(false);
        }
    }

    // ---------------------------------------------------------------
    // Main loop. Order matters: spotted -> reading -> freeze ->
    // pattern start -> peek -> hiding place.
    // ---------------------------------------------------------------
    private void Update()
    {
        if (!Knowledge.HasLastKnownPosition || Knowledge.Player == null || vision == null)
            return;

        UpdateRoute();

        if (Knowledge.IsSeeingPlayer)
            peekAttempts = 0;

        Vector3 player = Knowledge.EstimatePlayerPosition(maxPredictionTime);
        float distance = FlatDistance(player, transform.position);

        // The head follows where the bear thinks the player is (D-32) -
        // but moving, it also looks ahead now and then (D-83).
        UpdateLook(player);

        LogTick();                                          // debug, temporary

        if (CheckSpotted(distance))
            return;

        // 07 p. 1d (29.11): he just stands - it does not stare for ever.
        bool still = (mood == null || mood.Level == BearMoodLevel.Good) &&            // Good only (Medium / Angry - not described yet)
                     Knowledge.IsSeeingPlayer && Flat(Knowledge.LastKnownVelocity).magnitude < 0.3f;
        stillFor = still ? stillFor + Time.deltaTime : 0f;
        if (stillFor >= impatienceTime)
        {
            stillFor = 0f;
            hidingFirst = false;
            Debug.Log("[Stalk] IMPATIENT: he has stood still " + impatienceTime.ToString("F0") + " s - it steps out and starts the face-off itself (07 p. 1d)");
            ToFaceOff(distance, "impatient - he stood still " + impatienceTime.ToString("F0") + " s");
            return;
        }

        // 07 p. 8 (1.12): the far phase - he walks at it unseen -> it steps aside (off / not the far phase -> as before).
        if (Time.time < farUntil && farDodge)
        {
            if (UpdateFarDodge(player, distance))
                return;
        }
        else if (farDodging || farHolding)
        {
            farDodging = false;
            farHolding = false;
        }

        if (phase == Phase.Read)
        {
            UpdateRead(player);
            return;
        }

        if (UpdateFreeze())
            return;

        if (TryStartPattern())
            return;

        // No sight and no sound for a while -> peek (D-44, 8.11). Hears him
        // -> TimeSinceContact stays small -> it knows where he is, no peek.
        if (hidingFirst)
        {
            UpdateHideFirst(player);
            return;
        }

        // 07 p. 8 (1.12): the far phase - he stands: no peeks; he does not see it -
        // it stays where it is (no long trips) and keeps him in mind while it waits
        // (test 1.12: a peek on a flicker of his look, then lost after 15 s).
        // Off / not the far phase -> as before.
        bool farStill = Time.time < farUntil && farStayWhileHeStands && Flat(Knowledge.LastKnownVelocity).magnitude < 0.5f;
        if (farStill && phase != Phase.Peek && !SeenByPlayer())
        {
            if (!farStaying)
            {
                Debug.Log("[Stalk] FAR: he stands - it stays where it is, no trips, no peeks, keeps him in mind (07 p. 8)");
                Knowledge.SetLoseContactTime(Mathf.Max(stalkLoseContactTime, farUntil - Time.time + 10f));
            }
            farStaying = true;
            StandAndFace(player);
            return;
        }
        if (farStaying)
        {
            farStaying = false;
            Knowledge.SetLoseContactTime(stalkLoseContactTime);
        }

        if (!farStill && phase != Phase.Peek && Knowledge.TimeSinceContact >= noContactPeekTime &&   // farStill - 1.12, the far phase only
            Time.time - lastPeekTime >= peekInterval)
            StartPeek(player);

        if (phase == Phase.Peek)
        {
            UpdatePeek(player);
            return;
        }

        UpdateHiding(player, distance);
    }

    // The player's route = his movement while the bear last saw him.
    private void UpdateRoute()
    {
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);

        if (velocity.magnitude > 0.5f)
            route = velocity.normalized;
        else if (route == Vector3.zero)
            route = Knowledge.PlayerLookDirection;
    }

    // ---------------------------------------------------------------
    // Spotted (D-42, simplified). Returns true when the state changed.
    // ---------------------------------------------------------------
    private bool CheckSpotted(float distance)
    {
        bool newlySpotted = Knowledge.NoticedCount != knownNoticedCount;
        knownNoticedCount = Knowledge.NoticedCount;

        if (newlySpotted)
        {
            // D-83: a Good bear does not slip away when it is seen - it
            // stands its ground (the face-off, harmless for him) up to
            // goodFaceOffDistance. Medium / Angry - only close, as before.
            bool good = mood == null || mood.Level == BearMoodLevel.Good;
            // 07 'noticed from afar' (29.11): Good - a face-off at any distance (was: only up to goodFaceOffDistance, farther it 'read' him and stalked on).
            float standsAt = good ? float.MaxValue : encounterDistance;
            if (distance <= standsAt)
            {
                string how = distance <= encounterDistance ? "too close to hide" : "it does not slip away - stands its ground (good, D-83)";
                Debug.Log("[Stalk] spotted at " + distance.ToString("F0") + " m - " + how + ": FACE-OFF");
                hidingFirst = false;
                ToFaceOff(distance, "stalking - spotted at " + distance.ToString("F0") + " m");
                return true;
            }

            Debug.Log("[Stalk] spotted at " + distance.ToString("F0") + " m - stands and reads the player");
            phase = Phase.Read;
            phaseTimer = readTime;
            Movement.Stop();
            destinationSet = false;
            return false;
        }

        // It believes it is spotted and the player walks right at it.
        if (Knowledge.BelievesNoticed && Knowledge.IsSeeingPlayer && distance <= encounterDistance && PlayerComesToMe())
        {
            Debug.Log("[Stalk] the player comes toward the bear (" + distance.ToString("F0") + " m) - FACE-OFF");
            ToFaceOff(distance, "stalking - he comes toward the bear, " + distance.ToString("F0") + " m");
            return true;
        }

        return false;
    }

    // Spotted close (24.11): the face-off by mood decides - the same one
    // as after a close encounter. No BearFaceOffState -> the old Encounter.
    private void ToFaceOff(float distance, string why)
    {
        if (faceOff == null)
        {
            ChangeState(BearState.Tracking);
            return;
        }

        faceOff.Begin(distance, why);
        ChangeState(BearState.FaceOff);
    }

    private bool PlayerComesToMe()
    {
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);

        if (velocity.magnitude < 1f)
            return false;

        Vector3 toBear = Flat(transform.position - Knowledge.LastSeenPosition);
        return Vector3.Dot(velocity.normalized, toBear.normalized) > 0.7f;
    }

    // ---------------------------------------------------------------
    // Reading the player after being spotted far away (D-42).
    // He runs -> "he saw me": follow faster and closer, still hidden.
    // He walks on -> "he probably did not see me".
    // ---------------------------------------------------------------
    private void UpdateRead(Vector3 player)
    {
        Movement.Stop();
        Movement.FaceTowards(player, turnSpeed);

        if (Knowledge.IsSeeingPlayer && Knowledge.LastKnownVelocity.magnitude >= playerRunSpeed)
        {
            pursuitUntil = Time.time + pursuitTime;
            Debug.Log("[Stalk] the player RUNS - he saw me: follows faster and closer, still hidden (" + pursuitTime + " s)");
            hasTarget = false;
            StartWalk();
            return;
        }

        phaseTimer -= Time.deltaTime;
        if (phaseTimer > 0f)
            return;

        // 25.11: the text said "walks on" even when he stood still or the
        // bear had lost sight of him - the decision is only "he does not run".
        Debug.Log("[Stalk] read: he does not run (" + (Knowledge.IsSeeingPlayer
            ? Knowledge.LastKnownVelocity.magnitude.ToString("F1") + " m/s" : "out of sight") +
            ") - he probably did not see me, stalks on");
        hasTarget = false;
        StartWalk();
    }

    // ---------------------------------------------------------------
    // Freeze: the bear SEES the player looking its way -> stands still
    // until he looks away (+ unfreezeDelay; + unfreezeBlindDelay when
    // it does not see him at all - 25.11).
    // ---------------------------------------------------------------
    private bool UpdateFreeze()
    {
        bool watched = Knowledge.IsSeeingPlayer && PlayerLooksAtMe(freezeViewAngle);

        if (watched)
        {
            lastWatchedTime = Time.time;

            if (phase != Phase.Freeze && phase != Phase.UnderGaze)
            {
                // Freezes anywhere - moving draws the eye (D-83: the 25.11
                // "in the open it walks on" looked like running away). If he
                // keeps looking straight at it, BearKnowledge decides "he sees
                // me" -> CheckSpotted -> a Good bear stands its ground.
                phase = Phase.Freeze;
                freezeUntil = Time.time + Random.Range(freezeLimit.x, freezeLimit.y);
                Movement.Stop();
                destinationSet = false;

                if (logChoices)
                    Debug.Log("[Stalk] FREEZE: the player looks this way");
            }
        }
        else if (phase != Phase.Freeze && phase != Phase.UnderGaze)
            return false;
        else
        {
            float wait = Knowledge.IsSeeingPlayer ? unfreezeDelay : unfreezeBlindDelay;
            if (Time.time - lastWatchedTime >= wait)
            {
                if (phase == Phase.UnderGaze && logChoices)
                    Debug.Log("[Stalk] he looked away - stalks hidden again (07 'under his gaze')");
                StartWalk();
                return false;
            }
        }

        // 07 p. 1 (29.11): not a statue for ever (it stood while he backed away
        // 60 -> 84 m and lost him) - then cover close by, or after him openly.
        if (phase == Phase.Freeze && watched && Time.time >= freezeUntil)
            StartUnderGaze();
        if (phase == Phase.UnderGaze)
            UpdateUnderGaze();
        return true;
    }

    private void StartUnderGaze()
    {
        // Where he IS (29.11: a 6 s prediction put a walking-in player behind the bear - "cover" was a step back).
        Vector3 player = Knowledge.LastKnownPosition;
        phase = Phase.UnderGaze;
        destinationSet = false;
        gazeRepathAt = 0f;
        float near = float.MaxValue;
        Vector3 point = transform.position;
        if (cover != null && cover.Find(player, out point, 0.03f))
            near = FlatDistance(point, transform.position);
        gazeToCover = near <= gazeCoverDistance && near > 2f;
        if (gazeToCover)
        {
            gazeCover = point;
            if (logChoices)
                Debug.Log("[Stalk] FREEZE over - he still looks: walks to cover " + near.ToString("F0") + " m (07 p. 1)");
            return;
        }
        gazeKeep = Mathf.Max(gazeMinDistance, FlatDistance(player, transform.position));
        if (logChoices)
            Debug.Log("[Stalk] FREEZE over - he still looks, no cover close: follows him openly at his pace, ~" +
                      gazeKeep.ToString("F0") + " m (07 'under his gaze')");
    }

    private void UpdateUnderGaze()
    {
        Vector3 player = Knowledge.EstimatePlayerPosition(1f);
        if (gazeToCover)
        {
            if (FlatDistance(transform.position, gazeCover) <= arriveDistance)
            {
                phase = Phase.Freeze;                       // in cover, he still looks - a new freeze
                freezeUntil = Time.time + Random.Range(freezeLimit.x, freezeLimit.y);
                StandAndFace(player);
                if (logChoices)
                    Debug.Log("[Stalk] in cover under his look - freezes again");
                return;
            }
            Movement.SetSpeed(onShowMaxSpeed);              // a walk in his sight
            if (!destinationSet)
            {
                Movement.MoveTo(gazeCover);
                destinationSet = true;
            }
            return;
        }

        float distance = FlatDistance(player, transform.position);
        if (distance > gazeKeep + 1f)
        {
            Movement.SetSpeed(Mathf.Clamp(PlayerSpeed() + 0.3f, 1.2f, 4.5f));
            if (Time.time >= gazeRepathAt)
            {
                gazeRepathAt = Time.time + 0.25f;
                Vector3 to = Flat(player - transform.position).normalized;
                Movement.MoveTo(player - to * gazeKeep);
                destinationSet = true;
            }
        }
        else
            StandAndFace(player);
    }

    private bool PlayerLooksAtMe(float maxAngle)
    {
        Vector3 look = Knowledge.PlayerLookDirection;
        Vector3 toBear = Flat(transform.position - Knowledge.LastSeenPosition);

        if (look == Vector3.zero || toBear.sqrMagnitude < 0.01f)
            return false;

        return Vector3.Angle(look, toBear) <= maxAngle;
    }

    // ---------------------------------------------------------------
    // Pattern start (D-03, D-52). A fresh, unused choice of
    // BearPlayerAnalysis + the bear does not believe it is spotted
    // (D-43) + it saw the player a moment ago + the last pattern ended
    // at least patternCooldown ago -> the pattern's state.
    // ---------------------------------------------------------------
    private bool TryStartPattern()
    {
        if (analysis == null || !analysis.HasChoice)
            return false;

        if (analysis.TimeSinceChoice > analysis.memoryTime)
            return false;

        float choiceTime = Time.time - analysis.TimeSinceChoice;
        if (choiceTime <= usedChoiceTime + 0.01f)
            return false;                                   // this choice was already used

        if (Knowledge.BelievesNoticed || Knowledge.TimeSinceSeen > PatternFreshSight)
            return false;

        // 07 p. 8 (30.11): a meeting 2+ that came out of a pattern - its far phase
        // (patterns wait as long) governs the pause, not the pause between patterns.
        bool farAfterPattern = rearPursuit != null && farGrantedAt >= Time.time - rearPursuit.TimeSinceEnded;
        if (rearPursuit != null && rearPursuit.TimeSinceEnded < patternCooldown && !farAfterPattern)
            return false;                                   // pause between patterns

        if (Time.time < patternPauseUntil)
            return false;                                   // after a close encounter (D-75)

        if (Time.time - lastWatchedTime < patternAfterLook)
            return false;                                   // he has just looked its way

        usedChoiceTime = choiceTime;

        BearPattern chosen = analysis.LastChoice;
        BearPattern pattern = forcePattern == PatternPick.RearPursuit ? BearPattern.RearPursuit : chosen;

        if (pattern != BearPattern.RearPursuit || rearPursuit == null)
        {
            Debug.Log("[Stalk] pattern " + BearPatternChooser.Name(pattern) + " chosen - not made yet" +
                      (rearPursuit == null ? " (BearRearPursuitState is missing on the bear)" : "") + ", keeps stalking");
            return false;
        }

        Debug.Log("[Stalk] pattern " + BearPatternChooser.Name(pattern) +
                  (forcePattern == PatternPick.Auto ? " (analysis)" : " (forced; the analysis chose " + BearPatternChooser.Name(chosen) + ")") +
                  " - starts it, " + FlatDistance(transform.position, Knowledge.LastKnownPosition).ToString("F0") + " m from the player");
        ChangeState(BearState.RearPursuit);
        return true;
    }

    // ---------------------------------------------------------------
    // Peek (D-44): no sight and no sound for a while -> step out to a
    // place with a view toward where he probably is, look, hide again.
    // ---------------------------------------------------------------
    private void StartPeek(Vector3 player)
    {
        peekAttempts++;
        lastPeekTime = Time.time;
        phase = Phase.Peek;
        phaseTimer = peekLookTime;
        peekArrived = false;
        peekStart = Time.time;
        destinationSet = false;

        peekAim = PeekAim(player);

        float bestView = -1f;
        peekPoint = transform.position;
        Vector3 playerChest = peekAim + Vector3.up * PlayerChestHeight();

        for (int i = 0; i < 8; i++)
        {
            Vector2 offset = Random.insideUnitCircle * peekSearchRadius;
            Vector3 candidate = transform.position + new Vector3(offset.x, 0f, offset.y);

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                continue;

            Vector3 eye = hit.position + Vector3.up * BearEyeHeight();
            float view = LineOfSight.PointVisibility(eye, playerChest, Knowledge.Player, transform,
                                                     vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
            if (view > bestView)
            {
                bestView = view;
                peekPoint = hit.position;
            }
        }

        // No view from around here - step toward where the player probably is.
        if (bestView < 0.25f)
        {
            Vector3 toPlayer = Flat(peekAim - transform.position);
            Vector3 step = transform.position + toPlayer.normalized * Mathf.Min(peekSearchRadius, toPlayer.magnitude * 0.5f);

            if (NavMesh.SamplePosition(step, out NavMeshHit stepHit, 3f, NavMesh.AllAreas))
                peekPoint = stepHit.position;
        }

        float unseen = Knowledge.TimeSinceSeen;
        string since = float.IsInfinity(unseen) ? "has not seen the player yet" : unseen.ToString("F0") + " s without seeing him";
        Debug.Log("[Stalk] PEEK #" + peekAttempts + ": " + Knowledge.TimeSinceContact.ToString("F0") + " s without sight and sound (" + since +
                  ") - steps out " + FlatDistance(transform.position, peekPoint).ToString("F0") + " m to look where he probably is (" +
                  FlatDistance(player, peekAim).ToString("F0") + " m on along his route from the bear's estimate), view from there " +
                  Pct(Mathf.Max(bestView, 0f)) + " (D-44)");
    }

    // Where to look from the peek point (8.11): where the bear last knew
    // the player + half the way he could have walked on along his route
    // (he either stood still or walked on - the view cone, +-45 deg,
    // covers both from 20-50 m). Seen walking -> the estimate already
    // moves on with his velocity.
    private Vector3 PeekAim(Vector3 estimate)
    {
        if (route == Vector3.zero || Flat(Knowledge.LastKnownVelocity).magnitude >= 1f)
            return estimate;

        float time = Mathf.Min(Knowledge.TimeSinceContact, peekLeadTime);
        return estimate + route * (assumedPlayerSpeed * time * 0.5f);
    }

    private void UpdatePeek(Vector3 player)
    {
        // Contact again - sees him, or hears him (then it knows where he
        // is too; 8.11: before only sight ended a peek, after hearing him
        // the bear stood at the peek point).
        if (Knowledge.IsSeeingPlayer || Knowledge.TimeSinceContact < 0.5f)
        {
            Debug.Log("[Stalk] peek: " + (Knowledge.IsSeeingPlayer ? "sees" : "hears") + " the player (" +
                      FlatDistance(player, transform.position).ToString("F0") + " m) - back to hiding");
            peekAttempts = 0;
            hasTarget = false;
            StartWalk();
            return;
        }

        // The head looks where the player probably is, not at the old estimate.
        vision.SetLookTarget(peekAim + Vector3.up * PlayerChestHeight());

        if (!peekArrived)
        {
            Movement.SetSpeed(WalkSpeed(false, false));

            if (!destinationSet)
            {
                Movement.MoveTo(peekPoint);
                destinationSet = true;
            }

            // 29.11: it stood ~10 s short of the point (not on its NavMesh?) - stopped or 6 s -> looks from here.
            bool stuck = Time.time - peekStart > 1f && Movement.HasReachedDestination() || Time.time - peekStart > 6f;
            if (FlatDistance(transform.position, peekPoint) <= arriveDistance || stuck)
            {
                if (stuck && FlatDistance(transform.position, peekPoint) > arriveDistance)
                    Debug.Log("[Stalk] peek: could not get to the point (" + FlatDistance(transform.position, peekPoint).ToString("F0") + " m left) - looks from here");
                peekArrived = true;
                Movement.Stop();
                destinationSet = false;
            }
            return;
        }

        Movement.FaceTowards(peekAim, turnSpeed);

        phaseTimer -= Time.deltaTime;
        if (phaseTimer > 0f)
            return;

        // One more try a bit further. After that it waits: BearKnowledge
        // loses the player at stalkLoseContactTime (search by vector D-39 - later).
        if (peekAttempts < 2)
            StartPeek(player);
    }

    // ---------------------------------------------------------------
    // Hiding place + rhythm.
    // Places are checked / picked around "anchor" = where the player
    // will be when the bear gets there.
    // ---------------------------------------------------------------
    private void UpdateHiding(Vector3 player, float distance)
    {
        float dt = Time.deltaTime;
        bool inPursuit = Time.time < pursuitUntil;
        float scale = inPursuit ? pursuitDistanceFactor : 1f;

        UpdateLagging(distance, scale);
        float speed = WalkSpeed(lagging, inPursuit);

        // D-83: in his sight - a calm walk; it hurries only where it
        // believes he does not see it.
        if (OnShow(player))
            speed = Mathf.Min(speed, onShowMaxSpeed);

        repickTimer -= dt;
        checkTimer -= dt;

        bool needCheck = hasTarget && checkTimer <= 0f;
        bool needPick = !hasTarget || repickTimer <= 0f;
        if (needPick && hasTarget && Time.time < farUntil)  // 07 p. 8 (1.12): the far phase
        {
            if (farCommitToPlace && !arrived)
                needPick = false;                           // the place is kept until it gets there (a bad place - the check below)
            else if (farHoldNotRetreat && arrived && distance < farMin)
                needPick = false;                           // he came closer himself - it holds its place
        }

        if (needCheck || needPick)
        {
            Vector3 anchor = Anchor(player, speed);
            bool targetBad = false;

            if (needCheck)
            {
                checkTimer = 1f;
                targetBad = !IsStillGood(target, anchor, scale);
            }

            if (needPick || targetBad)
                PickHidingPlace(anchor, player, distance, scale, targetBad);
        }

        if (!hasTarget)
        {
            StandAndFace(player);
            return;
        }

        if (!arrived && FlatDistance(transform.position, target) <= arriveDistance)
        {
            arrived = true;
            repickTimer = Mathf.Min(repickTimer, 1.5f);     // the player moves on - next place soon
            LogRhythm("ARRIVED at its place");              // debug, temporary
        }

        // Fallen behind, or much farther from the player than its own
        // place -> no pauses, the bear has to catch up first.
        bool behindPlan = distance > FlatDistance(target, player) + BehindPlanMargin;
        bool mayPause = !lagging && !behindPlan;

        if (arrived && lagging)
            repickTimer = Mathf.Min(repickTimer, 0.5f);     // its place is left behind - pick a new one now

        // Pause, or waiting at the place: stand and face the player.
        if (arrived || (phase == Phase.Pause && mayPause))
        {
            StandAndFace(player);

            if (phase == Phase.Pause)
            {
                phaseTimer -= dt;
                if (phaseTimer <= 0f)
                    StartWalk();
            }
            return;
        }

        if (phase == Phase.Pause)
            StartWalk();                                    // fell behind during a pause - go on at once

        Movement.SetSpeed(speed);

        if (!destinationSet)
        {
            Movement.MoveTo(target);
            destinationSet = true;
        }

        // Time for a pause - only in cover (8.11). In the open it walks on
        // and looks again in 0.5 s, until it is hidden or at its place.
        phaseTimer -= dt;
        if (phaseTimer <= 0f && mayPause)
        {
            float exposure = Exposure(transform.position, player);
            if (exposure < pauseMaxExposure)
            {
                StartPause();
            }
            else
            {
                if (pauseSkips == 0)
                    LogRhythm("no pause here (exposure " + exposure.ToString("F2") + ") - walks on to cover");   // debug, temporary
                pauseSkips++;
                phaseTimer = 0.5f;
            }
        }
    }

    // How much the player could see the bear at this point: visible x 1
    // in his view, x OutOfViewExposure out of it (the rule of the places).
    private float Exposure(Vector3 point, Vector3 player)
    {
        Vector3 fromPlayer = Flat(point - player);
        return VisibleFromPlayer(point, player) * (InPlayerView(fromPlayer) ? 1f : OutOfViewExposure);
    }

    // Fallen behind = farther than the hiding ring + catchUpMargin
    // (5 m hysteresis, so it does not blink on the border).
    private void UpdateLagging(float distance, float scale)
    {
        float limit = searchRadius * scale + catchUpMargin;
        bool now = lagging ? distance > limit - 5f : distance > limit;

        if (now == lagging)
            return;

        lagging = now;

        if (logChoices)
            Debug.Log(lagging
                ? "[Stalk] fell behind (" + distance.ToString("F0") + " m) - catches up without pauses"
                : "[Stalk] caught up (" + distance.ToString("F0") + " m)");
    }

    // Where the player will be when the bear gets to its place: his last
    // seen velocity x the time the bear needs (at most maxLeadTime).
    // Follows the ground (NavMesh) so the rays do not start inside a hill.
    private Vector3 Anchor(Vector3 player, float bearSpeed)
    {
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        if (velocity.magnitude < 0.5f)
            return player;                                  // he stands - the place is around him

        float lead = Mathf.Min(maxLeadTime, FlatDistance(transform.position, player) / Mathf.Max(bearSpeed, 1f));
        Vector3 ahead = player + velocity * lead;

        if (NavMesh.SamplePosition(ahead, out NavMeshHit aheadHit, 5f, NavMesh.AllAreas) &&
            NavMesh.SamplePosition(player, out NavMeshHit playerHit, 5f, NavMesh.AllAreas))
        {
            ahead.y = player.y + (aheadHit.position.y - playerHit.position.y);
        }

        return ahead;
    }

    private void PickHidingPlace(Vector3 anchor, Vector3 player, float bearDistance, float scale, bool currentWentBad)
    {
        float minD = minDistance * scale;
        if (Knowledge.BelievesNoticed)
            minD = Mathf.Max(minD, spottedMinDistance);
        if (Time.time < farUntil)                           // 07 p. 8 (30.11): after a meeting 2+ - from afar;
            minD = Mathf.Max(minD, farHoldNotRetreat ? Mathf.Min(farMin, bearDistance) : farMin);   // 1.12: not closer than now
        float maxD = Mathf.Max(minD + 5f, searchRadius * scale);

        // The player turned (8.11): "own side" is left / right of HIS ROUTE,
        // so after a big turn the old side may lie across his path (the
        // bear walked through the open field to get there). Read the side
        // again from where the bear actually stands; straight behind /
        // ahead (0) -> a free choice, like the first one.
        if (side != 0 && route != Vector3.zero && sideRoute != Vector3.zero)
        {
            float turned = Vector3.Angle(route, sideRoute);
            if (turned > sideTurnAngle)
            {
                int was = side;
                side = SideOf(transform.position - player);
                sideRoute = route;

                if (logChoices)
                    Debug.Log("[Stalk] the player turned " + turned.ToString("F0") + " deg - own side re-read from where the bear stands: " +
                              SideName(side) + " (was " + SideName(was) + ")" + (side == 0 ? " - free choice" : ""));
            }
        }

        bool firstPick = side == 0;                         // debug: the side is set right now
        if (side == 0)
        {
            side = SideOf(transform.position - player);
            sideRoute = route;
        }
        int sideBefore = side;                              // debug

        // 1. Score the current place and the random points: ownSidePoints
        //    on its own side, otherSidePoints on the other one (side not
        //    known yet -> half right, half left).
        int total = Mathf.Max(0, ownSidePoints) + Mathf.Max(0, otherSidePoints);
        EnsureBuffers(total + 1);
        int count = 0;

        if (hasTarget && !currentWentBad)
            count = AddCandidate(target, KeepBonus, count, anchor, minD, maxD, scale);

        int askedOwnSide = 0;                               // debug (side unknown: right)
        int askedOtherSide = 0;                             // debug (side unknown: left)
        int noNavMesh = 0;                                  // debug: points with no NavMesh near

        for (int i = 0; i < total; i++)
        {
            int pointSide;                                  // +1 right of the route, -1 left
            if (side != 0)
                pointSide = i < ownSidePoints ? side : -side;
            else
                pointSide = i % 2 == 0 ? 1 : -1;

            if (pointSide == side || (side == 0 && pointSide > 0))
                askedOwnSide++;
            else
                askedOtherSide++;

            Vector3 candidate = anchor + CandidateDirection(pointSide) * Random.Range(minD, maxD);

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 5f, NavMesh.AllAreas))
            {
                noNavMesh++;
                continue;
            }

            count = AddCandidate(hit.position, 0f, count, anchor, minD, maxD, scale);
        }

        // 2. Side rule (D-35): its own side (or straight behind / ahead)
        //    always gets SideBonus. It crosses only when the other side is
        //    clearly better - noticeably better cover there.
        //    (4.11: "no bonus when its own side has no cover" made it cross
        //    away from a row of bushes with gaps - reverted.)
        bool found = false;
        float bestScore = -50f;
        Vector3 best = transform.position;
        int bestIndex = -1;                                 // debug
        bool seenNow = OnShow(player);                      // D-83: crosses only when it believes he does not see it

        for (int i = 0; i < count; i++)
        {
            float score = candidateScores[i];
            if (seenNow && candidateOtherSide[i])
                score = -60f;
            if (score <= -50f)
            {
                candidateFinal[i] = score;
                continue;                                   // outside the ring / crossing under his eyes / he sees it now
            }

            if (!candidateOtherSide[i])
                score += SideBonus;
            candidateFinal[i] = score;

            if (score > bestScore)
            {
                bestScore = score;
                best = candidatePoints[i];
                bestIndex = i;
                found = true;
            }
        }

        repickTimer = Random.Range(repickTime.x, repickTime.y);

        if (logCandidates)
            LogCandidates(count, bestIndex, firstPick, sideBefore, anchor, player, bearDistance, minD, maxD,
                          askedOwnSide, askedOtherSide, noNavMesh, currentWentBad);

        if (!found)
        {
            if (logChoices)
                Debug.Log("[Stalk] no hiding place found around the player - stays");
            return;
        }

        bool changed = !hasTarget || FlatDistance(best, target) > 0.5f;
        if (!changed)
            return;

        int newSide = SideOf(best - anchor);
        bool crossing = side != 0 && newSide != 0 && newSide != side;
        if (newSide != 0 && newSide != side)
        {
            side = newSide;
            sideRoute = route;                              // the side means "of THIS route" from now on
        }

        target = best;
        hasTarget = true;
        arrived = false;
        destinationSet = false;

        if (logChoices)
        {
            float open = VisibleFromPlayer(best, anchor);
            bool sees = SeesPlayerFrom(best, anchor);
            Debug.Log("[Stalk] hiding place " + FlatDistance(best, anchor).ToString("F0") + " m from where the player will be (" +
                      FlatDistance(anchor, player).ToString("F0") + " m ahead of him), bear now " + bearDistance.ToString("F0") +
                      " m from him | open to him " + Mathf.RoundToInt(open * 100f) + "%, sees him from there: " + (sees ? "yes" : "no") +
                      (crossing ? ", CROSSES to the other side" : "") +
                      (currentWentBad ? " (the old place went bad)" : ""));
        }
    }

    // Scores one point and stores it for the side rule.
    private int AddCandidate(Vector3 point, float bonus, int count, Vector3 anchor, float minD, float maxD, float scale)
    {
        float score = Score(point, anchor, minD, maxD, scale, out bool otherSide, out CandidateParts parts);

        candidatePoints[count] = point;
        candidateScores[count] = score + bonus;
        candidateOtherSide[count] = otherSide;
        candidateParts[count] = parts;                      // debug
        candidateIsCurrent[count] = bonus > 0f;             // debug
        return count + 1;
    }

    private void EnsureBuffers(int size)
    {
        if (candidatePoints != null && candidatePoints.Length >= size)
            return;

        candidatePoints = new Vector3[size];
        candidateScores = new float[size];
        candidateOtherSide = new bool[size];
        candidateParts = new CandidateParts[size];
        candidateFinal = new float[size];
        candidateIsCurrent = new bool[size];
    }

    // A direction from the anchor on the given side of the player's route
    // (+1 right, -1 left), alongside-behind him (pointSector), never ahead.
    private Vector3 CandidateDirection(int pointSide)
    {
        if (route == Vector3.zero)
        {
            Vector2 random = Random.insideUnitCircle.normalized;   // no route known - anywhere
            return new Vector3(random.x, 0f, random.y);
        }

        float angle = Random.Range(pointSector.x, pointSector.y) * pointSide;
        return Quaternion.AngleAxis(angle, Vector3.up) * route;
    }

    // ---------------------------------------------------------------
    // How good a hiding place is (higher = better). "player" here is
    // the anchor - where he will be. The side rule is added later
    // (PickHidingPlace), it depends on the other points.
    // Hidden from the player counts most, then distance, "the bear
    // watches him from cover", then "alongside-behind"; a long trip
    // there costs a bit.
    // ---------------------------------------------------------------
    // "parts" - the same numbers one by one, only for the debug log.
    private float Score(Vector3 point, Vector3 player, float minD, float maxD, float scale,
                        out bool otherSide, out CandidateParts parts)
    {
        otherSide = false;
        parts = new CandidateParts();

        Vector3 fromPlayer = Flat(point - player);
        float distance = fromPlayer.magnitude;

        parts.distance = distance;
        parts.side = SideOf(fromPlayer);
        parts.angle = route != Vector3.zero ? Vector3.Angle(route, fromPlayer) : -1f;
        parts.trip = FlatDistance(transform.position, point);

        if (distance < minD - 1f || distance > maxD + 10f)
        {
            parts.rejected = "outside the ring";
            return -100f;
        }

        float visible = VisibleFromPlayer(point, player);
        bool inView = InPlayerView(fromPlayer);
        float exposure = visible * (inView ? 1f : OutOfViewExposure);

        parts.visible = visible;
        parts.inView = inView;

        // Crossing the route right under the player's eyes - never.
        int pointSide = parts.side;
        otherSide = side != 0 && pointSide != 0 && pointSide != side;
        if (otherSide && inView)
        {
            parts.rejected = "other side, in his view";
            return -100f;
        }

        float ideal = Mathf.Clamp(Mathf.Lerp(coverDistance, openDistance, visible) * scale, minD, maxD);
        float distanceScore = 1f - Mathf.Clamp01(Mathf.Abs(distance - ideal) / 30f);

        float behindScore = 0.5f;
        if (route != Vector3.zero)
            behindScore = 1f - Mathf.Clamp01(Mathf.Abs(parts.angle - behindAngle) / 130f);

        // Watching FROM COVER (D-35: "behind a wall of bushes"): the more
        // hidden the place, the bigger the bonus; open ground gets none
        // (tests 4.11: the bonus in the open made it walk right behind
        // the player across a field).
        float cover = 1f - visible;
        float watch = cover > 0f && SeesPlayerFrom(point, player) ? cover : 0f;
        float trip = Mathf.Clamp01(parts.trip / 40f);

        parts.ideal = ideal;
        parts.hidden = (1f - exposure) * 3f;
        parts.distanceScore = distanceScore * 1.5f;
        parts.behind = behindScore;
        parts.watch = watch * seeFromHereWeight;

        return parts.hidden + parts.distanceScore + parts.behind + parts.watch - trip;
    }

    private bool IsStillGood(Vector3 point, Vector3 player, float scale)
    {
        Vector3 fromPlayer = Flat(point - player);
        float distance = fromPlayer.magnitude;

        float minD = minDistance * scale;
        if (Knowledge.BelievesNoticed)
            minD = Mathf.Max(minD, spottedMinDistance);
        if (Time.time < farUntil && !farHoldNotRetreat)
            minD = Mathf.Max(minD, farMin);                 // 07 p. 8 (30.11); 1.12: with the hold he came closer - no reason to leave

        if (distance < minD - 2f || distance > searchRadius * scale + 15f)
            return false;

        float exposure = VisibleFromPlayer(point, player) * (InPlayerView(fromPlayer) ? 1f : OutOfViewExposure);
        return exposure < GoodExposureLimit;
    }

    // How well the player (at "player") could see a bear standing at
    // this point: 3 rays - head, body, rear - and the average. The bear
    // is taken broadside to him (it walks alongside his route): the
    // longest silhouette. Same rule as the eyes (LineOfSight, D-31):
    // open 1, one bush 0.5, rock 0; a trunk covers one ray of three.
    private float VisibleFromPlayer(Vector3 point, Vector3 player)
    {
        Vector3 eye = player + Vector3.up * PlayerEyeHeight();
        Vector3 toPoint = Flat(point - player);
        Vector3 along = toPoint.sqrMagnitude > 0.0001f
            ? Vector3.Cross(Vector3.up, toPoint.normalized)
            : Vector3.right;

        Vector3 body = point + Vector3.up * BearBodyHeight();
        Vector3 head = body + along * BearHalfLength() + Vector3.up * 0.1f;
        Vector3 rear = body - along * BearHalfLength();

        float sum = RayFromPlayer(eye, head) + RayFromPlayer(eye, body) + RayFromPlayer(eye, rear);
        return sum / 3f;
    }

    private float RayFromPlayer(Vector3 eye, Vector3 bearPoint)
    {
        return LineOfSight.PointVisibility(eye, bearPoint, transform, Knowledge.Player,
                                           vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
    }

    // Canon D-35: "the bear sees the player from there". Same rule as
    // BearVision for a walking player in front (the head turns to him):
    // range = maxViewDistance x visible x walkFactor.
    private bool SeesPlayerFrom(Vector3 point, Vector3 player)
    {
        Vector3 eye = point + Vector3.up * BearEyeHeight();
        Vector3 chest = player + Vector3.up * PlayerChestHeight();
        float distance = Vector3.Distance(eye, chest);

        if (distance > vision.maxViewDistance)
            return false;

        float visible = LineOfSight.PointVisibility(eye, chest, Knowledge.Player, transform,
                                                    vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
        return distance <= vision.maxViewDistance * visible * vision.walkFactor;
    }

    private bool InPlayerView(Vector3 fromPlayer)
    {
        Vector3 look = Knowledge.PlayerLookDirection;
        if (look == Vector3.zero)
            return true;                                // unknown - assume he could see it

        return Vector3.Angle(look, fromPlayer) <= freezeViewAngle;
    }

    // +1 = right of the player's route, -1 = left, 0 = ahead / behind or unknown.
    private int SideOf(Vector3 fromPlayer)
    {
        fromPlayer.y = 0f;

        if (route == Vector3.zero || fromPlayer.sqrMagnitude < 0.01f)
            return 0;

        float angle = Vector3.SignedAngle(route, fromPlayer, Vector3.up);
        if (Mathf.Abs(angle) < 15f || Mathf.Abs(angle) > 165f)
            return 0;

        return angle > 0f ? 1 : -1;
    }

    // ---------------------------------------------------------------
    // Speed.
    // ---------------------------------------------------------------

    // The player's speed as the bear knows it. Not seen for a while ->
    // it assumes he walks on (even if it last saw him standing).
    private float PlayerSpeed()
    {
        float speed = Flat(Knowledge.LastKnownVelocity).magnitude;

        if (!Knowledge.IsSeeingPlayer && Knowledge.TimeSinceSeen > assumeMovingAfter)
            speed = Mathf.Max(speed, assumedPlayerSpeed);

        return speed;
    }

    private float WalkSpeed(bool catchingUp, bool inPursuit)
    {
        float playerSpeed = PlayerSpeed();
        float speed = Mathf.Clamp(playerSpeed * speedFactor + speedBonus, minSpeed, maxSpeed);

        if (catchingUp)
            speed = Mathf.Max(speed, Mathf.Min(maxSpeed, playerSpeed + catchUpSpeedBonus));

        if (inPursuit)
            speed = Mathf.Min(maxSpeed, Mathf.Max(speed, playerSpeed * 1.1f + 1f));

        return speed;
    }

    // ---------------------------------------------------------------
    // D-83: does it believe he can see it right now? It saw / heard him
    // in the last 2.5 s, it is in his view and at least onShowVisible of it is open to
    // him. Checked every 0.3 s (3 rays). It may be wrong - that is fine.
    // ---------------------------------------------------------------
    private bool OnShow(Vector3 player)
    {
        if (Time.time < onShowCheckAt)
            return onShow;

        onShowCheckAt = Time.time + 0.3f;
        Vector3 seenAt = Knowledge.LastSeenPosition;
        onShow = Knowledge.TimeSinceContact < 2.5f &&                // looking ahead 1-2 s does not reset it
                 InPlayerView(Flat(transform.position - seenAt)) &&
                 VisibleFromPlayer(transform.position, seenAt) >= onShowVisible;
        return onShow;
    }

    // D-83: the head is on him most of the time, but while it moves it
    // looks ahead now and then (lookOnTime / lookAwayTime, ~1/3 ahead).
    // Standing, frozen, reading - always on him.
    private void UpdateLook(Vector3 player)
    {
        bool moving = Movement.CurrentSpeed > 0.5f;
        if (!moving)
            lookingAhead = false;
        else if (Time.time >= lookSwitchAt)
        {
            lookingAhead = !lookingAhead;
            lookSwitchAt = Time.time + (lookingAhead ? Random.Range(lookAwayTime.x, lookAwayTime.y)
                                                     : Random.Range(lookOnTime.x, lookOnTime.y));
        }

        if (lookingAhead)
            vision.ClearLookTarget();
        else
            vision.SetLookTarget(player + Vector3.up * PlayerChestHeight());
    }

    // D-83: first sight - to the nearest cover; hurries only while it
    // believes he does not see it. There (or after 12 s) - stalking as usual.
    private void UpdateHideFirst(Vector3 player)
    {
        // 07 p. 1 (29.11): it may stand a moment before it goes (0 / 1 / 2 s).
        if (Time.time < hideDelayUntil)
        {
            StandAndFace(player);
            return;
        }

        // In cover: reads him coverReadTime s, then stalks.
        if (hideReadUntil >= 0f)
        {
            StandAndFace(player);
            if (Time.time < hideReadUntil)
                return;
            hidingFirst = false;
            hasTarget = false;
            Debug.Log("[Stalk] read him from cover - stalks from here");
            return;
        }

        float left = FlatDistance(transform.position, firstCover);
        if (left <= arriveDistance)
        {
            hideReadUntil = Time.time + Random.Range(coverReadTime.x, coverReadTime.y);
            StandAndFace(player);
            Debug.Log("[Stalk] in cover - reads him " + (hideReadUntil - Time.time).ToString("F0") + " s (07 p. 1)");
            return;
        }
        if (Time.time - hideFirstStart > 12f)
        {
            hidingFirst = false;
            hasTarget = false;
            StandAndFace(player);
            Debug.Log("[Stalk] did not get to cover in 12 s - stalks from here");
            return;
        }

        // Near - a walk; far - a run, only where it believes he does not see it.
        bool walk = left <= hideWalkIfCloser || OnShow(player);
        float speed = walk ? onShowMaxSpeed : Mathf.Max(WalkSpeed(true, false), 5f);
        Movement.SetSpeed(speed * hideScale);
        if (!destinationSet)
        {
            Movement.MoveTo(firstCover);
            destinationSet = true;
        }
    }

    // ---------------------------------------------------------------
    // Small helpers.
    // ---------------------------------------------------------------
    // ---------------------------------------------------------------
    // 07 p. 8 (1.12): the far phase - he does not see it and his line will
    // pass closer than farDodgeLine m -> it steps aside from his line
    // (farDodgeClear m), then stands until he is past the far limit. Walls on
    // both sides -> it freezes. True = it handles the bear this frame.
    // ---------------------------------------------------------------
    private bool UpdateFarDodge(Vector3 player, float distance)
    {
        if (farDodging)
        {
            if (FlatDistance(transform.position, farDodgeTarget) <= arriveDistance || Time.time >= farDodgeUntil)
            {
                farDodging = false;
                farHolding = true;
                Movement.Stop();
                Debug.Log("[Stalk] FAR: stepped aside - stands until he is " + farMin.ToString("F0") + " m away (07 p. 8)");
            }
            return true;
        }

        if (farHolding && distance >= farMin)
        {
            farHolding = false;
            hasTarget = false;                              // a new place from here
            Debug.Log("[Stalk] FAR: he is " + distance.ToString("F0") + " m away - stalks on (07 p. 8)");
            return false;
        }

        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        if (velocity.magnitude < 0.5f || SeenByPlayer())
        {
            if (farHolding)
                StandAndFace(player);
            return farHolding;                              // he sees it - the usual rules (spotted, face-off)
        }

        // Where his line passes the bear in the next farDodgeLookAhead s.
        Vector3 dir = velocity.normalized;
        Vector3 rel = Flat(transform.position - player);
        float ahead = Vector3.Dot(rel, dir);
        float reach = velocity.magnitude * farDodgeLookAhead;
        float passBy = (rel - dir * Mathf.Clamp(ahead, 0f, reach)).magnitude;
        if (ahead <= 0f || ahead > reach + farDodgeLine || passBy >= farDodgeLine)
        {
            if (farHolding)
                StandAndFace(player);
            return farHolding;
        }

        // Aside from his line: first the side it is on, then the other one.
        Vector3 perp = Vector3.Cross(Vector3.up, dir);
        float onSide = Vector3.Dot(rel, perp);
        float clear = Random.Range(farDodgeClear.x, farDodgeClear.y);
        NavMeshPath path = new NavMeshPath();
        for (int i = 0; i < 2; i++)
        {
            float sign = (onSide >= 0f ? 1f : -1f) * (i == 0 ? 1f : -1f);
            float move = clear - onSide * sign;             // from where it stands to "clear" m off his line on that side
            Vector3 point = transform.position + perp * sign * Mathf.Max(3f, move);
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 3f, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(transform.position, hit.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete)
                continue;

            farDodging = true;
            farHolding = false;
            farDodgeTarget = hit.position;
            farDodgeUntil = Time.time + 8f;
            bool walk = distance > farDodgeWalkIfFarther;
            Movement.SetSpeed(walk ? farDodgeWalkSpeed : farDodgeTrotSpeed);
            Movement.MoveTo(farDodgeTarget);
            Debug.Log("[Stalk] FAR: he walks at it unseen (his line passes " + passBy.ToString("F0") + " m from it, " + distance.ToString("F0") +
                      " m away) - steps aside " + FlatDistance(transform.position, farDodgeTarget).ToString("F0") + " m " + (walk ? "at a walk" : "at a trot") +
                      ", " + clear.ToString("F0") + " m off his line (07 p. 8)");
            return true;
        }

        if (!farHolding)
            Debug.Log("[Stalk] FAR: he walks at it unseen - no room aside on either side: FREEZES (07 p. 8)");
        farHolding = true;
        Movement.Stop();
        return true;
    }

    // Does HE see the bear now (camera + obstacles)?
    private bool SeenByPlayer()
    {
        if (farPlayerSight == null && Knowledge.Player != null)
            farPlayerSight = Knowledge.Player.GetComponent<PlayerSightOfBear>();
        return farPlayerSight != null ? farPlayerSight.VisibleShare > 0.1f : Knowledge.IsSeeingPlayer;
    }

    private void StandAndFace(Vector3 player)
    {
        Movement.Stop();
        destinationSet = false;
        Movement.FaceTowards(player, turnSpeed);
    }

    private void StartWalk()
    {
        phase = Phase.Walk;
        phaseTimer = Random.Range(walkTime.x, walkTime.y);
        destinationSet = false;
        pauseSkips = 0;
    }

    private void StartPause()
    {
        phase = Phase.Pause;
        phaseTimer = Random.Range(pauseTime.x, pauseTime.y);
        Movement.Stop();
        destinationSet = false;

        LogRhythm("PAUSE " + phaseTimer.ToString("F1") + " s on the way, " +
                  FlatDistance(transform.position, target).ToString("F0") + " m to its place" +
                  (pauseSkips > 0 ? ", after walking on " + (pauseSkips * 0.5f).ToString("F1") + " s in the open" : ""));   // debug, temporary
    }

    // Eye / chest height of the player above the point the bear tracks
    // (his transform), from his CharacterController if he has one.
    // ---------------------------------------------------------------
    // The bear's own size from its bones (13.11, BearBodyPoints): eyes,
    // body and length follow the model and its scale. The numbers in
    // the Inspector are used only without BearBodyPoints.
    // ---------------------------------------------------------------
    private bool HasBodyPoints => bodyPoints != null && bodyPoints.Active;

    private float BearEyeHeight()
    {
        return HasBodyPoints ? bodyPoints.EyeHeight : vision.eyeHeight;
    }

    private float BearBodyHeight()
    {
        return HasBodyPoints ? bodyPoints.BodyHeight : bodyHeight;
    }

    private float BearHalfLength()
    {
        return HasBodyPoints ? bodyPoints.HalfLength : bodyHalfLength;
    }

    private float PlayerEyeHeight()
    {
        FindPlayerBody();
        if (playerBody == null)
            return playerEyeHeight;

        return playerBody.bounds.max.y - Knowledge.Player.position.y - 0.15f;
    }

    private float PlayerChestHeight()
    {
        FindPlayerBody();
        if (playerBody == null)
            return playerEyeHeight * 0.6f;

        return playerBody.bounds.center.y - Knowledge.Player.position.y;
    }

    private void FindPlayerBody()
    {
        if (playerBody == null && Knowledge.Player != null)
            playerBody = Knowledge.Player.GetComponent<CharacterController>();
    }

    // Side for logs: R / L / mid (straight behind or ahead).
    private static string SideName(int s)
    {
        return s > 0 ? "R" : s < 0 ? "L" : "mid";
    }

    // Share for logs: 0.42 -> "42%".
    private static string Pct(float value)
    {
        return Mathf.RoundToInt(value * 100f) + "%";
    }

    private static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    // ===============================================================
    // DEBUG LOGS - TEMPORARY (8.11, tuning the side rule).
    // Behaviour does not depend on anything below. Remove when the
    // algorithm is approved (and the struct, arrays and calls marked
    // "debug" above).
    // ===============================================================

    // [Candidates] - one entry per choice of a hiding place: the bear's
    // side, how many points landed on each side, the best ones with
    // every part of their score, the best one on the other side.
    private void LogCandidates(int count, int bestIndex, bool firstPick, int sideBefore, Vector3 anchor, Vector3 player,
                               float bearDistance, float minD, float maxD, int askedOwnSide, int askedOtherSide,
                               int noNavMesh, bool currentWentBad)
    {
        // Count the points by side (R / L / behind-ahead) and the rejected ones.
        int right = 0;
        int left = 0;
        int middle = 0;
        int outsideRing = 0;
        int crossingInView = 0;

        for (int i = 0; i < count; i++)
        {
            if (candidateParts[i].rejected == "outside the ring")
                outsideRing++;
            else if (candidateParts[i].rejected != null)
                crossingInView++;
            else if (candidateParts[i].side > 0)
                right++;
            else if (candidateParts[i].side < 0)
                left++;
            else
                middle++;
        }

        // Order: best final score first (insertion sort, count <= 13).
        int[] order = new int[count];
        for (int i = 0; i < count; i++)
            order[i] = i;

        for (int i = 1; i < count; i++)
        {
            int key = order[i];
            int j = i - 1;
            while (j >= 0 && candidateFinal[order[j]] < candidateFinal[key])
            {
                order[j + 1] = order[j];
                j--;
            }
            order[j + 1] = key;
        }

        StringBuilder text = new StringBuilder();

        text.Append("[Candidates] t=").Append(Time.time.ToString("F1"))
            .Append(" | bear side ").Append(SideName(sideBefore))
            .Append(firstPick ? " (FIRST pick: side set from where the bear stands)" : "")
            .Append(" | bear now ").Append(bearDistance.ToString("F0")).Append(" m from the player, ")
            .Append(SideName(SideOf(transform.position - player))).Append(" of his route")
            .Append(" | player speed (bear's idea) ").Append(PlayerSpeed().ToString("F1")).Append(" m/s, anchor ")
            .Append(FlatDistance(anchor, player).ToString("F0")).Append(" m ahead of him")
            .Append(" | ring ").Append(minD.ToString("F0")).Append("-").Append(maxD.ToString("F0")).Append(" m")
            .Append(currentWentBad ? " | the old place WENT BAD" : "")
            .Append(sideBefore != 0 ? "\n  asked: own side " : "\n  asked (side unknown): R ").Append(askedOwnSide)
            .Append(sideBefore != 0 ? ", other side " : ", L ").Append(askedOtherSide)
            .Append(", no NavMesh ").Append(noNavMesh)
            .Append(" | valid: R ").Append(right).Append(", L ").Append(left).Append(", mid ").Append(middle)
            .Append(" | rejected: outside ring ").Append(outsideRing).Append(", other side in his view ").Append(crossingInView);

        // The best ones.
        int shown = 0;
        bool otherSideShown = false;
        for (int r = 0; r < count && shown < logCandidatesTop; r++)
        {
            int i = order[r];
            if (candidateParts[i].rejected != null)
                continue;

            text.Append("\n").Append(CandidateLine(i, r + 1, i == bestIndex));
            if (candidateOtherSide[i])
                otherSideShown = true;
            shown++;
        }

        // The best one on the other side, if it is not in the list (how far behind it is).
        if (!otherSideShown && sideBefore != 0)
        {
            int otherBest = -1;
            int otherRank = 0;
            for (int r = 0; r < count; r++)
            {
                int i = order[r];
                if (candidateParts[i].rejected == null && candidateOtherSide[i])
                {
                    otherBest = i;
                    otherRank = r + 1;
                    break;
                }
            }

            if (otherBest >= 0)
                text.Append("\n  best on the OTHER side:\n").Append(CandidateLine(otherBest, otherRank, false));
            else
                text.Append("\n  other side: no valid point");
        }

        // The result.
        if (bestIndex < 0)
        {
            text.Append("\n  -> NOTHING found, stays");
        }
        else
        {
            int chosenSide = candidateParts[bestIndex].side;
            bool crossing = sideBefore != 0 && chosenSide != 0 && chosenSide != sideBefore;
            text.Append("\n  -> ")
                .Append(candidateIsCurrent[bestIndex] ? "KEEPS the current place" : "new place")
                .Append(", side ").Append(SideName(chosenSide))
                .Append(crossing ? ", CROSSES" : "");
        }

        Debug.Log(text.ToString());
    }

    // One candidate: total = parts + side bonus (+ keep bonus).
    private string CandidateLine(int i, int rank, bool chosen)
    {
        CandidateParts p = candidateParts[i];
        bool sideBonus = !candidateOtherSide[i];
        float trip = Mathf.Clamp01(p.trip / 40f);

        return "  " + (chosen ? "*" : " ") + rank + ". " + SideName(p.side) +
               (candidateOtherSide[i] ? " OTHER side" : "") +
               (candidateIsCurrent[i] ? " CURRENT" : "") +
               " | total " + candidateFinal[i].ToString("F2") +
               (sideBonus ? " (side +" + SideBonus.ToString("F1") + ")" : "") +
               (candidateIsCurrent[i] ? " (keep +" + KeepBonus.ToString("F1") + ")" : "") +
               " = hidden " + p.hidden.ToString("F2") + " [open " + Pct(p.visible) + (p.inView ? ", IN his view" : ", out of view") + "]" +
               " + dist " + p.distanceScore.ToString("F2") + " [" + p.distance.ToString("F0") + " m, ideal " + p.ideal.ToString("F0") + "]" +
               " + behind " + p.behind.ToString("F2") + " [" + p.angle.ToString("F0") + " deg]" +
               " + watch " + p.watch.ToString("F2") +
               " - trip " + trip.ToString("F2") + " [" + p.trip.ToString("F0") + " m]";
    }

    // [StalkTick] - every tickInterval s: where the bear is against the
    // REAL player (not what the bear believes), its phase and speed.
    private void LogTick()
    {
        if (!logTick)
            return;

        tickTimer -= Time.deltaTime;
        if (tickTimer > 0f)
            return;

        float interval = Mathf.Max(tickInterval, 0.1f);
        tickTimer = interval;

        Transform real = Knowledge.Player;
        Vector3 fromPlayer = Flat(transform.position - real.position);
        float angle = route != Vector3.zero ? Vector3.Angle(route, fromPlayer) : -1f;
        float open = VisibleFromPlayer(transform.position, real.position);
        bool inView = Vector3.Angle(Flat(real.forward), fromPlayer) <= freezeViewAngle;

        float bearSpeed = FlatDistance(transform.position, lastTickBear) / interval;
        float playerSpeed = FlatDistance(real.position, lastTickPlayer) / interval;
        lastTickBear = transform.position;
        lastTickPlayer = real.position;

        float unseen = Knowledge.TimeSinceSeen;
        string sees = Knowledge.IsSeeingPlayer
            ? "yes"
            : "no (" + (float.IsInfinity(unseen) ? "never" : unseen.ToString("F1") + " s") + ")";

        Debug.Log("[StalkTick] t=" + Time.time.ToString("F1") + " " + phase +
                  (lagging ? " LAGGING" : "") + (Time.time < pursuitUntil ? " PURSUIT" : "") + (Time.time < farUntil ? " FAR" : "") +
                  " | " + fromPlayer.magnitude.ToString("F0") + " m from the player, " + SideName(SideOf(fromPlayer)) +
                  " of his route (" + angle.ToString("F0") + " deg), own side " + SideName(side) +
                  " | open to him " + Pct(open) + (inView ? ", IN his view" : "") +
                  " | sees him " + sees +
                  " | speed bear " + bearSpeed.ToString("F1") + " / player " + playerSpeed.ToString("F1") + " m/s" +
                  " | to its place " + (hasTarget ? FlatDistance(transform.position, target).ToString("F0") + " m" : "none") +
                  " | player (" + real.position.x.ToString("F0") + ", " + real.position.z.ToString("F0") + ")" +
                  " bear (" + transform.position.x.ToString("F0") + ", " + transform.position.z.ToString("F0") + ")");
    }

    // [Rhythm] - pauses and arrivals: how open the bear stands to the REAL player.
    private void LogRhythm(string what)
    {
        if (!logTick || Knowledge.Player == null)
            return;

        Transform real = Knowledge.Player;
        Vector3 fromPlayer = Flat(transform.position - real.position);
        bool inView = Vector3.Angle(Flat(real.forward), fromPlayer) <= freezeViewAngle;

        Debug.Log("[Rhythm] " + what + " | open to the player " + Pct(VisibleFromPlayer(transform.position, real.position)) +
                  (inView ? ", IN his view" : "") + " | " + fromPlayer.magnitude.ToString("F0") + " m from him");
    }

    // Selected bear in Play: green - hiding place, yellow - peek point.
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || !enabled)
            return;

        if (hasTarget)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(target, 0.8f);
            Gizmos.DrawLine(transform.position, target);
        }

        if (phase == Phase.Peek)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(peekPoint, 0.8f);
            Gizmos.DrawLine(transform.position, peekPoint);
        }
    }
}
