using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearFaceOffState, part 3 (24.12): the same meeting goes on (D-127) and
// the bear comes out of its own bush (D-128). Canon - 07 p. 4 and "common".
// "partial" = the same class in several files.
//
// D-127. A meeting that was only INTERRUPTED (he turned his back, walked
// off, was found not looking) goes on when he looks at the bear again
// soon: the same number, its warning and "wrong start" stay. A FINISHED
// one (won, right retreat, bluff, mercy, left after the scare) does not.
// When - BearStalkState.AfterFaceOff.
//
// D-128. Its own bush stands between them: he does not see the bear, so
// threats there are for nobody. It starts none and walks out at him until
// its front half is in the open. Not closer than comeOutKeep to him; a
// stone / trunk in the way or no room - a step aside (RegainSight).
// =====================================================================
public partial class BearFaceOffState
{
    [Header("Its own bush: comes out at him (24.12, D-128)")]
    [Tooltip("Good: its own bush hides it from him -> no new threats inside, it walks out at him until its front half is in the open. Off - as before 24.12 (threatens in the bush, steps aside).")]
    public bool comeOutOfBush = true;
    [Tooltip("Not closer to him than this (m, from the bear's body).")]
    public float comeOutKeep = 8f;
    [Tooltip("Looks for the edge of the bush at most this far ahead (m).")]
    public float comeOutMax = 7f;
    [Tooltip("Walks out at this speed (m/s).")]
    public float comeOutSpeed = 1.8f;
    [Tooltip("He sees at least this share of the bear -> it is in the open enough.")]
    [Range(0f, 1f)] public float comeOutSeen = 0.6f;

    // ----- D-127 -----
    public bool MeetingInterrupted => meetingInterrupted;

    private bool meetingInterrupted;        // the last meeting was cut short, not finished
    private bool pendingResume;
    private float beforeThisMeeting = -999f;    // the end of the meeting BEFORE this one

    // ----- D-128 -----
    private bool comingOut;
    private int comeOutTries;

    // Called on the ways to stalking, before the phase changes.
    // Leaving to cover, withdrawing and the scare are finished by themselves.
    private void MarkInterrupted()
    {
        bool scared = phase == Phase.Check && checkStep == CheckStep.Scare;
        meetingInterrupted = Mood == BearMoodLevel.Good && !scared && (phase == Phase.FaceOff || phase == Phase.Check);
    }

    // BearStalkState, instead of Begin(): then it switches the state.
    public void ResumeMeeting(float distance, string why)
    {
        Begin(distance, "the same meeting goes on: " + why, -1f, warned, !impatient && wrongStart);
        pendingResume = true;
    }

    // OnEnable. True = the same meeting: its number does not grow.
    private bool TakeResume()
    {
        bool resume = pendingResume && hasPending;
        pendingResume = false;
        meetingInterrupted = false;
        if (!resume)
            beforeThisMeeting = faceOffEndedAt;
        else if (!impatient)
            faceOffEndedAt = beforeThisMeeting;             // else the first meeting would come back as the second
        return resume;
    }

    // ---------------------------------------------------------------
    // D-128. True = this frame it only comes out (no threats). What he
    // does still counts: he runs, walks off, backs away - the rules go on.
    // ---------------------------------------------------------------
    private bool ComesOutOfBush(PlayerAction act, Vector3 player, float distance)
    {
        if (!comeOutOfBush || Mood != BearMoodLevel.Good || (display != null && display.IsBusy))
            return false;

        if (comingOut && !Advancing)
            comingOut = false;                              // it is there

        if (!comingOut && (SeenShare() >= comeOutSeen || !StartComingOut()))
            return false;

        return act == PlayerAction.Stands || act == PlayerAction.SideSteps || act == PlayerAction.Unknown;
    }

    // Looks for the nearest point toward him where the front half is out.
    private bool StartComingOut()
    {
        if (!comeOutOfBush || Mood != BearMoodLevel.Good || comeOutTries >= 3 ||
            goodStep == GoodStep.SeeOff || goodStep == GoodStep.Escort || !OwnBushBlocks())
            return false;

        Vector3 him = Knowledge.EstimatePlayerPosition(3f);
        Vector3 to = Flat(him - transform.position);
        float left = to.magnitude;
        if (left < 0.5f)
            return false;
        to /= left;

        float ahead = MuzzleAhead();
        float eyeUp = vision.eyes != null ? vision.eyes.position.y - transform.position.y : 1.5f;
        Vector3 target = him + Vector3.up * 1.2f;

        for (float step = 1f; step <= comeOutMax && left - step - ahead >= comeOutKeep; step += 0.5f)
        {
            if (!NavMesh.SamplePosition(transform.position + to * step, out NavMeshHit hit, 1f, NavMesh.AllAreas))
                break;                                      // nowhere to stand farther on
            Vector3 middle = hit.position + Vector3.up * 1f;
            if (Physics.CheckSphere(middle, 0.4f, vision.foliageLayers, QueryTriggerInteraction.Collide))
                continue;                                   // its middle is still in the bush

            Vector3 eye = hit.position + to * ahead + Vector3.up * eyeUp;
            Vector3 dir = (target - eye).normalized;
            if (Physics.Raycast(eye, dir, ownObstacleDistance, vision.blockingLayers | vision.foliageLayers, QueryTriggerInteraction.Collide))
                continue;                                   // one more bush right before its eyes

            comeOutTries++;
            comingOut = true;
            advanceTarget = hit.position;
            advanceUntil = Time.time + step / comeOutSpeed + 1.5f;
            Movement.SetSpeed(comeOutSpeed);
            Movement.MoveTo(advanceTarget);
            Log("its own bush hides it from him (he sees " + Mathf.RoundToInt(SeenShare() * 100f) + "%) - comes out at him " + step.ToString("F1") +
                " m, " + (left - step - ahead).ToString("F0") + " m to him then (try " + comeOutTries + ", D-128)");
            return true;
        }
        return false;
    }

    // The first thing on the line to him is a bush right at the bear.
    private bool OwnBushBlocks()
    {
        if (vision == null || Knowledge.Player == null)
            return false;
        Vector3 eye = vision.eyes != null ? vision.eyes.position : transform.position + Vector3.up * 1.5f;
        Vector3 dir = Knowledge.EstimatePlayerPosition(3f) + Vector3.up * 1.2f - eye;

        // A ray that starts inside a collider does not hit it - ask separately.
        if (Physics.CheckSphere(eye, 0.1f, vision.foliageLayers, QueryTriggerInteraction.Collide))
            return true;

        RaycastHit[] hits = Physics.RaycastAll(eye, dir.normalized, Mathf.Min(ownObstacleDistance, dir.magnitude),
                                               vision.blockingLayers | vision.foliageLayers, QueryTriggerInteraction.Collide);
        float nearest = float.MaxValue;
        bool bush = false;
        foreach (RaycastHit h in hits)
        {
            if (h.transform.IsChildOf(transform) || h.transform.IsChildOf(Knowledge.Player) || h.distance >= nearest)
                continue;
            nearest = h.distance;
            bush = (vision.foliageLayers.value & (1 << h.collider.gameObject.layer)) != 0;
        }
        return bush;
    }

    // How much of the bear he sees now (0-1).
    private float SeenShare()
    {
        if (playerSight == null && Knowledge.Player != null)
            playerSight = Knowledge.Player.GetComponent<PlayerSightOfBear>();
        return playerSight != null ? playerSight.VisibleShare : 1f;
    }
}
