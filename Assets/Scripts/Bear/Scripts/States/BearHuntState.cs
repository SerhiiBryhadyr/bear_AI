using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearHuntState - the open hunt (10_Bear_Hunt.md, D-73, D-115, D-133).
// The player saw the bear and went away: no reason to hide any more.
//
// PART 1 (26.12) - the start and the pressure (the bursts - part 2, BearHuntState.Bursts.cs):
//   1. BREAK-OUT (p. 4): a roar and cracking bushes - "run now".
//   2. PRESSURE (p. 5.1): the bear runs around him - left, right, behind -
//      noisy; goes quiet and comes out on the other side. It PHYSICALLY
//      crosses his path behind his back, never closer than crossBehind.
//      Not a pendulum: it may stay on one side or drop behind and growl.
//   28.12 (D-143): instead of the bursts - THE GAZE (BearHuntState.Gaze.cs): not looked at, it grows
//      bolder and charges; his look turns it away. The end (below) is the same.
//   3. He slows down to a walk (or stops) -> the SHOW: the bursts of part 2,
//      between them it runs around him. After noBurstTime without one, or
//      after the last dodge, it falls silent, slips into the nearest thicket
//      hidden from him and from there stalks him from afar (p. 7.2).
//   4. No sight and no sound (p. 7.1): first on along his course, then
//      arcs around the place where he must be - it never stands; loseTime -> BearKnowledge loses him -> search.
//   5. Contact -> attack (BearChaseState, as in the face-off).
//
// HOW IT MOVES. One picture: he is in the middle, the bear is on a circle
// around him. Angle 0 = right behind him, +90 = his left, -90 = his right.
// Every slot is an angle and a radius; the bear goes to it ALONG the
// circle through 0, so it always passes behind him. Two paces only, as
// the clips allow: run 9.5 and sprint 11 m/s; next to a walking player -
// a trot.
//
// Honest: where he is - only from BearKnowledge (sight, sound, a guess).
// =====================================================================
public partial class BearHuntState : BearStateBehaviour     // .Bursts.cs, .Thicket.cs (27.12), .Gaze.cs (28.12)
{
    public override BearState Id => BearState.Hunt;

    private enum Slot { Behind, Left, Right }

    [Header("Speed (p. 8)")]
    [Tooltip("The usual run (m/s) - as in a chase.")]
    public float runSpeed = 9.5f;
    [Tooltip("The sprint (m/s): when it is far from where it wants to be. 28.12 (test, D-149): 11, was 13 - flashed past in the open, not real.")]
    public float topSpeed = 11f;
    [Tooltip("Next to a walking player (m/s).")]
    public float trotSpeed = 6f;
    [Tooltip("Farther than this (m) from the place it runs to -> sprint (28.12; was 8)...")]
    public float sprintFrom = 15f;
    [Tooltip("...closer than this (m) -> back to the run.")]
    public float sprintUntil = 6f;
    [Tooltip("How fast it picks up speed (m/s2; 28.12, D-142): 5 -> 13 m/s in ~2.6 s, as a heavy body does. Only the start is slower - it turns and brakes as before. 0 - as on 27.12 (0 -> 13 m/s in 0.8 s: 'floats over the ground').")]
    public float speedUp = 5f;
    [Tooltip("Hunt only: how fast the body turns (deg/s; elsewhere the agent's own).")]
    public float turnRate = 200f;
    [Tooltip("How fast it slows down (m/s2): not at once.")]
    public float slowDown = 9f;
    [Tooltip("Before a turn it slows down: a turn of 100 deg and more - to this speed (m/s), up to 20 deg - not at all. 0 - off.")]
    public float sharpTurnSpeed = 5f;
    [Tooltip("At a full run the head turns at most this far (deg)...")]
    public float runHeadTurn = 50f;
    [Tooltip("...and this many times slower than standing (test 28.12: it turned its head at top speed as if it stood).")]
    public float runHeadSlower = 2f;

    [Tooltip("Hunt only: its grip - how sharp it turns and brakes at most (m/s2, 28.12; was 16 - turned on the spot at full speed). 11 at 11 m/s = a circle of 11 m.")]
    public float turnGrip = 11f;

    [Header("The circle around him (p. 5.1)")]
    [Tooltip("On his side: this far (m, between). In this range it picks the place with the most bushes.")]
    public Vector2 sideDistance = new Vector2(15f, 23f);
    [Tooltip("Behind him: this far (m, random).")]
    public Vector2 behindDistance = new Vector2(14f, 18f);
    [Tooltip("Never closer to him than this (m) while it passes behind his back.")]
    public float crossBehind = 14f;
    [Tooltip("How much of the circle it plans at once (deg): smaller - a rounder arc.")]
    public float arcStep = 45f;
    [Tooltip("Stays on one side this long (s, random).")]
    public Vector2 sideTime = new Vector2(4f, 9f);
    [Tooltip("Stays behind him this long (s, random): not for long, else it is a plain chase.")]
    public Vector2 behindTime = new Vector2(2f, 4f);
    [Tooltip("He stands: changes the place sooner (x time).")]
    [Range(0.1f, 1f)] public float standingTimeScale = 0.4f;
    [Tooltip("Leaving a side: the chance to cross to the other one...")]
    [Range(0f, 1f)] public float crossChance = 0.55f;
    [Tooltip("...to drop behind him (the rest - stays on this side).")]
    [Range(0f, 1f)] public float behindChance = 0.25f;
    [Tooltip("The chance it goes quiet on the way and is heard again only from the new place.")]
    [Range(0f, 1f)] public float quietChance = 0.6f;

