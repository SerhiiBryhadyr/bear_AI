using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearHuntState, part 2: the bursts - 10_Bear_Hunt.md p. 5.2-5.3, p. 6
// (D-133, D-140, D-141). "partial" = the same class in several files.
// Use Bursts off -> exactly part 1 (it only runs around him).
//
// 27.12, second version (D-141): seen, not out of nowhere. 28.12, third
// (D-142): the test showed it at ~80 deg from his course, he saw 0% of it,
// then it ran up from behind. So now: before his EYES and in TIME.
//
// ONE BURST
//   Going    - every second the bear works out where he will BE by the time
//              it gets there (his direction and his pace, 5-9 s ahead) and
//              seeks a LANE: 30-35 m from THAT place, at most viewAngle from
//              the way he looks, seen all along. He speeds up or turns on
//              the way -> it works it out again, or gives up;
//   Waiting  - stands there till he comes and looks its way; it is beside
//              or behind him already -> no burst;
//   Showing  - it APPEARS: from this moment he may dodge. One of three:
//              Dash  - a low start and runs at him;
//              Leap  - leaps out with its paws up, on the run;
//              Slam  - runs out, stops, slams the ground, then charges
//                      (30+ m and nearly head-on: it takes ~4 s);
//   Charge   - runs at him; ~1 s before the hit - a leap and a growl;
//   Passing / Looking - flew past, brakes, looks 1-2 s; a new pause.
// He stands (p. 6) and does not look at it -> it runs round before his eyes.
// Dense forest, no lane -> no burst: the bushes are the safe zone.
//
// THE DODGE (D-140): he runs (W+Shift), both:
//   turned >= turnFromCourse from the way he went before it appeared;
//   runs >= awayFromBear from the direction to the bear.
//   -> the line is fixed, it flies past. Anything else -> it turns after him.
// He saw it less than seenAtLeast s -> no hit, it runs past.
// Not one point of him is seen (a trunk) -> it runs past = a dodge.
//
// Honest: the bear chooses the moment only by what it knows of him. How
// he really moves and what he sees is read only to judge the hit.
// =====================================================================
public partial class BearHuntState
{
    private enum Burst { None, Going, Waiting, Showing, Charge, Passing, Looking }
    private enum Show { Dash, Leap, Slam }

    [Header("Bursts (part 2, p. 5.3)")]
    [Tooltip("Off - exactly part 1: it only runs around him.")]
    public bool useBursts = true;
    [Tooltip("The first burst: this long (s, random) after he slowed down.")]
    public Vector2 firstPause = new Vector2(3f, 8f);
    [Tooltip("Between bursts (s, random).")]
    public Vector2 burstPause = new Vector2(5f, 20f);
    [Tooltip("The chance of a long and completely silent pause...")]
    [Range(0f, 1f)] public float longPauseChance = 0.25f;
    [Tooltip("...this long (s, random).")]
    public Vector2 longPause = new Vector2(15f, 20f);
    [Tooltip("Bursts out only when he has walked (not run) at least this long (s).")]
    public float walkBefore = 4f;

    [Header("The lane (D-141, 27.12; D-142, 28.12)")]
    [Tooltip("Works out where he will be in this many seconds (between).")]
    public Vector2 aheadTime = new Vector2(5f, 9f);
    [Tooltip("It appears this far (m, between) from the place where he will be then.")]
    public Vector2 laneLength = new Vector2(30f, 35f);
    [Tooltip("At most this far (deg) from the way he looks: he sees it at once.")]
    public float viewAngle = 40f;
    [Tooltip("At least this much of the bear is seen all along the lane (0-1).")]
    [Range(0f, 1f)] public float laneSeen = 0.6f;
    [Tooltip("Waits there at most this long (s) after he should have come.")]
    public float laneWait = 4f;
    [Tooltip("Closer to him than this (m) it does not start: no time to react.")]
    public float showMin = 22f;
    [Tooltip("Slam: only from this far (m)...")]
    public float slamFrom = 30f;
    [Tooltip("...and at most this far off his course (deg).")]
    public float slamAngle = 25f;
    [Tooltip("The leap clip is made for about this speed (m/s): its paws go faster or slower with the bear.")]
    public float leapClipSpeed = 7f;

    [Header("The bull")]
    [Tooltip("The leap and the growl come this long (s) before the hit.")]
    public float lockTime = 1f;
    [Tooltip("A dash begun this long (s) before it appeared still counts.")]
    public float earlyDash = 0.5f;
    [Tooltip("Dodge: he turned at least this much (deg) from his own course...")]
    public float turnFromCourse = 35f;
    [Tooltip("...and runs at least this far (deg) from the direction to the bear.")]
    public float awayFromBear = 45f;
    [Tooltip("Dodge: he runs at least this long (s), or until it has passed.")]
    public float dashAtLeast = 0.5f;
    [Tooltip("Hit: this close (m) to the front of its body.")]
    public float hitDistance = 2f;
    [Tooltip("He saw the bear less than this (s) -> no hit, it runs past.")]
    public float seenAtLeast = 1f;
    [Tooltip("It flies past at least this far (m) from him.")]
    public float passBy = 2.5f;
    [Tooltip("Dodges in a row to the end, Good.")]
    public int dodgesToEnd = 3;
    [Tooltip("After it flew past it stands and looks (s, random).")]
    public Vector2 lookAfter = new Vector2(1f, 2f);

    [Header("He stands / runs at the bear (p. 6)")]
    [Tooltip("Stands this long (s) while the bear sees him -> it runs straight at him (only where he would see it coming).")]
    public float standHit = 2f;
    [Tooltip("...but not sooner than this (s) after a dodge.")]
    public float standAfterDodge = 3f;
    [Tooltip("Runs at the bear, outside a burst: came this much closer (m) -> attack for sure...")]
    public float runAtItBy = 8f;
    [Tooltip("...the bear is closer than this (m)...")]
    public float runAtItWithin = 20f;
    [Tooltip("...and he has seen it for this long (s).")]
    public float runAtItSeen = 1f;

