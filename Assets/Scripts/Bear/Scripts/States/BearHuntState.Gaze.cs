using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearHuntState, part 4 (28.12): THE GAZE - 10_Bear_Hunt.md p. 5.3,
// D-143. It replaces the bursts of part 2 (they stay in the file, off).
//
// The bear is afraid of a man who LOOKS at it. While he does not turn to
// it, it grows bolder; his look HOLDS it back - it never flees from him:
//
//   0 - closerAfter s   runs around him, as part 1;
//   closerAfter         closer and louder, never quiet;
//   warnAfter           the warning roar: "look at me";
//   strikeAfter         the CHARGE, from strikeFrom m, from any side.
//
//   He looks while it runs around -> the noise breaks off (he knows he
//   looked the right way), the clock starts from 0, it changes the side;
//   he looks while it charges     -> it veers off in an ARC, at the last
//   moment when the arc still passes him (veerPass m); he turned away
//   again -> it comes on; too late (latePass) or never -> the hit.
//   He goes AT it, walking or running (D-146; test 28.12: he followed it for
//   16 s and it ran before him) -> it stops, turns to him and roars; he
//   comes on -> it charges head-on, no look stops it; he turns aside ->
//   it goes on running around him.
//   He hangs about on one spot, staring -> it charges in spite of his look.
//   stopsToEnd charges stopped, or noBurstTime s without one -> it slips
//   away (part 1).
//
// "He looks" = his FACE is turned to it, not "he saw it": in a thicket he
// looks the right way and sees only bushes. The bear knows only what it
// sees of him; it does not see him -> the clock stands still.
//
// THE ARC. The bluff of the chase brakes before a point at its side and
// speeds up again - "slow motion". Here only the DIRECTION turns, a bit
// every frame, the speed stays; the usual run, the body leans in
// (BearTurnLean). The clips RunL / RunR are not used: they move the whole
// skeleton (jumps of 0.8-3.6 m, test 28.12) and twisted the neck.
// =====================================================================
public partial class BearHuntState
{
    private enum Strike { None, Charge, Veer, Brake, Stand }

    [Header("The gaze (p. 5.3, 28.12, D-143)")]
    [Tooltip("On - his look holds the bear back; the bursts of part 2 do not run. Off - part 1 and, if Use Bursts is on, part 2.")]
    public bool useGaze = true;
    [Tooltip("His face is turned to the bear: at most this far off (deg)...")]
    public float gazeAngle = 30f;
    [Tooltip("...for this long (s).")]
    public float gazeTime = 0.7f;
    [Tooltip("Not looked at for this long (s): closer and louder...")]
    public float closerAfter = 5f;
    [Tooltip("...at this distance (m, between)...")]
    public Vector2 closerDistance = new Vector2(16f, 18f);
    [Tooltip("...then the warning roar...")]
    public float warnAfter = 8f;
    [Tooltip("...then the charge (s, random).")]
    public Vector2 strikeAfter = new Vector2(9f, 12f);
    [Tooltip("The charge starts from this far (m, between).")]
    public Vector2 strikeFrom = new Vector2(15f, 28f);
    [Tooltip("In a charge: he looks at it this long (s) -> it will veer off...")]
    public float gazeInCharge = 0.25f;
    [Tooltip("...at the last moment when its arc still passes him this far (m, from its body; 28.12: before it was 1 s before the hit - and it ran through him)...")]
    public float veerPass = 5f;
    [Tooltip("...the arc would pass closer than this (m) -> he looked too late, it cannot turn any more: the hit.")]
    public float latePass = 1.5f;
    [Tooltip("How sharp the arc is (m/s2, sideways). 10 at 9.5 m/s = a circle of 9 m; not more than Turn Grip.")]
    public float veerGrip = 10f;
    [Tooltip("Hangs about: got away less than stareMove m in this long (s) -> it charges even under his look.")]
    public float stareTime = 10f;
    public float stareMove = 10f;
    [Tooltip("So many charges stopped by his look -> it slips away.")]
    public int stopsToEnd = 3;
    [Tooltip("D-146: he goes at the bear, closer than this (m)...")]
    public float comeWithin = 25f;
    [Tooltip("...his way is at most this far (deg) off the direction to it...")]
    public float comeAngle = 35f;
    [Tooltip("...came this much nearer (m) -> it stops, turns to him, roars (0 - never)...")]
    public float comeWarn = 3f;
    [Tooltip("...this much (m), and at least comeTime s after the roar -> it charges head-on...")]
    public float comeCharge = 8f;
    public float comeTime = 1f;
    [Tooltip("...he does not come on for this long (s) -> it runs around him again.")]
    public float comeForget = 1.5f;
    [Tooltip("The warning roars, as fierce as the break-out (Bear_HuntWarn_* + Bear_RoarAttack_*, 28.12), not the same twice. Empty - a usual roar. Tools -> Bear -> Assign Sounds.")]
    public AudioClip[] warnRoars;
    [Tooltip("This long (s) before the warning roar everything falls silent: the roar must stand out from its usual noise.")]
    public float hushBefore = 1f;