    [Header("Senses")]
    [Tooltip("Hears his steps this many times farther (run 40, walk 20 m).")]
    public float hearingBoost = 2f;
    [Tooltip("Good: no sight and no sound this long (s) -> lost him.")]
    public float loseTime = 7f;
    [Tooltip("Lost contact: this long (s) it runs on as if he kept his course, then to where he must be.")]
    public float oldCourseTime = 2f;
    [Tooltip("...then it circles there: this far (m, random) from where he may be...")]
    public Vector2 blindRadius = new Vector2(5f, 12f);
    [Tooltip("...at this speed (m/s).")]
    public float blindSpeed = 6f;
    [Tooltip("He is this close to its body (m) -> attack.")]
    public float contactDistance = 1f;

    [Header("The end without a burst (p. 6, p. 7.2)")]
    [Tooltip("He has walked or stood this long (s) -> the pressure is over, the show would start.")]
    public float walkToShow = 1.5f;
    [Tooltip("This long (s) without a burst -> falls silent, stalks him from afar.")]
    public float noBurstTime = 40f;
    [Tooltip("Slips away into the thicket at most this long (s), then stalks from where it is.")]
    public float slipAwayTime = 8f;
    [Tooltip("The whole hunt at most this long (s), a guard.")]
    public float maxHuntTime = 120f;

    [Header("Sound")]
    [Tooltip("Pushing through bushes (Bear_BushBrush_*). Tools -> Bear -> Assign Sounds.")]
    public AudioClip[] brushClips;
    [Range(0f, 1f)] public float brushVolume = 1f;
    [Tooltip("The roar of the break-out (Bear_HuntRoar_*, 28.12). Empty - the attack roars of BearThreatDisplay.")]
    public AudioClip[] startRoars;
    [Tooltip("Hoarse breathy growls while it runs around him (Bear_HuntGrowl_*, 28.12), mixed with the usual ones. Empty - only the usual ones.")]
    public AudioClip[] runGrowls;
    [Tooltip("Lower = a heavier body.")]
    public Vector2 brushPitch = new Vector2(0.7f, 0.85f);
    [Tooltip("While it runs through bushes: one sound every this many seconds (s, random).")]
    public Vector2 brushEvery = new Vector2(0.8f, 1.4f);
    [Tooltip("Growls while it is noisy: every this many seconds (s, random).")]
    public Vector2 growlEvery = new Vector2(3f, 6f);
    [Tooltip("Heard up to this far (m).")]
    public float soundDistance = 60f;
    [Tooltip("Loudness by distance (27.12): full up to nearDistance, then falls fast - by ear he knows how far it is (16 m ~40%, 25 m ~20%).")]
    public float nearDistance = 8f;

    [Header("Debug")]
    [Tooltip("[HuntTick] every 2 s: where it is on the circle, speed, does he see it.")]
    public bool logTick = true;

    // Read by BearPresenceSounds: it runs quietly now - no hoarse breathing.
    public bool Quiet => enabled && quiet;

    private NavMeshAgent agent;
    private float normalAcceleration;
    private float normalTurn;
    private BearHeadLook headLook;
    private BearTurnLean lean;
    private BearVision vision;
    private BearHearing hearing;
    private BearBodyPoints bodyPoints;
    private BearPlayerReaction reaction;
    private BearChaseState chase;
    private BearStalkState stalk;
    private BearFaceOffState faceOff;
    private BearThreatDisplay display;
    private BearVoice voice;
    private PlayerSightOfBear playerSight;
    private AudioSource[] sources;      // its own ones: BearVoice sounds almost the same at 15 and 25 m
    private int nextSource;

    private string startReason = "";
    private bool started;
    private float startedAt;
    private bool brokeOut;              // the break-out roar was given
    private bool brokeOutNow;           // its first crash - at full loudness

    private Vector3 heading;            // where he goes (smoothed)
    private Slot slot;
    private float slotRadius;
    private float slotUntil;
    private bool arrived;
    private float slotSince;
    private bool quiet;
    private bool sprinting;
    private float rampSpeed;            // the speed it has picked up so far (Pace)
    private float rampAt;
    private Vector3 goal;
    private float repathAt;
    private float radiusAt;