    [Header("Tests")]
    [Tooltip("Big words in the Game view: BURST, DODGED 1/3, HIT: why (BearDebugHud).")]
    public bool showWords = true;

    private readonly BearPathReader path = new BearPathReader();
    private PlayerController controller;
    private BearThreatAnimator threatAnim;
    private bool Bursting => burst != Burst.None;
    private bool Committed => burst == Burst.Passing || (burst == Burst.Charge && fixedLine);    // it flies past: a brush is no hit

    private Burst burst;
    private float burstSince;               // this step began
    private float burstAt;                  // the next burst not before
    private bool burstScheduled;
    private float pausePlanned;
    private bool pauseSilent;
    private int burstNo;
    private int dodges;
    private float lastDodgeAt = -999f;
    private float ranLastAt = -999f;        // the bear saw him running
    private float standsFor;
    private float noPlaceLogAt;

    // The lane.
    private struct Lane { public Vector3 start, end; public float angle, length, seen, hidden, score; public bool open; }
    private Lane lane;                      // start - the bear, end - he
    private bool laneStands;                // he stands: it came round before his eyes (p. 6)
    private float waitFor;
    private float lookAgainAt;
    private float lastAngle = float.NaN;    // signed, of the last burst (NaN = none)
    private bool viaSide;                   // first round his side, then to the start
    private Vector3 sidePoint;

    // The burst that runs now.
    private Show showing;
    private int lastShow = -1;
    private bool slamming;
    private float ranOutFrom;
    private bool straight;                  // no lane was looked for: he stood
    private float chargeFrom;               // m
    private bool signalled;                 // it has appeared: he may dodge
    private bool leapt;                     // the last leap before the hit
    private bool leapShown;                 // the leap it appears with
    private bool leapPlaying;
    private float normalActionSpeed = 1f;
    private float passedFor;
    private Vector3 courseBefore;           // his course before that (zero = he stood)
    private Vector3 bearing;                // him -> the bear then
    private bool fixedLine;
    private bool byCover;                   // the line is fixed because he is not seen
    private bool byBlind;                   // ...because he has not seen the bear
    private Vector3 lineDirection;
    private Vector3 linePoint;
    private float fixedAt;
    private float dashFor;
    private float unseenFor;
    private float sawFor;                   // he saw the bear in this burst (s)
    private float sawInARow;                // he sees the bear without a break (s), always counted
    private float closest;
    private float lookFor;

    // How he really moves (for the dodge only).
    private Vector3 truePoint;
    private bool hasTruePoint;
    private Vector3 trueVelocity;
    private readonly Queue<KeyValuePair<float, Vector3>> courses = new Queue<KeyValuePair<float, Vector3>>();
    private float gainAtIt;
    private int lastRoar = -1;

    private void StartBursts()
    {
        burst = Burst.None;
        burstScheduled = false;
        burstNo = 0;
        dodges = 0;
        lastDodgeAt = -999f;
        ranLastAt = Time.time;              // it knows nothing of his walk yet
        standsFor = 0f;
        lastAngle = float.NaN;
        gainAtIt = 0f;
        hasTruePoint = false;
        fixedLine = false;
        signalled = false;
        slamming = false;
        laneStands = false;
        leapPlaying = false;
        noPlaceLogAt = 0f;
        sawInARow = 0f;
        trueVelocity = Vector3.zero;
        courses.Clear();
        path.Clear();
        controller = Knowledge.Player != null ? Knowledge.Player.GetComponentInParent<PlayerController>() : null;
        threatAnim = GetComponent<BearThreatAnimator>();
    }

    // ---------------------------------------------------------------
    // Every frame, before everything else: what he does.
    // ---------------------------------------------------------------
    private void ReadHim()
    {
        // The truth - to judge the hit.
        Vector3 now = Knowledge.Player.position;
        float dt = Time.deltaTime;
        if (hasTruePoint && dt > 0.0001f)
            trueVelocity = Vector3.Lerp(trueVelocity, Flat(now - truePoint) / dt, 1f - Mathf.Exp(-dt / 0.05f));
        truePoint = now;
        hasTruePoint = true;
        courses.Enqueue(new KeyValuePair<float, Vector3>(Time.time, trueVelocity));
        while (courses.Count > 1 && Time.time - courses.Peek().Key > earlyDash)
            courses.Dequeue();
        bool sees = playerSight == null || playerSight.VisibleShare > 0.15f;
        sawInARow = sees ? sawInARow + dt : 0f;
        if (signalled && sees)
            sawFor += dt;

        // What the bear sees.
        if (!Knowledge.IsSeeingPlayer)
            return;
        Vector3 seen = Flat(Knowledge.LastKnownVelocity);
        path.Add(Knowledge.LastKnownPosition, seen);
        if (seen.magnitude >= 5f)
            ranLastAt = Time.time;
        standsFor = seen.magnitude < 0.5f ? standsFor + dt : 0f;
    }

    // ---------------------------------------------------------------
    // The fork in Update. true = the burst moves the bear this frame.
    // ---------------------------------------------------------------
    private bool UpdateBursts(Vector3 player)
    {
        if (!useBursts)
            return false;

        bool free = burst == Burst.None || burst == Burst.Going || burst == Burst.Waiting;
        if ((free || burst == Burst.Looking) && RunsAtIt())
            return true;
        if (free && StandsInSight(player))
            return true;

        switch (burst)
        {
            case Burst.None:    return PlanBurst(player);
            case Burst.Going:   UpdateGoing(player); return burst != Burst.None;
            case Burst.Waiting: UpdateWaiting(player); return burst != Burst.None;
            case Burst.Showing: UpdateShowing(player); return true;
            case Burst.Charge:  UpdateCharge(player); return true;
            case Burst.Passing: UpdatePassing(); return true;
            default:            UpdateLooking(player); return burst != Burst.None;
        }
    }

    private void SetBurst(Burst next)
    {
        burst = next;
        burstSince = Time.time;
        repathAt = 0f;
    }

