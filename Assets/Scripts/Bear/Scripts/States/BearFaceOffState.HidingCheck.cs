using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// BearFaceOffState, part 2: HE HID - the bear checks the place
// (07 p. 7, p. 9, p. 12; 22.12, D-122). Good, every meeting.
// "partial" = the same class in two files; this one holds only this rule.
//
// Why: before, a man out of sight ended the meeting -> stalking from afar
// -> it saw him again -> 12 s -> a new meeting... (9 -> 16 in minutes).
//
//   GO      trots to the exact point where it saw him LAST (not to the
//           bush that hid him: the bush may stand half way), the last
//           metres at a walk; a sound on the way -> goes to the sound;
//   LOOK    nobody there -> looks at the place for a moment;
//   PLACES  then behind the real hiding places around (BearHidingPlaces);
//           nobody -> patrol: he got away by himself;
//   SCARE   he is within scareDistance of its body -> a lunge + roar
//           point-blank, scareTime s to go. Goes -> stalking; runs -> a
//           chase with mercy, then stalking; stays -> attack.
// Sees him farther than that: still half hidden -> goes on to him; walks
// off -> stalking; runs -> chase; out in the open - looks at it -> the SAME
// meeting goes on (the counter does not grow), does not look -> stalking.
// He hides again after the scare: the same place, or the third time -> attack.
// Off (checkHidingPlace) - as before 22.12.
// =====================================================================
public partial class BearFaceOffState
{
    [Header("He hid: checks the place (07 p. 9, p. 12; 22.12, D-122)")]
    [Tooltip("Good, every meeting: he hid -> it goes to where it saw him last, scares him point-blank or searches the hiding places around. Off - as before 22.12 (first meeting: into its own cover; 2+: stalking from afar).")]
    public bool checkHidingPlace = true;
    [Tooltip("Goes there at this speed (m/s)...")]
    public float checkTrotSpeed = 5f;
    [Tooltip("...the last checkWalkWithin m - at a walk (m/s).")]
    public float checkWalkSpeed = 1.8f;
    public float checkWalkWithin = 6f;
    [Tooltip("This close to the point (m) = it is there.")]
    public float checkArriveWithin = 2.5f;
    [Tooltip("He is this close to the bear's fixed-shape body (m) -> the scare point-blank.")]
    public float scareDistance = 8f;
    [Tooltip("Closer than this (m) it slams its paws instead of the lunge - the lunge would touch him.")]
    public float scareSlamWithin = 3.5f;
    [Tooltip("After the scare he has this long (s) to go away...")]
    public float scareTime = 3f;
    [Tooltip("...already leaving - this long (s): slow backing needs it to get out of the radius.")]
    public float scareTimeLeaving = 6f;
    [Tooltip("He runs: the chase starts not earlier than this long (s) after the lunge began - its roar is heard; the rest of the lunge is cut.")]
    public float scareRunAfter = 1f;
    [Tooltip("Scared, then hid again within this distance (m) = the same place -> attack.")]
    public float scareSamePlace = 3f;
    [Tooltip("He stands and less than this share of him is visible = he still hides -> it goes on to him.")]
    [Range(0f, 1f)] public float stillHidingShare = 0.85f;
    [Tooltip("Nobody at the place: looks behind at most this many hiding places (0 = none)...")]
    public int searchPlaces = 4;
    [Tooltip("...in a circle this wide (m)...")]
    public float searchRadius = 15f;
    [Tooltip("...shifted this far (m) to where he was going...")]
    public float searchShift = 6f;
    [Tooltip("...at this speed (m/s)...")]
    public float searchSpeed = 3f;
    [Tooltip("...looks behind each this long (s)...")]
    public float searchLookTime = 1f;
    [Tooltip("...all together not longer than this (s).")]
    public float searchMaxTime = 30f;

    private enum CheckStep { Go, Look, Places, Scare }