    private bool show;                  // he has slowed down - part 2 would burst out now
    private float slowFor;
    private float noBurstSince;
    private bool blind;                 // no sight and no sound now
    private bool ended;
    private bool leaving;               // the hunt is over: slips into the thicket
    private float leaveUntil;
    private string leaveWhy = "";
    private Vector3 leavePoint;
    private bool inThicket;             // leavePoint is a thicket, not just "away"
    private BearCoverFinder cover;
    private Vector3 blindPoint;         // the next point of its arcs, no contact
    private float blindPointUntil = -1f;
    private float blindAngle;
    private float blindTurn = 1f;

    private float nextGrowl;
    private float nextBrush;
    private float tickAt;
    private readonly Collider[] around = new Collider[24];

    protected override void Awake()
    {
        base.Awake();
        agent = GetComponent<NavMeshAgent>();
        vision = GetComponent<BearVision>();
        hearing = GetComponent<BearHearing>();
        bodyPoints = GetComponent<BearBodyPoints>();
        reaction = GetComponent<BearPlayerReaction>();
        chase = GetComponent<BearChaseState>();
        stalk = GetComponent<BearStalkState>();
        faceOff = GetComponent<BearFaceOffState>();
    }

    // Who starts the hunt calls this, then ChangeState(Hunt).
    public void Begin(string why)
    {
        startReason = why;
    }

    // ---------------------------------------------------------------
    // Start / end.
    // ---------------------------------------------------------------
    private void OnEnable()
    {
        started = true;
        ended = false;
        startedAt = Time.time;
        brokeOut = false;
        show = false;
        slowFor = 0f;
        blind = false;
        leaving = false;
        blindPointUntil = -1f;
        holding = false;
        sprinting = false;
        quiet = false;
        repathAt = 0f;
        rampSpeed = Movement.CurrentSpeed;
        rampAt = Time.time;
        headLook = GetComponent<BearHeadLook>();
        lean = GetComponent<BearTurnLean>();
        if (lean == null)
            lean = gameObject.AddComponent<BearTurnLean>();
        lean.Active = true;
        StartBursts();
        StartGaze();
        tickAt = Time.time + 2f;
        voice = BearVoice.On(gameObject);
        display = GetComponent<BearThreatDisplay>();
        if (Knowledge.Player != null)
            playerSight = Knowledge.Player.GetComponent<PlayerSightOfBear>();

        Knowledge.SetLoseContactTime(loseTime);
        if (hearing != null)
            hearing.SetRangeMultiplier(hearingBoost);
        if (agent != null)
        {
            normalAcceleration = agent.acceleration;
            agent.acceleration = turnGrip;
            normalTurn = agent.angularSpeed;
            agent.angularSpeed = turnRate;
        }

        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        heading = Flat(Knowledge.LastKnownVelocity);
        if (heading.sqrMagnitude < 0.25f)
            heading = Flat(player - transform.position);    // no course known: away from the bear
        heading = heading.sqrMagnitude > 0.01f ? heading.normalized : transform.forward;

        Log("START: " + FlatDistance(player, transform.position).ToString("F0") + " m, " + startReason);
        startReason = "";
    }

    private void OnDisable()
    {
        if (!started || bearAI == null)
            return;
        started = false;

        if (!ended)
            Log("END after " + (Time.time - startedAt).ToString("F0") + " s: " +
                (Knowledge.Mode == KnowledgeMode.Unknown ? "LOST him (" + loseTime.ToString("F0") + " s without sight and sound)" : "another state took over"));

        Knowledge.ResetLoseContactTime();
        if (hearing != null)
            hearing.ResetRangeMultiplier();
        if (agent != null)
        {
            agent.acceleration = normalAcceleration;
            agent.angularSpeed = normalTurn;
        }
        if (vision != null)
            vision.ClearLookTarget();
        Movement.SetSpeedMultiplier(1f);
        StopStrike();
        RestorePaws();
        if (lean != null)
            lean.Active = false;
        if (headLook != null)
        {
            headLook.MostTurn = 180f;
            headLook.Slower = 1f;
        }
        if (faceOff != null)
            faceOff.MeetingEndedNow();
    }

    // ---------------------------------------------------------------
    // Every frame.
    // ---------------------------------------------------------------
    private void Update()
    {
        if (ended || !Knowledge.HasLastKnownPosition || Knowledge.Player == null)
            return;

        ReadHim();                                          // 27.12 (Bursts)
        KeepPaws();
        RunLook();

        if (BodyDistance() <= contactDistance && !(useBursts && Committed) && strike != Strike.Veer && strike != Strike.Charge)   // the charge has its own hit
        {
            End("CONTACT -> attack");
            if (chase != null)
            {
                chase.Prepare(0f, "the hunt - contact");
                ChangeState(BearState.Chase);
            }
            return;
        }

        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        if (vision != null)
            vision.SetLookTarget(player + Vector3.up * 1.2f);

        if (!BreakOut(player))
            return;

        if (holding)
        {
            UpdateHold(player);                             // 27.12 (Thicket)
            Tick(player);
            return;
        }

        if (leaving)
        {
            SlipAway(player);
            return;
        }

        ReadHeading();
        ReadPace();
        if (!Bursting && !Striking && CheckEnd(player))
            return;

        if (useGaze ? UpdateGaze(player) : UpdateBursts(player))   // 28.12 (Gaze) / 27.12 (Bursts)
        {
            if (!ended && !leaving)
            {
                UpdateSounds();
                Tick(player);
            }
            return;
        }

        if (IsBlind())
            RunBlind(player);
        else
            RunAround(player);

        UpdateSounds();
        Tick(player);
    }

