using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearChaseState - mode Knows, the player runs away
// (canon 03: "the player runs from the bear -> chase").
// Started by Tracking (the bear SEES the player moving away faster than
// chaseStartSpeed) or by a pattern (D-52) - the pattern calls Prepare()
// right before switching here.
//
// 1. Runs at chaseSpeed (a bit faster than the player's run, 8 m/s):
//    in the open you cannot outrun the bear - only cover and silence help.
// 2. Target (04, sections 19 and 21 - Direct Pursuit):
//    sees the player  -> the point where he will be in predictionTime;
//    does not see him -> the last known point from BearKnowledge
//                        (by ear it is only an area, D-20).
// 3. Chase from Tracking (as before): caught up -> stops, faces the
//    player, logs it (no attack yet). Seen slower than calmSpeed for
//    calmTime -> back to Tracking.
// 4. Chase from a pattern (D-52) ends only one of two ways - the
//    decision is made, it does not calm down:
//    - MERCY (chance by mood, given by the pattern): once the muzzle is
//      within mercyWindow, after a random mercyDelay (or at once at
//      mercyDistance) the bear veers off into the forest and lets the
//      player go (BearKnowledge.Release -> patrol);
//    - ATTACK: caught up -> log ATTACK (placeholder: there is no attack
//      yet), stands attackHold seconds, then lets the player go.
//    It loses the player after patternLoseContactTime without sight and
//    sound (not 3 s: 10.11 it gave up when he flashed behind a tree).
// 5. CONTACT (25.11): in any chase, when the bear physically runs into
//    the player (body line within contactDistance: he stopped dead, it
//    was veering off to spare him) - every decision is cancelled and it
//    ATTACKS. It never runs through him and on into the forest.
// Losing the player is decided by BearKnowledge (D-20) -> BearBrain ->
// SearchLastKnown, in both cases.
// =====================================================================
public class BearChaseState : BearStateBehaviour
{
    public override BearState Id => BearState.Chase;

    [Header("Speed")]
    [Tooltip("Chase speed, m/s. The player runs 8.")]
    public float chaseSpeed = 9.5f;

    [Header("Target")]
    [Tooltip("Run to where the player will be in this many seconds (only while seeing him).")]
    public float predictionTime = 0.6f;
    [Tooltip("How often the target is updated (s).")]
    public float repathInterval = 0.2f;

    [Header("Caught up")]
    [Tooltip("The bear stops this close (m, from the muzzle - BearBodyPoints, 13.11). From Tracking it waits; from a pattern - ATTACK (placeholder).")]
    public float catchDistance = 2f;
    public float turnSpeed = 360f;          // deg/s when facing the player in place

    [Header("Braking (25.11)")]
    [Tooltip("How hard it brakes, m/s2. 10 = about 1 g - a heavy animal on soil (9.5 m/s -> 0 in ~1 s, ~4.5 m). It starts braking early, so it stops about catchDistance from him; he stops suddenly - it may still run into him.")]
    public float brakeDeceleration = 10f;

    [Header("Contact (25.11)")]
    [Tooltip("Ran into him (m, from the body line muzzle -> rear: in front = from the muzzle, from the side = the flank touches him). Any decision is cancelled - mercy, waiting at catchDistance - it ATTACKS. Touch: it does not need to see him.")]
    public float contactDistance = 1f;

    [Header("End of chase (from Tracking)")]
    [Tooltip("The player is seen moving slower than this (m/s)...")]
    public float calmSpeed = 5f;
    [Tooltip("...for this many seconds -> back to Tracking.")]
    public float calmTime = 1.5f;