    private bool Striking => strike != Strike.None;

    private Strike strike;
    private float strikeSince;
    private float strikeAt;                 // not looked at this long -> the charge
    private int strikeNo;
    private int stops;
    private float unlooked;                 // s without his look
    private float gazeFor;
    private bool caught;                    // this look has already sent it back
    private bool closer;
    private bool warned;
    private bool warnedHeStays;
    private float warnedAt = -999f;         // the last warning roar
    private bool hushed;                    // the silence before the roar
    private int lastWarn = -1;
    private bool forced;                    // his look does not stop this charge
    private string forcedWhy = "", forcedWords = "";
    private float comeGain;                 // m he came at it
    private float notComingFor;
    private float chargeLook;
    private float strikeCheckAt;
    private float cannotLogAt;
    private float chargedFrom;
    private bool strikeLeapt;
    private float veerSign;
    private Vector3 veerCourse;
    private float veerTurned;
    private bool veerDone;
    private float veerClosest;
    private float fadeFrom = -1f;
    private readonly Queue<KeyValuePair<float, Vector3>> spots = new Queue<KeyValuePair<float, Vector3>>();

    private void StartGaze()
    {
        strike = Strike.None;
        strikeNo = 0;
        stops = 0;
        caught = false;
        gazeFor = 0f;
        fadeFrom = -1f;
        strikeCheckAt = 0f;
        cannotLogAt = 0f;
        spots.Clear();
        comeGain = 0f;
        notComingFor = 0f;
        warnedHeStays = false;
        warnedAt = -999f;
        ResetClock();
    }

    // From 0 again: he looked, or a charge is over.
    private void ResetClock()
    {
        unlooked = 0f;
        closer = false;
        warned = false;                                     // warnedHeStays is not touched: its clock is the place, not his look
        hushed = false;
        strikeAt = Random.Range(strikeAfter.x, strikeAfter.y);
    }

    // ---------------------------------------------------------------
    // The fork in Update. true = the charge moves the bear this frame,
    // false = it runs around him (part 1).
    // ---------------------------------------------------------------
    private bool UpdateGaze(Vector3 player)
    {
        FadeSounds();
        RememberSpot(player);

        switch (strike)
        {
            case Strike.Charge: UpdateStrike(player); return true;
            case Strike.Veer:   UpdateVeer(); return true;
            case Strike.Brake:  UpdateBrake(player); return true;
            case Strike.Stand:  UpdateStand(player); return true;
        }

        if (ComesAtIt())                                    // D-146 (walking too; p. 6 had only running)
        {
            StartStand(player);
            return true;
        }

        ReadGaze(player);
        GrowBolder(player);
        return Striking;
    }

    // ---------------------------------------------------------------
    // Does he look? Only while the bear sees him.
    // ---------------------------------------------------------------
    private bool LooksAtIt(Vector3 player)
    {
        Vector3 look = Knowledge.PlayerLookDirection;
        return Knowledge.TimeSinceSeen < 0.3f && look != Vector3.zero && Vector3.Angle(look, Flat(transform.position - player)) <= gazeAngle;
    }