    // ---------------------------------------------------------------
    // 1. The break-out (p. 4). A threat action still plays: cut only if he
    // does not look, else it ends by itself first (07 "common", D-134).
    // ---------------------------------------------------------------
    private bool BreakOut(Vector3 player)
    {
        if (brokeOut)
            return true;

        if (display != null && display.IsBusy)
        {
            if (SeenByHim())
            {
                Movement.Stop();
                return false;
            }
            display.Abort();
        }

        brokeOut = true;
        AudioClip roar = NextRoar(startRoars != null && startRoars.Length > 0 ? startRoars : display != null ? display.attackRoarClips : null) ?? Pick(display != null ? display.roarClips : null);
        voice.Play(roar, 1f);
        brokeOutNow = true;
        PlayBrush();
        brokeOutNow = false;
        nextBrush = Time.time + 0.35f;                      // one more right after it - a big body breaks through
        nextGrowl = Time.time + Random.Range(growlEvery.x, growlEvery.y);
        noBurstSince = Time.time;

        // The first place: the nearer side.
        float angle = AngleNow(player);
        TakeSlot(angle >= 0f ? Slot.Left : Slot.Right, player, false);
        Log("BREAK-OUT" + (roar == null ? " (no roar clip)" : " " + roar.name) + (brushClips == null || brushClips.Length == 0 ? ", no brush clips - run Tools -> Bear -> Assign Sounds" : ""));
        return true;
    }

    // ---------------------------------------------------------------
    // What it knows about him.
    // ---------------------------------------------------------------
    // Where he goes: smoothed, so a jerk of the camera does not throw the
    // whole circle around. He stands -> the last course.
    private void ReadHeading()
    {
        if (!Knowledge.IsSeeingPlayer)
            return;
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        if (velocity.magnitude < 0.5f)
            return;
        heading = Vector3.Slerp(heading, velocity.normalized, 1f - Mathf.Exp(-Time.deltaTime / 0.6f));
        heading = Flat(heading).normalized;
    }

    // He runs -> pressure. He walks or stands -> the show (part 2).
    private void ReadPace()
    {
        if (!Knowledge.IsSeeingPlayer)
            return;
        bool slow = Flat(Knowledge.LastKnownVelocity).magnitude < 5f;
        slowFor = slow ? slowFor + Time.deltaTime : 0f;

        if (!show && slowFor >= walkToShow)
        {
            show = true;
            noBurstSince = Time.time;
            Log("SHOW" + (useGaze || useBursts ? "" : " would start (Use Bursts is off)") + ": he slowed down " + (Time.time - startedAt).ToString("F0") + " s after the start");
        }
    }

    private bool CheckEnd(Vector3 player)
    {
        bool tooLong = Time.time - startedAt >= maxHuntTime;
        if (!tooLong && !(show && Time.time - noBurstSince >= noBurstTime))
            return false;

        StartSlipAway(player, tooLong ? "too long (" + maxHuntTime.ToString("F0") + " s)" : noBurstTime.ToString("F0") + " s without a " + (useGaze ? "charge" : "burst"));
        return true;
    }

    // ---------------------------------------------------------------
    // The end (p. 7.2, 27.12): falls silent and slips into the nearest
    // thicket hidden from him (BearCoverFinder: not a lone bush, not closer
    // than 15 m to him). It does not run far - it would lose him. There the
    // far phase of stalking begins: it stands and watches until he goes away
    // (test 27.12: the hunt ended 5 m from him -> a new face-off at once).
    // ---------------------------------------------------------------
    private void StartSlipAway(Vector3 player, string why)
    {
        leaving = true;
        quiet = true;
        sprinting = false;
        leaveWhy = why;
        leaveUntil = Time.time + slipAwayTime;
        Knowledge.SetLoseContactTime(loseTime + slipAwayTime);

        if (cover == null)
            cover = GetComponent<BearCoverFinder>();
        bool found = cover != null && cover.Find(player, out leavePoint, 0.03f);
        inThicket = found;
        if (!found)
        {
            Vector3 away = Flat(transform.position - player);
            away = away.sqrMagnitude > 0.01f ? away.normalized : transform.forward;
            leavePoint = player + away * 30f;
        }
        repathAt = 0f;
        Log("SLIPS AWAY after " + (Time.time - startedAt).ToString("F0") + " s: " + why + " - " +
            (found ? "into the thicket " : "no thicket around, just away ") + FlatDistance(transform.position, leavePoint).ToString("F0") + " m off, silent");
    }

