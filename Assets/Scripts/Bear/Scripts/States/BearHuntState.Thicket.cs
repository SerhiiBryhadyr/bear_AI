using UnityEngine;

// =====================================================================
// BearHuntState, part 3 (27.12): after the hunt it waits in the thicket
// (10_Bear_Hunt.md p. 7.2, D-140). It stands, silent, faces him and lets
// HIM make the distance. It leaves the thicket when:
//   - he is farther than the limit (35-40 m)      -> stalking from afar;
//   - he comes within thicketFaceOff of its body  -> face-off, a new meeting;
//   - he saw it and walks at it                   -> face-off at once;
//   - he stands thicketImpatience s               -> face-off (07 p. 1d);
//   - no sight and no sound for lostInThicket s   -> stalking (it searches).
// Hold In Thicket off -> as on 26.12: stalking at once.
// =====================================================================
public partial class BearHuntState
{
    [Header("In the thicket after the hunt (p. 7.2, 27.12)")]
    [Tooltip("Off - as on 26.12: stalking begins as soon as it is in the thicket.")]
    public bool holdInThicket = true;
    [Tooltip("He is this close (m) to its body -> it comes out itself: a face-off.")]
    public float thicketFaceOff = 8f;
    [Tooltip("He stands this long (s) -> face-off.")]
    public float thicketImpatience = 12f;
    [Tooltip("No sight and no sound this long (s) -> stalking (28.12; was 10: he got 60 m away meanwhile, and the stalking had to run after him in the open).")]
    public float lostInThicket = 3f;

    private bool holding;
    private float holdSince;
    private float holdLimit;
    private int holdNoticed;
    private float holdStands;

    private void StartHold(Vector3 player)
    {
        holding = true;
        holdSince = Time.time;
        holdStands = 0f;
        holdNoticed = Knowledge.NoticedCount;
        Vector2 far = faceOff != null ? faceOff.farPhaseDistance : new Vector2(35f, 40f);
        holdLimit = Random.Range(far.x, far.y);
        Knowledge.SetLoseContactTime(lostInThicket + 5f);
        Movement.Stop();
        Log("IN THE THICKET, " + FlatDistance(transform.position, player).ToString("F0") + " m from him: stands and waits till he is " +
            holdLimit.ToString("F0") + " m away");
    }

    private void UpdateHold(Vector3 player)
    {
        Movement.FaceTowards(player, 120f);
        float distance = FlatDistance(transform.position, player);
        bool contact = Knowledge.TimeSinceContact < 1f;

        // He stands: a short loss of sight does not clear it (D-124).
        if (Knowledge.IsSeeingPlayer)
            holdStands = Flat(Knowledge.LastKnownVelocity).magnitude < 0.5f ? holdStands + Time.deltaTime : 0f;
        else if (Knowledge.TimeSinceSeen > 8f || Knowledge.TimeSinceHeard < 1f)
            holdStands = 0f;
        else if (holdStands > 0f)
            holdStands += Time.deltaTime;

        float body = bodyPoints != null && bodyPoints.Active ? bodyPoints.DistanceFromFixedBody(player) : distance;
        if (contact && body <= thicketFaceOff)
            HoldToFaceOff(distance, "he came within " + body.ToString("F1") + " m of the thicket");
        else if (contact && Knowledge.NoticedCount > holdNoticed && distance <= 20f && reaction != null && reaction.Current == PlayerAction.Approaches)
            HoldToFaceOff(distance, "he saw it in the thicket and walks at it");
        else if (holdStands >= thicketImpatience && Knowledge.IsSeeingPlayer)
            HoldToFaceOff(distance, "he stands " + holdStands.ToString("F0") + " s - it is impatient");
        else if (distance >= holdLimit)
            HoldToStalk("he is " + distance.ToString("F0") + " m away");
        else if (Knowledge.TimeSinceContact >= lostInThicket)
            HoldToStalk("no sight and no sound for " + lostInThicket.ToString("F0") + " s");
    }

    private void HoldToFaceOff(float distance, string why)
    {
        holding = false;
        End(leaveWhy + "; waited in the thicket " + (Time.time - holdSince).ToString("F0") + " s - " + why + " -> FACE-OFF");
        if (faceOff == null)
        {
            ToFarStalk();
            return;
        }
        faceOff.Begin(distance, "after the hunt: " + why);
        ChangeState(BearState.FaceOff);
    }

    private void HoldToStalk(string why)
    {
        holding = false;
        End(leaveWhy + "; waited in the thicket " + (Time.time - holdSince).ToString("F0") + " s - " + why);
        ToFarStalk();
    }
}