    private CheckStep checkStep;
    private float checkStepStart;
    private float checkGoTimeout;
    private Vector3 checkGoal;              // where it goes now
    private Vector3 checkHeading;           // his movement when it saw him last
    private Vector3 checkFrom;              // where the bear lost him from
    private float checkSeenFor;
    private float checkRedirectAt = -999f;
    private float checkFaceOffEnd;          // the end of the meeting BEFORE this one (to go on with the same)
    private float searchEndAt = -1f;
    private readonly List<BearHidingPlaces.Place> places = new List<BearHidingPlaces.Place>();
    private int placeIndex;
    private float placeSince;
    private float placeLookUntil = -1f;

    private int scares;                     // in this meeting
    private Vector3 scarePlace;
    private float scareEndedAt = -1f;       // the lunge has ended - his seconds count from here
    private float scareUnseenFor;

    // A new meeting (OnEnable).
    private void ResetHidingCheck()
    {
        scares = 0;
        searchEndAt = -1f;
    }

    // ---------------------------------------------------------------
    // Start: he has been out of sight hiddenTime s (HandleHidden).
    // ---------------------------------------------------------------
    private void StartHidingCheck(string why)
    {
        if (phase == Phase.FaceOff)
            checkFaceOffEnd = faceOffEndedAt;
        SetPhase(Phase.Check);
        Knowledge.SetLoseContactTime(9999f);                // it decides itself when to give up
        SetHearingBoost(true);

        checkHeading = Flat(Knowledge.LastKnownVelocity);
        checkFrom = transform.position;
        checkSeenFor = 0f;
        searchEndAt = -1f;
        places.Clear();

        GoToPoint(Knowledge.LastSeenPosition);
        Log("CHECKS THE PLACE: " + why + " - goes to where it saw him last, " + FlatDistance(transform.position, checkGoal).ToString("F0") +
            " m, he moved " + checkHeading.magnitude.ToString("F1") + " m/s (meeting " + meetingNo + ", 07 p. 9)");
    }

    private void GoToPoint(Vector3 point)
    {
        checkGoal = point;
        checkGoTimeout = FlatDistance(transform.position, point) / 3f + 8f;
        repathTimer = 0f;
        SetCheckStep(CheckStep.Go);
    }

    private void SetCheckStep(CheckStep step)
    {
        checkStep = step;
        checkStepStart = Time.time;
    }

    // While it checks, touching him is not an attack without a warning
    // (D-50): it scares him first. After the scare he must come at it.
    private bool CheckTakesContact()
    {
        if (phase != Phase.Check)
            return false;
        bool showing = display != null && display.IsBusy;
        return checkStep != CheckStep.Scare || showing || reaction.Current != PlayerAction.Approaches;
    }

    // ---------------------------------------------------------------
    // Every frame of Phase.Check.
    // ---------------------------------------------------------------
    private void UpdateHidingCheck(Vector3 player, float distance)
    {
        if (checkStep == CheckStep.Scare)
        {
            UpdateScare(player, distance);
            return;
        }

        if (display != null && display.IsBusy)              // on its hind legs - it does not walk (07, 9.12)
        {
            Movement.Stop();
            repathTimer = 0f;
            checkStepStart = Time.time;
            return;
        }

        if (BodyDistance() <= contactDistance)              // walked right into him
        {
            StartScare(distance);
            return;
        }

        if (Knowledge.IsSeeingPlayer)
        {
            checkSeenFor += Time.deltaTime;                 // one frame between two leaves does not count
            if (checkSeenFor >= 0.2f && CheckSeesHim(distance))
                return;
        }
        else
        {
            bool sawHimAgain = checkSeenFor >= 0.2f && FlatDistance(Knowledge.LastSeenPosition, checkGoal) > 2f;
            checkSeenFor = 0f;
            if (sawHimAgain)
            {
                // Saw him for a moment and lost him: that place is the last one now, not
                // the old one (test 23.12: saw him 11 m away, then searched round the old point).
                checkHeading = Flat(Knowledge.LastKnownVelocity);
                checkFrom = transform.position;
                GoToPoint(Knowledge.LastSeenPosition);
                Log("saw him and lost him again - goes to where it saw him now, " + FlatDistance(transform.position, checkGoal).ToString("F0") + " m");
            }
            else
                CheckHearsHim();
        }

        switch (checkStep)
        {
            case CheckStep.Go: UpdateCheckGo(); break;
            case CheckStep.Look: UpdateCheckLook(); break;
            default: UpdateCheckPlaces(); break;
        }
    }