    private void SlipAway(Vector3 player)
    {
        if (FollowsItAway(player))                          // 28.12 (Gaze, D-146)
            return;
        Pace(runSpeed);
        // 28.12: it is often ahead of him now - round him, not through him.
        Vector3 to = leavePoint;
        if (TooNear(transform.position, leavePoint, player))
        {
            Vector3 way = Flat(leavePoint - transform.position).normalized;
            Vector3 across = Vector3.Cross(Vector3.up, way);
            if (Vector3.Dot(across, transform.position - player) < 0f)
                across = -across;
            to = player + across * 16f + way * 4f;
        }
        GoTo(to);

        bool there = FlatDistance(transform.position, leavePoint) <= 2f || Movement.HasReachedDestination();
        if (!there && Time.time < leaveUntil)
            return;

        if (there && holdInThicket && inThicket && faceOff != null && FlatDistance(transform.position, leavePoint) <= 3f)
        {
            StartHold(player);
            return;
        }

        End(leaveWhy + "; " + (!there ? "did not get there in time" : inThicket ? "in the thicket" : "away, no thicket") + ", " + FlatDistance(transform.position, player).ToString("F0") + " m from him");
        ToFarStalk();
    }

    private void ToFarStalk()
    {
        if (stalk == null)
        {
            Knowledge.Release("the hunt is over (no BearStalkState)");
            return;
        }
        float seconds = faceOff != null ? faceOff.farPhaseTime : 45f;
        Vector2 far = faceOff != null ? faceOff.farPhaseDistance : new Vector2(35f, 40f);
        stalk.FarPhaseNext(seconds, Random.Range(far.x, far.y), "after the hunt");
        ChangeState(BearState.Stalk);
    }

    private void End(string why)
    {
        ended = true;
        Log("END after " + (Time.time - startedAt).ToString("F0") + " s: " + why);
    }

    // ---------------------------------------------------------------
    // 2. No sight, no sound (p. 7.1): the first seconds as if he kept his
    // course, then it circles there in arcs, now closer, now farther -
    // somewhere between the last place it saw him and where he would be by
    // now (he may have sat down behind). BearKnowledge loses him.
    // ---------------------------------------------------------------
    private bool IsBlind()
    {
        bool now = Knowledge.TimeSinceContact > 0.5f;
        if (now != blind)
        {
            blind = now;
            blindPointUntil = -1f;
            Log(now ? "no contact - runs on along his course" : "contact again (" + Knowledge.LastContactSource + ")");
        }
        return now && Knowledge.TimeSinceContact > oldCourseTime;
    }

    private void RunBlind(Vector3 guess)
    {
        quiet = false;

        // Still far from there: runs.
        Vector3 last = Knowledge.LastKnownPosition;
        float left = Mathf.Min(FlatDistance(transform.position, guess), FlatDistance(transform.position, last));
        if (blindPointUntil < 0f && left > blindRadius.y)
        {
            SetPace(left, false);
            GoTo(guess);
            return;
        }

        if (Time.time >= blindPointUntil || FlatDistance(transform.position, blindPoint) < 2.5f)
        {
            if (blindPointUntil < 0f)
            {
                blindAngle = Vector3.SignedAngle(Vector3.forward, Flat(transform.position - guess), Vector3.up);
                blindTurn = Random.value < 0.5f ? 1f : -1f;
                Log("circles around the place where he must be");
            }
            else if (Random.value < 0.3f)
                blindTurn = -blindTurn;
            blindAngle += blindTurn * Random.Range(60f, 100f);
            Vector3 centre = Vector3.Lerp(last, guess, Random.value);
            blindPoint = centre + Quaternion.Euler(0f, blindAngle, 0f) * Vector3.forward * Random.Range(blindRadius.x, blindRadius.y);
            blindPointUntil = Time.time + 2.5f;
            repathAt = 0f;
        }
        sprinting = false;
        Pace(blindSpeed);
        GoTo(blindPoint);
    }