    private void ReadGaze(Vector3 player)
    {
        if (!Knowledge.IsSeeingPlayer)
            return;

        if (!LooksAtIt(player))
        {
            gazeFor = Mathf.Max(0f, gazeFor - 2f * Time.deltaTime);
            if (gazeFor <= 0f)
                caught = false;
            unlooked += Time.deltaTime;
            return;
        }

        gazeFor = Mathf.Min(gazeFor + Time.deltaTime, gazeTime + 0.3f);     // while he looks the clock does not run
        if (gazeFor < gazeTime)
            return;
        if (!caught)
            Caught(player);
        ResetClock();
    }

    // His look: silent at once and off to another side - away from his eyes.
    private void Caught(Vector3 player)
    {
        caught = true;
        Log("GAZE caught it after " + unlooked.ToString("F1") + " s, " + FlatDistance(player, transform.position).ToString("F0") + " m, he sees " + SeenNow() +
            (warned ? " (after the warning)" : ""));
        if (unlooked > 2f)
            Say("ПОГЛЯД СТРИМАВ ведмедя");
        fadeFrom = Time.time;
        TakeSlot(SlotOutOfSight(), player, true);
    }

    private Slot SlotOutOfSight()
    {
        Slot[] all = { Slot.Behind, Slot.Left, Slot.Right };
        Slot best = Slot.Behind;
        float bestScore = float.NegativeInfinity;
        foreach (Slot s in all)
        {
            float angle = s == Slot.Behind ? 0f : s == Slot.Left ? 90f : -90f;
            float away = Vector3.Angle(Knowledge.PlayerLookDirection, Quaternion.Euler(0f, angle, 0f) * -heading);
            float score = Mathf.Min(away, 100f) + Random.Range(0f, 25f) - (s == slot ? 40f : 0f);
            if (score <= bestScore)
                continue;
            bestScore = score;
            best = s;
        }
        return best;
    }

    // ---------------------------------------------------------------
    // Bolder with every second he does not look.
    // ---------------------------------------------------------------
    private void GrowBolder(Vector3 player)
    {
        if (unlooked >= closerAfter)
        {
            if (!closer)
            {
                closer = true;
                slotRadius = Random.Range(closerDistance.x, closerDistance.y);
                nextGrowl = Mathf.Min(nextGrowl, Time.time + 0.5f);
                Log("BOLDER: not looked at for " + unlooked.ToString("F0") + " s - closer and louder");
            }
            bool hush = !warned && !warnedHeStays && unlooked >= warnAfter - hushBefore;
            if (hush && !hushed)
            {
                hushed = true;
                fadeFrom = Time.time;                       // its noise breaks off - then the roar
            }
            quiet = hush;
            nextGrowl = Mathf.Min(nextGrowl, Time.time + 2f);
        }

        // He hangs about: the same, whatever he looks at. One roar until he goes
        // (28.12: his look reset it every frame - 74 roars on top of each other).
        bool about = HangsAbout(stareTime - 3f);
        if (warnedHeStays && !about)
            warnedHeStays = false;
        if (!warnedHeStays && about)
        {
            warnedHeStays = true;
            Warn("he does not go away");
        }
        else if (!warned && unlooked >= warnAfter)
        {
            warned = true;
            Warn("not looked at for " + unlooked.ToString("F0") + " s");
        }

        bool stays = warnedHeStays && Time.time - warnedAt >= 2f && HangsAbout(stareTime);
        bool unseen = warned && unlooked >= strikeAt && gazeFor <= 0f;
        if ((!stays && !unseen) || Time.time < strikeCheckAt)
            return;
        strikeCheckAt = Time.time + 0.2f;
        if (CanStrike(player, out string why))
            StartStrike(player, stays ? "he hangs about here" : null, "ти не йдеш звідси");
        else if (Time.time >= cannotLogAt)
        {
            cannotLogAt = Time.time + 3f;
            Log("would charge, but " + why);
        }
    }

    private void Warn(string why)
    {
        quiet = false;
        AudioClip roar = WarnRoar();
        Log("WARNS: " + why + (roar != null ? " - " + roar.name : ""));
        Say(warnedHeStays && !warned ? "РИК: іди звідси" : "РИК: глянь на ведмедя");
    }