    private float InBurst => Time.time - burstSince;

    // p. 6: he stands in sight -> straight at him, if he would see it coming.
    private bool StandsInSight(Vector3 player)
    {
        if (standsFor < standHit || Knowledge.TimeSinceContact > 0.5f || Time.time - lastDodgeAt < standAfterDodge)
            return false;
        float distance = FlatDistance(transform.position, player);
        if (distance < 10f || !InHisView(player) || LaneSeen(transform.position, player) < laneSeen)
            return false;                                   // 28.12: he does not look its way - PlanBurst brings it round

        straight = true;
        lane = new Lane { start = transform.position, end = player, length = distance, seen = 1f };
        StartShowing(player, "he stands " + standsFor.ToString("F1") + " s in sight - straight at him");
        return true;
    }

    // ---------------------------------------------------------------
    // The pause, then the lane.
    // ---------------------------------------------------------------
    private void SchedulePause(bool first)
    {
        pauseSilent = !first && Random.value < longPauseChance;
        Vector2 range = first ? firstPause : pauseSilent ? longPause : burstPause;
        pausePlanned = Random.Range(range.x, range.y);
        burstAt = Time.time + pausePlanned;
        burstScheduled = true;
        Log("next burst in " + pausePlanned.ToString("F0") + " s" + (pauseSilent ? ", SILENT till then" : ""));
    }

    private const float PlanLead = 6f;      // s before the burst it starts to run there

    private bool PlanBurst(Vector3 player)
    {
        if (!show)
            return false;
        if (!burstScheduled)
            SchedulePause(true);
        if (pauseSilent)
            quiet = true;

        // Some seconds earlier: it has to run there. He stands - no pause (p. 6).
        bool stands = standsFor >= standHit && Time.time - lastDodgeAt >= standAfterDodge && Knowledge.PlayerLookDirection != Vector3.zero;
        if (Time.time < lookAgainAt || Knowledge.TimeSinceContact > 1.5f)
            return false;
        if (!stands && (Time.time < burstAt - PlanLead || Time.time - ranLastAt < 1.5f))
            return false;
        lookAgainAt = Time.time + 1f;

        if (!FindLane(player, stands, out string why))
        {
            if (Time.time >= noPlaceLogAt)
            {
                noPlaceLogAt = Time.time + 6f;
                Log("no burst: " + why + " - looks again every second");
            }
            return false;
        }

        straight = false;
        quiet = true;                                       // silence before the burst
        SetBurst(Burst.Going);
        Log((stands ? "he stands and does not look at it - runs round before his eyes" : path.Describe()) + "; LANE " + why);
        return true;
    }

    // ---------------------------------------------------------------
    // Where will he BE when the bear gets there? His direction and his pace,
    // 5-9 s ahead; the bear must be there before him. From where can it run
    // at him so that he sees it all the way? Rays from his eyes there - the
    // same rules as the eyes of both (LineOfSight).
    // ---------------------------------------------------------------
    private bool FindLane(Vector3 player, bool stands, out string why)
    {
        Vector3 course = stands ? Knowledge.PlayerLookDirection : path.Direction.sqrMagnitude > 0.01f ? path.Direction : heading;
        float speed = stands ? 0f : HisPace();
        float side = Vector3.SignedAngle(course, Flat(transform.position - player), Vector3.up) >= 0f ? 1f : -1f;

        bool found = false;
        int tried = 0, late = 0, dark = 0;
        float bestNeed = 0f, bestTime = 0f;
        Lane best = new Lane { score = float.NegativeInfinity };
        int times = stands ? 1 : 5;
        for (int t = 0; t < times; t++)
        {
            float seconds = stands ? 0f : Mathf.Lerp(aheadTime.x, aheadTime.y, t / 4f);
            if (!NavMesh.SamplePosition(player + course * speed * seconds, out NavMeshHit there, 5f, NavMesh.AllAreas))
                continue;
            bool open = Openness(there.position) >= 0.6f;

            for (int i = 0; i < 7; i++)
            {
                float angle = Mathf.Clamp(Mathf.Lerp(-viewAngle, viewAngle, i / 6f) * 0.9f + Random.Range(-4f, 4f), -viewAngle, viewAngle);
                if (!float.IsNaN(lastAngle) && Mathf.Abs(angle - lastAngle) < 15f)
                    continue;                               // not the same way twice in a row
                Vector3 direction = Quaternion.Euler(0f, angle, 0f) * course;
                if (!NavMesh.SamplePosition(there.position + direction * Random.Range(laneLength.x, laneLength.y), out NavMeshHit hit, 5f, NavMesh.AllAreas))
                    continue;
                float length = FlatDistance(hit.position, there.position);
                if (length < laneLength.x - 4f)
                    continue;
                tried++;

                // There before him? Round him, not past him.
                float way = WayTo(player, hit.position, course, out bool round, out Vector3 via);
                if (!stands && TimeToRun(way) + 0.5f > seconds)
                {
                    late++;
                    continue;
                }
                float seen = LaneSeen(hit.position, there.position);
                if (seen < laneSeen)
                {
                    dark++;
                    continue;
                }
                float hidden = 1f - SeenFrom(there.position, hit.position + Vector3.up * 1.1f);
                float score = seen + 0.6f * hidden + Random.Range(0f, 0.5f) - way * 0.008f - 0.2f * Mathf.Abs(angle) / viewAngle;
                if (Mathf.Sign(angle) != side && !open && CrossesInSight(player, hit.position))
                    score -= 1f;                            // he would watch it cross his way
                if (score <= best.score)
                    continue;

                // The real way: round trees and rocks it is longer than a straight line.
                float real = round ? RealWay(transform.position, via) + RealWay(via, hit.position) : RealWay(transform.position, hit.position);
                float need = TimeToRun(real) + 0.5f;
                if (float.IsInfinity(real) || (!stands && need > seconds))
                {
                    late++;
                    continue;
                }
                found = true;
                viaSide = round;
                sidePoint = via;
                bestNeed = need;
                bestTime = seconds;
                best = new Lane { start = hit.position, end = there.position, angle = angle, length = length, seen = seen, hidden = hidden, open = open, score = score };
            }
        }

        if (!found)
        {
            why = tried == 0 ? "no ground to run on ahead of him"
                : dark >= late ? "DENSE - no open lane ahead of him (" + dark + " of " + tried + " hidden, " + late + " too far)"
                : "cannot get ahead of him in time (" + late + " of " + tried + ", " + dark + " hidden; he " + speed.ToString("F1") + " m/s)";
            return false;
        }
        lane = best;
        laneStands = stands;
        repathAt = 0f;
        why = lane.length.ToString("F0") + " m long, " + Mathf.Abs(lane.angle).ToString("F0") + " deg to his " + (lane.angle > 0f ? "right" : "left") +
              ", seen " + Mathf.RoundToInt(lane.seen * 100f) + "%, its start hidden " + Mathf.RoundToInt(lane.hidden * 100f) + "%" + (lane.open ? ", OPEN ground" : "") +
              (stands ? "" : "; he goes " + speed.ToString("F1") + " m/s, will be " + FlatDistance(player, lane.end).ToString("F0") + " m further in " + bestTime.ToString("F0") + " s") +
              "; the bear: " + FlatDistance(transform.position, lane.start).ToString("F0") + " m to go, " + bestNeed.ToString("F1") + " s";
        return true;
    }