    // ---------------------------------------------------------------
    // 3. The circle (p. 5.1).
    // ---------------------------------------------------------------
    private void RunAround(Vector3 player)
    {
        // Not seen for a while (it only hears him): as if he walks on along his course.
        Vector3 velocity = Knowledge.TimeSinceSeen < 3f ? Flat(Knowledge.LastKnownVelocity) : heading * 4f;
        bool stands = velocity.magnitude < 0.5f;
        float angle = AngleNow(player);

        // He turned round and the bear is in front of him now: not the long way
        // behind his back - to the side it is on.
        Slot near = angle >= 0f ? Slot.Left : Slot.Right;
        if (Mathf.Abs(angle) > 120f && slot != near && Time.time - slotSince > 1.5f)      // 27.12: not to and fro while he spins
        {
            Log("he turned - the bear is ahead of him, goes to his " + near);
            TakeSlot(near, player, quiet);
        }
        float target = SlotAngle();

        // On its place: the clock of the slot starts, it is heard again.
        if (!arrived && Mathf.Abs(Mathf.DeltaAngle(angle, target)) < 25f && FlatDistance(player, transform.position) < slotRadius + 6f)
        {
            arrived = true;
            Vector2 time = slot == Slot.Behind ? behindTime : sideTime;
            slotUntil = Time.time + Random.Range(time.x, time.y) * (stands ? standingTimeScale : 1f);
            Log("AT " + slot + " after " + (Time.time - slotSince).ToString("F1") + " s, " + FlatDistance(player, transform.position).ToString("F0") +
                " m from him" + (quiet ? " - breaks the silence" : ""));
            if (quiet)
            {
                quiet = false;
                PlayBrush();
                Growl();
            }
        }

        bool stuck = !arrived && Time.time - slotSince > 10f;
        if ((arrived && Time.time >= slotUntil) || stuck)
        {
            if (stuck)
                Log("cannot get to " + slot + " in 10 s - another place");
            NextSlot(player);
            target = SlotAngle();
        }

        // The bushes on this side are looked at again as he moves on.
        if (slot != Slot.Behind && Time.time >= radiusAt)
            slotRadius = Mathf.MoveTowards(slotRadius, PickRadius(player), 3f);

        if (arrived && RunBeside(player, velocity, angle, target))
            return;

        // The next piece of the arc: always through 0 = behind his back.
        float next = Mathf.MoveTowards(angle, target, arcStep);
        float radius = Mathf.Abs(next) < 60f ? Mathf.Max(slotRadius, crossBehind) : slotRadius;
        Vector3 point = player + Quaternion.Euler(0f, next, 0f) * -heading * radius;

        // He moves on while the bear runs there.
        float left = FlatDistance(transform.position, point);
        point += velocity * Mathf.Clamp(left / runSpeed, 0.6f, 1.5f);

        // 28.12: how far to its PLACE, along the circle - not to the next piece of the arc.
        float toPlace = Mathf.Abs(Mathf.DeltaAngle(angle, target)) * Mathf.Deg2Rad * slotRadius + Mathf.Abs(FlatDistance(player, transform.position) - slotRadius);
        SetPace(toPlace, velocity.magnitude < 5f);
        GoTo(point);
    }

    // 27.12: on its place it runs beside him at his pace instead of running
    // up to a point again and again (test 26.12: 13 m/s - stop - 13 m/s, the
    // paws slid at every stop). Ahead of him - a bit slower, behind - faster.
    private bool RunBeside(Vector3 player, Vector3 velocity, float angle, float target)
    {
        float distance = FlatDistance(player, transform.position);
        if (velocity.magnitude < 0.5f || Mathf.Abs(Mathf.DeltaAngle(angle, target)) > 40f || Mathf.Abs(distance - slotRadius) > 6f)
            return false;

        sprinting = false;
        // How far it is ahead of its place along his course (m).
        float ahead = Vector3.Dot(Flat(transform.position - player), heading) - Mathf.Cos((180f - target) * Mathf.Deg2Rad) * slotRadius;
        float speed = velocity.magnitude - Mathf.Clamp(ahead * 0.4f, -2f, 2f);
        Pace(Mathf.Clamp(speed, 2f, runSpeed));

        // Well ahead, so the agent does not brake before the point; a little in or out to keep the distance.
        Vector3 outward = Flat(transform.position - player).normalized;
        GoTo(transform.position + heading * 8f + outward * Mathf.Clamp(slotRadius - distance, -3f, 3f));
        return true;
    }

    // Not a pendulum: crosses, drops behind him or stays (p. 5.1).
    private void NextSlot(Vector3 player)
    {
        if (slot == Slot.Behind)
        {
            TakeSlot(Random.value < 0.5f ? Slot.Left : Slot.Right, player, Random.value < quietChance);
            return;
        }

        float roll = Random.value;
        if (roll < crossChance)
            TakeSlot(slot == Slot.Left ? Slot.Right : Slot.Left, player, Random.value < quietChance);
        else if (roll < crossChance + behindChance)
            TakeSlot(Slot.Behind, player, Random.value < quietChance);
        else
        {
            slotUntil = Time.time + Random.Range(sideTime.x, sideTime.y) * 0.6f;
            Log("stays on his " + slot);
        }
    }

    private void TakeSlot(Slot next, Vector3 player, bool goQuiet)
    {
        slot = next;
        arrived = false;
        slotSince = Time.time;
        quiet = goQuiet;
        slotRadius = PickRadius(player);
        repathAt = 0f;
        Log("-> " + slot + ", " + slotRadius.ToString("F0") + " m from him" + (goQuiet ? ", QUIET" : ", noisy"));
    }

    private float SlotAngle()
    {
        return slot == Slot.Behind ? 0f : slot == Slot.Left ? 90f : -90f;
    }