    // 28.12 (test): the warning was lost among its usual sounds. Now it goes
    // through the bear's VOICE, as the roar of the break-out: at 16 m twice as
    // loud as the sounds of the run, and its breathing waits for it.
    private AudioClip WarnRoar()
    {
        if (Time.time - warnedAt < 1.8f)
            return null;                                    // never two at once, whatever asks
        warnedAt = Time.time;
        AudioClip roar = null;
        if (warnRoars != null && warnRoars.Length > 0)
        {
            int pick = Random.Range(0, warnRoars.Length);
            if (pick == lastWarn)
                pick = (pick + 1) % warnRoars.Length;
            lastWarn = pick;
            roar = warnRoars[pick];
        }
        else
            roar = Pick(display != null ? display.roarClips : null);
        fadeFrom = Time.time;                               // nothing else over it
        voice.Play(roar, 1f);
        nextGrowl = Time.time + 3.5f;
        nextBrush = Time.time + 1.5f;
        return roar;
    }

    // Where he was during the last stareTime s.
    private void RememberSpot(Vector3 player)
    {
        if (spots.Count == 0 || Time.time - lastSpotAt >= 0.5f)
        {
            lastSpotAt = Time.time;
            spots.Enqueue(new KeyValuePair<float, Vector3>(Time.time, player));
        }
        while (spots.Count > 1 && Time.time - spots.Peek().Key > stareTime + 0.6f)
            spots.Dequeue();
    }
    private float lastSpotAt;

    // For "seconds" he has not got farther than stareMove (its share) from where he is.
    private bool HangsAbout(float seconds)
    {
        if (spots.Count == 0 || Time.time - spots.Peek().Key < seconds || Knowledge.TimeSinceContact > 1f)
            return false;
        Vector3 now = Knowledge.LastKnownPosition;
        foreach (KeyValuePair<float, Vector3> spot in spots)
            if (Time.time - spot.Key <= seconds && FlatDistance(spot.Value, now) > stareMove * seconds / stareTime)
                return false;
        return true;
    }

    // ---------------------------------------------------------------
    // The charge.
    // ---------------------------------------------------------------
    private bool CanStrike(Vector3 player, out string why)
    {
        why = null;
        float distance = FlatDistance(transform.position, player);
        if (!Knowledge.IsSeeingPlayer)
            why = "it does not see him";
        else if (distance < strikeFrom.x)
        {
            slotRadius = Mathf.Max(slotRadius, closerDistance.y);       // takes a run-up first
            why = "it is too close (" + distance.ToString("F0") + " m)";
        }
        else if (distance > strikeFrom.y)
            why = "it is too far (" + distance.ToString("F0") + " m)";
        else
        {
            float way = RealWay(transform.position, player);
            if (way > distance * 1.3f + 2f)
                why = "no straight way to him (" + way.ToString("F0") + " m round)";
        }
        return why == null;
    }

    private void SetStrike(Strike next)
    {
        strike = next;
        strikeSince = Time.time;
        repathAt = 0f;
    }

    // why - his look will not stop this one (null = it can).
    private void StartStrike(Vector3 player, string why, string words)
    {
        strikeNo++;
        forced = why != null;
        forcedWhy = why;
        forcedWords = words;
        comeGain = 0f;
        chargeLook = 0f;
        strikeLeapt = false;
        chargedFrom = FlatDistance(transform.position, player);
        quiet = false;
        sprinting = false;
        fadeFrom = -1f;
        nextGrowl = Time.time + 20f;                        // nothing else over its roar
        SetStrike(Strike.Charge);

        AudioClip roar = NextRoar(startRoars != null && startRoars.Length > 0 ? startRoars : display != null ? display.attackRoarClips : null);
        voice.Play(roar, 1f);                               // as loud as the break-out
        brokeOutNow = true;
        PlayBrush();
        brokeOutNow = false;
        Log("CHARGE #" + strikeNo + " from " + chargedFrom.ToString("F0") + " m, " + AngleNow(player).ToString("F0") + " deg (0 = behind him): " +
            (forced ? why + " - his look will not stop it" : "not looked at for " + unlooked.ToString("F1") + " s"));
        Say(forced ? "КИДОК: " + words : "КИДОК! Глянь на ведмедя");
    }