    // It sees him while it checks. True = this frame is decided.
    private bool CheckSeesHim(float distance)
    {
        float body = CheckDistance();
        if (body <= scareDistance)
        {
            StartScare(distance);
            return true;
        }

        PlayerAction act = reaction.Current;
        if (ComesAtBear(distance))
        {
            BackToFaceOff("he comes at the bear while it looks for him");
            ComesAtIt("he comes at the bear while it looks for him");
            return true;
        }

        switch (act)
        {
            case PlayerAction.RunsAway:
                if (warned && scares == 0)
                    Attack("he ran from his hiding place after its warning (meeting " + meetingNo + ", 07 p. 8)");
                else
                    CheckChase("he runs from his hiding place (07 p. 9 -> p. 5)");
                return true;

            case PlayerAction.WalksAway:
                if (reaction.TimeInCurrent < bluffConfirm)
                    return false;
                ToStalk("he walks off from his hiding place - stalks him (07 p. 9)");
                return true;

            case PlayerAction.BacksAway:
            case PlayerAction.BacksAwaySlow:
                if (reaction.TimeInCurrent < 0.5f)
                    return false;
                BackToFaceOff("he backs away, " + body.ToString("F0") + " m");
                return true;

            case PlayerAction.Stands:
            case PlayerAction.SideSteps:
                if (vision != null && vision.LastVisibleShare < stillHidingShare)
                {
                    // Still behind his bush / stone: it goes to him.
                    checkGoal = Knowledge.LastSeenPosition;
                    if (checkStep != CheckStep.Go)
                    {
                        Log("sees him half hidden, " + body.ToString("F0") + " m, visible " + Mathf.RoundToInt(vision.LastVisibleShare * 100f) + "% - goes to him");
                        GoToPoint(checkGoal);
                    }
                    return false;
                }
                if (reaction.TimeInCurrent < 0.5f)
                    return false;
                if (LooksAtBear() && SeenByHim())
                    BackToFaceOff("he is in the open and looks at it, " + body.ToString("F0") + " m");
                else
                    ToStalk("found him in the open, " + body.ToString("F0") + " m, he does not look at it - stalks him (07 p. 9)");
                return true;
        }
        return false;
    }

    // A step or a rustle after it lost him -> goes there.
    private void CheckHearsHim()
    {
        if (PhaseTime < 0.5f || Knowledge.TimeSinceHeard > 0.3f || Knowledge.LastContactSource != ContactSource.Sound)
            return;
        if (Time.time - checkRedirectAt < 2f || FlatDistance(Knowledge.LastKnownPosition, checkGoal) < 2f)
            return;

        checkRedirectAt = Time.time;
        checkFrom = transform.position;
        checkHeading = Vector3.zero;                        // it does not see which way he goes
        GoToPoint(Knowledge.LastKnownPosition);
        Log("hears him (" + FlatDistance(transform.position, checkGoal).ToString("F0") + " m) - goes to the sound");
    }

    private void UpdateCheckGo()
    {
        LookAt(checkGoal);
        float left = FlatDistance(transform.position, checkGoal);
        float going = Time.time - checkStepStart;

        bool there = left <= checkArriveWithin || (going > 0.7f && Movement.HasReachedDestination());
        if (there || going >= checkGoTimeout)
        {
            Movement.Stop();
            SetCheckStep(CheckStep.Look);
            Log("at the place (" + left.ToString("F1") + " m from the point) - nobody in sight, looks around");
            return;
        }

        Movement.SetSpeed(left > checkWalkWithin ? checkTrotSpeed : checkWalkSpeed);
        Repath(checkGoal);
    }