    [Header("Chase from a pattern (D-52)")]
    [Tooltip("Mercy countdown starts only when the muzzle is this close (m): it always veers off on his heels, not from afar (13.11).")]
    public float mercyWindow = 10f;
    [Tooltip("...then mercy comes after a random delay in this range (s)...")]
    public Vector2 mercyDelay = new Vector2(1f, 3f);
    [Tooltip("...or earlier, when the bear gets this close (m, from the muzzle).")]
    public float mercyDistance = 5f;
    [Tooltip("Mercy: the bear runs this far from the player (m), to its side, into the forest.")]
    public Vector2 mercyRunDistance = new Vector2(25f, 35f);
    [Tooltip("Mercy (29.11): first it steps this far (m, random) SIDEWAYS - square to the line to him - so the veer never runs through him; then into the forest.")]
    public Vector2 mercySideStep = new Vector2(5f, 7f);
    [Tooltip("Room to veer off (29.11): the NavMesh path sideways and on may be at most this many times longer than straight - else it is a wall, no bluff, attack.")]
    public float veerDetour = 1.6f;
    [Tooltip("27.12: the points aside are taken at the real height of the ground (a gentle slope is not a wall) and room at ANY of the distances below is enough. Off - exactly as before 27.12: at the bear's own height, 20 m only.")]
    public bool veerOnGround = true;
    [Tooltip("Room to run into the forest after the step aside (m): the first distance that is free on either side.")]
    public float[] veerRoom = { 20f, 12f, 8f };
    [Tooltip("Mercy run at most this long (s), then it lets the player go.")]
    public float mercyRunTime = 6f;
    [Tooltip("Attack placeholder: stands this long (s) after catching up, then lets the player go.")]
    public float attackHold = 2f;
    [Tooltip("A chase from a pattern loses the player after this long without sight and sound (s). From Tracking - the normal 3 s (D-20).")]
    public float patternLoseContactTime = 6f;

    private enum ChaseMode { FromTracking, FromPattern, Mercy, Attacked }

    private ChaseMode mode;
    private float repathTimer;
    private float calmTimer;
    private bool caught;
    private bool braking;

    // Given by a pattern before the switch (Prepare).
    private bool prepared;
    private float preparedMercy;
    private bool preparedStalkAfter;
    private bool stalkAfterMercy;   // 29.11 (07 p. 2a): a bluff charge ends in stalking, not patrol
    private bool preparedTrialIfFaces;
    private bool trialIfFaces;      // 29.11 (07 p. 2b): Good, he ran - turns to face it -> brakes -> face-off (the trial)
    private bool facingStop;        // ...braking now
    private BearPlayerReaction reaction;
    private string reason = "";

    private bool willSpare;
    private float spareAt;          // -1 = the countdown has not started (outside mercyWindow)
    private float spareDelay;
    private BearBodyPoints bodyPoints;
    private Vector3 mercyPoint;
    private Vector3 mercyWaypoint;  // 29.11: first a step aside - the veer never crosses him
    private NavMeshPath veerPath;   // 29.11: checks there is room to veer off
    private bool mercyAside;        // still on that first sideways leg
    private string pathFail = "";  // why the last PathOk failed (diagnosis)
    private float timer;

    // ---------------------------------------------------------------
    // A pattern calls this RIGHT BEFORE ChangeState(Chase):
    // mercyChance 0 = attack for sure, 0.95 = almost always spares.
    // ---------------------------------------------------------------
    // stalkAfter (29.11, 07 p. 2a): after veering off it STALKS him (patterns
    // wait 60 s) instead of letting him go - a bluff charge, not the end of the story.
    // trialIfFaces (29.11, 07 p. 2b): Good, first meeting, he ran - if he turns to face
    // it before the mercy (stands or backs away), it brakes and goes back to the face-off.
    public void Prepare(float mercyChance, string why, bool stalkAfter = false, bool trialIfFaces = false)
    {
        prepared = true;
        preparedMercy = mercyChance;
        preparedStalkAfter = stalkAfter;
        preparedTrialIfFaces = trialIfFaces;
        reason = why;
    }

