using UnityEngine;

// =====================================================================
// BearFaceOffState, part 4 (26.12): the decision window before the hunt.
// Canon - 10_Bear_Hunt.md p. 2-3 (D-115, D-133), 07 p. 4-5.
// "partial" = the same class in several files.
//
// Good, face-off: he turns his back and walks off, or he runs. The bear
// does not stand and does not decide at once:
//   1. it goes after him at his pace and keeps the distance it had;
//   2. walking and running are counted apart; as soon as one of them has
//      lasted decideTime (1.5 s) - ONE roll:
//        walked -> hunt 30% / stalking 70%
//        ran    -> hunt 50% / chase with mercy 50%
//   3. he turns to it, stops or backs away in time -> the count is over,
//      the face-off goes on;
//   4. he went out of sight while going away -> it decides at once by
//      what it saw. He stood or backed away -> not here: 07 p. 9.
//
// Not here (the old rules stay): he ran during the trial, or walked / ran
// after the last warning in a meeting 2+ -> attack; Medium and Angry.
// Use Hunt off -> exactly as before 26.12.
//
// An action that plays (hind legs, paw slam) is cut only when he does not
// look AND the bear has to go after him (07 "common", D-134).
// =====================================================================
public partial class BearFaceOffState
{
    [Header("Hunt: the decision window (10_Bear_Hunt p. 3, 26.12, D-133)")]
    [Tooltip("Good: he walks off or runs from the face-off -> the bear follows him, then one roll: the hunt or the old way. Needs BearHuntState on the bear. Off - exactly as before 26.12.")]
    public bool useHunt = true;
    [Tooltip("TEST: the roll always gives the hunt. For the game - off.")]
    public bool testHuntAlways = false;
    [Tooltip("He turned his back and walked off: the chance of the hunt (the rest - stalking).")]
    [Range(0f, 1f)] public float huntIfWalked = 0.3f;
    [Tooltip("He ran: the chance of the hunt (the rest - a chase with mercy).")]
    [Range(0f, 1f)] public float huntIfRan = 0.5f;
    [Tooltip("Walking or running this long (s) - the bear decides.")]
    public float decideTime = 1.5f;
    [Tooltip("In the window it goes after him not faster than this (m/s).")]
    public float windowMaxSpeed = 9.5f;
    [Tooltip("Out of its sight this long (s) while going away -> it decides at once.")]
    public float windowLostAfter = 0.5f;

    private BearHuntState hunt;
    private bool huntSearched;
    private bool deciding;
    private float decidingPhase = -1f;      // the face-off the window belongs to (its phaseStart)
    private float walkedFor;
    private float ranFor;
    private float windowKeep;               // the distance it had when he turned
    private Answer answerBefore;
    private bool windowCut;                 // an action was cut in this window

    // ---------------------------------------------------------------
    // One fork in UpdateFaceOff. True = this frame is handled here.
    // ---------------------------------------------------------------
    private bool UpdateHuntWindow(PlayerAction act, Vector3 player, float distance)
    {
        if (deciding && decidingPhase != phaseStart)
            deciding = false;                               // that face-off is over

        if (!HuntAllowed(act))
        {
            CancelWindow(act + " - the old rules decide");
            return false;
        }

        bool goes = act == PlayerAction.RunsAway || act == PlayerAction.WalksAway;
        if (act == PlayerAction.WalksAway && goodStep == GoodStep.Trial && BacksWithEyesOff())
            goes = false;                                   // he only looks elsewhere (07 p. 2c)

        if (!deciding)
        {
            if (!goes || !Knowledge.IsSeeingPlayer)
                return false;

            // 27.12: it already watches / follows / tries him (07 p. 2, 8) - a glance or a
            // step aside must not break that (test 26.12: a rush was cut after 0.4 s). The
            // old code goes on; the window takes over just before the old rule would answer.
            bool already = goodStep != GoodStep.Reading;
            if (already && act == PlayerAction.WalksAway && reaction.TimeInCurrent < bluffConfirm - 0.1f)
                return false;
            StartWindow(act, distance);
            if (already && act == PlayerAction.WalksAway)
                walkedFor = reaction.TimeInCurrent;         // these seconds count
        }

        // Out of sight while going away: it saw him leave - no more waiting.
        if (!Knowledge.IsSeeingPlayer && Knowledge.TimeSinceSeen >= windowLostAfter)
        {
            Decide(ranFor > walkedFor, "went out of its sight");
            return true;
        }

        if (!goes)
        {
            CancelWindow("he " + act + " - the face-off goes on");
            return false;
        }

        if (act == PlayerAction.RunsAway)
            ranFor += Time.deltaTime;
        else
            walkedFor += Time.deltaTime;

        if (ranFor >= decideTime || walkedFor >= decideTime)
        {
            Decide(ranFor >= decideTime, "in sight");
            return true;
        }

        GoAfterHim(player, distance);
        return true;
    }