    private void UpdateCheckLook()
    {
        LookAt(checkGoal);
        Movement.FaceTowards(checkGoal, turnSpeed * 0.5f);
        if (Time.time - checkStepStart < searchLookTime)
            return;

        if (searchEndAt < 0f)
            searchEndAt = Time.time + searchMaxTime;

        if (searchPlaces > 0 && vision != null && Time.time < searchEndAt)
            BearHidingPlaces.Find(checkGoal, checkHeading, checkFrom, searchRadius, searchShift, searchPlaces,
                                  vision, transform, Knowledge.Player, places);
        else
            places.Clear();

        string names = "";
        foreach (BearHidingPlaces.Place p in places)
            names += (names == "" ? "" : ", ") + p.name + " " + FlatDistance(checkGoal, p.centre).ToString("F0") + " m";
        Log("SEARCH: " + places.Count + " hiding places around" + (names == "" ? "" : ": " + names) + " (07 p. 12)");

        placeIndex = 0;
        StartPlace();
        SetCheckStep(CheckStep.Places);
    }

    private void StartPlace()
    {
        placeSince = Time.time;
        placeLookUntil = -1f;
        repathTimer = 0f;
    }

    // From one hiding place to the next: comes up until it sees its far side.
    private void UpdateCheckPlaces()
    {
        if (placeIndex >= places.Count || Time.time >= searchEndAt)
        {
            Log("NOT FOUND: looked behind " + Mathf.Min(placeIndex, places.Count) + " places - he got away, patrol (07 p. 12)");
            Knowledge.Release("face-off - he hid and it did not find him", forgetIgnoreTime);
            return;
        }

        BearHidingPlaces.Place place = places[placeIndex];
        LookAt(place.behind);

        if (placeLookUntil < 0f)
        {
            float left = FlatDistance(transform.position, place.behind);
            bool near = left <= 2f || (Time.time - placeSince > 0.7f && Movement.HasReachedDestination());
            bool tooLong = Time.time - placeSince > 10f;
            if (!near && !tooLong && !(left <= 6f && SeesBehind(place)))
            {
                Movement.SetSpeed(searchSpeed);
                Repath(place.behind);
                return;
            }
            Movement.Stop();
            placeLookUntil = Time.time + searchLookTime;
        }

        Movement.FaceTowards(place.behind, turnSpeed * 0.5f);
        if (Time.time < placeLookUntil)
            return;

        placeIndex++;
        StartPlace();
    }

    private bool SeesBehind(BearHidingPlaces.Place place)
    {
        Vector3 eye = vision.eyes != null ? vision.eyes.position : transform.position + Vector3.up * 1.5f;
        return LineOfSight.PointVisibility(eye, place.behind + Vector3.up * 0.8f, Knowledge.Player, transform,
                                           vision.blockingLayers, vision.foliageLayers, vision.foliageBlock) >= 0.5f;
    }

    // ---------------------------------------------------------------
    // SCARE: point-blank, then he has a few seconds to go.
    // ---------------------------------------------------------------
    private void StartScare(float distance)
    {
        Vector3 at = Knowledge.IsSeeingPlayer ? Knowledge.LastSeenPosition : Knowledge.Player.position;
        float body = CheckDistance();

        if (scares > 0 && FlatDistance(at, scarePlace) <= scareSamePlace)
        {
            Attack("scared him once and he hides at the same place again (07 p. 9)");
            return;
        }
        if (scares >= 2)
        {
            Attack("found him hiding the third time in this meeting (07 p. 9, D-101)");
            return;
        }

        scares++;
        scarePlace = at;
        warned = true;                                      // this is the warning (D-50)
        scareEndedAt = -1f;
        scareUnseenFor = 0f;
        approachFrom = -1f;
        SetCheckStep(CheckStep.Scare);
        Movement.Stop();
        Movement.SetSpeedMultiplier(1f);

        bool slam = body <= scareSlamWithin;
        if (display != null)
        {
            if (slam)
                display.Slam(distance);
            else
                display.WarnLunge(distance);
        }
        Log("FOUND HIM HIDING, " + body.ToString("F1") + " m from its body - SCARES him (" + (slam ? "paw slam" : "lunge") + " + roar), " +
            scareTime.ToString("F0") + " s to go away (scare " + scares + ", meeting " + meetingNo + ", 07 p. 9)");
    }