    // ---------------------------------------------------------------
    // Start / end: fast running only inside this state.
    // ---------------------------------------------------------------
    private void OnEnable()
    {
        caught = false;
        braking = false;
        calmTimer = 0f;
        repathTimer = 0f;
        Movement.SetSpeed(chaseSpeed);

        if (prepared)
        {
            prepared = false;
            stalkAfterMercy = preparedStalkAfter;
            preparedStalkAfter = false;
            trialIfFaces = preparedTrialIfFaces;
            preparedTrialIfFaces = false;
            facingStop = false;
            mode = ChaseMode.FromPattern;
            Knowledge.SetLoseContactTime(patternLoseContactTime);
            willSpare = Random.value < preparedMercy;
            spareAt = -1f;
            spareDelay = Random.Range(mercyDelay.x, mercyDelay.y);

            Debug.Log("[Chase] started by the pattern: " + reason + ", " + DistanceToPlayer().ToString("F1") +
                      " m, mercy chance " + Mathf.RoundToInt(preparedMercy * 100f) + "% -> " +
                      (willSpare ? "will SPARE him" : "will NOT spare him"));
            return;
        }

        trialIfFaces = false;
        facingStop = false;
        mode = ChaseMode.FromTracking;
        reason = "the player runs away";
        Debug.Log("[Chase] started: the player runs away, " + DistanceToPlayer().ToString("F1") + " m");
    }

    private void OnDisable()
    {
        prepared = false;

        if (bearAI == null)
            return;

        if (mode != ChaseMode.FromTracking && Knowledge != null)
            Knowledge.ResetLoseContactTime();
        if (Movement != null)
            Movement.SetSpeedMultiplier(1f);
    }

    // ---------------------------------------------------------------
    // Every frame: mercy run / attack hold -> calmed down (Tracking
    // chase only) -> time to spare (pattern chase) -> caught up -> run.
    // ---------------------------------------------------------------
    private void Update()
    {
        if (!Knowledge.HasLastKnownPosition)
            return;

        if (mode != ChaseMode.Attacked && TouchesPlayer(out float contact))
        {
            AttackOnContact(contact);
            return;
        }

        if (mode == ChaseMode.Mercy)
        {
            UpdateMercy();
            return;
        }

        if (mode == ChaseMode.Attacked)
        {
            UpdateAttackHold();
            return;
        }

        if (mode == ChaseMode.FromTracking && PlayerCalmedDown())
        {
            Debug.Log("[Chase] the player stopped running -> Tracking");
            ChangeState(BearState.Tracking);
            return;
        }

        // 29.11 (07 p. 2b): he ran, then turned to face it - it brakes, then the face-off.
        if (mode == ChaseMode.FromPattern && (facingStop || (trialIfFaces && PlayerTurnedToFaceIt())))
        {
            UpdateFacingStop();
            return;
        }

        if (mode == ChaseMode.FromPattern && willSpare && TimeToSpare())
        {
            StartMercy();
            return;
        }

        if (HandleCaughtUp())
            return;

        ApplyBraking();

        repathTimer -= Time.deltaTime;
        if (repathTimer > 0f)
            return;

        repathTimer = repathInterval;
        RunToTarget();
    }

    // ---------------------------------------------------------------
    // Mercy moment (D-52, 13.11). Before: a random 4-7 s from the start -
    // a chase from 11 m spared him at 11 m, he never felt caught. Now the
    // countdown starts only inside mercyWindow, so mercy comes at about
    // mercyDistance..mercyWindow from the muzzle; at mercyDistance - at once.
    // ---------------------------------------------------------------
    private bool TimeToSpare()
    {
        float distance = DistanceToPlayer();

        if (distance <= mercyDistance)
            return true;

        if (spareAt < 0f && distance <= mercyWindow)
            spareAt = Time.time + spareDelay;

        return spareAt >= 0f && Time.time >= spareAt;
    }

    // 29.11 (07 p. 2b): he stopped running and faces it (stands or backs away) -
    // not when it is already too close to brake (8 m).
    private bool PlayerTurnedToFaceIt()
    {
        if (reaction == null)
            reaction = GetComponent<BearPlayerReaction>();
        if (reaction == null || !Knowledge.IsSeeingPlayer || DistanceToPlayer() < 8f)
            return false;
        PlayerAction act = reaction.Current;
        return (act == PlayerAction.Stands || act == PlayerAction.BacksAwaySlow || act == PlayerAction.BacksAway) &&
               reaction.TimeInCurrent >= 0.5f && reaction.FacingAngle <= 45f;
    }