    // How fast he goes, as the bear judges it: now and on average (~3 s).
    private float HisPace()
    {
        float now = Flat(Knowledge.LastKnownVelocity).magnitude;
        return Mathf.Clamp(path.Pace > 0.1f ? (now + path.Pace) * 0.5f : now, 1.5f, 8f);
    }

    // How long (s) the bear needs for this way: it picks up speed first (speedUp).
    private float TimeToRun(float metres)
    {
        if (speedUp <= 0f)
            return metres / topSpeed + 0.5f;
        float from = Mathf.Min(Movement.CurrentSpeed, topSpeed);
        float upTime = (topSpeed - from) / speedUp;
        float upWay = (from + topSpeed) * 0.5f * upTime;
        if (metres >= upWay)
            return upTime + (metres - upWay) / topSpeed;
        return (Mathf.Sqrt(from * from + 2f * speedUp * metres) - from) / speedUp;
    }

    private float RealWay(Vector3 from, Vector3 to)
    {
        if (realPath == null)
            realPath = new NavMeshPath();
        if (!NavMesh.CalculatePath(OnMesh(from), OnMesh(to), NavMesh.AllAreas, realPath) || realPath.status != NavMeshPathStatus.PathComplete)
            return float.PositiveInfinity;
        Vector3[] corners = realPath.corners;
        float way = 0f;
        for (int i = 1; i < corners.Length; i++)
            way += FlatDistance(corners[i - 1], corners[i]);
        return way;
    }
    private NavMeshPath realPath;

    // Does he look its way now? The bear sees where his face is turned.
    private bool InHisView(Vector3 player)
    {
        Vector3 look = Knowledge.PlayerLookDirection;
        return Knowledge.IsSeeingPlayer && look != Vector3.zero && Vector3.Angle(look, Flat(transform.position - player)) <= viewAngle;
    }

    // He walks and the bear is beside or behind him: too late for a burst.
    private bool HePassedIt(Vector3 player)
    {
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        return velocity.magnitude > 0.5f && Vector3.Angle(velocity, Flat(transform.position - player)) > 75f;
    }

