using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearFaceOffState - the Encounter face to face, by mood (D-52,
// Ideas/Rear_Pursuit_Moods.md). Moved out of BearRearPursuitState on
// 21.11 without changing the behaviour (G-12: the face-off got a second
// user - the surprise meeting at close range, D-57).
//
// Who starts it: whoever calls Begin() and then ChangeState(FaceOff),
// like BearChaseState.Prepare(). Now - pattern 1 when the player has
// noticed the bear; the close encounter (BearCloseEncounterState, D-75:
// they saw each other, a roar from behind, he turned while it backed
// off); BearBoundaries (Good: the last warning, D-75). Later - being
// spotted while stalking (D-41).
//
// 1. FACE-OFF: the bear stops, watches reactionDelay seconds, then
//    reads what the player does (BearPlayerReaction) and answers by
//    the mood table (D-52):
//                      Good             Medium               Angry
//    comes at it       roar, last       attack               attack
//                      warning; comes
//                      on -> attack (25.11, D-75)
//    runs              chase, mercy 95% chase, mercy 50%     attack
//    walks away        stalks him       hunt (*)             hunt (*)
//    (bluff)           (27.11)
//    backs away        watches, lets    follows ~4 s; not    attack
//                      him go           slowed -> attack
//    backs slowly /    watches, lets    aggressive threat;   hesitates,
//    stands            him go           must HIDE within     attacks in 3-8 s
//                                       15 s, else attack
//    turns away after  stalks again     chase, mercy 50%     attack
//    backing (a look away shorter than turnAwayGrace - to see where he
//    goes - does not count; counted from the turn, also while he is out
//    of sight - 11.11)
//    hides             lets him go      LOST (2)             attack
//    Good / Medium let him go when he is backOffGain farther than where
//    the face-off began (not closer than releaseDistance).
//    (*) hunt - BearHuntState, step 4. Until it exists: Medium - 50%
//        attack / 50% lets him go, Angry - attack.
// 2. LOST behind cover (Medium, 11.11): from the moment he is out of
//    sight the bear listens harder (hearingBoost, BearHearing); a walk /
//    run heard -> chase. Hidden hiddenTime -> SEARCH (BearAreaSearch):
//    the place where it saw him last, then X, Y, Z, looking around at
//    each; a quiet step -> the next point is there. Not found -> it
//    REMEMBERS him memoryTime seconds, wandering (patrol points) with
//    normal ears. Search or memory: sees him walk / run away or hears a
//    walk / run -> chase; sees him stand / back away / come -> FACE-OFF
//    again with only refindEscapeTime to hide; found findsToAttack
//    times -> attack. Memory over -> forgets him (no long ignoring).
// 3. END: chase or attack (BearChaseState), RUNS TO COVER and watches
//    him from there (25.11, D-77; it was "walks away for show" on open
//    ground): BearCoverFinder picks a thicket, not a lone bush; it trots
//    there (walks if near), stands front-on to him and watches. He comes
//    within ambushDistance -> it bursts out and attacks (any mood). He
//    goes away / hideTime is over -> stalking (patterns wait
//    leavePatternPause). NO cover around and he holds his ground -> it
//    does not leave: PRESSES him (Good too): one threat level up every
//    pressureStep s he stands, after the lunge he still stands -> attack;
//    backing away calms it, far -> stalking. Or back to stalking, or the
//    player is lost (D-20). TimeSinceEnded - read by pattern 1.
// 4. WHAT THE PLAYER SEES (D-76, 25.11): BearThreatDisplay shows threat
//    levels 0-3 (stares / rears up -> angry stance + huff -> paw slam +
//    roar -> lunge + roar), one step at a time (WantedLevel). An action
//    is never cut: the decisions above wait until it ends. Contact - he
//    is contactDistance from the bear's body - is an attack at once,
//    from any phase, even in the middle of an action.
// 5. GOOD, 27.11 (D-83, addition of 26.11):
//    - MEETINGS 2, 3, 4+ - rewritten on 30.11, see 8.
//    - First meeting: he turns his back and walks off -> it stalks him
//      (a wrong move; was: threat, then cover). He backs away
//      bluffChargeAfterBacking s in sight -> one roll, bluffChargeChance:
//      BLUFF CHARGE (a chase that always veers off - BearChaseState
//      mercy - runs off into the forest, lets him go).
//    - He does not back away and is closer than goodLevel2Distance /
//      goodLevel3Distance -> threat level 2 / 3.
// 6. GOOD, FIRST MEETING by 07_Bear_Moods.md (29.11, B-11) - replaces
//    "watches 8-12 s -> runs to cover -> ambush" and the 10% bluff roll:
//    - p. 2, he backs away: branchAfterBacking s or branchGain m (or the
//      meeting began farther than farMeeting -> at once withdraw) -> one
//      branch: a) BLUFF CHARGE branchBluff -> stalking (not patrol);
//      b) ESCORT branchEscort: rush a few m toward him, paw slam + roar,
//      follows him escortFollowTime s at escortDistance, then withdraws;
//      c) WITHDRAW (the rest): walks out of his sight to cover -> stalking.
//    - p. 3, he stands: staged advance - after every level up a step of
//      advanceStep m toward him; after the lunge he still stands
//      pressureAttackAfter s -> attack. Backs away -> p. 2.
//    - Good in cover (he hid): no ambush - he comes close -> it steps out.
//    (p. 2 branches a / b / c - replaced on 29.11 night, see 7.)
// 7. GOOD, FIRST MEETING, 07 p. 2 rewritten (29.11 night, B-11):
//    - RIGHT START: within orientTime s he backs away slowly (S+Shift /
//      crouched) -> SEE-OFF: it only watches him go; out of its sight ->
//      it lets him go (graceTime s - he may even run), then patrols.
//    - WRONG START: S for wrongStartBacking s (or he stood too long) ->
//      it FOLLOWS him openly at his pace, followDistance m behind. S
//      bluffAfterBacking s more -> bluff charge -> stalking (no room to
//      veer off -> attack). Slow backing -> the TRIAL: trialTime s of slow
//      backing facing it; it follows and RUSHES at him every rushEvery s
//      (stops rushStopDistance m from him, the last one lastRushDistance m;
//      paw slam + roar). He stood through a rush: rushStandBonus s off.
//      Looked away lookAwayTime s -> a rush, the trial starts again. Ran ->
//      attack; came at it -> attack; walked off -> stalking (p. 4); stood
//      trialStandPause s outside a rush -> p. 3. Done -> a gesture
//      (BearThreatDisplay.LetGoGesture), walks away departDistance m /
//      out of his sight -> lets him go (graceTime s).
//    - After it let him go once, every next face-off is the second meeting
//      (07 p. 8), no time limit. testFirstMeetingOnly - for tests.
// 8. GOOD, MEETINGS 2, 3, 4+ by 07 p. 8 (30.11, D-86; 1.12) - separate
//    meetings with alike rules, numbered over the whole game (goodMeetings):
//    - CALM OPENING (1.12) like the first: looks at him / rears up. RIGHT
//      RETREAT: slow backing (S+Shift / crouched) begun within laterWindow s
//      of the face-off's start and held slowBackConfirm s. Then by the
//      meeting number: 2nd - follows him followChance2 (followMeters2 m),
//      else only watches him go; 3rd - followChance3 (followMeters3 m); 4th+
//      - a SHORT TRIAL (shortTrialTime s, at most shortTrialMaxRushes
//      rushes, the mistakes of p. 2c). Slow backing begun too late - the
//      short trial too. S bluffAfterBacking s -> bluff charge -> stalking.
//    - He stands after the window: closer than laterLungeDistance - the
//      lunge + sharp roar (the last warning); farther - it walks at him
//      first (CloseIn). After the lunge he stands standWarnAfter s -> one
//      more warning (paw slam + roar); impatientAttackAfter s more -> attack.
//    - Before the lunge (no warning yet, D-50): walks off -> stalking (p. 4),
//      runs -> a chase with mercy (p. 5), comes at it -> p. 6. After it:
//      walks / runs off, comes at it -> attack.
//    - The meeting is over and he is alive -> no patrol, no grace. He still
//      watches it: it walks away and looks back over its shoulder every
//      glanceEvery s; he does not look / hid -> STALKING from afar,
//      farPhaseTime s at farPhaseDistance m, the patterns wait as long
//      (BearStalkState.FarPhaseNext; the old "noticed" does not count).
// =====================================================================
public partial class BearFaceOffState : BearStateBehaviour    // part 2 - BearFaceOffState.HidingCheck.cs (22.12)
{
    public override BearState Id => BearState.FaceOff;

    [Header("Face-off (D-52)")]
    [Tooltip("After being noticed the bear watches this long (s) before it reads what the player does.")]
    public float reactionDelay = 0.8f;
    [Tooltip("'Comes at the bear' counts only this fast (m/s)...")]
    public float approachAttackSpeed = 1f;
    [Tooltip("...and only after he really got this much closer (m) walking toward it: turning around on the move is no reason to attack (11.11).")]
    public float approachGain = 2f;

    [Header("07 p. 8 'comes at the bear - pressure' (21.12, D-121)")]
    [Tooltip("Good, meetings 2+: it sums how far he came at it in this meeting - only his own moves toward it (small steps too), backing subtracts, its own steps do not count, only while it sees him; counted even while an action plays (test 21.12: he walked 19 -> 14 m during its rear-up - no answer). Off - as before 21.12.")]
    public bool approachCounting = true;
    [Tooltip("He came this far at it (m) -> threat level 1 (angry stance, huff).")]
    public float approachLevel1 = 1.5f;
    [Tooltip("He came this far at it (m) -> threat level 2 (paw slam + roar).")]
    public float approachLevel2 = 3f;
    [Tooltip("He came this far at it (m) -> the lunge + sharp roar, the last warning (07 p. 6); a playing action is cut.")]
    public float approachWarnAt = 4f;
    [Tooltip("After any last warning he came this much closer (m) -> attack (07 p. 6).")]
    public float approachAttackAfterWarn = 2f;
    [Tooltip("Backing away (S or S+Shift) this long (s) = 'he has backed away': turning away after it is not a bluff. Standing does not count.")]
    public float backedAwayTime = 1f;
    [Range(0f, 1f)] public float goodMercy = 0.95f;
    [Range(0f, 1f)] public float mediumMercy = 0.5f;
    [Tooltip("Good: watches the backing / standing player this long (s, random), then turns and leaves. 8-12 s from 25.11 (D-76): time for 2-3 threat actions.")]
    public Vector2 goodWatchTime = new Vector2(8f, 12f);
    [Tooltip("Good, bluff: threatens (growls, hind legs) this long (s), then leaves.")]
    public float threatTime = 4f;
    [Tooltip("Medium, backing at normal speed: follows him this long (s); he does not slow down -> attack.")]
    public float mediumFollowTime = 4f;
    [Tooltip("Medium, until the hunt exists (step 4): chance it attacks after a bluff.")]
    [Range(0f, 1f)] public float mediumBluffAttack = 0.5f;
    [Tooltip("Angry, slow backing / standing: attacks at a random moment in this range (s).")]
    public Vector2 angryHesitation = new Vector2(3f, 8f);
    [Tooltip("Good lets him go when he is at least this far (m)...")]
    public float releaseDistance = 25f;
    [Tooltip("...and this much farther (m) than where the face-off began (10.11: noticed at 26 m must not mean 'already far').")]
    public float backOffGain = 10f;
    [Tooltip("A look away shorter than this (s) - to see where he goes while backing - is not 'turned away'.")]
    public float turnAwayGrace = 2f;
    [Tooltip("Walking away (without backing first) counts as a bluff only after this long (s): a step aside or turning on the spot is not a bluff (11.11).")]
    public float bluffConfirm = 1f;
    [Tooltip("Medium, slow backing / standing: he must hide from the bear within this time (s) from the face-off, or it attacks. Only cover saves (10.11).")]
    public float mediumEscapeTime = 15f;
    [Tooltip("Hidden from the bear this long (s) -> Good lets him go, Medium listens first.")]
    public float hiddenTime = 2f;
    [Tooltip("A step at least this loud (hearing radius, m) counts: walk 10, run 20 (back 7, slow back 4, crouch 2.5).")]
    public float loudStep = 10f;

    [Header("Lost behind cover (Medium, 11.11)")]
    [Tooltip("Out of sight -> listens harder: hearing radius x this (run 50, walk 25, back 17, slow back 10, crouch 6 m) until the search ends.")]
    public float hearingBoost = 2.5f;
    [Tooltip("The search did not find him -> remembers him this long (s): a walk / run heard, or seeing him, still means him.")]
    public float memoryTime = 30f;
    [Tooltip("Wanders at this speed (x normal) while it remembers him.")]
    public float memoryWalkSpeed = 0.7f;
    [Tooltip("Found him again and he stands / backs away: he must hide within this time (s) - shorter than the first time.")]
    public float refindEscapeTime = 8f;
    [Tooltip("Found him again this many times -> attack, he keeps hanging around (2 = the third meeting).")]
    public int findsToAttack = 2;
    [Tooltip("Forgets him: ignores him only this long (s) - just so BearBrain sends it on patrol, not to search again.")]
    public float forgetIgnoreTime = 2f;

    [Header("Good: the last warning (D-75, 25.11)")]
    [Tooltip("Roar before the attack when he comes at a Good bear. Empty -> the warning roar of BearRearPursuitState.")]
    public AudioClip warningRoarClip;
    [Range(0f, 1f)] public float roarVolume = 1f;

    [Header("Leaving to cover (D-77, 25.11)")]
    [Tooltip("Runs to cover at this speed (m/s): a trot, not a full run.")]
    public float coverRunSpeed = 6f;
    [Tooltip("Cover nearer than this (m) - it walks there.")]
    public float coverWalkIfCloser = 12f;
    public float coverWalkSpeed = 2.5f;
    [Tooltip("Gives up getting there after this long (s) and hides where it is.")]
    public float coverMaxRunTime = 12f;
    [Tooltip("In cover: he comes this close to the bear's body (m) -> it bursts out and attacks (any mood).")]
    public float ambushDistance = 8f;
    [Tooltip("In cover: he is this far (m) -> stalking.")]
    public float hideReleaseDistance = 35f;
    [Tooltip("In cover this long (s) -> stalking.")]
    public float maxHideTime = 25f;
    [Tooltip("In cover it sees him come at it at least this fast (m/s), closer than coverStepOutDistance -> steps out: Good - the last warning, others - attack (26.11).")]
    public float coverChargeSpeed = 3f;
    public float coverStepOutDistance = 25f;
    [Tooltip("In cover it neither sees nor hears him this long (s) -> goes to look (stalking).")]
    public float coverBlindTime = 3f;
    [Tooltip("After the face-off the patterns wait this long (s).")]
    public float leavePatternPause = 60f;

    [Header("No cover: presses him to leave (25.11)")]
    [Tooltip("He stands: one threat level up every this many seconds (Good too, up to the lunge).")]
    public float pressureStep = 4f;
    [Tooltip("After the lunge (level 3) he still stands this long (s) -> attack, even Good.")]
    public float pressureAttackAfter = 3f;

    [Header("Contact")]
    [Tooltip("During the face-off the player is lost after this long without sight and sound (s) - the same as in pattern 1.")]
    public float loseContactTime = 15f;
    [Tooltip("He is this close to the bear's body (m, BearBodyPoints) -> attack at once, from any phase, even in the middle of a threat action (25.11). The lunge moves the muzzle ~1 m forward - it reaches him too.")]
    public float contactDistance = 1f;

    [Header("Threat the player sees (D-76, 25.11)")]
    [Tooltip("Good: he stands (or walks off pretending) this long (s) -> level 1 'go away' (the angry stance). Backing away brings it down.")]
    public float goodLevel1After = 3f;
    [Tooltip("Good: he does not back away and is closer than this (m) -> level 2: paw slam + sharp roar (27.11).")]
    public float goodLevel2Distance = 10f;
    [Tooltip("Good: he does not back away and is closer than this (m) -> level 3: lunge + sharp roar (27.11).")]
    public float goodLevel3Distance = 6f;

    [Header("Good: meetings 2, 3, 4+ (07 p. 8, 30.11)")]
    [Tooltip("A face-off this soon (s) after the last one ended is the next meeting (after 'lets him go' - any time): it opens with the lunge + sharp roar.")]
    public float secondMeetingMemory = 120f;
    [Tooltip("The right retreat: slow backing (S+Shift / crouched) begun within this long (s) of the lunge's start and held slowBackConfirm s.")]
    public float laterWindow = 2f;
    [Tooltip("Meeting 2, the right retreat: the chance it follows him...")]
    [Range(0f, 1f)] public float followChance2 = 0.35f;
    [Tooltip("...this far (m, random) - at his pace, growls, no rushes; then watches him go.")]
    public Vector2 followMeters2 = new Vector2(8f, 12f);
    [Tooltip("Meeting 3: the chance it follows him...")]
    [Range(0f, 1f)] public float followChance3 = 0.65f;
    public Vector2 followMeters3 = new Vector2(10f, 20f);
    [Tooltip("From this meeting on the right retreat gives the SHORT TRIAL - the top for Good.")]
    public int shortTrialFrom = 4;
    [Tooltip("The short trial: this long (s, random) of slow backing...")]
    public Vector2 shortTrialTime = new Vector2(10f, 15f);
    [Tooltip("...with at most this many rushes (looking away still costs one).")]
    public int shortTrialMaxRushes = 2;
    [Tooltip("He stands after the lunge this long (s, random) -> one more warning: the paw slam + roar.")]
    public Vector2 standWarnAfter = new Vector2(2f, 3f);
    [Tooltip("...and stands this long (s) more after it -> attack.")]
    public float impatientAttackAfter = 3f;
    [Tooltip("23.12 (D-125, 07 p. 8): meeting 2+ - he runs or backs away with S while the lunge / the hind legs still play: it answers at once and the action is cut (the first meeting did so for running from 29.11). Off - waits until the action ends, as before 23.12.")]
    public bool answerAtOnce = true;
    [Tooltip("Meeting 2+: he stands after the window - closer than this (m) it lunges at once; farther it first walks at him (1.12).")]
    public float laterLungeDistance = 20f;
    [Tooltip("A meeting 2+ is over and he still watches it: it walks away and looks back over its shoulder every this many seconds (s, random)...")]
    public Vector2 glanceEvery = new Vector2(3f, 4f);
    [Tooltip("...for this long (s).")]
    public float glanceTime = 1f;
    [Tooltip("The look back: he is within this angle (deg) from where it walks - the head turns on the move (the head reaches 80 deg, the eyes see ~45 deg more); farther - it stops and turns the body a bit.")]
    public float glanceHeadOnlyAngle = 120f;
    [Tooltip("1.12: it walks to a cover - the nearest to him, hidden from him, not closer to him than the bear (aside). Off = some way off from him.")]
    public bool departToCover = true;
    [Tooltip("A meeting is over, he is alive: it stalks him from afar this long (s); the patterns wait as long.")]
    public float farPhaseTime = 45f;
    [Tooltip("...at least this far from him (m, random).")]
    public Vector2 farPhaseDistance = new Vector2(35f, 40f);

    [Header("Good, first meeting: 07 p. 2 (29.11 night)")]
    [Tooltip("After the face-off began he has this long (s) to start backing away slowly (S+Shift / crouched) - the right start: it only watches him go.")]
    public float orientTime = 3f;
    [Tooltip("Slow backing must last this long (s) to count.")]
    public float slowBackConfirm = 1f;
    [Tooltip("Backing away at normal speed (S) this long (s) at the start = the wrong start: it follows him.")]
    public float wrongStartBacking = 2f;
    [Tooltip("After the wrong start: S this long (s) more -> bluff charge -> stalking.")]
    public float bluffAfterBacking = 1f;
    [Tooltip("Follows him this far behind (m, random) - not inside the 12 m boundary.")]
    public Vector2 followDistance = new Vector2(12f, 15f);
    [Tooltip("Catching up: his speed + this (m/s), at most followMaxSpeed.")]
    public float followCatchUp = 1.5f;
    public float followMaxSpeed = 5f;
    [Tooltip("The trial: this long (s) of slow backing, facing it -> it lets him go.")]
    public float trialTime = 25f;
    [Tooltip("D-118 (22.12): the full trial (first meeting) has this many rushes, the last one is the closest. 0 = no limit, as before 22.12.")]
    public int fullTrialRushes = 2;
    [Tooltip("D-118, D-120 (22.12): in the trial the distances of the rushes and of following him are measured from the bear's fixed-shape body, not from its centre (~2 m closer to him than it looked). Off - from the centre, as before.")]
    public bool rushFromBody = true;
    [Tooltip("The trial: a rush at him every this many seconds (s, random).")]
    public Vector2 rushEvery = new Vector2(5f, 8f);
    [Tooltip("A rush stops this far from him (m, random)...")]
    public Vector2 rushStopDistance = new Vector2(6.5f, 8.5f);
    [Tooltip("...the last one (the trial nearly over) - this close (m, random). Not closer than 5: the paw slam throws the body forward (29.11).")]
    public Vector2 lastRushDistance = new Vector2(5f, 6.5f);
    public float rushSpeed = 5.5f;
    [Tooltip("After the paw slam it stands this long (s, random), then follows again.")]
    public Vector2 rushStand = new Vector2(1f, 2f);
    [Tooltip("He stood still at least rushStandNeeded s between its stop for the paw slam and the moment it follows again: this much off the trial (s).")]
    public float rushStandBonus = 3f;
    [Tooltip("...standing this long (s) inside that window is enough (29.11: he cannot know when the rush ends).")]
    public float rushStandNeeded = 2f;
    [Tooltip("He stands outside a rush: the clock waits this long (s), then p. 3 (staged advance).")]
    public float trialStandPause = 3f;
    [Tooltip("He looks farther than this from the bear (deg)...")]
    public float lookAwayAngle = 60f;
    [Tooltip("...this long (s) -> a rush, the trial starts again.")]
    public float lookAwayTime = 1.5f;
    [Tooltip("Won: walks away this far (m) or until he cannot see it.")]
    public float departDistance = 30f;
    public float departSpeed = 1.8f;
    public float departMaxTime = 20f;
    [Tooltip("24.12: while it walks away after the won trial it does not 'lose' him: it goes with its back to him, 15 s without contact came before departMaxTime (20 s) - it turned round, searched and began meeting 2 instead of letting him go. Off - as before 24.12.")]
    public bool departKeepsContact = true;
    [Tooltip("07 p. 2c 'looked away > 1.5 s -> a rush, the clock from zero' (24.12): in the trial he still backs away, only his camera is off the bear - that is 'looked away'. Off - it counted as 'turned his back and walks off' -> stalking (test 24.12: camera 87 deg off, S+Shift).")]
    public bool backingIsNotLeaving = true;
    [Tooltip("24.12: Good, face to face it never 'loses' him by the clock (15 s): out of sight - its own bush -> steps aside, hid -> checks the place (07 p. 9), the same meeting. Off - after 15 s it searched and the meeting began anew with the next number (test 24.12: he stood 12 m away, its own bush in the way).")]
    public bool faceOffKeepsContact = true;
    [Tooltip("It let him go: once he is out of its sight it ignores him this long (s, random) - he may even run - then patrols. Longer is silly: he could run at it unnoticed (29.11).")]
    public Vector2 graceTime = new Vector2(5f, 10f);
    [Tooltip("07 p. 1c (29.11): he stands farther than this (m) after orientTime s - it does not stare from afar: walks at him to this distance, then p. 3.")]
    public float closeInDistance = 20f;
    public float closeInSpeed = 1.8f;
    [Tooltip("TEST: every face-off is the first meeting (the memory and 'it let him go' are ignored).")]
    public bool testFirstMeetingOnly = false;
    [Tooltip("Withdraw: walks to cover at this speed (m/s) - Good does not run away in his sight...")]
    public float withdrawWalkSpeed = 2.2f;
    [Tooltip("...cover farther than coverWalkIfCloser - a slow trot (m/s).")]
    public float withdrawTrotSpeed = 3.5f;
    [Tooltip("Withdraw: gives up getting there after this long (s) -> stalking from where it is.")]
    public float withdrawMaxTime = 12f;
    [Tooltip("He stands (07 p. 3): after every threat level up it steps this far toward him (m, random)...")]
    public Vector2 advanceStep = new Vector2(1.5f, 2f);
    [Tooltip("...not closer to him than this (m).")]
    public float advanceMinDistance = 4f;
    public float advanceSpeed = 1.5f;
    [Tooltip("07 (29.11): the sight line is blocked this close to the bear's eyes (m) - its own bush, not 'he hid': it steps aside to see him.")]
    public float ownObstacleDistance = 3f;
    [Tooltip("...it tries to see him again this long (s), then he counts as hidden.")]
    public float ownObstacleTime = 4f;
    [Tooltip("07 'on its hind legs it does not walk' (9.12): while a threat action plays (hind legs etc.) the step aside waits, the clock above waits too. Off - steps at once, as before 9.12 (it floated sideways on its hind legs).")]
    public bool noStepWhileShowing = true;

    [Header("Good: bluff charge (27.11; first meeting - replaced by the branches above, 29.11)")]
    [Tooltip("First meeting: he has backed away this long (s) in its sight -> one roll for the bluff charge.")]
    public float bluffChargeAfterBacking = 3f;
    [Tooltip("Chance of the bluff charge: charges, veers off at the last moment (BearChaseState mercy, always), runs off into the forest, lets him go.")]
    [Range(0f, 1f)] public float bluffChargeChance = 0.1f;

    [Header("Movement")]
    public float turnSpeed = 180f;
    public float repathInterval = 0.25f;

    private enum Phase { FaceOff, Leave, Search, Lost, Withdraw, Check }   // Check - he hid (22.12, D-122)
    private enum Answer { None, Watch, Threat, Follow, Hesitate }

    // --- Read by BearRearPursuitState (pause between patterns) ---
    public float TimeSinceEnded => enabled ? 0f : Time.time - endedAt;

    private BearVision vision;
    private BearPlayerReaction reaction;
    private BearMood mood;
    private BearChaseState chase;
    private BearHearing hearing;
    private BearAreaSearch search;
    private BearRearPursuitState rearPursuit;
    private BearVoice voice;
    private BearPatrolSystem patrol;
    private BearStalkState stalk;
    private BearThreatDisplay display;
    private bool hindWaitLogged;            // 07 (9.12): 'waits until it is down' said once
    private BearBodyPoints bodyPoints;
    private BearCoverFinder cover;
    private BearPatience patience;          // 25.12 (D-130)

    private Phase phase;
    private float phaseStart;
    private bool started;
    private float endedAt = -999f;
    private float repathTimer;

    // Begin() -> OnEnable: what started the face-off.
    private bool hasPending;
    private float pendingDistance;
    private string pendingWhy = "";
    private float pendingEscapeTime = -1f;

    private Answer answer;
    private float answerEnd;
    private bool hadRetreat;
    private bool warned;                // Good: the last warning was given (roar)
    private bool pendingWarned;
    private bool pendingWrongStart;
    private float hiddenTimer;
    private float turnedAwayAt = -1f;   // he turned his back after backing away (-1 = he did not)
    private bool hearingBoosted;
    private int finds;                  // Medium: found him again after losing him
    private float memoryEnd;
    private float approachSum;          // 21.12: m he came at it in this meeting
    private float approachSinceWarn;    // 21.12: m after the last warning
    private Vector3 approachLastPos;
    private bool approachHasPos;
    private bool approachWarnSeen;      // 21.12: the warning that starts the 2 m count
    private int approachLevelSaid;      // 21.12: the level already logged
    private float approachPhaseStart = -999f;
    private float approachFrom = -1f;   // distance when he started walking toward the bear (-1 = he does not)
    private float releaseAt;            // Good: lets him go at this distance
    private float escapeDeadline;       // Medium: must be hidden by then
    private float escapeTotal;          // ... out of this many seconds (threat levels)
    private float hesitateTotal;        // Angry: the hesitation, s (threat levels)
    private float goodImpatience;       // Good: how long he has stood (s) - threat level 1

    private Vector3 leavePoint;
    private string leaveReason = "";
    private bool atCover;               // got to its cover, watches him from there
    private float hideStart;
    private bool pressing;              // no cover: stays and presses him to leave
    private float pressureTime;         // how long he has held his ground while pressed (s)
    private float level3Since = -1f;    // pressed: when the lunge level was reached
    private float faceOffEndedAt = -999f; // the last face-off ended (second meeting, 27.11)
    private bool impatient;             // Good, meeting 2+ (07 p. 8)
    private bool letGo;                 // it let him go (07 p. 2g), waits for BearBrain
    private float standSince = -1f;     // meeting 2+: he stands since (-1 = he does not)
    private float standWarnAt;          // meeting 2+: he stands this long -> the paw slam warning
    private bool standWarned;           // meeting 2+: the paw slam warning was given
    private float warnIdleAt = -1f;     // meeting 2+: the warning ended - the last seconds count from here
    private int goodMeetings;           // Good meetings begun over the game, the first included (07 p. 8 counter)
    private int meetingNo;              // this meeting's number
    private float escortLeft;           // meeting 2 / 3: still to follow him (m)
    private Vector3 escortLastPlayer;
    private float growlAt;
    private float trialFull;            // the trial's full length (s): trialTime or the short one
    private int rushesDone;
    private int maxRushes = -1;         // -1 = no limit
    private bool laterDepart;           // meeting 2+ over, he watches it: it walks away, looking back (1.12)
    private float glanceAt;
    private float glanceUntil = -1f;
    private bool glanceStops;           // the look back needs the body - it stops for it
    private int advancedLevel;          // Good, he stands: the last threat level it stepped on
    private Vector3 advanceTarget;
    private float advanceUntil = -1f;   // stepping toward him until then
    private enum GoodStep { Reading, SeeOff, Follow, Trial, Victory, Escort }   // 07 p. 2 (29.11 night); Escort - p. 8 (30.11)
    private GoodStep goodStep;
    private bool wrongStart;            // he started wrong - slow backing no longer saves him at once
    private float sBackFor;             // S while it follows (s)
    private float keepDistance;
    private float trialLeft = -1f;      // the trial: seconds of slow backing still needed (-1 = not begun)
    private float trialLogAt;
    private float standFor;             // he stands outside a rush (s)
    private float lookAwayFor;
    private bool rushing;
    private bool rushSlammed;
    private float rushStoodFor;         // he stood still this long since it stopped for the paw slam (s)
    private float rushStart;
    private float rushStopAt;
    private float rushFrom;             // distance when the rush began (m)
    private float rushStandUntil;
    private float nextRushAt;
    private Vector3 rushTarget;
    private float gestureUntil;
    private bool gestureSide;
    private bool departing;             // the Withdraw phase walks away after it let him go
    private bool releasedOnce;          // it let him go once - every next face-off is the second meeting (07 p. 8)
    private bool closingIn;             // 07 p. 1c: walks at him from afar
    private Vector3 withdrawPoint;
    private float unseenFor;            // withdraw: he has not seen it this long (s)
    private PlayerSightOfBear playerSight;  // withdraw: is the bear still in his view (07 p. 2c)
    private bool Advancing => Time.time < advanceUntil;
    private float ownBlockedFor;         // 07 (29.11): out of sight because of an obstacle at the bear itself

    private float PhaseTime => Time.time - phaseStart;
    private BearMoodLevel Mood => mood != null ? mood.Level : BearMoodLevel.Good;

    // ---------------------------------------------------------------
    // Setup / start / end.
    // ---------------------------------------------------------------
    protected override void Awake()
    {
        base.Awake();
        vision = GetComponent<BearVision>();
        reaction = GetComponent<BearPlayerReaction>();
        mood = GetComponent<BearMood>();
        chase = GetComponent<BearChaseState>();
        hearing = GetComponent<BearHearing>();
        search = GetComponent<BearAreaSearch>();
        patrol = GetComponent<BearPatrolSystem>();
        stalk = GetComponent<BearStalkState>();
        rearPursuit = GetComponent<BearRearPursuitState>();
        voice = BearVoice.On(gameObject);
        bodyPoints = GetComponent<BearBodyPoints>();

        display = GetComponent<BearThreatDisplay>();
        if (display == null)
        {
            display = gameObject.AddComponent<BearThreatDisplay>();
            Debug.Log("BearFaceOffState: BearThreatDisplay added in Play - add it to the bear to keep its settings.");
        }

        cover = GetComponent<BearCoverFinder>();
        if (cover == null)
        {
            cover = gameObject.AddComponent<BearCoverFinder>();
            Debug.Log("BearFaceOffState: BearCoverFinder added in Play - add it to the bear to keep its settings.");
        }

        patience = GetComponent<BearPatience>();
        if (patience == null)
        {
            patience = gameObject.AddComponent<BearPatience>();
            Debug.Log("BearFaceOffState: BearPatience added in Play - add it to the bear to keep its settings.");
        }

        if (reaction == null)
            Debug.LogError("BearFaceOffState: BearPlayerReaction is missing on the bear.");
        if (mood == null)
            Debug.LogWarning("BearFaceOffState: BearMood is missing on the bear - the mood is Good.");
        if (chase == null)
            Debug.LogError("BearFaceOffState: BearChaseState is missing on the bear - attacks and chases will not work.");
        if (search == null)
            Debug.LogError("BearFaceOffState: BearAreaSearch is missing on the bear - Medium cannot search for him (add the component).");
    }

    // Who starts the face-off calls this first, then ChangeState(FaceOff).
    // distance / why - for the log and the release distance; escapeTime -
    // Medium, how long he has to hide (-1 = mediumEscapeTime); warned -
    // the caller has already roared the last warning (BearBoundaries).
    // wrongStart (29.11, 07 p. 2b): he ran, then turned to face it - the slow
    // backing no longer saves him at once (Good, first meeting -> the trial).
    public void Begin(float distance, string why, float escapeTime = -1f, bool warned = false, bool wrongStart = false)
    {
        pendingWrongStart = wrongStart;
        pendingWarned = warned;
        pendingDistance = distance;
        pendingWhy = why;
        pendingEscapeTime = escapeTime;
        hasPending = true;
    }

    // Mercy chance in a chase, by mood. Pattern 1 reads it too (he runs
    // after its warning), so the numbers live in one place.
    public float MercyFor(BearMoodLevel level)
    {
        switch (level)
        {
            case BearMoodLevel.Good: return goodMercy;
            case BearMoodLevel.Medium: return mediumMercy;
            default: return 0f;
        }
    }

    private void OnEnable()
    {
        started = true;
        Knowledge.SetLoseContactTime(loseContactTime);
        finds = 0;
        bool sameMeeting = TakeResume();                    // 24.12 (D-127)
        if (!sameMeeting)
            ResetHidingCheck();                             // 22.12 (D-122)
        repathTimer = 0f;

        float distance = hasPending ? pendingDistance : DistanceToPlayer();
        string why = hasPending ? pendingWhy : "enabled without Begin()";
        float escapeTime = hasPending ? pendingEscapeTime : -1f;
        hasPending = false;

        StartFaceOff(distance, why, escapeTime, !sameMeeting);
    }

    private void OnDisable()
    {
        if (!started || bearAI == null)
            return;

        started = false;
        endedAt = Time.time;
        faceOffEndedAt = Time.time;                         // second meeting (27.11)

        if (vision != null)
            vision.ClearLookTarget();
        if (Knowledge != null)
            Knowledge.ResetLoseContactTime();
        if (Movement != null)
            Movement.SetSpeedMultiplier(1f);
        if (search != null)
            search.Stop();
        SetHearingBoost(false);
        if (display != null)
            display.Stop();
    }

    // ---------------------------------------------------------------
    // Main loop.
    // ---------------------------------------------------------------
    private void Update()
    {
        if (letGo || !Knowledge.HasLastKnownPosition || Knowledge.Player == null || reaction == null)
            return;

        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        float distance = FlatDistance(player, transform.position);

        // Contact (25.11): he ran into the bear - attack at once, from any
        // phase, even in the middle of a threat action (it is cut).
        // Checking where he hid it scares him first (22.12, D-122).
        if (TouchesPlayer(out float touch) && !CheckTakesContact())
        {
            if (display != null)
                display.Abort();
            Attack("CONTACT at " + touch.ToString("F1") + " m from its body - he ran into it");
            return;
        }

        // The head on him only face to face. Leaving (a show - it does not look
        // back, 25.11) and searching (it does not know where he is): the head
        // goes with the body (StartLeave / StartSearch clear the look).
        if (vision != null && phase == Phase.FaceOff)
            vision.SetLookTarget(player + Vector3.up * 1.2f);

        switch (phase)
        {
            case Phase.FaceOff: UpdateFaceOff(player, distance); break;
            case Phase.Search: UpdateSearch(); break;
            case Phase.Lost: UpdateLost(); break;
            case Phase.Withdraw: UpdateWithdraw(distance); break;
            case Phase.Check: UpdateHidingCheck(player, distance); break;   // 22.12 (D-122)
            default: UpdateLeaving(distance); break;
        }
    }

    // ===============================================================
    // 1. FACE-OFF by mood (D-52)
    // ===============================================================
    // escapeTime: Medium, how long he has to hide (found again - shorter).
    // newMeeting: a new face-off, not a turn back inside the same one - counted (07 p. 8).
    private void StartFaceOff(float distance, string why, float escapeTime = -1f, bool newMeeting = false)
    {
        SetPhase(Phase.FaceOff);
        Movement.Stop();
        answer = Answer.None;
        hadRetreat = false;
        warned = pendingWarned;
        pendingWarned = false;
        hiddenTimer = 0f;
        turnedAwayAt = -1f;
        SetHearingBoost(false);
        if (search != null)
            search.Stop();
        releaseAt = Mathf.Max(releaseDistance, distance + backOffGain);
        escapeTotal = escapeTime > 0f ? escapeTime : mediumEscapeTime;
        escapeDeadline = Time.time + reactionDelay + escapeTotal;
        goodImpatience = 0f;
        pressing = false;
        pressureTime = 0f;
        level3Since = -1f;
        standSince = -1f;
        letGo = false;
        goodStep = GoodStep.Reading;
        wrongStart = pendingWrongStart;
        pendingWrongStart = false;
        sBackFor = 0f;
        trialLeft = -1f;
        rushing = false;
        standFor = 0f;
        lookAwayFor = 0f;
        departing = false;
        laterDepart = false;
        closingIn = false;
        advancedLevel = 0;
        advanceUntil = -1f;
        ownBlockedFor = 0f;
        comeOutTries = 0;
        comingOut = false;
        float sinceLast = Time.time - faceOffEndedAt;
        // 29.11: back from a chase (he ran, then turned to face it) - the same meeting goes on, not a second one.
        impatient = Mood == BearMoodLevel.Good && !testFirstMeetingOnly && !wrongStart && (releasedOnce || sinceLast <= secondMeetingMemory);
        if (newMeeting && Mood == BearMoodLevel.Good && !wrongStart)
            goodMeetings++;                                 // 07 p. 8 (30.11): every meeting counts
        meetingNo = impatient ? Mathf.Max(2, goodMeetings) : Mathf.Max(1, goodMeetings);
        standWarned = false;
        warnIdleAt = -1f;
        standWarnAt = Random.Range(standWarnAfter.x, standWarnAfter.y);
        trialFull = trialTime;
        maxRushes = -1;
        rushesDone = 0;
        if (display != null)
            display.Begin();

        Knowledge.MarkNoticed("face-off - noticed at " + distance.ToString("F0") + " m");
        Log("NOTICED at " + distance.ToString("F0") + " m (" + why + ") - FACE-OFF");

        // Meeting 2+ (07 p. 8; calm opening - 1.12): it looks at him / rears up like the first time - no lunge yet.
        if (impatient)
            Log("MEETING " + meetingNo + " (" + (releasedOnce ? "it let him go before - he is still on its land" : "the last face-off ended " + sinceLast.ToString("F0") + " s ago") + ") - " +
                "looks at him; the right retreat: slow backing within " + laterWindow.ToString("F0") + " s; he stands - the lunge (farther than " +
                laterLungeDistance.ToString("F0") + " m it walks at him first) (07 p. 8)");
    }

    private void UpdateFaceOff(Vector3 player, float distance)
    {
        // Stands and turns to him - unless it follows him or steps toward
        // him (threat level 1). In the middle of an action it turns slowly.
        if (Advancing && (FlatDistance(transform.position, advanceTarget) <= 0.3f || Movement.HasReachedDestination()))
        {
            advanceUntil = -1f;                             // the step toward him is done (07 p. 3)
            Movement.Stop();
            Movement.SetSpeedMultiplier(1f);
        }

        if (answer != Answer.Follow && !Advancing && (display == null || !display.Moving))
        {
            Movement.Stop();
            Movement.FaceTowards(player, display != null && display.IsBusy ? turnSpeed * 0.3f : turnSpeed);
        }

        if (PhaseTime < reactionDelay)
            return;

        PlayerAction act = reaction.Current;

        // Only real backing counts (10.11: standing a second after turning
        // around also counted - then walking away was not a bluff).
        if ((act == PlayerAction.BacksAway || act == PlayerAction.BacksAwaySlow) &&
            reaction.TimeInCurrent >= backedAwayTime)
            hadRetreat = true;

        UpdateTurnedAway(act);

        // 10 p. 3 (26.12, D-133): Good, he walks off or runs - the window, then the hunt
        // or the old way (BearFaceOffState.HuntWindow.cs). Use Hunt off - as before.
        if (UpdateHuntWindow(act, player, distance))
            return;

        // 07 p. 2 (29.11 night): Good, first meeting - its own steps, decided
        // before the threat display (29.11: the branch waited for the
        // animations, he got from 16 to 29 m).
        // 07 p. 8 (30.11): meetings 2+ use the same steps after the right retreat (see-off, escort, short trial).
        if (Mood == BearMoodLevel.Good && (!impatient || goodStep != GoodStep.Reading) && !pressing && UpdateGoodFirst(act, player, distance))
            return;

        // 07 p. 8 (21.12, D-121): he comes at it step by step - counted even
        // while an action plays. Off - as before.
        if (UpdateApproach(distance))
            return;

        // 07 p. 8 (23.12, D-125): meeting 2+, he runs or backs away with S while an
        // action plays - answered at once, not after it. Off - as before.
        if (AnswersAtOnce(act))
            return;

        // 24.12 (D-128): its own bush hides it from him - no threats inside, it comes out at him.
        if (ComesOutOfBush(act, player, distance))
            return;

        // What the player sees (D-76). An action is never cut (25.11):
        // every decision below waits until it ends.
        if (display != null)
        {
            display.Tick(WithApproach(WantedLevel(act, distance)), distance, player);
            if (display.IsBusy)
                return;
        }

        if (act == PlayerAction.Unknown)
        {
            approachFrom = -1f;

            // He turned his back and went out of sight: the bear saw him
            // leave - that is "turned away", not "hid" (fix 11.11: under
            // trees the bear never saw the 2 s in one piece).
            if (turnedAwayAt >= 0f)
            {
                if (TurnedAwayLongEnough)
                    TurnedAwayOutOfSight();
                return;
            }

            // 07 (29.11): its own bush / stone right in front of it took the view -
            // he did not hide; it steps aside to see him again.
            if (Mood == BearMoodLevel.Good && ownBlockedFor < ownObstacleTime && OwnObstacleBlocks())
            {
                if (WaitsOnHindLegs())
                    return;                                 // 07 (9.12): no step on its hind legs
                ownBlockedFor += Time.deltaTime;
                if (!Advancing)
                    RegainSight();
                return;
            }

            HandleHidden();
            return;
        }

        ownBlockedFor = 0f;
        hiddenTimer = 0f;
        SetHearingBoost(false);

        // Comes at the bear (one small step does not count): Good warns
        // once with a roar, the others attack.
        if (ComesAtBear(distance))
        {
            ComesAtIt("he comes at the bear");
            return;
        }

        switch (Mood)
        {
            case BearMoodLevel.Good: FaceOffGood(act, distance); break;
            case BearMoodLevel.Medium: FaceOffMedium(act, player, distance); break;
            default: FaceOffAngry(act); break;
        }
    }

    // 07 p. 8 (23.12, D-125). Only while an action plays - otherwise
    // FaceOffImpatient decides, by the same rules. Test 23.12: he ran from its
    // lunge, the answer waited until the lunge ended - he was 47 m away and it
    // counted as "backed away"; 22.12: S for 3 s during the lunge - no bluff.
    private bool AnswersAtOnce(PlayerAction act)
    {
        if (!answerAtOnce || !impatient || Mood != BearMoodLevel.Good || pressing || display == null || !display.IsBusy)
            return false;

        if (act == PlayerAction.RunsAway)
        {
            StopClosingIn();
            if (warned)
                Attack("he ran after its warning, during the action (meeting " + meetingNo + ", 07 p. 8)");
            else
                ChaseAfterMeeting("he runs before its warning, during the action (meeting " + meetingNo + ", 07 p. 8 -> p. 5)");
            return true;
        }

        if (act == PlayerAction.BacksAway && reaction.TimeInCurrent >= bluffAfterBacking)
        {
            StopClosingIn();
            GoodBluff("he backs away at normal speed (S) during the action (meeting " + meetingNo + ")");
            return true;
        }
        return false;
    }

    // Good: only scares him, no idea to kill.
    private void FaceOffGood(PlayerAction act, float distance)
    {
        if (impatient)
        {
            FaceOffImpatient(act, distance);
            return;
        }

        if (pressing)
        {
            UpdatePressure(act, distance);
            return;
        }

        // 07 p. 2c / p. 5 (29.11): he runs - the trial has begun: attack; otherwise a chase
        // (was: after backing away "does not understand, stalks again" - against 07).
        if (act == PlayerAction.RunsAway)
        {
            if (trialLeft >= 0f)
                Attack("he turned and ran - the trial is not over (07 p. 2c)");
            else
                ChaseWithMercy(goodMercy, "he runs (good mood, 07 p. 5)", true, !impatient);   // 29.11: after the mercy - stalking (principle 4)
            return;
        }

        if (act == PlayerAction.WalksAway)
        {
            if (hadRetreat)
            {
                if (!TurnedAwayLongEnough)
                    return;                                 // a short look where he goes

                Log("he backed away, then turned and walks off - stalks him (07 p. 4)");
                MarkInterrupted();
                ChangeState(BearState.Stalk);
                return;
            }

            if (reaction.TimeInCurrent < bluffConfirm)
                return;                                     // a step aside is not a bluff (11.11)

            // 27.11: he turned his back on it - a wrong move: it stalks him
            // (was: threat, then cover).
            ToStalk("he turned his back and walks off (good mood) - a wrong move, it stalks him");
            return;
        }
        // 07 p. 3 (29.11): he stands (or edges closer) - a staged advance.
        if (act == PlayerAction.Stands || act == PlayerAction.Approaches)
        {
            pressureTime += Time.deltaTime;
            StandAdvance(distance);
            return;
        }

        // He backs away - the threat calms down; what it does - UpdateGoodFirst (07 p. 2).
        if (act == PlayerAction.BacksAway || act == PlayerAction.BacksAwaySlow)
        {
            pressureTime = Mathf.Max(0f, pressureTime - 2f * Time.deltaTime);
            level3Since = -1f;
        }
    }

    // 07 (29.11): is the line to him blocked right at the bear (<= ownObstacleDistance)?
    private bool OwnObstacleBlocks()
    {
        if (vision == null || Knowledge.Player == null)
            return false;
        Vector3 eye = vision.eyes != null ? vision.eyes.position : transform.position + Vector3.up * 1.5f;
        Vector3 target = Knowledge.Player.position + Vector3.up * 1.2f;
        Vector3 dir = target - eye;
        float dist = dir.magnitude;
        if (dist < 0.5f)
            return false;
        RaycastHit[] hits = Physics.RaycastAll(eye, dir / dist, dist, vision.blockingLayers | vision.foliageLayers, QueryTriggerInteraction.Collide);
        float nearest = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (h.transform.IsChildOf(transform) || h.transform.IsChildOf(Knowledge.Player))
                continue;
            nearest = Mathf.Min(nearest, h.distance);
        }
        return nearest <= ownObstacleDistance;
    }

    // 07 'on its hind legs it does not walk' (9.12): a threat action still
    // plays (hind legs, a slam...) -> the step aside waits until it is down.
    private bool WaitsOnHindLegs()
    {
        if (!noStepWhileShowing || display == null || !display.IsBusy)
        {
            hindWaitLogged = false;
            return false;
        }

        if (!hindWaitLogged)
        {
            hindWaitLogged = true;
            Log("its own bush / tree took the view, but it is still showing (hind legs) - waits until it is down, then steps aside (07, 9.12)");
        }
        return true;
    }

    // Steps 2-3 m to the side from where the line to him is clear.
    private void RegainSight()
    {
        if (StartComingOut())                               // 24.12 (D-128): out at him; no way - aside, as before
            return;

        Vector3 player = Knowledge.Player.position + Vector3.up * 1.2f;
        Vector3 toHim = player - transform.position;
        toHim.y = 0f;
        Vector3 side = Vector3.Cross(Vector3.up, toHim.normalized);
        float eyeUp = vision.eyes != null ? vision.eyes.position.y - transform.position.y : 1.5f;

        foreach (float sign in new[] { 1f, -1f })
        {
            Vector3 spot = transform.position + side * sign * Random.Range(2f, 3f);
            if (!NavMesh.SamplePosition(spot, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
                continue;
            Vector3 eye = hit.position + Vector3.up * eyeUp;
            Vector3 dir = player - eye;
            if (Physics.Raycast(eye, dir.normalized, dir.magnitude - 0.5f, vision.blockingLayers, QueryTriggerInteraction.Ignore))
                continue;                                   // a solid thing in the way from there too

            advanceTarget = hit.position;
            advanceUntil = Time.time + 2.5f;
            Movement.SetSpeed(advanceSpeed);
            Movement.MoveTo(advanceTarget);
            Log("its own bush took the view (he is in the open) - steps aside to see him (07, 29.11)");
            return;
        }
        Log("its own bush took the view - no clear spot aside, waits");
        advanceUntil = Time.time + 1f;                      // try again in a second
        advanceTarget = transform.position;
    }

    // 07 p. 3: after every level up (the display shows it) a step toward him;
    // after the lunge he still stands pressureAttackAfter s -> attack.
    private void StandAdvance(float distance)
    {
        int shown = display != null ? display.Level : Mathf.Clamp(1 + (int)(pressureTime / pressureStep), 1, 3);
        if (shown > advancedLevel && (display == null || !display.IsBusy))
        {
            advancedLevel = shown;
            if (distance > advanceMinDistance)
            {
                Vector3 to = Knowledge.EstimatePlayerPosition(3f) - transform.position;
                to.y = 0f;
                float step = Mathf.Min(Random.Range(advanceStep.x, advanceStep.y), distance - advanceMinDistance);
                advanceTarget = transform.position + to.normalized * Mathf.Max(0.5f, step);
                advanceUntil = Time.time + 2.5f;
                Movement.SetSpeed(advanceSpeed);
                Movement.MoveTo(advanceTarget);
                Log("he stands - steps toward him " + step.ToString("F1") + " m (level " + shown + ", 07 p. 3)");
            }
        }

        if (shown < 3)
        {
            level3Since = -1f;
            return;
        }
        if (level3Since < 0f)
            level3Since = Time.time;
        if (Time.time - level3Since >= pressureAttackAfter)
            Attack("he stood after the lunge " + pressureAttackAfter.ToString("F0") + " s (first meeting, 07 p. 3)");
    }

    // ===============================================================
    // 07 p. 2 (29.11 night): Good, first meeting, he backs away.
    // Reading (the first orientTime s decide) -> right start: SEE-OFF /
    // wrong start: FOLLOW at his pace -> slow backing: TRIAL (rushes) ->
    // VICTORY (a gesture, walks away, lets him go). S after the wrong
    // start -> bluff charge -> stalking. True = it handled this frame.
    // ===============================================================
    private bool UpdateGoodFirst(PlayerAction act, Vector3 player, float distance)
    {
        switch (goodStep)
        {
            case GoodStep.SeeOff: UpdateSeeOff(act, player, distance); return true;
            case GoodStep.Follow: UpdateFollow(act, player, distance); return true;
            case GoodStep.Trial: UpdateTrial(act, player, distance); return true;
            case GoodStep.Victory: UpdateVictory(player); return true;
            case GoodStep.Escort: UpdateEscort(act, player, distance); return true;
        }

        // 07 p. 1c (29.11): far away he just stands - it does not stare from afar, it walks at him.
        if (act == PlayerAction.Stands && (closingIn ? distance > closeInDistance - 2f
                                                     : distance > closeInDistance && reaction.TimeInCurrent >= orientTime))
        {
            CloseIn(player, distance);
            return true;
        }
        if (closingIn)
        {
            closingIn = false;
            answer = Answer.None;
            Movement.Stop();
            Log("stops walking at him (" + distance.ToString("F0") + " m, he " + act + ")");
        }

        // 29.11: running is decided at once, not after the threat action (a rear-up
        // let him run from 30 to 75 m before the chase began).
        if (act == PlayerAction.RunsAway)
        {
            if (trialLeft >= 0f)
                Attack("he turned and ran - the trial is not over (07 p. 2c)");
            else
                ChaseWithMercy(goodMercy, "he runs (good mood, 07 p. 5)", true, true);
            return true;
        }

        // Reading: the first seconds decide (stands, walks off, comes at it - FaceOffGood).
        if (act == PlayerAction.BacksAwaySlow && reaction.TimeInCurrent >= slowBackConfirm)
        {
            float startedAt = PhaseTime - reaction.TimeInCurrent;
            if (!wrongStart && startedAt <= orientTime)
                StartSeeOff(startedAt);
            else
                StartTrial(wrongStart ? "he backs away slowly again"
                                      : "he began to back away slowly only " + startedAt.ToString("F1") + " s after the face-off began - too late");
            return true;
        }
        if (act == PlayerAction.BacksAway && reaction.TimeInCurrent >= (wrongStart ? bluffAfterBacking : wrongStartBacking))
        {
            if (wrongStart)
                GoodBluff("he backs away at normal speed (S) again");
            else
                StartFollow("WRONG START - he backs away at normal speed (S) " + wrongStartBacking.ToString("F0") + " s");
            return true;
        }
        return false;
    }

    // 07 p. 1c (29.11): "not staring from afar" - it walks at him, no threats on the way.
    private void CloseIn(Vector3 player, float distance)
    {
        if (!closingIn)
        {
            closingIn = true;
            answer = Answer.Follow;                         // walks: no standing threats
            if (display != null)
                display.Stop();
            Log("he stands far away (" + distance.ToString("F0") + " m) - it walks at him to ~" + closeInDistance.ToString("F0") + " m (07 p. 1c)");
        }
        if (display != null && display.IsBusy)
        {
            Movement.Stop();
            Movement.FaceTowards(player, turnSpeed * 0.3f);
            return;
        }
        Movement.SetSpeed(closeInSpeed);
        Vector3 to = Flat(player - transform.position).normalized;
        Repath(player - to * (closeInDistance - 3f));
    }

    // --- 2a. The right start: it only watches him go. ---
    private void StartSeeOff(float startedAt, string why = null)
    {
        goodStep = GoodStep.SeeOff;
        answer = Answer.None;                               // stands and watches (after the escort too, 07 p. 8)
        hiddenTimer = 0f;
        standFor = 0f;
        Log(why ?? ("RIGHT START - he backs away slowly " + Mathf.Max(0f, startedAt).ToString("F1") +
            " s after the face-off began: it only watches him go (07 p. 2a)"));
    }

    private void UpdateSeeOff(PlayerAction act, Vector3 player, float distance)
    {
        if (act == PlayerAction.Unknown)
        {
            if (turnedAwayAt >= 0f)
            {
                if (TurnedAwayLongEnough)
                    TurnedAwayOutOfSight();
                return;
            }
            if (OwnBlocked())
                return;
            hiddenTimer += Time.deltaTime;
            // 24.12: 'on its hind legs it does not walk' (07, 9.12) - first it comes down, then leaves
            // (test 24.12: it let him go while rearing up and rode off on its hind legs for ~4 s).
            bool stillUp = noStepWhileShowing && display != null && display.IsBusy && hiddenTimer < hiddenTime + 10f;
            if (hiddenTimer >= hiddenTime && !stillUp)
            {
                if (impatient)
                    EndLaterMeeting("it watched him go - he is out of its sight");
                else
                    FinishRelease("it watched him go - he is out of its sight (07 p. 2a)");
            }
            return;
        }
        hiddenTimer = 0f;
        ownBlockedFor = 0f;

        if (ComesAtBear(distance))
        {
            ComesAtIt("he comes at the bear while it watches him go");
            return;
        }
        if (impatient && distance >= releaseAt)
        {
            EndLaterMeeting("it watched him back away to " + distance.ToString("F0") + " m");
            return;
        }

        if (display != null)
            display.Tick(0, distance, player);              // it watches; a slowly backing man calms it

        if (act == PlayerAction.Stands)
        {
            standFor += Time.deltaTime;
            if (standFor >= trialStandPause)
                ToReading("he stopped and stands " + trialStandPause.ToString("F0") + " s while it watched him go - p. 3");
            return;
        }
        standFor = 0f;

        if (impatient)
        {
            LaterMistakes(act, distance, "while it watches him go");
            return;
        }
        if (act == PlayerAction.BacksAway && reaction.TimeInCurrent >= bluffAfterBacking)
            StartFollow("he spoiled it - backs away at normal speed (S), like the wrong start");
        else if (act == PlayerAction.RunsAway)
            ChaseWithMercy(goodMercy, "he runs while it watches him go (07 p. 5)", true, true);
        else if (act == PlayerAction.WalksAway && TurnedAwayLongEnough)
            ToStalk("he turned his back and walks off while it watched him go - stalks him (07 p. 4)");
    }

    // --- 07 p. 8 (30.11): meeting 2 / 3, the right retreat - it follows him a bit. ---
    private void StartEscort(float meters, float distance)
    {
        goodStep = GoodStep.Escort;
        answer = Answer.Follow;                             // walks: no standing threats
        escortLeft = meters;
        escortLastPlayer = Knowledge.Player != null ? Knowledge.Player.position : transform.position;
        keepDistance = Mathf.Max(followDistance.x, distance);   // at his pace - it does not close in
        standFor = 0f;
        growlAt = Time.time + Random.Range(1f, 3f);
        if (display != null)
            display.Stop();
        Log("meeting " + meetingNo + ": follows him " + meters.ToString("F0") + " m at his pace, ~" + keepDistance.ToString("F0") +
            " m behind - growls, no rushes; then watches him go (07 p. 8)");
    }

    private void UpdateEscort(PlayerAction act, Vector3 player, float distance)
    {
        if (act == PlayerAction.Unknown)
        {
            LostWhileFollowing(player);
            return;
        }
        hiddenTimer = 0f;
        ownBlockedFor = 0f;

        if (ComesAtBear(distance))
        {
            ComesAtIt("he comes at the bear while it follows him (meeting " + meetingNo + ")");
            return;
        }
        if (LaterMistakes(act, distance, "while it follows him"))
            return;
        if (act == PlayerAction.Stands)
        {
            standFor += Time.deltaTime;
            if (standFor >= trialStandPause)
            {
                ToReading("he stopped and stands " + trialStandPause.ToString("F0") + " s while it follows him (meeting " + meetingNo + ")");
                return;
            }
        }
        else
            standFor = 0f;

        // How far he has gone since it began to follow.
        if (Knowledge.Player != null)
        {
            escortLeft -= FlatDistance(Knowledge.Player.position, escortLastPlayer);
            escortLastPlayer = Knowledge.Player.position;
        }
        if (escortLeft <= 0f)
        {
            Movement.Stop();
            Movement.SetSpeedMultiplier(1f);
            StartSeeOff(0f, "meeting " + meetingNo + ": followed him far enough - stops and watches him go (07 p. 8)");
            return;
        }
        if (Time.time >= growlAt && display != null && !display.IsBusy)
        {
            display.GrowlOnly();
            growlAt = Time.time + Random.Range(4f, 7f);
        }
        KeepFollowing(player, distance);
    }

    // Meeting 2+ (07 p. 8): his wrong moves while it watches him go / follows him (true = handled).
    private bool LaterMistakes(PlayerAction act, float distance, string where)
    {
        if (act == PlayerAction.RunsAway)
        {
            if (warned)
                Attack("he ran " + where + " after its warning (meeting " + meetingNo + ", 07 p. 8)");
            else
                ChaseAfterMeeting("he runs " + where + " (meeting " + meetingNo + ", no warning yet - 07 p. 8 -> p. 5)");
            return true;
        }
        if (act == PlayerAction.WalksAway && TurnedAwayLongEnough)
        {
            if (warned)
                Attack("he turned his back and walked off " + where + " at " + distance.ToString("F0") + " m after its warning (meeting " + meetingNo + ", 07 p. 8)");
            else
                ToStalk("he turned his back and walks off " + where + " (meeting " + meetingNo + ", no warning yet - 07 p. 8 -> p. 4)");
            return true;
        }
        if (act == PlayerAction.BacksAway && reaction.TimeInCurrent >= bluffAfterBacking)
        {
            GoodBluff("he backs away at normal speed (S) " + where + " (meeting " + meetingNo + ")");
            return true;
        }
        return false;
    }

    // --- 2b. The wrong start: it follows him openly at his pace. ---
    private void StartFollow(string why)
    {
        goodStep = GoodStep.Follow;
        wrongStart = true;
        answer = Answer.Follow;                             // walks after him: no standing threats
        sBackFor = 0f;
        standFor = 0f;
        keepDistance = Random.Range(followDistance.x, followDistance.y);
        if (display != null)
            display.Stop();                                 // an action that plays ends by itself
        Log(why + " - follows him openly at his pace, ~" + keepDistance.ToString("F0") + " m (07 p. 2b)");
    }

    private void UpdateFollow(PlayerAction act, Vector3 player, float distance)
    {
        if (act == PlayerAction.Unknown)
        {
            LostWhileFollowing(player);
            return;
        }
        hiddenTimer = 0f;
        ownBlockedFor = 0f;

        if (ComesAtBear(distance))
        {
            ComesAtIt("he comes at the bear while it follows him");
            return;
        }
        if (act == PlayerAction.RunsAway)
        {
            ChaseWithMercy(goodMercy, "he runs while it follows him (07 p. 5)", true, true);
            return;
        }
        if (act == PlayerAction.WalksAway && reaction.TimeInCurrent >= bluffConfirm)
        {
            ToStalk("he turned his back and walks off while it follows him - stalks him (07 p. 4)");
            return;
        }
        if (act == PlayerAction.BacksAwaySlow && reaction.TimeInCurrent >= slowBackConfirm)
        {
            StartTrial("he backs away slowly now");
            return;
        }
        if (act == PlayerAction.BacksAway)
        {
            sBackFor += Time.deltaTime;
            if (sBackFor >= bluffAfterBacking)
            {
                GoodBluff("he keeps backing away at normal speed (S)");
                return;
            }
        }
        if (act == PlayerAction.Stands)
        {
            standFor += Time.deltaTime;
            if (standFor >= trialStandPause)
            {
                ToReading("he stopped and stands " + trialStandPause.ToString("F0") + " s while it follows him - p. 3");
                return;
            }
        }
        else
            standFor = 0f;

        KeepFollowing(player, distance);
    }

    // --- 2c. The trial: slow backing, facing it, while it rushes at him. ---
    private void StartTrial(string why)
    {
        if (goodStep != GoodStep.Follow)
        {
            keepDistance = Random.Range(followDistance.x, followDistance.y);
            if (display != null)
                display.Stop();
        }
        if (rushFromBody)
            keepDistance = Random.Range(followDistance.x, followDistance.y) + MuzzleAhead();   // 22.12 (D-118)
        if (maxRushes < 0 && fullTrialRushes > 0)
            maxRushes = fullTrialRushes;                    // the full trial (22.12, D-118); the short one has its own
        goodStep = GoodStep.Trial;
        wrongStart = true;
        answer = Answer.Follow;
        if (trialLeft < 0f)
            trialLeft = trialFull;
        trialLogAt = Time.time + 5f;
        standFor = 0f;
        lookAwayFor = 0f;
        rushing = false;
        nextRushAt = Time.time + Random.Range(rushEvery.x, rushEvery.y);
        Log("TRIAL: " + why + " - " + trialLeft.ToString("F0") + " s of slow backing, facing it, and it lets him go; " +
            "follows ~" + keepDistance.ToString("F0") + " m and rushes at him (07 p. 2c)");
    }

    private void UpdateTrial(PlayerAction act, Vector3 player, float distance)
    {
        if (act == PlayerAction.Unknown && !rushing)
        {
            LostWhileFollowing(player);
            return;
        }
        if (act != PlayerAction.Unknown)
        {
            hiddenTimer = 0f;
            ownBlockedFor = 0f;
        }

        // The wrong moves (07 p. 2c).
        if (ComesAtBear(distance))
        {
            Attack("he comes at the bear during the trial (07 p. 2c)");
            return;
        }
        if (act == PlayerAction.RunsAway)
        {
            Attack("he turned and ran during the trial (07 p. 2c)");
            return;
        }
        if (act == PlayerAction.WalksAway && reaction.TimeInCurrent >= bluffConfirm && !BacksWithEyesOff())
        {
            ToStalk("he turned his back and walks off during the trial - stalks him (07 p. 4)");
            return;
        }
        if (act == PlayerAction.BacksAway && reaction.TimeInCurrent >= bluffAfterBacking)
        {
            GoodBluff("he backs away at normal speed (S) during the trial");
            return;
        }

        // He must keep it in view.
        bool looks = act == PlayerAction.Unknown || LooksAtBear();
        lookAwayFor = looks ? 0f : lookAwayFor + Time.deltaTime;
        if (lookAwayFor >= lookAwayTime)
        {
            lookAwayFor = 0f;
            trialLeft = trialFull;
            if (!impatient && fullTrialRushes > 0)
                rushesDone = 0;                             // the trial starts again - its rushes too (22.12)
            Log("TRIAL: he looked away " + lookAwayTime.ToString("F1") + " s - a rush, the trial starts again (" + trialFull.ToString("F0") + " s)");
            if (!rushing)
                StartRush(player, distance);
            return;
        }

        // The clock: slow backing; in a rush standing still counts too.
        bool slow = act == PlayerAction.BacksAwaySlow;
        bool stands = act == PlayerAction.Stands;
        if (rushing)
        {
            // 29.11: the window - from its stop for the paw slam until it follows again.
            if (rushSlammed && stands)
                rushStoodFor += Time.deltaTime;
            if (slow || stands)
                trialLeft -= Time.deltaTime;
        }
        else if (slow)
        {
            trialLeft -= Time.deltaTime;
            standFor = 0f;
        }
        else if (stands)
        {
            standFor += Time.deltaTime;
            if (standFor >= trialStandPause)
            {
                ToReading("he stopped and stands " + trialStandPause.ToString("F0") + " s during the trial - p. 3 (" +
                          Mathf.Max(0f, trialLeft).ToString("F0") + " s of the trial left)");
                return;
            }
        }

        if (Time.time >= trialLogAt)
        {
            trialLogAt = Time.time + 5f;
            Log("TRIAL: " + Mathf.Max(0f, trialLeft).ToString("F0") + " s left, " + distance.ToString("F0") + " m, he " + act);
        }

        if (rushing)
        {
            UpdateRush(player, distance);
            return;
        }
        if (trialLeft <= 0f)
        {
            StartVictory(distance);
            return;
        }
        if (Time.time >= nextRushAt && distance <= keepDistance + 3f &&   // far behind - it catches up first (29.11: a rush from 23 m)
            (maxRushes < 0 || rushesDone < maxRushes))                   // the short trial (07 p. 8): at most maxRushes
        {
            StartRush(player, distance);
            return;
        }
        KeepFollowing(player, distance);
    }

    private void StartRush(Vector3 player, float distance)
    {
        rushing = true;
        rushesDone++;
        rushSlammed = false;
        rushStoodFor = 0f;
        rushStart = Time.time;
        rushFrom = distance;
        bool last = trialLeft <= rushEvery.y ||
                    (!impatient && fullTrialRushes > 0 && rushesDone >= fullTrialRushes);   // 22.12 (D-118)
        rushStopAt = last ? Random.Range(lastRushDistance.x, lastRushDistance.y) : Random.Range(rushStopDistance.x, rushStopDistance.y);
        float ahead = rushFromBody ? MuzzleAhead() : 0f;    // 22.12 (D-118): the numbers are from its body
        rushStopAt += ahead;
        Vector3 to = Flat(player - transform.position).normalized;
        rushTarget = distance <= rushStopAt + 1f ? transform.position : player - to * rushStopAt;
        Movement.SetSpeed(rushSpeed);
        Movement.MoveTo(rushTarget);
        Log("TRIAL: RUSH at him from " + distance.ToString("F0") + " m, stops ~" + (rushStopAt - ahead).ToString("F1") + " m from him" + (rushFromBody ? " (from its body)" : "") +
            (last ? " (the last, the closest)" : "") + ", " + Mathf.Max(0f, trialLeft).ToString("F0") + " s left");
    }

    // How far its fixed-shape body reaches ahead of its centre (D-120), m.
    private float MuzzleAhead()
    {
        return bodyPoints != null && bodyPoints.Active ? bodyPoints.FixedFront : 0f;
    }

    private void UpdateRush(Vector3 player, float distance)
    {
        if (!rushSlammed)
        {
            // 29.11: the time limit grows with the distance (from 23 m it struck at 11 m);
            // it brakes over the last 3 m - else it slid into the paw slam at 5 m/s.
            float toStop = distance - rushStopAt;
            if (Time.time - rushStart < 1.5f + Mathf.Max(0f, rushFrom - rushStopAt) / rushSpeed && toStop > 0.5f)
            {
                Movement.SetSpeed(toStop < 3f ? Mathf.Lerp(1.5f, rushSpeed, toStop / 3f) : rushSpeed);
                Vector3 to = Flat(player - transform.position).normalized;
                rushTarget = player - to * rushStopAt;      // he moves - the stop point goes with him
                Repath(rushTarget);
                return;
            }
            Movement.Stop();
            Movement.SetSpeedMultiplier(1f);
            Movement.FaceTowards(player, turnSpeed);
            if (display != null)
                display.Slam(distance);
            rushSlammed = true;
            rushStandUntil = -1f;
            return;
        }

        Movement.Stop();
        Movement.FaceTowards(player, turnSpeed * 0.3f);
        if (display != null && display.IsBusy)
            return;
        if (rushStandUntil < 0f)
        {
            rushStandUntil = Time.time + Random.Range(rushStand.x, rushStand.y);
            return;
        }
        if (Time.time < rushStandUntil)
            return;

        rushing = false;
        standFor = 0f;
        if (display != null)
            display.Stop();
        if (rushStoodFor >= rushStandNeeded)
        {
            trialLeft -= rushStandBonus;
            Log("TRIAL: he stood still " + rushStoodFor.ToString("F1") + " s at the rush - " + rushStandBonus.ToString("F0") + " s off (" +
                Mathf.Max(0f, trialLeft).ToString("F0") + " s left)");
        }
        else
            Log("TRIAL: rush over - he stood " + rushStoodFor.ToString("F1") + " s (" + rushStandNeeded.ToString("F0") + " s needed for the bonus)");
        nextRushAt = Time.time + Random.Range(rushEvery.x, rushEvery.y);
    }

    // --- 2g. It lets him go: a gesture, walks away, ignores him graceTime s. ---
    private void StartVictory(float distance)
    {
        goodStep = GoodStep.Victory;
        answer = Answer.Follow;                             // it turns itself (side-on)
        Movement.Stop();
        string gesture = display != null ? display.LetGoGesture(distance) : "none";
        gestureSide = gesture == "side";
        gestureUntil = Time.time + 2f;
        Log("WON: he backed away right through the trial - it lets him go: " + gesture + " (07 p. 2g)");
    }

    private void UpdateVictory(Vector3 player)
    {
        Vector3 to = Flat(player - transform.position);
        Vector3 look = gestureSide && to.sqrMagnitude > 0.01f
            ? transform.position + Vector3.Cross(Vector3.up, to.normalized) * 5f
            : player;
        Movement.FaceTowards(look, turnSpeed * 0.5f);
        if (Time.time < gestureUntil || (display != null && display.IsBusy))
            return;
        if (display != null)
            display.Stop();
        if (impatient)
            EndLaterMeeting("he won the short trial - after the gesture it stalks him from afar");
        else
            StartDepart();
    }

    private void StartDepart()
    {
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        SetPhase(Phase.Withdraw);
        unseenFor = 0f;
        departing = true;
        if (departKeepsContact)
            Knowledge.SetLoseContactTime(9999f);            // FinishRelease ends it, not "lost him" (24.12); OnDisable puts it back
        Vector3 away = Flat(transform.position - player);
        withdrawPoint = transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : -transform.forward) * departDistance;
        if (NavMesh.SamplePosition(withdrawPoint, out NavMeshHit hit, 8f, NavMesh.AllAreas))
            withdrawPoint = hit.position;
        Movement.SetSpeed(departSpeed);
        Movement.MoveTo(withdrawPoint);
        if (vision != null)
            vision.ClearLookTarget();
        Log("WALKS AWAY " + FlatDistance(transform.position, withdrawPoint).ToString("F0") + " m - it let him go (07 p. 2g)");
    }

    private void FinishRelease(string why)
    {
        letGo = true;
        releasedOnce = true;
        float grace = Random.Range(graceTime.x, graceTime.y);
        Log("LETS HIM GO: " + why + " - ignores him " + grace.ToString("F0") + " s, then patrols; the next meeting will be meeting " +
            (goodMeetings + 1) + " (07 p. 2g, p. 8)");
        Knowledge.Release("face-off - " + why, grace);
    }

    // --- Helpers of p. 2. ---
    private void ToReading(string why)
    {
        goodStep = GoodStep.Reading;
        answer = Answer.None;
        rushing = false;
        standFor = 0f;
        Log(why);
    }

    private void GoodBluff(string why)
    {
        // 25.12 (D-130, 07 p. 8): it remembers his mistakes - out of patience, it attacks for real.
        if (patience.MistakeEndsInAttack("S"))
        {
            Attack("out of patience after " + patience.Mistakes.ToString("0.#") + " mistakes - " + why + " (07 p. 8, D-130)");
            return;
        }

        if (chase != null && !chase.FindVeer(Knowledge.EstimatePlayerPosition(3f), out _))
        {
            Attack("bluff charge (" + why + "), but NO ROOM TO VEER OFF (walls on both sides) - attacks for real (07, 29.11)");
            return;
        }
        if (impatient && stalk != null)                     // 07 p. 8 (30.11): after the bluff - stalking from afar
            stalk.FarPhaseNext(farPhaseTime, Random.Range(farPhaseDistance.x, farPhaseDistance.y), "after meeting " + meetingNo + " (bluff charge)");
        ChaseWithMercy(1f, "BLUFF CHARGE - " + why + "; veers off at the last moment, then stalks (07 p. 2b)", true);
    }

    // It walks after him at his pace, keepDistance behind; waits while an action plays.
    private void KeepFollowing(Vector3 player, float distance)
    {
        if (Advancing)
            return;
        if (display != null && display.IsBusy)
        {
            Movement.Stop();
            Movement.FaceTowards(player, turnSpeed * 0.3f);
            return;
        }
        if (distance > keepDistance + 1f)
        {
            float speed = reaction.Speed + (distance > keepDistance + 3f ? followCatchUp : 0.3f);
            Movement.SetSpeed(Mathf.Clamp(speed, 1.2f, followMaxSpeed));
            Vector3 to = Flat(player - transform.position).normalized;
            Repath(player - to * keepDistance);
        }
        else
        {
            Movement.Stop();
            Movement.FaceTowards(player, turnSpeed);
        }
    }

    // Follow / trial: it lost sight of him - its own bush, or it walks on to where he must be; hid -> as before.
    private void LostWhileFollowing(Vector3 player)
    {
        if (turnedAwayAt >= 0f)
        {
            if (TurnedAwayLongEnough)
                TurnedAwayOutOfSight();
            return;
        }
        if (OwnBlocked())
            return;
        if (!Advancing)
        {
            Movement.SetSpeed(Mathf.Clamp(reaction.Speed + followCatchUp, 1.5f, followMaxSpeed));
            Repath(player);
        }
        HandleHidden();
    }

    // 07 (29.11): its own bush / stone right at it took the view - steps aside (true = handled).
    private bool OwnBlocked()
    {
        if (Mood != BearMoodLevel.Good || ownBlockedFor >= ownObstacleTime || !OwnObstacleBlocks())
            return false;
        if (WaitsOnHindLegs())
            return true;                                    // 07 (9.12): no step on its hind legs
        ownBlockedFor += Time.deltaTime;
        if (!Advancing)
            RegainSight();
        return true;
    }

    // 24.12 (07 p. 2c): he moves backwards or sideways to his own look (S, A / D) - he
    // did not turn and walk off, he only looks elsewhere. Walks off = goes where he looks.
    private bool BacksWithEyesOff()
    {
        if (!backingIsNotLeaving)
            return false;
        Vector3 look = Knowledge.PlayerLookDirection;
        Vector3 move = Flat(Knowledge.LastKnownVelocity);
        if (look == Vector3.zero || move.sqrMagnitude < 0.01f)
            return false;
        return Vector3.Angle(look, move) > 60f;
    }

    // He faces the bear (his body, within lookAwayAngle).
    private bool LooksAtBear()
    {
        Vector3 look = Knowledge.PlayerLookDirection;
        Vector3 toBear = Flat(transform.position - Knowledge.Player.position);
        if (look == Vector3.zero || toBear.sqrMagnitude < 0.01f)
            return true;
        return Vector3.Angle(look, toBear) <= lookAwayAngle;
    }

    // ===============================================================
    // 07 p. 2c WITHDRAW: walks out of his sight (to cover, else away from
    // him) -> stalking. Good does not run away in his sight.
    // ===============================================================
    private void StartWithdraw(string why)
    {
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        SetPhase(Phase.Withdraw);
        unseenFor = 0f;
        departing = false;
        laterDepart = false;

        if (cover == null || !cover.Find(player, out withdrawPoint))
        {
            Vector3 away = transform.position - player;
            away.y = 0f;
            withdrawPoint = transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : -transform.forward) * 12f;
            if (NavMesh.SamplePosition(withdrawPoint, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                withdrawPoint = hit.position;
        }

        float far = FlatDistance(transform.position, withdrawPoint);
        Movement.SetSpeed(far > coverWalkIfCloser ? withdrawTrotSpeed : withdrawWalkSpeed);
        Movement.MoveTo(withdrawPoint);
        if (vision != null)
            vision.ClearLookTarget();
        Log("WITHDRAWS " + far.ToString("F0") + " m: " + why);
    }

    private void UpdateWithdraw(float distance)
    {
        if (ComesAtBear(distance))
        {
            ComesAtIt("he comes at the bear while it withdraws");
            return;
        }
        if (laterDepart)
        {
            UpdateLaterDepart();                            // 07 p. 8 (1.12)
            return;
        }
        if (!departing && reaction.Current == PlayerAction.RunsAway && Knowledge.IsSeeingPlayer)
        {
            ChaseWithMercy(goodMercy, "he runs while it withdraws (good mood)");
            return;
        }

        // Out of HIS view (camera + obstacles, PlayerSightOfBear), not out of the
        // bear's: walking away it does not look back, so its own eyes would say "gone" at once.
        if (playerSight == null && Knowledge.Player != null)
            playerSight = Knowledge.Player.GetComponent<PlayerSightOfBear>();
        bool seenByHim = playerSight != null ? playerSight.VisibleShare > 0.1f : Knowledge.IsSeeingPlayer;
        unseenFor = seenByHim ? 0f : unseenFor + Time.deltaTime;
        if (unseenFor >= 1f || PhaseTime >= (departing ? departMaxTime : withdrawMaxTime))
        {
            Movement.SetSpeedMultiplier(1f);
            if (departing)
            {
                FinishRelease("he won the trial - it walked away " + (unseenFor >= 1f ? "out of his sight" : "(time)"));
                return;
            }
            ToStalk("withdrew " + (unseenFor >= 1f ? "out of his sight" : "(time - he still sees it)") + " - stalks him (07 p. 2c)");
            return;
        }

        // 29.11: got to the cover, but he still sees it (he moved, the cover was
        // not between them) - not done: on, farther from him, until he loses it.
        bool arrived = PhaseTime > 0.5f && (Movement.HasReachedDestination() || FlatDistance(transform.position, withdrawPoint) <= 1.5f);
        if (arrived)
        {
            Vector3 player = Knowledge.EstimatePlayerPosition(3f);
            Vector3 next;
            if (departing || cover == null || !cover.Find(player, out next) || FlatDistance(next, transform.position) < 2f)
            {
                Vector3 away = transform.position - player;
                away.y = 0f;
                next = transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : transform.forward) * 10f;
                if (NavMesh.SamplePosition(next, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                    next = hit.position;
            }
            withdrawPoint = next;
            Movement.MoveTo(withdrawPoint);
            Log("at the cover, but he still sees it - goes on " + FlatDistance(transform.position, withdrawPoint).ToString("F0") + " m");
        }
    }

    // Meetings 2, 3, 4+, Good (07 p. 8; calm opening - 1.12). It opened like the
    // first one (looks at him / rears up), no lunge yet. The right retreat -
    // slow backing begun within laterWindow s of the face-off's start, held
    // slowBackConfirm s - saves him (LaterRightRetreat); begun later - the
    // short trial. S -> bluff charge -> stalking. He stands after the window:
    // closer than laterLungeDistance - the lunge + sharp roar (the last
    // warning); farther - it walks at him first. After the lunge he stands ->
    // one more warning, then attack. Before the lunge (no warning yet, D-50):
    // walks off -> stalking (p. 4), runs -> a chase with mercy (p. 5); after
    // it -> attack. Comes at it -> ComesAtIt (p. 6). Hidden -> HandleHidden.
    private void FaceOffImpatient(PlayerAction act, float distance)
    {
        if (distance >= releaseAt)
        {
            StopClosingIn();
            EndLaterMeeting("he backed away to " + distance.ToString("F0") + " m");
            return;
        }

        if (act == PlayerAction.RunsAway)
        {
            StopClosingIn();
            if (warned)
                Attack("he ran after its warning (meeting " + meetingNo + ")");
            else
                ChaseAfterMeeting("he runs before its warning (meeting " + meetingNo + ", 07 p. 8 -> p. 5)");
            return;
        }

        if (act == PlayerAction.WalksAway)
        {
            standSince = -1f;
            if (!warned)
            {
                if (reaction.TimeInCurrent >= bluffConfirm)
                {
                    StopClosingIn();
                    ToStalk("he turned his back and walks off before its warning (meeting " + meetingNo + ", 07 p. 8 -> p. 4)");
                }
                return;
            }
            bool looksBack = hadRetreat ? !TurnedAwayLongEnough : reaction.TimeInCurrent < bluffConfirm;
            if (!looksBack)
                Attack("he turned his back and walked off at " + distance.ToString("F0") + " m after its warning (meeting " + meetingNo + ")");
            return;
        }

        if (act == PlayerAction.BacksAwaySlow)
        {
            standSince = -1f;
            warnIdleAt = -1f;
            if (reaction.TimeInCurrent < slowBackConfirm)
                return;                                     // a tap is not a retreat yet
            StopClosingIn();
            float startedAt = PhaseTime - reaction.TimeInCurrent;
            if (startedAt <= laterWindow)
                LaterRightRetreat(startedAt, distance);
            else
            {
                Log("LATE RETREAT, meeting " + meetingNo + " - slow backing only " + startedAt.ToString("F1") + " s after the face-off began (window " +
                    laterWindow.ToString("F0") + " s)");
                StartShortTrial();                          // 07 p. 8 (1.12): late -> the short trial, not a bluff
            }
            return;
        }

        if (act == PlayerAction.BacksAway)
        {
            standSince = -1f;
            warnIdleAt = -1f;
            if (reaction.TimeInCurrent >= bluffAfterBacking)
            {
                StopClosingIn();
                GoodBluff("he backs away at normal speed (S) (meeting " + meetingNo + ")");
            }
            return;
        }

        // 22.12 (D-118): a step aside round an obstacle - not a retreat, not standing yet.
        if (act == PlayerAction.SideSteps)
        {
            standSince = -1f;
            warnIdleAt = -1f;
            return;
        }

        // He stands (or a small step toward it). No warning yet: after the window -
        // the lunge; far away it walks at him first (07 p. 8, 1.12; as p. 1c).
        if (!warned)
        {
            if (PhaseTime < laterWindow)
                return;                                     // the window: he may still back away
            if (distance > laterLungeDistance)
            {
                CloseIn(Knowledge.EstimatePlayerPosition(3f), distance);
                return;
            }
            StopClosingIn();
            warned = true;
            standSince = -1f;
            standWarned = false;
            if (display != null)
                display.WarnLunge(distance);
            Log("he stands after the window - LUNGE + sharp roar, the last warning (meeting " + meetingNo + ", " + distance.ToString("F0") + " m)");
            return;
        }

        // After the lunge: one more warning, then attack.
        if (standSince < 0f)
            standSince = Time.time;
        if (!standWarned)
        {
            if (Time.time - standSince >= standWarnAt)
            {
                standWarned = true;
                warnIdleAt = -1f;
                if (display != null)
                    display.Slam(distance);
                Log("he stands " + standWarnAt.ToString("F1") + " s after the lunge - one more warning: paw slam + roar (meeting " + meetingNo + ", 07 p. 8)");
            }
            return;
        }
        if (warnIdleAt < 0f)
            warnIdleAt = Time.time;                         // the warning has ended - the last seconds count from here
        if (Time.time - warnIdleAt >= impatientAttackAfter)
            Attack("he stood " + impatientAttackAfter.ToString("F0") + " s more after the last warning (meeting " + meetingNo + ")");
    }

    // Meeting 2+: it walked at him from afar (CloseIn) - stop it.
    private void StopClosingIn()
    {
        if (!closingIn)
            return;
        closingIn = false;
        answer = Answer.None;
        Movement.Stop();
        Movement.SetSpeedMultiplier(1f);
    }

    // Meeting 2+ (07 p. 8 -> p. 5, 1.12): he runs before its warning - a chase with mercy, then stalking from afar.
    private void ChaseAfterMeeting(string why)
    {
        if (stalk != null)
            stalk.FarPhaseNext(farPhaseTime, Random.Range(farPhaseDistance.x, farPhaseDistance.y), "after meeting " + meetingNo + " (chase)");
        ChaseWithMercy(goodMercy, why, true);
    }

    // 07 p. 8 (30.11): the right retreat - what it does by the meeting number.
    private void LaterRightRetreat(float startedAt, float distance)
    {
        string head = "RIGHT RETREAT, meeting " + meetingNo + " - slow backing " + Mathf.Max(0f, startedAt).ToString("F1") + " s after the face-off began";
        if (meetingNo >= shortTrialFrom)
        {
            Log(head);
            StartShortTrial();
            return;
        }
        bool third = meetingNo >= 3;
        float chance = third ? followChance3 : followChance2;
        Vector2 meters = third ? followMeters3 : followMeters2;
        float roll = Random.value;
        string odds = " (follows " + Mathf.RoundToInt(chance * 100f) + "%, rolled " + Mathf.RoundToInt(roll * 100f) + ")";
        if (roll < chance)
        {
            Log(head + " - follows him" + odds);
            StartEscort(Random.Range(meters.x, meters.y), distance);
        }
        else
            StartSeeOff(startedAt, head + " - only watches him go" + odds);
    }

    // 07 p. 8 (30.11): meeting 4+, the right retreat - a short trial, the top for Good.
    private void StartShortTrial()
    {
        trialFull = Random.Range(shortTrialTime.x, shortTrialTime.y);
        trialLeft = trialFull;
        maxRushes = shortTrialMaxRushes;
        rushesDone = 0;
        StartTrial("SHORT TRIAL, meeting " + meetingNo + " (07 p. 8) - at most " + shortTrialMaxRushes + " rushes");
    }

    // 07 p. 8 (30.11; 1.12): a meeting 2+ is over, he is alive - no patrol, no
    // grace. He still watches it -> it walks away, looking back over its
    // shoulder (StartLaterDepart); he does not -> stalking from afar at once.
    private void EndLaterMeeting(string why)
    {
        if (Knowledge.IsSeeingPlayer && LooksAtBear() && SeenByHim())
        {
            StartLaterDepart(why);
            return;
        }
        Log("MEETING " + meetingNo + " OVER: " + why);
        EndLaterMeetingNow("he does not watch it");
    }

    private void EndLaterMeetingNow(string why)
    {
        if (stalk == null)
        {
            Knowledge.Release("meeting " + meetingNo + " over - " + why + " (no BearStalkState)");
            return;
        }
        float keep = Random.Range(farPhaseDistance.x, farPhaseDistance.y);
        Log("-> STALKS him from afar (>= " + keep.ToString("F0") + " m, " + farPhaseTime.ToString("F0") + " s), then a pattern - " + why + " (07 p. 8)");
        stalk.FarPhaseNext(farPhaseTime, keep, "after meeting " + meetingNo);
        ChangeState(BearState.Stalk);
    }

    // 07 p. 8 (1.12): side-on, a huff (the gesture), then it walks some way off from him.
    private void StartLaterDepart(string why)
    {
        meetingInterrupted = false;                         // it walks off by itself - finished (24.12)
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        SetPhase(Phase.Withdraw);
        unseenFor = 0f;
        departing = true;
        laterDepart = true;
        Vector3 away = Flat(transform.position - player);
        if (away.sqrMagnitude < 0.01f)
            away = -transform.forward;
        away = Quaternion.Euler(0f, Random.Range(-60f, 60f), 0f) * away.normalized;   // some way off from him, not always the same
        withdrawPoint = transform.position + away * departDistance;
        if (NavMesh.SamplePosition(withdrawPoint, out NavMeshHit hit, 8f, NavMesh.AllAreas))
            withdrawPoint = hit.position;
        if (departToCover && cover != null && cover.FindAside(player, out Vector3 aside))
            withdrawPoint = aside;                          // 1.12: to a cover aside, not straight back
        Movement.SetSpeed(departSpeed);
        Movement.MoveTo(withdrawPoint);
        if (vision != null)
            vision.ClearLookTarget();
        glanceAt = Time.time + Random.Range(glanceEvery.x, glanceEvery.y);
        glanceUntil = -1f;
        Log("MEETING " + meetingNo + " OVER: " + why + " - he still watches it: walks away " + FlatDistance(transform.position, withdrawPoint).ToString("F0") +
            " m, looks back over its shoulder every " + glanceEvery.x.ToString("F0") + "-" + glanceEvery.y.ToString("F0") + " s; he looks away -> stalks him (07 p. 8)");
    }

    private void UpdateLaterDepart()
    {
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        unseenFor = SeenByHim() ? 0f : unseenFor + Time.deltaTime;
        // 1.12: by the distance only - stopped for the look back, the agent reported "arrived" at once.
        bool arrived = FlatDistance(transform.position, withdrawPoint) <= 1.5f;
        if (unseenFor >= 1f || arrived || PhaseTime >= departMaxTime)
        {
            Movement.SetSpeedMultiplier(1f);
            if (vision != null)
                vision.ClearLookTarget();
            EndLaterMeetingNow(unseenFor >= 1f ? "walked out of his sight" : arrived ? "got to its place" : "walked away (time)");
            return;
        }

        if (glanceUntil > 0f)                               // it looks back over its shoulder
        {
            if (vision != null)
                vision.SetLookTarget(player + Vector3.up * 1.2f);
            if (glanceStops)
                Movement.FaceTowards(player, 60f);          // the head alone would not reach - turns the body a bit
            if (Time.time < glanceUntil)
                return;
            glanceUntil = -1f;
            if (vision != null)
                vision.ClearLookTarget();
            if (!Knowledge.IsSeeingPlayer || !LooksAtBear())
            {
                EndLaterMeetingNow("it looked back over its shoulder - he " + (Knowledge.IsSeeingPlayer ? "does not look at it" : "is out of its sight"));
                return;
            }
            Log("looked back over its shoulder" + (glanceStops ? " (stopped, turned)" : " (on the move)") + " - he still watches it: walks on");
            if (glanceStops)
            {
                Movement.SetSpeed(departSpeed);
                Movement.MoveTo(withdrawPoint);
            }
            glanceAt = Time.time + Random.Range(glanceEvery.x, glanceEvery.y);
            return;
        }
        if (Time.time >= glanceAt)
        {
            glanceUntil = Time.time + glanceTime;
            Vector3 to = Flat(player - transform.position);   // 1.12: on the move if the head reaches
            glanceStops = to.sqrMagnitude > 0.01f && Vector3.Angle(transform.forward, to) > glanceHeadOnlyAngle;
            if (glanceStops)
                Movement.Stop();
        }
    }

    // Does HE see the bear now (camera + obstacles, PlayerSightOfBear)?
    private bool SeenByHim()
    {
        if (playerSight == null && Knowledge.Player != null)
            playerSight = Knowledge.Player.GetComponent<PlayerSightOfBear>();
        return playerSight != null ? playerSight.VisibleShare > 0.1f : Knowledge.IsSeeingPlayer;
    }

    // Medium: a realistic bear - guards its territory.
    private void FaceOffMedium(PlayerAction act, Vector3 player, float distance)
    {
        if (act == PlayerAction.RunsAway)
        {
            ChaseWithMercy(mediumMercy, hadRetreat ? "turned and ran while backing (medium)" : "he runs (medium)");
            return;
        }

        if (act == PlayerAction.WalksAway)
        {
            if (!hadRetreat)
            {
                if (reaction.TimeInCurrent >= bluffConfirm)     // a step aside is not a bluff (11.11)
                    Bluff();
            }
            else if (TurnedAwayLongEnough)                          // a short look where he goes does not count
                ChaseWithMercy(mediumMercy, "turned away while backing (medium)");
            return;
        }

        if (act == PlayerAction.BacksAway)
        {
            if (answer != Answer.Follow)
            {
                answer = Answer.Follow;
                answerEnd = Time.time + mediumFollowTime;
                Log("he backs away at normal speed - follows him at his pace; not slower in " + mediumFollowTime + " s -> attack");
            }

            if (Time.time >= answerEnd)
            {
                Attack("kept backing away at normal speed (medium)");
                return;
            }

            Movement.SetSpeed(Mathf.Max(reaction.Speed, 1f));
            Repath(player);
            return;
        }

        // Slow backing / standing: aggressive threat, does not follow - but
        // he must hide (HandleHidden) before escapeDeadline (10.11).
        // Later the flashlight etc. (D-01) can change the deadline here.
        if (answer != Answer.Threat)
        {
            answer = Answer.Threat;
            Movement.Stop();
            Log("AGGRESSIVE THREAT: bounces, rears up, huffs (placeholder) - he must hide within " +
                Mathf.Max(0f, escapeDeadline - Time.time).ToString("F0") + " s");
        }

        if (Time.time >= escapeDeadline)
            Attack("he did not hide in time (medium)");
    }

    // Angry: no compromise.
    private void FaceOffAngry(PlayerAction act)
    {
        if (act == PlayerAction.RunsAway || act == PlayerAction.BacksAway)
        {
            Attack(act == PlayerAction.RunsAway ? "he runs (angry)" : "he backs away at normal speed (angry)");
            return;
        }

        if (act == PlayerAction.WalksAway)
        {
            if (!hadRetreat)
            {
                if (reaction.TimeInCurrent >= bluffConfirm)     // a step aside is not a bluff (11.11)
                    Bluff();
            }
            else if (TurnedAwayLongEnough)                          // a short look where he goes does not count
                Attack("turned away (angry)");
            return;
        }

        // Slow backing / standing: hesitates, then charges anyway.
        if (answer != Answer.Hesitate)
        {
            answer = Answer.Hesitate;
            answerEnd = Time.time + Random.Range(angryHesitation.x, angryHesitation.y);
            hesitateTotal = answerEnd - Time.time;
            Log("hesitates - will charge in " + (answerEnd - Time.time).ToString("F1") + " s (angry)");
        }

        if (Time.time >= answerEnd)
            Attack("charged after hesitating (angry)");
    }

    // He pretends he did not see the bear and walks on. Hunt (step 4)
    // is not made yet: Medium - 50% attack / 50% lets him go, Angry - attack.
    private void Bluff()
    {
        if (Mood == BearMoodLevel.Medium && Random.value >= mediumBluffAttack)
        {
            StartLeave("bluff - lets him go this time (medium; the hunt is not made yet)");
            return;
        }

        Attack("bluff - he walks away as if he did not see (" + Mood + "; the hunt is not made yet)");
    }

    // He is out of the bear's sight.
    private void HandleHidden()
    {
        hiddenTimer += Time.deltaTime;

        // Medium listens harder from the moment he is gone (11.11).
        if (Mood == BearMoodLevel.Medium)
        {
            SetHearingBoost(true);

            if (HeardStep(hiddenTimer, out float loudness) && loudness >= loudStep)
            {
                ChaseWithMercy(mediumMercy, "heard him " + StepName(loudness) + " after he hid (medium)");
                return;
            }
        }

        if (hiddenTimer < hiddenTime)
            return;

        switch (Mood)
        {
            case BearMoodLevel.Good:
                if (checkHidingPlace)
                    StartHidingCheck("he hid");             // 07 p. 9 (22.12, D-122); off - as before
                else if (impatient)
                    EndLaterMeeting("he hid (the check is off)");
                else
                    StartLeave("he hid (good mood)");
                return;

            case BearMoodLevel.Angry:
                Attack("he hid (angry) - goes for him");
                return;
        }

        StartSearch(Knowledge.LastSeenPosition, "the place where it saw him last", "he hid");
    }

    // --- Turned away after backing (fix 11.11) ---
    // Counted from the moment he turned his back; does NOT reset when the
    // bear loses sight of him. Resets only when the bear sees him facing
    // it again (backing, standing, coming).
    private void UpdateTurnedAway(PlayerAction act)
    {
        if (!hadRetreat)
        {
            turnedAwayAt = -1f;
            return;
        }

        // 24.12 (07 p. 2c): in the trial backing with the camera off the bear is "looked away", not "turned his back".
        if (act == PlayerAction.WalksAway && goodStep == GoodStep.Trial && Mood == BearMoodLevel.Good && BacksWithEyesOff())
            return;

        if (act == PlayerAction.WalksAway || act == PlayerAction.RunsAway)
        {
            if (turnedAwayAt < 0f)
                turnedAwayAt = Time.time;
        }
        else if (act != PlayerAction.Unknown)
        {
            turnedAwayAt = -1f;
        }
    }

    private bool TurnedAwayLongEnough => turnedAwayAt >= 0f && Time.time - turnedAwayAt >= turnAwayGrace;

    private void TurnedAwayOutOfSight()
    {
        switch (Mood)
        {
            case BearMoodLevel.Good:
                if (impatient)
                {
                    if (warned)
                        Attack("he turned his back and went out of sight after its warning (meeting " + meetingNo + ")");
                    else
                        ToStalk("he turned his back and went out of sight, no warning yet (meeting " + meetingNo + ", 07 p. 8 -> p. 4)");
                    return;
                }
                Log("he backed away, then turned away and went out of sight - the bear does not understand, stalks again");
                MarkInterrupted();
                ChangeState(BearState.Stalk);
                return;

            case BearMoodLevel.Medium:
                ChaseWithMercy(mediumMercy, "turned away while backing, then out of sight (medium)");
                return;

            default:
                Attack("turned away (angry), then out of sight");
                return;
        }
    }

    // ===============================================================
    // 2. LOST behind cover (Medium, 11.11): search, then memory.
    // ===============================================================
    private void StartSearch(Vector3 point, string pointName, string why)
    {
        if (search == null)
        {
            StartLeave(why + " - no BearAreaSearch on the bear, lets him go");
            return;
        }

        SetPhase(Phase.Search);
        Knowledge.SetLoseContactTime(9999f);            // stays "knows": the pattern itself decides when it forgets
        SetHearingBoost(true);
        if (vision != null)
            vision.ClearLookTarget();

        Log("SEARCH: " + why + " - checks " + pointName + ", then X, Y, Z; listens x" + hearingBoost);
        search.Begin(point, pointName);
    }

    private void UpdateSearch()
    {
        if (CheckFoundOrHeard("while searching"))
            return;

        // A quiet step (louder ones end in a chase above) -> goes there.
        if (HeardStep(PhaseTime, out float loudness))
            search.Redirect(Knowledge.LastKnownPosition, "a quiet " + StepName(loudness));

        search.Tick();

        if (search.IsDone)
            StartMemory();
    }

    private void StartMemory()
    {
        SetPhase(Phase.Lost);
        SetHearingBoost(false);
        memoryEnd = Time.time + memoryTime;
        Movement.SetSpeedMultiplier(memoryWalkSpeed);
        WanderOn();
        Log("did not find him - remembers him " + memoryTime + " s, wanders off (patrol points), normal ears");
    }

    private void UpdateLost()
    {
        if (CheckFoundOrHeard("while it still remembers him"))
            return;

        // A quiet step close by -> searches again from there.
        if (HeardStep(PhaseTime, out float loudness))
        {
            StartSearch(Knowledge.LastKnownPosition, "where it heard the sound", "heard a quiet " + StepName(loudness) + " close by");
            return;
        }

        if (Time.time >= memoryEnd)
        {
            Log("FORGOT him after " + memoryTime + " s of memory - patrol, no long ignoring");
            Knowledge.Release("face-off - forgot him after the search", forgetIgnoreTime);
            return;
        }

        if (Movement.HasReachedDestination())
            WanderOn();
    }

    // Search or memory: he shows up, or he is heard.
    //   seen walking / running away, or a walk / run heard -> chase;
    //   seen standing, backing away or coming -> FACE-OFF again with only
    //   refindEscapeTime to hide; found findsToAttack times -> attack.
    private bool CheckFoundOrHeard(string where)
    {
        PlayerAction act = reaction.Current;

        if (Knowledge.IsSeeingPlayer && act != PlayerAction.Unknown)
        {
            if (act == PlayerAction.RunsAway || act == PlayerAction.WalksAway)
            {
                ChaseWithMercy(mediumMercy, "saw him " + (act == PlayerAction.RunsAway ? "run" : "walk") + " away " + where + " (medium)");
                return true;
            }

            finds++;
            if (finds >= findsToAttack)
            {
                Attack("found him again " + where + " (meeting " + (finds + 1) + ") - he keeps hanging around (medium)");
                return true;
            }

            StartFaceOff(DistanceToPlayer(), "found him again " + where + ", he " + act, refindEscapeTime);
            return true;
        }

        if (HeardStep(PhaseTime, out float loudness) && loudness >= loudStep)
        {
            ChaseWithMercy(mediumMercy, "heard him " + StepName(loudness) + " " + where + " (medium)");
            return true;
        }

        return false;
    }

    // A step heard less than 0.5 s ago, and not before 'since' seconds ago
    // (a step heard while the bear still saw him does not count).
    private bool HeardStep(float since, out float loudness)
    {
        loudness = Knowledge.LastHeardLoudness;
        float age = Knowledge.TimeSinceHeard;
        return age < 0.5f && age < since;
    }

    private static string StepName(float loudness)
    {
        if (loudness >= 15f) return "run";
        if (loudness >= 10f) return "walk";
        if (loudness >= 5f) return "step back";
        return "slow step";
    }

    private void WanderOn()
    {
        Transform point = patrol != null ? patrol.GetRandomPoint() : null;

        if (point != null)
            Movement.MoveTo(point.position);
        else
            Movement.Stop();
    }

    private void SetHearingBoost(bool on)
    {
        if (hearing == null || on == hearingBoosted)
            return;

        hearingBoosted = on;
        if (on)
            hearing.SetRangeMultiplier(hearingBoost);
        else
            hearing.ResetRangeMultiplier();
    }

    // ===============================================================
    // 3. ENDINGS
    // ===============================================================
    private void Attack(string why)
    {
        Log("ATTACK -> chase without mercy: " + why);
        StartChase(0f, why);
    }

    // He comes at the bear. Good: the first time - a roar, the last
    // warning (it stands its ground; he must come approachGain closer
    // again to be attacked); after that - attack. Others - attack.
    private void ComesAtIt(string why)
    {
        if (Mood != BearMoodLevel.Good || warned)
        {
            Attack(why + (warned ? " after the last warning" : ""));
            return;
        }

        if (impatient)
            StopClosingIn();                                // meeting 2+ (1.12): it walked at him - stops for the warning
        if (phase != Phase.FaceOff)
            StartFaceOff(DistanceToPlayer(), "the last warning while leaving");   // turns back to him (resets warned); meeting 2+ opens calm now (1.12)

        warned = true;
        approachFrom = -1f;     // he has to come closer again
        AudioClip clip = warningRoarClip != null ? warningRoarClip : (rearPursuit != null ? rearPursuit.warningRoarClip : null);
        if (display != null)
            display.WarnLunge(DistanceToPlayer());          // the lunge + a sharp roar at the strike (26.11)
        else if (voice != null)
            voice.Play(clip, roarVolume);
        Log("LAST WARNING - roar" + (clip == null ? " (no clip)" : "") + ": " + why + "; comes on -> attack");
    }

    // trialIfFaces (29.11): Good, first meeting, he runs - turns to face it -> back to the face-off (07 p. 2b).
    private void ChaseWithMercy(float mercy, string why, bool stalkAfter = false, bool trialIfFaces = false)
    {
        Log("CHASE, mercy " + Mathf.RoundToInt(mercy * 100f) + "%: " + why);
        StartChase(mercy, why, stalkAfter, trialIfFaces);
    }

    private void StartChase(float mercy, string why, bool stalkAfter = false, bool trialIfFaces = false)
    {
        if (chase == null)
        {
            Knowledge.Release("no BearChaseState on the bear");
            return;
        }

        // 29.11: the chase must not start in a standing threat pose - it ran
        // 5-9 m/s in the angry stance ("floats"). Cut the action, like contact.
        if (display != null)
            display.Abort();
        chase.Prepare(mercy, why, stalkAfter, trialIfFaces);
        ChangeState(BearState.Chase);
    }

    // The face-off is over (D-77, 25.11): it runs to the best cover and
    // watches him from there - no more "walks away for show" and standing
    // on open ground. No cover around: he holds his ground -> it stays and
    // presses him to leave; he is going anyway -> stalking.
    private void StartLeave(string why)
    {
        Vector3 player = Knowledge.LastKnownPosition;

        if (cover != null && cover.Find(player, out Vector3 point))
        {
            SetPhase(Phase.Leave);
            leaveReason = why;
            leavePoint = point;
            atCover = false;

            float far = FlatDistance(transform.position, point);
            bool run = far > coverWalkIfCloser;
            Movement.SetSpeed(run ? coverRunSpeed : coverWalkSpeed);
            Movement.MoveTo(point);
            if (vision != null)
                vision.ClearLookTarget();                   // runs off - the head with the body
            Log((run ? "RUNS" : "WALKS") + " TO COVER " + far.ToString("F0") + " m away: " + why);
            return;
        }

        PlayerAction act = reaction != null ? reaction.Current : PlayerAction.Unknown;
        bool holdsGround = act == PlayerAction.Stands || act == PlayerAction.Approaches;

        if (holdsGround && phase == Phase.FaceOff && !pressing)
        {
            pressing = true;
            pressureTime = 0f;
            level3Since = -1f;
            Log("NO COVER - does not leave, PRESSES him to go (" + why + "): a level up every " +
                pressureStep.ToString("F0") + " s he stands, after the lunge -> attack");
            return;
        }

        ToStalk(why + "; no cover around - he is going anyway");
    }

    private void UpdateLeaving(float distance)
    {
        if (!atCover)
        {
            // Comes at the bear while it runs off - still the old rule.
            if (ComesAtBear(distance) && distance < releaseDistance)
            {
                ComesAtIt("he comes at the bear while it leaves");
                return;
            }

            bool arrived = PhaseTime > 0.5f &&
                           (Movement.HasReachedDestination() || FlatDistance(transform.position, leavePoint) <= 1.5f);
            if (!arrived && PhaseTime < coverMaxRunTime)
                return;

            atCover = true;
            hideStart = Time.time;
            Movement.Stop();
            Movement.SetSpeedMultiplier(1f);
            SetHearingBoost(true);                          // 26.11: sharp ears in cover (x hearingBoost)
            Log("IN COVER" + (arrived ? "" : " (did not get there in " + coverMaxRunTime.ToString("F0") + " s - hides where it is)") +
                " - faces him, watches, listens x" + hearingBoost + "; he comes within " + ambushDistance.ToString("F0") + " m -> bursts out");
        }

        // In cover: front-on to him (the narrowest silhouette), the head on him.
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        Movement.Stop();
        Movement.FaceTowards(player, turnSpeed * 0.5f);
        if (vision != null)
            vision.SetLookTarget(player + Vector3.up * 1.2f);

        float near = BodyDistance();
        if (near <= ambushDistance)
        {
            if (Mood == BearMoodLevel.Good)                 // 07 p. 3 (29.11): Good has no ambush - it steps out
                ComesAtIt("he came to its cover (" + near.ToString("F1") + " m) - it steps out");
            else
                Attack("he came to its cover (" + near.ToString("F1") + " m) - bursts out");
            return;
        }

        // 26.11: not a statue - it keeps track of him from cover.
        PlayerAction act = reaction.Current;
        if (Knowledge.IsSeeingPlayer)
        {
            // Comes at its cover: it steps out - Good warns (roar + lunge;
            // one more step -> attack), others attack.
            if (act == PlayerAction.Approaches && reaction.Speed >= coverChargeSpeed && distance <= coverStepOutDistance)
            {
                ComesAtIt("he comes at its cover (" + distance.ToString("F0") + " m, " + reaction.Speed.ToString("F1") + " m/s) - it steps out");
                return;
            }

            // Leaves: it follows him - stalking from here.
            if (act == PlayerAction.RunsAway || act == PlayerAction.WalksAway)
            {
                ToStalk(leaveReason + "; from cover it saw him " + (act == PlayerAction.RunsAway ? "run" : "walk") + " away - follows");
                return;
            }
        }
        else if (Time.time - hideStart > 0.5f)
        {
            // Out of sight: sharp ears - a step heard -> goes to look at once;
            // nothing seen or heard for coverBlindTime -> goes to look too.
            if (Knowledge.TimeSinceHeard < 0.5f)
            {
                ToStalk(leaveReason + "; in cover it heard him (" + StepName(Knowledge.LastHeardLoudness) + ") - goes to look");
                return;
            }
            if (Knowledge.TimeSinceContact >= coverBlindTime)
            {
                ToStalk(leaveReason + "; lost sight of him in cover " + Knowledge.TimeSinceContact.ToString("F0") + " s - goes to look");
                return;
            }
        }

        float hidden = Time.time - hideStart;
        if (distance >= hideReleaseDistance)
            ToStalk(leaveReason + "; hid in cover, he went away (" + distance.ToString("F0") + " m)");
        else if (hidden >= maxHideTime)
            ToStalk(leaveReason + "; watched him from cover " + hidden.ToString("F0") + " s");
    }

    // No cover (25.11): stays face to face and presses him to go. He
    // stands -> the level goes up (WantedLevel); after the lunge he still
    // stands pressureAttackAfter s -> attack, even Good. Backing away calms
    // it down; far / turned and walking off -> stalking; running -> chase.
    private void UpdatePressure(PlayerAction act, float distance)
    {
        if (act == PlayerAction.RunsAway)
        {
            ChaseWithMercy(goodMercy, "he runs (pressed, good mood)");
            return;
        }

        if (act == PlayerAction.WalksAway && reaction.TimeInCurrent >= bluffConfirm)
        {
            ToStalk("pressed - he turned and walks off");
            return;
        }

        if (distance >= releaseAt)
        {
            ToStalk("pressed - he went away (" + distance.ToString("F0") + " m)");
            return;
        }

        if (act == PlayerAction.BacksAway || act == PlayerAction.BacksAwaySlow)
            pressureTime = Mathf.Max(0f, pressureTime - Time.deltaTime);
        else if (act == PlayerAction.Stands || act == PlayerAction.Approaches)
            pressureTime += Time.deltaTime;

        bool atLunge = display == null ? pressureTime >= 2f * pressureStep : display.Level >= 3;
        if (!atLunge)
        {
            level3Since = -1f;
            return;
        }

        if (level3Since < 0f)
            level3Since = Time.time;

        if (Time.time - level3Since >= pressureAttackAfter && act != PlayerAction.BacksAway && act != PlayerAction.BacksAwaySlow)
            Attack("pressed to the end - he would not go (no cover, " + Mood + ")");
    }

    private void ToStalk(string why)
    {
        MarkInterrupted();                                  // 24.12 (D-127)
        if (impatient && Mood == BearMoodLevel.Good)
        {
            EndLaterMeeting(why);                           // 07 p. 8 (30.11): after a meeting 2+ - from afar
            return;
        }
        if (stalk == null)
        {
            Knowledge.Release("face-off - " + why + " (no BearStalkState)");
            return;
        }

        stalk.PausePatterns(leavePatternPause, "after the face-off");
        Log("-> STALKING: " + why);
        ChangeState(BearState.Stalk);
    }

    // ===============================================================
    // Helpers.
    // ===============================================================
    private void SetPhase(Phase newPhase)
    {
        if (phase == Phase.FaceOff && newPhase != Phase.FaceOff)
            faceOffEndedAt = Time.time;                     // second meeting (27.11)
        phase = newPhase;
        phaseStart = Time.time;
        repathTimer = 0f;
        approachFrom = -1f;
        if (faceOffKeepsContact && Mood == BearMoodLevel.Good)      // 24.12; Check and StartDepart set their own after this
            Knowledge.SetLoseContactTime(newPhase == Phase.FaceOff ? 9999f : loseContactTime);

        // Leaves, searches, wanders: no standing threats.
        if (newPhase != Phase.FaceOff && display != null)
            display.Stop();
    }

    // ---------------------------------------------------------------
    // Threat level the player should see now (D-76, 25.11):
    // 0 "I see you", 1 "go away", 2 "last warning", 3 "I'll attack",
    // -1 = it walks after him (no standing threats).
    //   Good:   he stands or walks off pretending goodLevel1After s -> 1;
    //           backing away brings it back to 0. Not backing and closer
    //           than goodLevel2Distance / goodLevel3Distance -> 2 / 3 (27.11).
    //           Meetings 2+ (07 p. 8): 0 until the lunge (calm opening, 1.12); then 1; he still stands after the paw slam warning - 2.
    //   Medium: counts down to the attack: the first third of the time
    //           to hide - 1, the second - 2, the last - 3.
    //   Angry:  the same, until its charge.
    // ---------------------------------------------------------------
    private int WantedLevel(PlayerAction act, float distance)
    {
        if (answer == Answer.Follow)
            return -1;

        bool backs = act == PlayerAction.BacksAway || act == PlayerAction.BacksAwaySlow;

        if (impatient)                                      // meetings 2+ (07 p. 8; calm opening - 1.12)
            return !warned ? 0 : (backs || !standWarned ? 1 : 2);

        int level;
        if (pressing)                                       // no cover: up to the lunge, Good too
            level = Mathf.Clamp(1 + (int)(pressureTime / pressureStep), 1, 3);
        else if (Mood == BearMoodLevel.Good)
        {
            if (act == PlayerAction.Stands || answer == Answer.Threat)
                goodImpatience += Time.deltaTime;
            else if (backs)
                goodImpatience = Mathf.Max(0f, goodImpatience - 2f * Time.deltaTime);
            level = goodImpatience >= goodLevel1After ? 1 : 0;
        }
        else if (answer == Answer.Threat)
            return LevelByTime(escapeDeadline, escapeTotal);
        else if (answer == Answer.Hesitate)
            return LevelByTime(answerEnd, hesitateTotal);
        else
            return 0;

        // Good, first meeting (07 p. 3, 29.11): he stands - one level up every pressureStep s.
        if (Mood == BearMoodLevel.Good && pressureTime > 0f && (act == PlayerAction.Stands || act == PlayerAction.Approaches))
            level = Mathf.Max(level, Mathf.Clamp(1 + (int)(pressureTime / pressureStep), 1, 3));

        // Good (27.11): he does not back away and is close - higher.
        if (Mood == BearMoodLevel.Good &&
            (act == PlayerAction.Stands || act == PlayerAction.Approaches || act == PlayerAction.WalksAway))
        {
            if (distance <= goodLevel3Distance)
                level = Mathf.Max(level, 3);
            else if (distance <= goodLevel2Distance)
                level = Mathf.Max(level, 2);
        }
        return level;
    }

    private static int LevelByTime(float deadline, float total)
    {
        float left = (deadline - Time.time) / Mathf.Max(1f, total);
        return left > 0.66f ? 1 : left > 0.33f ? 2 : 3;
    }

    // Contact (25.11): to where he really is, from the body line (bones -
    // the lunge carries the muzzle forward, the contact zone goes with it).
    private bool TouchesPlayer(out float distance)
    {
        distance = BodyDistance();
        return distance <= contactDistance;
    }

    // From the bear's body line to where he really is (m).
    private float BodyDistance()
    {
        Vector3 player = Knowledge.Player.position;
        return bodyPoints != null && bodyPoints.Active
            ? bodyPoints.DistanceFromBody(player)
            : FlatDistance(player, transform.position);
    }

    // He walks or runs at the bear AND has really come approachGain closer
    // since he started (11.11: turning around while walking passed 40 deg
    // from the bear for 0.8 s and counted as an attack from 24 m).
    private bool ComesAtBear(float distance)
    {
        if (reaction.Current != PlayerAction.Approaches || reaction.Speed < approachAttackSpeed)
        {
            approachFrom = -1f;
            return false;
        }

        if (approachFrom < 0f)
            approachFrom = distance;

        return approachFrom - distance >= approachGain;
    }

    // ---------------------------------------------------------------
    // 07 p. 8 'comes at the bear - pressure' (21.12, D-121). Good,
    // meetings 2+: the sum of his own moves toward the bear in this
    // meeting (small steps too; backing subtracts; its steps do not
    // count; only while it sees him). 4 m -> the lunge + roar, the last
    // warning (p. 6; a playing action is cut - it answers him at once);
    // after any last warning 2 m more -> attack. Returns true when it acted.
    // ---------------------------------------------------------------
    private bool UpdateApproach(float distance)
    {
        if (!approachCounting || Mood != BearMoodLevel.Good || !impatient || phase != Phase.FaceOff || Knowledge.Player == null)
        {
            approachHasPos = false;
            return false;
        }

        if (Mathf.Abs(phaseStart - approachPhaseStart) > 0.01f)    // a new face-off - count from zero
        {
            approachPhaseStart = phaseStart;
            approachSum = 0f;
            approachSinceWarn = 0f;
            approachHasPos = false;
            approachWarnSeen = warned;
            approachLevelSaid = 0;
        }

        if (!Knowledge.IsSeeingPlayer)
        {
            approachHasPos = false;                         // it counts only what it sees
            return false;
        }

        Vector3 pos = Knowledge.Player.position;
        if (approachHasPos)
        {
            Vector3 toBear = Flat(transform.position - pos);
            if (toBear.sqrMagnitude > 0.01f)
            {
                float toward = Vector3.Dot(Flat(pos - approachLastPos), toBear.normalized);   // + toward it, - away
                approachSum = Mathf.Max(0f, approachSum + toward);
                approachSinceWarn = Mathf.Max(0f, approachSinceWarn + toward);
            }
        }
        approachLastPos = pos;
        approachHasPos = true;

        if (warned && !approachWarnSeen)
        {
            approachWarnSeen = true;                        // any last warning (the lunge after the window too)
            approachSinceWarn = 0f;
        }

        if (!warned)
        {
            int level = approachSum >= approachLevel2 ? 2 : approachSum >= approachLevel1 ? 1 : 0;
            if (level > approachLevelSaid)
            {
                approachLevelSaid = level;
                Log("he came " + approachSum.ToString("F1") + " m at it in this meeting - threat level " + level + " (07 p. 8, D-121)");
            }

            if (approachSum < approachWarnAt)
                return false;

            if (display != null && display.IsBusy)
                display.Abort();                            // it answers him at once, not after rearing up
            ComesAtIt("he came " + approachSum.ToString("F1") + " m at it in meeting " + meetingNo + " (07 p. 8, D-121)");
            approachWarnSeen = true;
            approachSinceWarn = 0f;
            return true;
        }

        if (approachSinceWarn < approachAttackAfterWarn)
            return false;

        if (display != null && display.IsBusy)
            display.Abort();
        ComesAtIt("he came " + approachSinceWarn.ToString("F1") + " m closer (meeting " + meetingNo + ", 07 p. 8, D-121)");
        return true;
    }

    // 21.12 (D-121): before the last warning his steps at it raise the level.
    private int WithApproach(int wanted)
    {
        if (!approachCounting || !impatient || warned || Mood != BearMoodLevel.Good || wanted < 0)
            return wanted;
        if (approachSum >= approachLevel2)
            return Mathf.Max(wanted, 2);
        if (approachSum >= approachLevel1)
            return Mathf.Max(wanted, 1);
        return wanted;
    }

    private void Repath(Vector3 point)
    {
        repathTimer -= Time.deltaTime;
        if (repathTimer > 0f)
            return;

        repathTimer = repathInterval;
        Movement.MoveTo(point);
    }

    private float DistanceToPlayer()
    {
        return FlatDistance(Knowledge.LastKnownPosition, transform.position);
    }

    private void Log(string text)
    {
        Debug.Log("[FaceOff] " + Mood + " | " + phase + " | " + text);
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

    // Selected bear in Play: magenta - where it leaves to.
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || !enabled || phase != Phase.Leave)
            return;

        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(leavePoint, 0.8f);
        Gizmos.DrawLine(transform.position, leavePoint);
    }
}