    private void UpdateFacingStop()
    {
        if (!facingStop)
        {
            facingStop = true;
            Debug.Log("[Chase] he turned to face it (" + reaction.Current + ", " + DistanceToPlayer().ToString("F1") +
                      " m) - brakes, back to the face-off (07 p. 2b)");
        }
        float speed = Mathf.Max(0f, Movement.CurrentSpeed - brakeDeceleration * Time.deltaTime);
        Movement.LimitSpeed(speed);
        if (speed > 1f)
            return;

        Movement.Stop();
        BearFaceOffState faceOff = GetComponent<BearFaceOffState>();
        if (faceOff == null)
        {
            facingStop = false;
            trialIfFaces = false;
            return;
        }
        faceOff.Begin(DistanceToPlayer(), "he ran, then turned to face it", -1f, false, true);
        ChangeState(BearState.FaceOff);
    }

    // Seen slower than calmSpeed long enough. Not seeing = unknown, timer resets.
    private bool PlayerCalmedDown()
    {
        bool seenSlow = Knowledge.IsSeeingPlayer && Knowledge.LastKnownVelocity.magnitude < calmSpeed;
        calmTimer = seenSlow ? calmTimer + Time.deltaTime : 0f;
        return calmTimer >= calmTime;
    }

    // ---------------------------------------------------------------
    // Close enough. From Tracking: stop and face (+1 m margin so the
    // bear does not twitch between "run" and "stop"). From a pattern:
    // ATTACK - a placeholder until the attack exists.
    // ---------------------------------------------------------------
    private bool HandleCaughtUp()
    {
        float distance = DistanceToPlayer();
        bool close = caught ? distance <= catchDistance + 1f : distance <= catchDistance;

        if (!close)
        {
            caught = false;
            return false;
        }

        if (mode == ChaseMode.FromPattern)
        {
            mode = ChaseMode.Attacked;
            timer = attackHold;
            Movement.Stop();
            Debug.Log("[Chase] ATTACK at " + distance.ToString("F1") + " m (placeholder - there is no attack yet): " + reason);
            return true;
        }

        if (!caught)
        {
            caught = true;
            Movement.Stop();
            Debug.Log("[Chase] CAUGHT UP: " + distance.ToString("F1") + " m (no attack yet)");
        }

        Movement.FaceTowards(Knowledge.LastKnownPosition, turnSpeed);
        return true;
    }

    // ---------------------------------------------------------------
    // Contact (25.11): measured to where he really is, not to the last
    // known point - at a metre it feels and smells him, sight is not
    // needed. From the body line, so a flank sweeping through him on a
    // turn counts too, not only the muzzle.
    // ---------------------------------------------------------------
    private bool TouchesPlayer(out float distance)
    {
        distance = float.PositiveInfinity;
        Transform player = Knowledge.Player;
        if (player == null)
            return false;

        if (bodyPoints == null)
            bodyPoints = GetComponent<BearBodyPoints>();

        distance = bodyPoints != null && bodyPoints.Active
            ? bodyPoints.DistanceFromBody(player.position)
            : Flat(player.position - transform.position).magnitude;

        return distance <= contactDistance;
    }

    private void AttackOnContact(float distance)
    {
        string was = mode == ChaseMode.Mercy ? "it was veering off to spare him"
            : mode == ChaseMode.FromTracking ? "it was only chasing (from Tracking)"
            : willSpare ? "it was going to spare him"
            : "it was going to attack anyway";

        mode = ChaseMode.Attacked;
        timer = attackHold;
        Movement.Stop();
        Debug.Log("[Chase] CONTACT at " + distance.ToString("F1") + " m from its body - ran into him, " + was +
                  " -> ATTACK (placeholder - there is no attack yet): " + reason);
    }