    private void UpdateStrike(Vector3 player)
    {
        Vector3 him = Knowledge.Player.position;
        Vector3 toHim = Flat(him - transform.position).normalized;
        float front = FrontDistance(him);
        float left = TimeToHit(front);
        bool runsAtIt = Vector3.Dot(trueVelocity, toHim) < -5f;

        chargeLook = LooksAtIt(him) ? chargeLook + Time.deltaTime : Mathf.Max(0f, chargeLook - 2f * Time.deltaTime);
        // Both arcs it could run now, with him going on as he goes: how close?
        float passRight = ArcPass(1f, veerGrip);
        float passLeft = ArcPass(-1f, veerGrip);
        float pass = Mathf.Max(passLeft, passRight);
        bool holds = !forced && !runsAtIt && !strikeLeapt && chargeLook >= gazeInCharge;
        if (holds && pass <= veerPass + 0.4f && pass >= latePass && left < 2.5f)
        {
            StartVeer(him, front, passRight >= passLeft ? 1f : -1f, pass);
            return;
        }

        // Too late to turn: the leap.
        if (!strikeLeapt && (left <= 0.35f || (pass < latePass && left <= 1f)))
        {
            strikeLeapt = true;
            PlayLeap();
            PlayAt(Pick(display != null ? display.growlClips : null), 1f, 1.1f);
        }

        bool runs = trueVelocity.magnitude > 6f && Vector3.Dot(trueVelocity, toHim) > 0f;
        Pace(runs ? topSpeed : runSpeed);
        Vector3 target = Knowledge.TimeSinceContact < 0.5f ? him + trueVelocity * Mathf.Clamp(front / runSpeed, 0f, 0.5f) : player;
        RunTo(target + Flat(target - transform.position).normalized * 3f);  // beyond him: no braking in front of him
        // The last metres: it hits him, it does not run on through him (28.12).
        if (!runs && front < 6f)
            Movement.LimitSpeed(Mathf.Min(rampSpeed, Mathf.Sqrt(9f + 28f * Mathf.Max(0f, front - 1.2f))));

        if ((front <= hitDistance && !CannotSeeHimAtAll(him)) || BodyDistance() <= contactDistance)
        {
            string why = forced ? forcedWhy : runsAtIt ? "he ran at it" : chargeLook > 0f ? "he looked too late (" + chargeLook.ToString("F1") + " s)" : "he did not look";
            string words = forced ? forcedWords : runsAtIt ? "побіг на ведмедя" : chargeLook > 0f ? "глянув запізно" : "не глянув на ведмедя";
            Log("CHARGE #" + strikeNo + " from " + chargedFrom.ToString("F0") + " m -> HIT after " + (Time.time - strikeSince).ToString("F1") + " s: " + why + "; stopped before: " + stops);
            Say("УДАР: " + words);
            strike = Strike.None;
            Movement.LimitSpeed(2.5f);                      // stops at him; else ~5 m on (no attack animation yet)
            AttackNow("HIT", "the hunt - charge #" + strikeNo);
            return;
        }
        if (Knowledge.TimeSinceContact > 1.5f || Time.time - strikeSince > 8f)
        {
            Log("CHARGE #" + strikeNo + " -> " + (Knowledge.TimeSinceContact > 1.5f ? "lost him on the way" : "did not catch him in 8 s"));
            Say("ПОВЗ");
            EndStrike(false);
        }
    }

    // ---------------------------------------------------------------
    // D-146: he goes at the bear - his look holds it back, it does not make
    // it flee. It stands its ground.
    // ---------------------------------------------------------------
    private bool ComesAtIt()
    {
        Vector3 toBear = Flat(transform.position - Knowledge.Player.position);
        bool comes = trueVelocity.magnitude > 1f && toBear.magnitude <= comeWithin && Knowledge.TimeSinceContact <= 1f &&
                     Vector3.Angle(trueVelocity, toBear) <= comeAngle;
        if (comes)
        {
            comeGain += Vector3.Dot(trueVelocity, toBear.normalized) * Time.deltaTime;
            notComingFor = 0f;
        }
        else
        {
            comeGain = Mathf.Max(0f, comeGain - 2f * Time.deltaTime);
            notComingFor += Time.deltaTime;
        }
        return comeWarn > 0f && comes && comeGain >= comeWarn;
    }