    // Where the canon has another answer, the old code gives it.
    private bool HuntAllowed(PlayerAction act)
    {
        if (!useHunt || Mood != BearMoodLevel.Good || pressing || goodStep == GoodStep.Victory)
            return false;
        if (impatient && warned)
            return false;                                   // meeting 2+, after the warning: attack (07 p. 8)
        if (trialLeft >= 0f && act == PlayerAction.RunsAway)
            return false;                                   // ran during the trial: attack (07 p. 2c)

        if (!huntSearched)
        {
            huntSearched = true;
            hunt = GetComponent<BearHuntState>();
            if (hunt == null)
                Debug.LogWarning("[FaceOff] Use Hunt is on, but BearHuntState is missing on the bear - the old rules work. Tools -> Bear -> Assign Sounds adds it.");
        }
        return hunt != null;
    }

    private void StartWindow(PlayerAction act, float distance)
    {
        deciding = true;
        decidingPhase = phaseStart;
        walkedFor = 0f;
        ranFor = 0f;
        windowCut = false;
        windowKeep = distance;

        StopClosingIn();
        rushing = false;
        advanceUntil = -1f;
        answerBefore = answer;
        answer = Answer.Follow;                             // it walks: no standing threats, no Stop() every frame
        Log("WINDOW: he " + act + " at " + distance.ToString("F0") + " m - goes after him at his pace, decides after " +
            decideTime.ToString("F1") + " s (10 p. 3)");
    }

    private void CancelWindow(string why)
    {
        if (!deciding)
            return;
        deciding = false;
        answer = answerBefore;
        if (goodStep == GoodStep.Trial)
            nextRushAt = Mathf.Max(nextRushAt, Time.time + 2f);     // the trial goes on, not with a rush at once
        Movement.Stop();
        Movement.SetSpeedMultiplier(1f);
        Log("WINDOW over: " + why + " (walked " + walkedFor.ToString("F1") + " s, ran " + ranFor.ToString("F1") + " s)");
    }

    // At his pace, the distance it had when he turned. An action is cut only
    // if he does not look and really gets away (07 "common", D-134).
    private void GoAfterHim(Vector3 player, float distance)
    {
        if (display != null && display.IsBusy && !windowCut)
        {
            bool getsAway = reaction.Speed >= reaction.slowBackSpeed;
            if (!getsAway || SeenShare() > 0.05f)
            {
                Movement.Stop();
                Movement.FaceTowards(player, turnSpeed * 0.3f);
                return;                                     // it ends by itself
            }
            display.Abort();
            windowCut = true;                               // it still blends out for a moment
            Log("WINDOW: he does not look - cuts the action and goes after him (D-134)");
        }

        if (distance < windowKeep - 1f)
        {
            Movement.Stop();
            Movement.FaceTowards(player, turnSpeed);
            return;
        }
        float speed = reaction.Speed + (distance > windowKeep + 2f ? followCatchUp : 0f);
        Movement.SetSpeed(Mathf.Clamp(speed, 1.2f, windowMaxSpeed));
        Repath(player);
    }

    // ---------------------------------------------------------------
    // One roll (10 p. 2). Everything but the hunt - the old ways out.
    // ---------------------------------------------------------------
    private void Decide(bool ran, string where)
    {
        deciding = false;
        answer = answerBefore;

        float chance = testHuntAlways ? 1f : ran ? huntIfRan : huntIfWalked;
        float roll = Random.value;
        bool hunts = roll < chance;
        string why = "he " + (ran ? "ran" : "turned his back and walked off") + " (" + where + ", walked " +
                     walkedFor.ToString("F1") + " s, ran " + ranFor.ToString("F1") + " s; hunt " +
                     Mathf.RoundToInt(chance * 100f) + "%, rolled " + Mathf.RoundToInt(roll * 100f) + ")";

        if (hunts)
        {
            Log("DECIDES: HUNT - " + why);
            hunt.Begin("meeting " + meetingNo + ", " + why);
            ChangeState(BearState.Hunt);
            return;
        }

        if (!ran)
        {
            Log("DECIDES: STALKING - " + why);
            ToStalk("he turned his back and walks off (07 p. 4)");
            return;
        }

        Log("DECIDES: CHASE with mercy - " + why);
        if (impatient)
            ChaseAfterMeeting("he runs before its warning (meeting " + meetingNo + ", 07 p. 5)");
        else
            ChaseWithMercy(goodMercy, "he runs (good mood, 07 p. 5)", true, true);
    }

    // BearHuntState, when it ends: the hunt was a part of this meeting, so
    // the time to the next one is counted from its end (10 p. 7.3).
    public void MeetingEndedNow()
    {
        faceOffEndedAt = Time.time;
    }
}