    // ---------------------------------------------------------------
    // Braking (25.11): the closing speed allowed now = what it can kill
    // with brakeDeceleration before catchDistance. The player's own speed
    // away from the bear is added (it adapts to him, he may stop suddenly).
    // Far away the limit is above chaseSpeed - it runs as usual.
    // ---------------------------------------------------------------
    private void ApplyBraking()
    {
        float distance = DistanceToPlayer();
        Vector3 toPlayer = Flat(Knowledge.LastKnownPosition - transform.position);
        float away = Knowledge.IsSeeingPlayer && toPlayer.sqrMagnitude > 0.01f
            ? Mathf.Max(0f, Vector3.Dot(Flat(Knowledge.LastKnownVelocity), toPlayer.normalized))
            : 0f;
        float allowed = away + Mathf.Sqrt(2f * brakeDeceleration * Mathf.Max(0f, distance - catchDistance));

        if (allowed >= chaseSpeed)
        {
            if (braking)
            {
                braking = false;
                Movement.SetSpeed(chaseSpeed);
            }
            return;
        }

        if (!braking)
        {
            braking = true;
            Debug.Log("[Chase] BRAKING at " + distance.ToString("F1") + " m: " + Movement.CurrentSpeed.ToString("F1") +
                      " m/s, he moves away at " + away.ToString("F1") + " m/s");
        }

        Movement.LimitSpeed(allowed);
    }

    // Seen -> predicted point; not seen -> last known point (no direction).
    private void RunToTarget()
    {
        Vector3 velocity = Knowledge.IsSeeingPlayer ? Knowledge.LastKnownVelocity : Vector3.zero;
        Movement.MoveTo(Knowledge.LastKnownPosition + velocity * predictionTime);
    }

    // ---------------------------------------------------------------
    // Mercy (D-52): sharply veers off to its own side of the player's
    // run and a bit back, into the forest; there it lets him go.
    // ---------------------------------------------------------------
    private void StartMercy()
    {
        Vector3 player = Knowledge.LastKnownPosition;
        Vector3 away = Flat(transform.position - player);
        if (away.sqrMagnitude < 0.01f)
            away = -transform.forward;
        away.Normalize();

        Vector3 run = Flat(Knowledge.LastKnownVelocity);
        Vector3 side = Vector3.Cross(Vector3.up, run.sqrMagnitude > 0.25f ? run.normalized : away);
        if (Vector3.Dot(side, away) < 0f)
            side = -side;                                   // its own side, not across the player

        Vector3 direction = (side + away * 0.5f).normalized;
        float distance = Random.Range(mercyRunDistance.x, mercyRunDistance.y);
        mercyPoint = player + direction * distance;

        if (NavMesh.SamplePosition(mercyPoint, out NavMeshHit hit, 8f, NavMesh.AllAreas))
            mercyPoint = hit.position;
        else
            mercyPoint = transform.position + direction * 15f;

        // 29.11: the straight line to mercyPoint could pass right through him
        // (he stopped in front of it -> CONTACT -> attack, "it ran through me").
        // So first a step SIDEWAYS, square to the line bear -> him: from there on
        // it is never closer to him than it is now (~5 m), then into the forest.
        Vector3 toHim = Flat(player - transform.position);
        Vector3 square = Vector3.Cross(Vector3.up, toHim.sqrMagnitude > 0.01f ? toHim.normalized : transform.forward);
        if (Vector3.Dot(square, side) < 0f)
            square = -square;                               // the same side as the final run

        // 07 (29.11): nowhere to veer off (a ravine - walls on both sides) -> no mercy, it attacks.
        if (!FindVeer(player, out Vector3 room))
        {
            willSpare = false;
            spareAt = -1f;
            Debug.Log("[Chase] NO ROOM TO VEER OFF (walls on both sides) - it cannot spare him here -> ATTACK (" + reason + ")");
            return;
        }
        if (Vector3.Dot(room, square) < 0f)
            square = -square;                               // the side where there is room
        direction = (square + away * 0.5f).normalized;
        mercyPoint = player + direction * distance;
        if (NavMesh.SamplePosition(mercyPoint, out NavMeshHit hit2, 8f, NavMesh.AllAreas))
            mercyPoint = hit2.position;

        mercyWaypoint = transform.position + square * Random.Range(mercySideStep.x, mercySideStep.y);
        if (NavMesh.SamplePosition(mercyWaypoint, out NavMeshHit aside, 4f, NavMesh.AllAreas))
            mercyWaypoint = aside.position;
        mercyAside = true;

        mode = ChaseMode.Mercy;
        timer = mercyRunTime;
        Movement.SetSpeed(chaseSpeed * 0.8f);
        Movement.MoveTo(mercyWaypoint);

        Debug.Log("[Chase] MERCY at " + DistanceToPlayer().ToString("F1") + " m: veers off into the forest (" + reason + ")");
    }