    private void UpdateScare(Vector3 player, float distance)
    {
        bool showing = display != null && display.IsBusy;
        Movement.Stop();
        Movement.FaceTowards(player, showing ? turnSpeed * 0.3f : turnSpeed);
        if (vision != null)
            vision.SetLookTarget(player + Vector3.up * 1.2f);

        bool sees = Knowledge.IsSeeingPlayer;
        scareUnseenFor = sees ? 0f : scareUnseenFor + Time.deltaTime;

        // He runs: the chase starts at once, not after the lunge (test 23.12: he
        // was out of its sight by the end of it - and got away without a chase).
        if (Time.time - checkStepStart >= scareRunAfter && RunsFromScare(sees))
        {
            CheckChase("scared him point-blank and he runs (07 p. 9)");
            return;
        }

        if (showing)
            return;                                         // first it finishes the lunge
        if (scareEndedAt < 0f)
            scareEndedAt = Time.time;

        if (!sees)
        {
            if (scareUnseenFor < 1.5f)
                return;
            if (FlatDistance(Knowledge.LastSeenPosition, scarePlace) > scareDistance)
                ToStalk("scared him - he went out of its sight, stalks him (07 p. 9)");
            else
                StartHidingCheck("he hid again after the scare");
            return;
        }

        PlayerAction act = reaction.Current;
        float body = CheckDistance();

        if (ComesAtBear(distance))
        {
            Attack("he comes at the bear after the scare (07 p. 9)");
            return;
        }
        if (body >= scareDistance + 1f)
        {
            ToStalk("scared him - he left (" + body.ToString("F0") + " m), stalks him (07 p. 9)");
            return;
        }

        bool leaving = act == PlayerAction.WalksAway || act == PlayerAction.BacksAway ||
                       act == PlayerAction.BacksAwaySlow || act == PlayerAction.SideSteps;
        float waited = Time.time - scareEndedAt;
        if (waited >= (leaving ? scareTimeLeaving : scareTime))
            Attack("scared him and he stayed " + waited.ToString("F0") + " s, " + body.ToString("F1") + " m (07 p. 9)");
    }

    // It sees him run away, or lost him from sight while he was running away.
    private bool RunsFromScare(bool sees)
    {
        if (sees)
            return reaction.Current == PlayerAction.RunsAway;

        Vector3 velocity = Flat(Knowledge.LastKnownVelocity);
        Vector3 away = Flat(Knowledge.LastSeenPosition - transform.position);
        return scareUnseenFor >= 0.3f && velocity.magnitude >= reaction.runSpeed && Vector3.Dot(velocity, away) > 0f;
    }

    // ---------------------------------------------------------------
    // Ways out.
    // ---------------------------------------------------------------
    // He runs: a chase with mercy, after it always stalking.
    private void CheckChase(string why)
    {
        if (impatient)
            ChaseAfterMeeting(why);
        else
            ChaseWithMercy(goodMercy, why, true);
    }

    // The same meeting goes on: its number, warning and "wrong start" stay.
    private void BackToFaceOff(string why)
    {
        bool later = impatient;
        if (!later)
            faceOffEndedAt = checkFaceOffEnd;               // else the first meeting would come back as the second
        pendingWarned = warned;
        pendingWrongStart = !later && wrongStart;
        Knowledge.SetLoseContactTime(loseContactTime);
        Movement.SetSpeedMultiplier(1f);
        StartFaceOff(DistanceToPlayer(), "found him - the same meeting goes on: " + why);
    }

    // --- Helpers ---
    private void LookAt(Vector3 point)
    {
        if (vision != null)
            vision.SetLookTarget(point + Vector3.up);
    }

    // From the bear's fixed-shape body to him (D-120).
    private float CheckDistance()
    {
        Vector3 him = Knowledge.Player.position;
        return bodyPoints != null && bodyPoints.Active ? bodyPoints.DistanceFromFixedBody(him) : FlatDistance(him, transform.position);
    }
}