    private void StartStand(Vector3 player)
    {
        SetStrike(Strike.Stand);
        Movement.Stop();
        quiet = false;
        sprinting = false;
        WarnRoar();
        Log("HE GOES AT IT (" + comeGain.ToString("F1") + " m nearer, " + trueVelocity.magnitude.ToString("F1") + " m/s, " + FlatDistance(player, transform.position).ToString("F0") +
            " m left) - it stops, turns to him, roars (D-146)");
        Say("РИК: не йди на ведмедя");
    }

    private void UpdateStand(Vector3 player)
    {
        ComesAtIt();
        if (Movement.CurrentSpeed < 1f)
            Movement.FaceTowards(player, 300f);

        float stood = Time.time - strikeSince;
        if (comeGain >= comeCharge && notComingFor <= 0f && stood >= comeTime)
        {
            bool runs = trueVelocity.magnitude > 6f;
            StartStrike(player, runs ? "he ran at it" : "he walked at it", runs ? "побіг на ведмедя" : "пішов на ведмедя");
            return;
        }
        if (notComingFor < comeForget)
            return;
        Log("he turned aside - it runs around him again (stood " + stood.ToString("F1") + " s)");
        strike = Strike.None;
        comeGain = 0f;
        ResetClock();
        TakeSlot(AngleNow(player) >= 0f ? Slot.Left : Slot.Right, player, false);
    }

    // It slips into the thicket and he goes after it: no fleeing either -
    // the same as in the thicket (p. 7.2): a face-off.
    private bool FollowsItAway(Vector3 player)
    {
        if (!useGaze || faceOff == null || !ComesAtIt() || FlatDistance(player, transform.position) > 20f)
            return false;
        holdSince = Time.time;
        HoldToFaceOff(FlatDistance(player, transform.position), "he goes after it");
        return true;
    }

    // ---------------------------------------------------------------
    // He looks at it: an arc past him at full speed.
    // ---------------------------------------------------------------
    // How close to him (m, from its body) an arc to this side passes, if it
    // began now: 1.6 s ahead, he goes on as he goes. It begins to turn ~0.1 s later.
    private float ArcPass(float sign, float grip)
    {
        const float Step = 0.05f;
        Vector3 bear = transform.position;
        Vector3 course = Flat(transform.forward).normalized;
        Vector3 him = Knowledge.Player.position;
        float speed = Mathf.Max(Movement.CurrentSpeed, 5f);
        float front = bodyPoints != null && bodyPoints.Active ? bodyPoints.FixedFront : 2f;
        float degrees = grip / Mathf.Max(6f, speed) * 57.3f * Step;
        float closest = 999f;
        float turned = 0f;
        for (float t = 0f; t < 1.6f; t += Step)
        {
            if (t >= 0.1f && turned < 110f)
            {
                course = Quaternion.Euler(0f, sign * degrees, 0f) * course;
                turned += degrees;
            }
            bear += course * speed * Step;
            speed = Mathf.MoveTowards(speed, runSpeed, speedUp * Step);
            him += trueVelocity * Step;
            Vector3 to = Flat(him - bear);
            Vector3 onBody = course * Mathf.Clamp(Vector3.Dot(to, course), -1.6f, front);
            closest = Mathf.Min(closest, (to - onBody).magnitude);
        }
        return closest;
    }

    private void StartVeer(Vector3 him, float front, float sign, float pass)
    {
        stops++;
        // Is there ground on that side? Not - the other one, if it still passes him.
        Vector3 course = Flat(transform.forward).normalized;
        bool room = RoomToVeer(course, sign);
        if (!room && RoomToVeer(course, -sign))
        {
            float other = ArcPass(-sign, veerGrip);
            if (other >= latePass)
            {
                sign = -sign;
                pass = other;
                room = true;
            }
        }

        Log("CHARGE #" + strikeNo + " from " + chargedFrom.ToString("F0") + " m -> STOPPED by his look at " + front.ToString("F1") + " m, " + stops + "/" + stopsToEnd +
            (room ? ": veers off to the " + (sign > 0f ? "right" : "left") + ", will pass " + pass.ToString("F1") + " m from him" : ": no room to veer - brakes"));
        Say("ПОГЛЯД ЗУПИНИВ " + stops + "/" + stopsToEnd);
        if (!room)
        {
            SetStrike(Strike.Brake);
            return;
        }
        veerCourse = course;
        veerSign = sign;
        veerClosest = 999f;
        if (agent != null)
            agent.acceleration = 18f;                       // it must follow the arc exactly
        veerTurned = 0f;
        veerDone = false;
        SetStrike(Strike.Veer);
    }