    // 07 (29.11): is there room to veer off, left or right? A NavMesh path
    // sideways (mercySideStep) and on ~20 m into the forest; a stone or a
    // bush is walked around - only a real wall (a ravine) blocks: no path,
    // or a path more than veerDetour times longer than the straight line.
    public bool FindVeer(Vector3 player, out Vector3 sideDirection)
    {
        if (veerOnGround)
            return FindVeerOnGround(player, out sideDirection);     // 27.12

        Vector3 toHim = Flat(player - transform.position);
        Vector3 fwd = toHim.sqrMagnitude > 0.01f ? toHim.normalized : transform.forward;
        Vector3 square = Vector3.Cross(Vector3.up, fwd);
        float first = Random.value < 0.5f ? 1f : -1f;
        string why = "";

        for (int k = 0; k < 2; k++)
        {
            Vector3 dir = square * (k == 0 ? first : -first);
            Vector3 aside = transform.position + dir * mercySideStep.y;
            Vector3 beyond = aside + (dir - fwd * 0.3f).normalized * 20f;
            bool ok = PathOk(transform.position, aside);
            string leg = ok ? "on 20 m" : "the step aside";
            ok = ok && PathOk(aside, beyond);
            if (ok)
            {
                sideDirection = dir;
                return true;
            }
            why += (k == 0 ? "" : "; ") + (k == 0 ? "first side" : "other side") + ": " + leg + " - " + pathFail;
        }
        Debug.Log("[Chase] veer check failed (29.11 diagnosis): " + why);
        sideDirection = Vector3.zero;
        return false;
    }

    // ---------------------------------------------------------------
    // 27.12: the same question, but the points lie ON THE GROUND. Before,
    // they were at the bear's own height and the NavMesh was looked for
    // only 2-4 m around them: on a slope of ~9 deg the ground 27 m aside
    // is 4-5 m lower or higher -> "no NavMesh there" on both sides -> a
    // bluff became a real attack. Real walls still block: there the
    // NavMesh has no path (or a long detour).
    // The longest free run first; either side is good.
    // ---------------------------------------------------------------
    private bool FindVeerOnGround(Vector3 player, out Vector3 sideDirection)
    {
        Vector3 toHim = Flat(player - transform.position);
        Vector3 fwd = toHim.sqrMagnitude > 0.01f ? toHim.normalized : transform.forward;
        Vector3 square = Vector3.Cross(Vector3.up, fwd);
        float first = Random.value < 0.5f ? 1f : -1f;
        string why = "";

        foreach (float room in veerRoom)
        {
            for (int k = 0; k < 2; k++)
            {
                Vector3 dir = square * (k == 0 ? first : -first);
                Vector3 aside = OnGround(transform.position + dir * mercySideStep.y);
                Vector3 beyond = OnGround(aside + (dir - fwd * 0.3f).normalized * room);
                string height = " (ground " + (beyond.y - transform.position.y).ToString("+0.0;-0.0") + " m from the bear)";

                bool stepOk = PathOk(transform.position, aside);
                if (stepOk && PathOk(aside, beyond))
                {
                    Debug.Log("[Chase] veer check: room for " + room.ToString("F0") + " m, side " + (k == 0 ? "1" : "2") + height);
                    sideDirection = dir;
                    return true;
                }
                why += (why == "" ? "" : "; ") + "side " + (k == 0 ? "1" : "2") + ", " +
                       (stepOk ? room.ToString("F0") + " m" : "the step aside") + height + " - " + pathFail;
            }
        }

        Debug.Log("[Chase] veer check failed (on the ground, 27.12): " + why);
        sideDirection = Vector3.zero;
        return false;
    }