    // How well he sees the bear along the way from "start" to him: the worst
    // of three points, the last quarter of the way is not asked.
    private float LaneSeen(Vector3 start, Vector3 his)
    {
        his = OnMesh(his);                                  // the ground under him, not the middle of his body
        float worst = 1f;
        for (int i = 0; i < 3; i++)
        {
            Vector3 point = Vector3.Lerp(start, his, 0.15f + 0.25f * i);
            if (NavMesh.SamplePosition(point, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                point = hit.position;
            worst = Mathf.Min(worst, SeenFrom(his, point + Vector3.up * 1.1f));
        }
        return worst;
    }

    // 0-1: how open it is around a place (8 ways, 20 m).
    private float Openness(Vector3 place)
    {
        int clear = 0;
        for (int i = 0; i < 8; i++)
        {
            Vector3 point = place + Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward * 20f;
            if (NavMesh.SamplePosition(point, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                point = hit.position;
            if (SeenFrom(place, point + Vector3.up * 1.1f) >= 0.5f)
                clear++;
        }
        return clear / 8f;
    }

    // Straight there - or first past his side, if the straight way comes near him.
    private float WayTo(Vector3 player, Vector3 to, Vector3 course, out bool round, out Vector3 via)
    {
        round = TooNear(transform.position, to, player);
        via = to;
        if (!round)
            return FlatDistance(transform.position, to);
        Vector3 across = Vector3.Cross(Vector3.up, course);
        if (Vector3.Dot(across, transform.position - player) < 0f)
            across = -across;                               // the side it is on
        via = player + across * 17f + course * 10f;
        return FlatDistance(transform.position, via) + FlatDistance(via, to);
    }

    private static bool TooNear(Vector3 from, Vector3 to, Vector3 player)
    {
        Vector3 way = Flat(to - from);
        float t = way.sqrMagnitude > 0.01f ? Mathf.Clamp01(Vector3.Dot(Flat(player - from), way) / way.sqrMagnitude) : 0f;
        return t > 0.05f && FlatDistance(from + way * t, player) < 12f;
    }

    // The last half of the way there: does he see it from where he is now?
    private bool CrossesInSight(Vector3 player, Vector3 to)
    {
        Vector3 his = OnMesh(player);
        for (int i = 1; i <= 3; i++)
            if (SeenFrom(his, Vector3.Lerp(transform.position, to, 0.4f + 0.2f * i) + Vector3.up * 1.1f) > 0.3f)
                return true;
        return false;
    }

    // How well a point is seen from his eyes there (0-1), the shared rules.
    private float SeenFrom(Vector3 his, Vector3 point)
    {
        if (vision == null)
            return 1f;
        return LineOfSight.PointVisibility(his + Vector3.up * 1.6f, point, transform, Knowledge.Player, vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
    }

    private void UpdateGoing(Vector3 player)
    {
        Vector3 to = viaSide ? sidePoint : lane.start;
        float left = FlatDistance(transform.position, to);
        SetPace(viaSide ? 99f : left, false);
        GoTo(to);

        if (viaSide && (left <= 4f || !TooNear(transform.position, lane.start, player)))
        {
            viaSide = false;
            repathAt = 0f;
            return;
        }
        if (!viaSide && (left <= 2f || Movement.HasReachedDestination()))
        {
            Movement.Stop();
            waitFor = laneWait + (laneStands ? 0f : Mathf.Min(6f, Mathf.Max(0f, FlatDistance(player, transform.position) - lane.length) / HisPace()));
            SetBurst(Burst.Waiting);
            return;
        }

        // Every second again: his way and his pace. By the time it is there he
        // may be somewhere else - or almost at that very place.
        if (Time.time >= lookAgainAt)
        {
            lookAgainAt = Time.time + 1f;
            string wrong = Knowledge.TimeSinceContact < 1f ? WrongLane(player) : null;
            if (wrong != null)
            {
                bool stands = standsFor >= standHit && Knowledge.PlayerLookDirection != Vector3.zero;
                if (!FindLane(player, stands, out string why))
                {
                    GiveUp(wrong + ", no lane there", player);
                    return;
                }
                Log(wrong + " -> a new LANE " + why);
            }
        }
        if (InBurst > 12f)
            GiveUp("did not get there in 12 s", player);
        else if (Knowledge.TimeSinceContact > 4f)
            GiveUp("lost contact on the way", player);
    }

    // Is the lane still right for him? null = yes.
    private string WrongLane(Vector3 player)
    {
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        if (laneStands)
            return velocity.magnitude > 1f ? "he goes on" : null;
        if (!StillComes(player))
            return "he went another way";
        float left = viaSide ? FlatDistance(transform.position, sidePoint) + FlatDistance(sidePoint, lane.start) : FlatDistance(transform.position, lane.start);
        Vector3 his = velocity.magnitude > 0.5f ? player + velocity.normalized * HisPace() * TimeToRun(left) : player;
        float gap = FlatDistance(his, lane.start);
        return gap < showMin ? "too late: he would be " + gap.ToString("F0") + " m from it (goes " + HisPace().ToString("F1") + " m/s)" : null;
    }

    // His course still leads to the open place (or he is there already).
    private bool StillComes(Vector3 player)
    {
        Vector3 to = Flat(lane.end - player);
        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        return to.magnitude < 6f || velocity.magnitude < 0.5f || Vector3.Angle(velocity, to) < 35f;
    }

    private void UpdateWaiting(Vector3 player)
    {
        Movement.FaceTowards(player, 240f);
        float distance = FlatDistance(transform.position, player);

        bool ready = laneStands ? Time.time - ranLastAt >= 0.5f : Time.time - ranLastAt >= walkBefore && Time.time >= burstAt;

        if (distance < showMin && !laneStands)
            GiveUp("he is only " + distance.ToString("F0") + " m away - no time to react", player);
        else if (HePassedIt(player))
            GiveUp("the bear is beside or behind him", player);
        else if (InBurst > waitFor)
            GiveUp("waited " + waitFor.ToString("F0") + " s - " + (InHisView(player) ? "he did not come out" : "he does not look its way"), player);
        else if (!laneStands && !StillComes(player))
            GiveUp("he went another way", player);
        else if (ready && distance <= lane.length + 3f && InHisView(player) && LaneSeen(transform.position, player) >= laneSeen)
            StartShowing(player, laneStands ? "he stands" : "the pause was " + pausePlanned.ToString("F0") + " s, " + Mathf.Abs(lane.angle).ToString("F0") + " deg to his " + (lane.angle > 0f ? "right" : "left"));
    }

    // Not now: back to the circle, tries again soon.
    private void GiveUp(string why, Vector3 player)
    {
        Log("no burst: " + why);
        burst = Burst.None;
        quiet = pauseSilent;
        burstAt = Mathf.Max(burstAt, Time.time + 2f);
        TakeSlot(AngleNow(player) >= 0f ? Slot.Left : Slot.Right, player, quiet);
    }

    // ---------------------------------------------------------------
    // It appears. From here he may dodge.
    // ---------------------------------------------------------------
    private void StartShowing(Vector3 player, string why)
    {
        burstNo++;
        chargeFrom = FlatDistance(transform.position, player);
        signalled = true;
        leapt = false;
        leapShown = false;
        passedFor = 0f;
        fixedLine = false;
        byCover = false;
        byBlind = false;
        dashFor = 0f;
        unseenFor = 0f;
        sawFor = 0f;
        closest = 999f;
        ranOutFrom = chargeFrom;
        slamming = false;
        quiet = false;
        sprinting = false;
        pauseSilent = false;
        nextGrowl = Time.time + 5f;                         // no other growl may sound like the signal
        courseBefore = courses.Count > 0 ? courses.Peek().Value : trueVelocity;
        if (courseBefore.magnitude < 0.5f)
            courseBefore = Vector3.zero;
        bearing = Flat(transform.position - Knowledge.Player.position).normalized;

        // One of three, not the same twice. The slam needs room: ~4 s on the spot,
        // he walks on ~15 m - only from afar and nearly head-on.
        Vector3 ahead = courseBefore != Vector3.zero ? courseBefore : Knowledge.PlayerLookDirection;
        bool slamFits = chargeFrom >= slamFrom && Vector3.Angle(ahead, bearing) <= slamAngle;
        int kinds = slamFits && display != null ? 3 : 2;
        int pick = Random.Range(0, kinds);
        if (pick == lastShow)
            pick = (pick + 1) % kinds;
        lastShow = pick;
        showing = (Show)pick;

        SetBurst(Burst.Showing);
        brokeOutNow = true;                                 // at full loudness
        PlayBrush();
        brokeOutNow = false;
        PlayAt(Pick(display != null ? display.huffClips : null), 1f, 1f);
        Play(showing == Show.Dash ? BearThreatAnimator.BurstStart : null);     // Leap - when it runs (UpdateCharge)
        Log("BURST #" + burstNo + " (" + showing + ") from " + chargeFrom.ToString("F0") + " m, he sees " + SeenNow() + ", " + Vector3.Angle(Knowledge.PlayerLookDirection, bearing).ToString("F0") + " deg from his look: " + why);
        Say("ВИЛІТ!");
    }

    private void UpdateShowing(Vector3 player)
    {
        TrackDash(Knowledge.Player.position, FrontDistance(Knowledge.Player.position));

        // Dash and Leap: it runs at once.
        if (showing != Show.Slam)
        {
            SetBurst(Burst.Charge);
            return;
        }

        // Slam: out into the open, stops, slams; then the charge.
        if (!slamming)
        {
            Pace(runSpeed);
            RunTo(player);
            bool seen = playerSight == null || playerSight.VisibleShare > 0.3f;
            float ran = ranOutFrom - FlatDistance(transform.position, player);
            if ((seen && ran >= 3f) || ran >= 9f || InBurst > 1.5f)
            {
                slamming = true;
                Movement.Stop();
                display.Slam(FlatDistance(transform.position, player));
                burstSince = Time.time;
            }
            return;
        }

        Movement.FaceTowards(player, 200f);
        if (InBurst < 0.4f || (display.IsBusy && InBurst < 5f))
            return;
        display.Stop();
        if (fixedLine && !byBlind)
        {
            Dodged("turned away while it slammed");         // it scared him off - no need to run
            return;
        }
        fixedLine = false;
        if (HePassedIt(player))
        {
            Log("BURST #" + burstNo + " (Slam) -> CANCELLED: he walked past it meanwhile - does not run after him from behind");
            Say("ПОВЗ: ведмідь лишився позаду");
            EndBurst();
            return;
        }
        SetBurst(Burst.Charge);
    }

    private void UpdateCharge(Vector3 player)
    {
        Vector3 him = Knowledge.Player.position;
        float front = FrontDistance(him);
        closest = Mathf.Min(closest, front);
        TrackDash(him, front);

        if (showing == Show.Leap && !leapShown && Movement.CurrentSpeed >= 5f)
        {
            leapShown = true;                               // paws up - on the run, not from standing
            PlayLeap();
        }
        if (!leapt && TimeToHit(front) <= lockTime)
        {
            leapt = true;                                   // the last moment: a leap with the paws, a growl
            if (!leapPlaying)
                PlayLeap();
            PlayAt(Pick(display != null ? display.growlClips : null), 1f, 1.1f);
        }

        // It fell behind him and he has not seen it: no running after him (D-142).
        passedFor = !fixedLine && sawFor < seenAtLeast * 0.5f && HePassedIt(player) ? passedFor + Time.deltaTime : 0f;
        if (passedFor > 0.3f)
        {
            Log("BURST #" + burstNo + " (" + showing + ") -> CANCELLED: the bear is behind him and he has not seen it");
            Say("ПОВЗ: ведмідь лишився позаду");
            EndBurst();
            return;
        }

        // He has not seen it: no hit out of nowhere.
        if (!fixedLine && front <= 8f && sawFor < seenAtLeast * 0.5f)
            FixLine(him, false, true);

        if (fixedLine)
        {
            Pace(runSpeed);
            RunTo(linePoint + lineDirection * 8f);
            if (HasPassed())
            {
                if (byBlind)
                    RanPast();
                else
                    Dodged(byCover ? "not seen - cover" : "ran aside " + dashFor.ToString("F1") + " s");
            }
            return;
        }

        // Straight at him; a man who runs straight on is caught up at a sprint.
        bool runs = trueVelocity.magnitude > 6f;
        Pace(runs ? topSpeed : runSpeed);
        Vector3 target = Knowledge.TimeSinceContact < 0.5f ? him + trueVelocity * Mathf.Clamp(front / runSpeed, 0f, 0.5f) : player;
        // A little beyond him, so the agent does not brake in front of him.
        RunTo(target + Flat(target - transform.position).normalized * 3f);

        bool unseen = unseenFor > 0f;
        if (!unseen && (front <= hitDistance || BodyDistance() <= contactDistance))
        {
            if (sawFor < seenAtLeast)
                FixLine(him, false, true);
            else
                Hit(front);
            return;
        }
        if (unseen && Knowledge.TimeSinceContact > 0.5f && FlatDistance(transform.position, player) < 3f)
        {
            Log("BURST #" + burstNo + " -> he is gone from where the bear ran to, closest " + closest.ToString("F1") + " m - no hit, no dodge");
            Say("ПОВЗ: ведмідь тебе загубив");
            EndBurst();
            return;
        }
        if (InBurst > 7f)
        {
            Log("BURST #" + burstNo + " -> ran out after 7 s, closest " + closest.ToString("F1") + " m - no hit, no dodge");
            Say("ПОВЗ");
            EndBurst();
        }
    }

    // D-140: does he run aside? Fixes the line, or frees it if he gave up too soon.
    private void TrackDash(Vector3 him, float front)
    {
        bool unseen = CannotSeeHimAtAll(him);
        unseenFor = unseen ? unseenFor + Time.deltaTime : 0f;
        bool dash = IsDash();
        if (dash)
            dashFor += Time.deltaTime;

        if (!fixedLine && dash)
            FixLine(him, false, false);
        else if (!fixedLine && unseenFor >= 0.25f && front <= 8f)
            FixLine(him, true, false);
        else if (fixedLine && !byCover && !byBlind && !dash && dashFor < dashAtLeast && !HasPassed())
        {
            fixedLine = false;                              // he stopped running too soon
            Log("he ran only " + dashFor.ToString("F1") + " s - it turns after him again");
        }
        else if (fixedLine && byCover && !unseen && !HasPassed())
            fixedLine = false;                              // he looked out
    }

    private float TimeToHit(float front)
    {
        Vector3 toHim = Flat(Knowledge.Player.position - transform.position).normalized;
        float closing = Mathf.Max(Movement.CurrentSpeed, runSpeed * 0.7f) - Vector3.Dot(trueVelocity, toHim);
        return closing > 0.5f ? Mathf.Max(0f, front - hitDistance) / closing : 99f;
    }

    // He runs (W+Shift), turned enough from his own course and not toward the bear.
    private bool IsDash()
    {
        bool runs = controller != null ? controller.IsRunning : trueVelocity.magnitude > 6f;
        if (!runs || trueVelocity.magnitude < 3f)
            return false;
        float turned = courseBefore == Vector3.zero ? 180f : Vector3.Angle(courseBefore, trueVelocity);
        return turned >= turnFromCourse && Vector3.Angle(bearing, trueVelocity) >= awayFromBear;
    }

    // It flies past: a line through a point passBy m behind his back
    // (he does not run - passBy m to the side of him).
    private void FixLine(Vector3 him, bool cover, bool blindToIt)
    {
        fixedLine = true;
        byCover = cover;
        byBlind = blindToIt;
        fixedAt = Time.time;
        repathAt = 0f;
        Vector3 toBear = Flat(transform.position - him).normalized;
        Vector3 aside = Vector3.Cross(Vector3.up, toBear);
        if (trueVelocity.magnitude > 0.5f && Vector3.Dot(aside, trueVelocity) > 0f)
            aside = -aside;                                 // not where he goes
        linePoint = cover || blindToIt ? him + aside * (passBy + 1f) : him - trueVelocity.normalized * passBy;
        lineDirection = Flat(linePoint - transform.position);
        lineDirection = lineDirection.sqrMagnitude > 0.25f ? lineDirection.normalized : Flat(transform.forward).normalized;
    }

    private bool HasPassed()
    {
        return Vector3.Dot(Flat(linePoint - transform.position), lineDirection) <= 0f || Time.time - fixedAt > 5f;
    }

    private void Dodged(string how)
    {
        dodges++;
        lastDodgeAt = Time.time;
        noBurstSince = Time.time;
        lastAngle = straight ? float.NaN : lane.angle;
        Log("BURST #" + burstNo + " (" + showing + ") from " + chargeFrom.ToString("F0") + " m -> DODGED (" + how + "), saw it " + sawFor.ToString("F1") + " s, closest " +
            closest.ToString("F1") + " m, " + dodges + "/" + dodgesToEnd);
        Say("УХИЛ " + dodges + "/" + dodgesToEnd);

        if (dodges >= dodgesToEnd)
        {
            burst = Burst.None;
            signalled = false;
            CutAnimation();
            StartSlipAway(Knowledge.LastKnownPosition, dodges + " dodges - he is not an easy prey");
            return;
        }
        SetBurst(Burst.Passing);
        CutAnimation();
    }

    // He never saw it: past him, nothing is counted.
    private void RanPast()
    {
        Log("BURST #" + burstNo + " (" + showing + ") -> RAN PAST: he saw it only " + sawFor.ToString("F1") + " s - no hit, no dodge, closest " + closest.ToString("F1") + " m");
        Say("ПОВЗ: ти не бачив ведмедя");
        lastDodgeAt = Time.time;
        SetBurst(Burst.Passing);
        CutAnimation();
    }

    // Brakes hard (~1 g, D-78): a few metres more.
    private void UpdatePassing()
    {
        float speed = Mathf.Max(0f, Movement.CurrentSpeed - 10f * Time.deltaTime);
        Movement.LimitSpeed(speed);
        if (speed > 1f && InBurst < 2f)
            return;
        Movement.Stop();
        lookFor = Random.Range(lookAfter.x, lookAfter.y);
        SetBurst(Burst.Looking);
    }

    private void UpdateLooking(Vector3 player)
    {
        Movement.FaceTowards(player, 200f);
        if (InBurst >= lookFor)
            EndBurst();
    }

    private void EndBurst()
    {
        burst = Burst.None;
        fixedLine = false;
        signalled = false;
        CutAnimation();
        show = true;
        noBurstSince = Time.time;
        standsFor = 0f;
        SchedulePause(false);
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        TakeSlot(AngleNow(player) >= 0f ? Slot.Left : Slot.Right, player, pauseSilent);
    }

    // The placeholder attack of the chase, as after a contact.
    private void Hit(float front)
    {
        string why, words;
        float turned = courseBefore == Vector3.zero ? 0f : Vector3.Angle(courseBefore, trueVelocity);
        if (trueVelocity.magnitude < 0.5f)
        {
            why = "he stood";
            words = "стояв";
        }
        else if (dashFor > 0f)
        {
            why = "ran aside only " + dashFor.ToString("F1") + " s";
            words = "біг убік замало";
        }
        else if (trueVelocity.magnitude > 6f)
        {
            why = "he ran, but turned " + turned.ToString("F0") + " deg, " + Vector3.Angle(bearing, trueVelocity).ToString("F0") + " deg from the bear";
            words = "біг, але не звернув";
        }
        else
        {
            why = "he walked (" + trueVelocity.magnitude.ToString("F1") + " m/s)";
            words = "ішов, а не біг";
        }
        Log("BURST #" + burstNo + " (" + showing + ") from " + chargeFrom.ToString("F0") + " m -> HIT at " + front.ToString("F1") + " m: " + why +
            ", saw it " + sawFor.ToString("F1") + " s; dodges " + dodges + "/" + dodgesToEnd);
        Say("УДАР: " + words);
        AttackNow("HIT", "the hunt - burst #" + burstNo);
    }

    private void AttackNow(string end, string why)
    {
        burst = Burst.None;
        fixedLine = false;
        signalled = false;
        CutAnimation();
        End(end + " -> attack");
        if (chase == null)
            return;
        chase.Prepare(0f, why);
        ChangeState(BearState.Chase);
    }

    // ---------------------------------------------------------------
    // p. 6: he sees the bear and runs AT it -> an attack for sure.
    // ---------------------------------------------------------------
    private bool RunsAtIt()
    {
        Vector3 toBear = Flat(transform.position - Knowledge.Player.position);
        bool runs = controller != null ? controller.IsRunning : trueVelocity.magnitude > 6f;

        if (!runs || sawInARow <= 0f || toBear.magnitude > runAtItWithin || Vector3.Angle(trueVelocity, toBear) > 45f || Knowledge.TimeSinceContact > 1f)
        {
            gainAtIt = Mathf.Max(0f, gainAtIt - 4f * Time.deltaTime);
            return false;
        }
        gainAtIt += Vector3.Dot(trueVelocity, toBear.normalized) * Time.deltaTime;
        if (gainAtIt < runAtItBy || sawInARow < runAtItSeen)
            return false;

        Log("HE RAN AT THE BEAR (" + gainAtIt.ToString("F1") + " m closer, " + toBear.magnitude.ToString("F0") + " m left, saw it " + sawInARow.ToString("F1") + " s) -> death (p. 6)");
        Say("УДАР: побіг на ведмедя");
        AttackNow("ran at the bear", "the hunt - he ran at the bear (death even on Good)");
        return true;
    }

    // ---------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------
    // Clips of the Threat group; without them (the tool was not run) - only the run.
    private void Play(string action)
    {
        if (action != null && threatAnim != null)
            threatAnim.Play(action);
    }

    // The leap clip fits ~leapClipSpeed; test 28.12: at 12 m/s the paws slid
    // 73-91%. While it plays, its speed follows the bear's (KeepPaws, every frame).
    private void PlayLeap()
    {
        if (threatAnim == null)
            return;
        if (!leapPlaying)
            normalActionSpeed = threatAnim.actionSpeed;
        leapPlaying = true;
        Play(BearThreatAnimator.BurstLeap);
    }

    private void KeepPaws()
    {
        if (!leapPlaying)
            return;
        if (threatAnim.IsBusy)
            threatAnim.actionSpeed = Mathf.Clamp(Movement.CurrentSpeed / leapClipSpeed, 0.8f, 1.6f);
        else
            RestorePaws();
    }

    private void RestorePaws()
    {
        if (leapPlaying && threatAnim != null)
            threatAnim.actionSpeed = normalActionSpeed;
        leapPlaying = false;
    }

    private void CutAnimation()
    {
        RestorePaws();
        if (threatAnim != null)
            threatAnim.ToLocomotion(true);
    }

    private void Say(string words)
    {
        if (showWords)
            BearDebugHud.Banner(words, 2.5f);
    }

    private string SeenNow()
    {
        return playerSight != null ? Mathf.RoundToInt(playerSight.VisibleShare * 100f) + "% of it" : "?";
    }

    // Not the same break-out roar twice in a row.
    private AudioClip NextRoar(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0)
            return null;
        int pick = Random.Range(0, clips.Length);
        if (pick == lastRoar)
            pick = (pick + 1) % clips.Length;
        lastRoar = pick;
        return clips[pick];
    }

    // From the front end of its fixed-shape body (D-120).
    private float FrontDistance(Vector3 him)
    {
        float ahead = bodyPoints != null && bodyPoints.Active ? bodyPoints.FixedFront : 0f;
        return FlatDistance(transform.position + Flat(transform.forward).normalized * ahead, him);
    }

    // Not one point of him is seen from the bear's eyes: a trunk, a rock, thick bushes.
    private bool CannotSeeHimAtAll(Vector3 him)
    {
        if (vision == null)
            return false;
        Vector3 eye = vision.eyes != null ? vision.eyes.position : transform.position + Vector3.up * vision.eyeHeight;
        Vector3 across = Vector3.Cross(Vector3.up, Flat(him - eye).normalized) * 0.3f;
        float feet = him.y;
        float top = 1.6f;
        CharacterController body = Knowledge.Player.GetComponentInChildren<CharacterController>();
        if (body != null)
        {
            feet = body.bounds.min.y;
            top = body.bounds.size.y * 0.9f;
        }
        Vector3 ground = new Vector3(him.x, feet, him.z);
        return Hidden(eye, ground + Vector3.up * 0.3f) && Hidden(eye, ground + Vector3.up * top) &&
               Hidden(eye, ground + Vector3.up * (top * 0.6f)) && Hidden(eye, ground + Vector3.up * (top * 0.75f) + across) &&
               Hidden(eye, ground + Vector3.up * (top * 0.75f) - across);
    }

    private bool Hidden(Vector3 eye, Vector3 point)
    {
        return LineOfSight.PointVisibility(eye, point, Knowledge.Player, transform, vision.blockingLayers, vision.foliageLayers, vision.foliageBlock) < 0.05f;
    }

    // Ten times a second: a new path every frame would make the agent stutter.
    private void RunTo(Vector3 point)
    {
        if (Time.time < repathAt)
            return;
        repathAt = Time.time + 0.1f;
        goal = OnMesh(point);
        Movement.MoveTo(goal);
    }

    private static Vector3 OnMesh(Vector3 point)
    {
        return NavMesh.SamplePosition(point, out NavMeshHit hit, 6f, NavMesh.AllAreas) ? hit.position : point;
    }

    // Selected bear in Play: green - the lane it runs to.
    private void DrawLane()
    {
        if (burst == Burst.None || straight)
            return;
        Gizmos.color = Color.green;
        Gizmos.DrawLine(lane.start + Vector3.up, lane.end + Vector3.up);
        Gizmos.DrawWireSphere(lane.start + Vector3.up, 1f);
    }
}