    // The ground along the arc, ~12 m of it.
    private bool RoomToVeer(Vector3 course, float sign)
    {
        Vector3 point = transform.position;
        float speed = Mathf.Max(6f, Movement.CurrentSpeed);
        for (int i = 0; i < 6; i++)
        {
            course = Quaternion.Euler(0f, sign * veerGrip / speed * 57.3f * (2f / speed), 0f) * course;
            Vector3 next = point + course * 2f;
            if (!NavMesh.SamplePosition(next, out NavMeshHit hit, 3f, NavMesh.AllAreas) || FlatDistance(hit.position, next) > 1f)
                return false;
            if (NavMesh.Raycast(OnMesh(point), hit.position, out NavMeshHit _, NavMesh.AllAreas))
                return false;
            point = hit.position;
        }
        return true;
    }

    // The direction turns a little every frame, the speed stays.
    private void UpdateVeer()
    {
        Pace(runSpeed);
        veerClosest = Mathf.Min(veerClosest, BodyDistance());
        // He stepped into its way: as sharp as it can.
        float grip = !veerDone && ArcPass(veerSign, veerGrip) < 1.8f ? 16f : veerGrip;
        if (veerTurned < 110f)
        {
            float step = grip / Mathf.Max(6f, Movement.CurrentSpeed) * 57.3f * Time.deltaTime;
            veerTurned += step;
            veerCourse = Quaternion.Euler(0f, veerSign * step, 0f) * veerCourse;
        }
        else if (!veerDone)
        {
            veerDone = true;
            CutAnimation();                                 // straight again: the usual run
            strikeSince = Time.time;
        }
        // Often: each new point is only a few degrees off, the agent does not brake.
        if (Time.time >= repathAt)
        {
            repathAt = Time.time + 0.05f;
            Movement.MoveTo(OnMesh(transform.position + veerCourse * 10f));
        }
        if ((veerDone && Time.time - strikeSince > 1f) || Time.time - strikeSince > 4f)
        {
            Log("veered off: passed him at " + veerClosest.ToString("F1") + " m (from its body)");
            EndStrike(true);
        }
    }

    // Nowhere to turn: brakes hard, looks, goes.
    private void UpdateBrake(Vector3 player)
    {
        float speed = Mathf.Max(0f, Movement.CurrentSpeed - 14f * Time.deltaTime);
        Movement.LimitSpeed(speed);
        if (speed < 0.5f)
        {
            Movement.Stop();
            Movement.FaceTowards(player, 200f);
        }
        if (Time.time - strikeSince > 2f)
            EndStrike(true);
    }

    private void EndStrike(bool byLook)
    {
        strike = Strike.None;
        if (agent != null)
            agent.acceleration = turnGrip;
        CutAnimation();
        ResetClock();
        warnedHeStays = false;
        spots.Clear();
        comeGain = 0f;
        noBurstSince = Time.time;
        nextGrowl = Time.time + Random.Range(growlEvery.x, growlEvery.y);
        Vector3 player = Knowledge.EstimatePlayerPosition(3f);
        if (stops >= stopsToEnd)
        {
            StartSlipAway(player, stops + " charges stopped by his look");
            return;
        }
        TakeSlot(AngleNow(player) >= 0f ? Slot.Left : Slot.Right, player, byLook);
    }

    // The hunt is switched off in the middle of a charge.
    private void StopStrike()
    {
        if (Striking)
            CutAnimation();
        strike = Strike.None;
    }

    // The noise breaks off (~0.3 s), not with a click.
    private void FadeSounds()
    {
        if (fadeFrom < 0f || sources == null)
            return;
        bool over = Time.time - fadeFrom > 0.35f;
        foreach (AudioSource source in sources)
        {
            if (over)
                source.Stop();
            else
                source.volume *= Mathf.Exp(-Time.deltaTime * 10f);
        }
        if (over)
            fadeFrom = -1f;
    }
}