    // The same point at the height of the terrain under it. No terrain there - as it was.
    private static Vector3 OnGround(Vector3 point)
    {
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain.terrainData == null)
                continue;
            Vector3 corner = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (point.x < corner.x || point.z < corner.z || point.x > corner.x + size.x || point.z > corner.z + size.z)
                continue;
            point.y = corner.y + terrain.SampleHeight(point);
            break;
        }
        return point;
    }

    private bool PathOk(Vector3 from, Vector3 to)
    {
        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        NavMeshQueryFilter filter = new NavMeshQueryFilter
        {
            agentTypeID = agent != null ? agent.agentTypeID : 0,
            areaMask = NavMesh.AllAreas
        };
        if (!NavMesh.SamplePosition(from, out NavMeshHit a, 2f, filter) || !NavMesh.SamplePosition(to, out NavMeshHit b, 4f, filter))
        {
            pathFail = "no NavMesh there";
            return false;
        }
        if (veerPath == null)
            veerPath = new NavMeshPath();
        if (!NavMesh.CalculatePath(a.position, b.position, filter, veerPath) || veerPath.status != NavMeshPathStatus.PathComplete)
        {
            pathFail = "no path";
            return false;
        }

        float length = 0f;
        Vector3[] corners = veerPath.corners;
        for (int i = 1; i < corners.Length; i++)
            length += Vector3.Distance(corners[i - 1], corners[i]);
        float straight = Vector3.Distance(a.position, b.position);
        pathFail = "detour x" + (length / Mathf.Max(0.1f, straight)).ToString("F1");
        return length <= veerDetour * straight + 1f;
    }

    private void UpdateMercy()
    {
        timer -= Time.deltaTime;

        if (mercyAside)                                     // 29.11: the sideways step first
        {
            if (Flat(mercyWaypoint - transform.position).magnitude > 1.5f && mercyRunTime - timer < 1.5f)
                return;
            mercyAside = false;
            Movement.MoveTo(mercyPoint);
            return;
        }

        if (timer > 0f && Flat(mercyPoint - transform.position).magnitude > 2f)
            return;

        if (stalkAfterMercy)                                // 29.11: a bluff charge -> it keeps him in mind
        {
            stalkAfterMercy = false;
            BearStalkState stalk = GetComponent<BearStalkState>();
            if (stalk != null)
            {
                stalk.PausePatterns(60f, "after a bluff charge / mercy");
                Debug.Log("[Chase] veered off into the forest, now STALKS him - it keeps him in mind (" + reason + ")");
                ChangeState(BearState.Stalk);
                return;
            }
        }

        Knowledge.Release("mercy after a chase (" + reason + ")");
    }

    // Attack placeholder: stands, faces the player, then lets him go.
    private void UpdateAttackHold()
    {
        Movement.FaceTowards(Knowledge.LastKnownPosition, turnSpeed);

        timer -= Time.deltaTime;
        if (timer > 0f)
            return;

        Knowledge.Release("after the attack (placeholder)");
    }

    // From the muzzle (13.11): the muzzle is ~1.8 m ahead of the root, so
    // from the root the bear ran into the player before it "caught" him.
    // Without BearBodyPoints - from the root, as before.
    private float DistanceToPlayer()
    {
        if (bodyPoints == null)
            bodyPoints = GetComponent<BearBodyPoints>();

        if (bodyPoints != null && bodyPoints.Active)
            return bodyPoints.DistanceFromMuzzle(Knowledge.LastKnownPosition);

        return Flat(Knowledge.LastKnownPosition - transform.position).magnitude;
    }

    private static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }
}