    // On a side - where the bushes are (it wants to be heard, not seen).
    private float PickRadius(Vector3 player)
    {
        radiusAt = Time.time + 3f;
        if (slot == Slot.Behind)
            return Random.Range(behindDistance.x, behindDistance.y);
        if (useGaze && unlooked >= closerAfter)
            return Random.Range(closerDistance.x, closerDistance.y);

        Vector3 direction = Quaternion.Euler(0f, SlotAngle(), 0f) * -heading;
        float best = (sideDistance.x + sideDistance.y) * 0.5f;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < 4; i++)
        {
            float radius = Mathf.Lerp(sideDistance.x, sideDistance.y, i / 3f);
            Vector3 point = player + direction * radius + heading * 4f;     // a little ahead: he comes there
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                continue;
            float score = Mathf.Min(BushesAt(hit.position, 5f), 6) - 0.15f * i + Random.Range(0f, 0.5f);
            if (useGaze)                                    // 28.12: where he sees least of it
                score += 5f * (1f - SeenFrom(OnMesh(player), hit.position + Vector3.up * 1.1f));
            if (score <= bestScore)
                continue;
            bestScore = score;
            best = radius;
        }
        return best;
    }

    private int BushesAt(Vector3 point, float radius)
    {
        return vision == null ? 0 : Physics.OverlapSphereNonAlloc(point, radius, around, vision.foliageLayers, QueryTriggerInteraction.Collide);
    }

    // The bear on the circle: 0 = behind him, + = his left, - = his right.
    private float AngleNow(Vector3 player)
    {
        return Vector3.SignedAngle(-heading, Flat(transform.position - player), Vector3.up);
    }

    // Two running paces only (the clips slide in between), a trot next to
    // a walking man. The gap on / off keeps it from flickering.
    private void SetPace(float left, bool slowPlayer)
    {
        if (sprinting && left < sprintUntil)
            sprinting = false;
        else if (!sprinting && left > sprintFrom)
            sprinting = true;

        Pace(sprinting ? topSpeed : slowPlayer ? trotSpeed : runSpeed);
    }

    // ---------------------------------------------------------------
    // 28.12 (D-142): a heavy body picks up speed little by little. Only the
    // SPEED it asks for grows by speedUp m/s every second. The agent's own
    // Acceleration stays high: it also turns the bear - with 5 it would need
    // a circle of ~34 m at 13 m/s and fly off its place around him.
    // 28.12 (D-149): slower - little by little too, and before a sharp turn.
    // ---------------------------------------------------------------
    private void Pace(float wanted)
    {
        float dt = Mathf.Clamp(Time.time - rampAt, 0f, 0.1f);
        rampAt = Time.time;
        if (speedUp <= 0f)
            rampSpeed = wanted;
        else
        {
            wanted = Mathf.Min(wanted, TurnSpeed());
            rampSpeed = Mathf.MoveTowards(rampSpeed, wanted, (wanted > rampSpeed ? speedUp : slowDown) * dt);
        }
        // It stood or was held up: starts again from its real speed.
        if (speedUp > 0f)
            rampSpeed = Mathf.Min(rampSpeed, Movement.CurrentSpeed + 1f);
        Movement.SetSpeed(rampSpeed);
    }

    // How fast it may go into the turn that comes now.
    private float TurnSpeed()
    {
        if (sharpTurnSpeed <= 0f || agent == null || !agent.hasPath)
            return 99f;
        Vector3 velocity = Flat(agent.velocity);
        Vector3 to = Flat(agent.steeringTarget - transform.position);
        if (to.magnitude < 0.5f)
            return 99f;
        // From a stand (28.12: it spun round and was off): turns on the spot in
        // slow steps first, then runs.
        if (velocity.magnitude < 3f)
            return Vector3.Angle(transform.forward, to) > 50f ? 1.2f : 99f;
        float angle = Vector3.Angle(velocity, to);
        return angle <= 20f ? 99f : Mathf.Lerp(topSpeed, sharpTurnSpeed, Mathf.InverseLerp(20f, 100f, angle));
    }

    // At a run the head is steadier; the body leans into the turns.
    private void RunLook()
    {
        if (headLook == null)
            return;
        float k = Mathf.InverseLerp(5f, runSpeed, Movement.CurrentSpeed);
        headLook.MostTurn = Mathf.Lerp(90f, runHeadTurn, k);
        headLook.Slower = Mathf.Lerp(1f, runHeadSlower, k);
    }

    private void GoTo(Vector3 point)
    {
        if (Time.time < repathAt)
            return;
        repathAt = Time.time + 0.2f;

        if (NavMesh.SamplePosition(point, out NavMeshHit hit, 6f, NavMesh.AllAreas))
            point = hit.position;
        goal = point;
        Movement.MoveTo(point);
    }

    // ---------------------------------------------------------------
    // Sounds: bushes under a heavy body, growls. Quiet - none.
    // ---------------------------------------------------------------
    private void UpdateSounds()
    {
        if (quiet)
            return;

        if (Time.time >= nextGrowl)
            Growl();

        if (Time.time < nextBrush || Movement.CurrentSpeed < 4f || BushesAt(transform.position + Vector3.up, 1.5f) == 0)
            return;
        PlayBrush();
    }

    private void Growl()
    {
        nextGrowl = Time.time + Random.Range(growlEvery.x, growlEvery.y);
        bool hoarse = runGrowls != null && runGrowls.Length > 0 && Random.value < 0.6f;
        PlayAt(Pick(hoarse ? runGrowls : display != null ? display.growlClips : null), 1f, 1f);
    }

    private void PlayBrush()
    {
        nextBrush = Time.time + Random.Range(brushEvery.x, brushEvery.y);

        // Louder the faster it runs and the thicker the bushes (p. 5.4).
        float bySpeed = Mathf.Lerp(0.5f, 1f, Movement.CurrentSpeed / topSpeed);
        float byBushes = Mathf.Lerp(0.6f, 1f, BushesAt(transform.position + Vector3.up, 1.5f) / 3f);
        PlayAt(Pick(brushClips), brushVolume * (brokeOutNow ? 1f : bySpeed * byBushes), Random.Range(brushPitch.x, brushPitch.y));
    }

    // Its own 3D sources, in turn: a new pitch must not bend the sound that
    // still plays. Loudness falls fast with distance (nearDistance).
    private void PlayAt(AudioClip clip, float volume, float pitch)
    {
        if (clip == null)
            return;

        if (sources == null)
        {
            sources = new AudioSource[4];
            for (int i = 0; i < sources.Length; i++)
                sources[i] = MakeSource();
        }

        AudioSource source = sources[nextSource];
        nextSource = (nextSource + 1) % sources.Length;
        source.clip = clip;
        source.volume = volume;
        source.pitch = pitch;
        source.Play();
        SoundJournal.Played(clip, "hunt", pitch);
    }

    private AudioSource MakeSource()
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;                           // 13 m/s would bend the pitch
        source.maxDistance = soundDistance;

        // x: 0..1 of soundDistance, y: loudness. Full close by, then like
        // near / distance, a bit steeper, silence at the end.
        AnimationCurve curve = new AnimationCurve();
        curve.AddKey(new Keyframe(0f, 1f, 0f, 0f));
        for (int i = 0; i <= 10; i++)
        {
            float metres = Mathf.Lerp(nearDistance, soundDistance, i * i / 100f);     // denser close by
            float loudness = Mathf.Pow(nearDistance / metres, 1.3f) * (1f - Mathf.InverseLerp(soundDistance * 0.6f, soundDistance, metres));
            curve.AddKey(new Keyframe(metres / soundDistance, loudness));
        }
        for (int i = 0; i < curve.length; i++)
            curve.SmoothTangents(i, 0f);
        source.rolloffMode = AudioRolloffMode.Custom;
        source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, curve);
        return source;
    }

    private static AudioClip Pick(AudioClip[] clips)
    {
        return clips != null && clips.Length > 0 ? clips[Random.Range(0, clips.Length)] : null;
    }

    // ---------------------------------------------------------------
    // Helpers and debug.
    // ---------------------------------------------------------------
    private bool SeenByHim()
    {
        return playerSight != null && playerSight.VisibleShare > 0.05f;
    }

    private float BodyDistance()
    {
        Vector3 player = Knowledge.Player.position;         // touch: it does not need to see him
        return bodyPoints != null && bodyPoints.Active ? bodyPoints.DistanceFromBody(player) : FlatDistance(player, transform.position);
    }

    private void Tick(Vector3 player)
    {
        if (!logTick || Time.time < tickAt)
            return;
        tickAt = Time.time + 2f;
        Debug.Log("[HuntTick] " + (Time.time - startedAt).ToString("F0") + " s | " + slot + (arrived ? "" : " (on the way)") + (quiet ? ", quiet" : "") +
                  " | " + FlatDistance(player, transform.position).ToString("F0") + " m, angle " + AngleNow(player).ToString("F0") +
                  " | bear " + Movement.CurrentSpeed.ToString("F1") + " m/s" + (sprinting ? " SPRINT" : "") + ", he " + Flat(Knowledge.LastKnownVelocity).magnitude.ToString("F1") +
                  " m/s | he sees it " + (playerSight != null ? Mathf.RoundToInt(playerSight.VisibleShare * 100f) + "%" : "?") +
                  " | contact " + Knowledge.TimeSinceContact.ToString("F1") + " s ago" + (show ? " | show" : "") + (Bursting ? " | burst " + burst : "") + (Striking ? " | " + strike : useGaze ? " | not looked at " + unlooked.ToString("F0") + " s" : "") + (holding ? " | in the thicket" : ""));
    }

    private void Log(string text)
    {
        Debug.Log("[Hunt] " + text);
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

    // Selected bear in Play: orange - where it runs now, his course.
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || !enabled || bearAI == null)
            return;
        Gizmos.color = new Color(1f, 0.5f, 0f);
        Gizmos.DrawWireSphere(goal, 0.6f);
        Gizmos.DrawLine(transform.position, goal);
        Gizmos.DrawRay(Knowledge.LastKnownPosition + Vector3.up, heading * 5f);
        path.DrawGizmos(Knowledge.LastKnownPosition.y + 0.5f);
        DrawLane();
    }
}
