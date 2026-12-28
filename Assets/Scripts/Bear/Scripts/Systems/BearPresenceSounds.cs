using UnityEngine;

// =====================================================================
// BearPresenceSounds - the bear is not silent (D-34, 26.11): breathing,
// sniffing, grumbling, panting after a run, a breath after a roar.
// Quiet and close only (maxDistance) - hearing it breathe means it is
// RIGHT THERE. Its own 3D AudioSource, so it never cuts a roar
// (roars and huffs play on BearVoice).
//
//   Breathing is built from single breaths (26.11: one loop of rare
//   heavy breaths sounded like a man in an oxygen mask): medium breaths
//   with a deep one now and then (deepChance), a random pause between.
//   face-off / close encounter - tense raspy breaths (tenseBreaths; none -
//       ordinary ones), a throaty rumble only now and then (rumbleChance),
//       rarer and quieter (27.11: rumbling all the time sounded like a
//       crocodile)
//   calm (patrol, idle, sound, search) - breaths + now and then a sniff
//       or a grumble (calmSoundInterval)
//   stalking - breaths only, quieter and slower (stalkVolume): careful
//   No single breaths assigned - the old breathing loop (breathLoop).
//   running hard (a chase; a rush in the face-off) - fast hoarse breaths one
//       after another (runBreaths, 29.11: calm breathing behind him in a chase)
//   after a run (faster than runSpeed for runTime s, then slow) - panting
//   after a roar - AfterRoar() (BearThreatDisplay, the face-off)
// =====================================================================
public class BearPresenceSounds : MonoBehaviour
{
    [Header("Breathing (single breaths, Assets/Audio/Bear)")]
    [Tooltip("Ordinary breaths, medium pace (Bear_Breath_*).")]
    public AudioClip[] breaths;
    [Tooltip("Deep slow breaths, now and then (Bear_BreathDeep_*).")]
    public AudioClip[] deepBreaths;
    [Tooltip("Throaty rumbling breaths - face-off, close encounter (Bear_BreathRumble_*). Empty - ordinary breaths.")]
    public AudioClip[] rumbleBreaths;
    [Tooltip("Tense raspy breaths - face-off, close encounter (Bear_BreathTense_*, 27.11). Empty - ordinary breaths.")]
    public AudioClip[] tenseBreaths;
    [Tooltip("Running hard - a chase, a rush in the face-off: fast hoarse breaths one after another (Bear_BreathRun_*, 29.11). Empty - as before.")]
    public AudioClip[] runBreaths;
    [Tooltip("Gap between running breath clips (s, random).")]
    public Vector2 runBreathGap = new Vector2(0f, 0.15f);
    [Tooltip("Face-off: chance a breath is a throaty rumble (27.11).")]
    [Range(0f, 1f)] public float rumbleChance = 0.2f;
    [Tooltip("Face-off / close encounter: pause between breaths (s, random), on top of the breath itself (27.11; was 0.4-1.1).")]
    public Vector2 threatBreathPause = new Vector2(1.5f, 3f);
    [Tooltip("Face-off / close encounter: breathing volume (x; 0.71 = -3 dB), so growls and roars stand out (27.11).")]
    [Range(0f, 1f)] public float threatBreathVolume = 0.71f;
    [Tooltip("No breath while the bear's voice sounds (roar, growl, huff): the next one this long after it (s, random), 28.11 - sounds came back to back.")]
    public Vector2 afterVoiceGap = new Vector2(0.5f, 1f);
    [Tooltip("Threat level 2-3 (paw slam, lunge): pauses between breaths x this - it breathes faster when agitated (28.11).")]
    [Range(0.2f, 1f)] public float agitatedPauseScale = 0.6f;
    [Tooltip("Pause between breaths (s, random), on top of the breath itself.")]
    public Vector2 breathPause = new Vector2(0.6f, 1.6f);
    [Tooltip("Share of deep breaths among ordinary ones.")]
    [Range(0f, 1f)] public float deepChance = 0.25f;
    [Tooltip("No single breaths assigned - this loop instead (Bear_BreathCalm_Loop_01).")]
    public AudioClip breathLoop;

    [Header("Catching its breath after a run (28.12, D-150) - off = as before")]
    [Tooltip("Fast breathing only while it really runs; it stops - the fast clip fades, then heavy slow breaths, slower and quieter, till it is calm. Off - as before 28.12: fast breaths all through a chase / a hunt even standing, and the panting over them (two clips at once).")]
    public bool catchBreath = true;
    [Tooltip("Heavy breaths after a run (Bear_Pant_*). Empty - the panting clip below.")]
    public AudioClip[] catchBreaths;
    [Tooltip("Running this long (s) - completely out of breath.")]
    public float effortTime = 6f;
    [Tooltip("Standing or walking this long (s) - calm again.")]
    public float recoverTime = 14f;

    [Header("Other clips (Assets/Audio/Bear)")]
    public AudioClip pant;                                  // Bear_Pant_01
    [Tooltip("Breaths after a roar, one at random (Bear_BreathAfterRoar_*). 28.11: the old one sounded like a V8 exhaust - removed; empty - none.")]
    public AudioClip[] afterRoars;
    [Tooltip("Chance a roar is followed by such a breath - now and then, not every time (28.11).")]
    [Range(0f, 1f)] public float afterRoarChance = 0.3f;
    [Tooltip("At most once per this many seconds (28.11).")]
    public float afterRoarCooldown = 15f;
    public AudioClip[] calmSounds;                          // Bear_Sniff_01, Bear_Grumble_01
    [Tooltip("Calm: an ordinary roar now and then instead of a sniff - heard far (BearVoice), not a threat (26.11).")]
    public AudioClip[] calmRoars;
    [Range(0f, 1f)] public float calmRoarChance = 0.12f;
    [Tooltip("Off from 28.11: the bear always keeps the human in mind and does not give itself away with a roar while it walks. A roar from afar comes later as its own event (frustration, D-79 plan).")]
    public bool roarWhenCalm = false;

    [Header("How far and how loud")]
    [Tooltip("Full volume closer than this (m).")]
    public float minDistance = 2f;
    [Tooltip("Silent farther than this (m): only close by.")]
    public float maxDistance = 15f;
    [Range(0f, 1f)] public float volume = 1f;
    [Tooltip("Stalking: the breathing this much quieter (x).")]
    [Range(0f, 1f)] public float stalkVolume = 0.3f;

    [Header("Hidden: stalking, pattern 1 before its warning (07, 5.12, D-95) - off = as before 5.12")]
    [Tooltip("While the bear hides (stalking; pattern 1 before the warning roar) its breathing is heard only close: fades evenly to silence at hiddenMaxDistance (4.99 m - barely). Test 5.12: breathing behind him gave the bear away before the roar.")]
    public bool hiddenBreathClose = true;
    [Tooltip("Hidden: silent farther than this (m).")]
    public float hiddenMaxDistance = 5f;
    [Tooltip("Hidden: full (stalkVolume) closer than this (m).")]
    public float hiddenMinDistance = 1f;

    [Header("When")]
    [Tooltip("Calm states: a sniff / grumble every this many seconds (random).")]
    public Vector2 calmSoundInterval = new Vector2(8f, 20f);
    [Tooltip("Faster than this (m/s)...")]
    public float runSpeed = 4f;
    [Tooltip("...for this long (s), then slower than walkSpeed -> panting.")]
    public float runTime = 3f;
    public float walkSpeed = 2f;

    private AudioSource loopSource;                         // the old loop (no single breaths)
    private AudioSource breathSource;                       // single breaths
    private AudioSource shotSource;                         // pant, sniff, grumble, after roar
    private float nextBreath;
    private AudioClip lastBreath;
    private BearAI bearAI;
    private BearMovement movement;
    private BearVoice voice;
    private BearThreatDisplay display;
    private float nextCalmSound;
    private float fastFor;
    private float effort;                                   // 0 calm .. 1 out of breath (28.12)
    private float slowFor;
    private bool runClip;                                   // the breath that plays now is a running one
    private float afterRoarAt = -1f;
    private float lastAfterRoar = -999f;
    private BearRearPursuitState rearPursuit;               // 5.12: hidden until its warning roar
    private BearHuntState hunt;                             // 26.12 (10_Bear_Hunt)
    private bool closeRange;                                // 5.12: the sources now use the hidden range

    private void Start()
    {
        bearAI = GetComponent<BearAI>();
        movement = GetComponent<BearMovement>();
        voice = BearVoice.On(gameObject);
        display = GetComponent<BearThreatDisplay>();
        rearPursuit = GetComponent<BearRearPursuitState>();
        hunt = GetComponent<BearHuntState>();
        loopSource = MakeSource(true);
        breathSource = MakeSource(false);
        shotSource = MakeSource(false);

        if (!HasBreaths && breathLoop != null)
        {
            loopSource.clip = breathLoop;
            loopSource.time = Random.Range(0f, breathLoop.length);
            loopSource.Play();
        }
        nextCalmSound = Time.time + Random.Range(calmSoundInterval.x, calmSoundInterval.y);
    }

    // A breath right after a roar (call with the roar's length).
    public void AfterRoar(float roarLength)
    {
        if (afterRoars == null || afterRoars.Length == 0 ||
            Time.time - lastAfterRoar < afterRoarCooldown || Random.value >= afterRoarChance)
            return;                                         // 28.11: now and then, not after every roar
        lastAfterRoar = Time.time;
        afterRoarAt = Time.time + Mathf.Max(0f, roarLength - 0.2f);
    }

    private void Update()
    {
        BearState state = bearAI != null && bearAI.StateMachine != null ? bearAI.StateMachine.CurrentState : BearState.Idle;
        bool stalking = state == BearState.Stalk;
        bool calm = state == BearState.Idle || state == BearState.Patrol ||
                    state == BearState.InvestigateSound || state == BearState.SearchLastKnown;

        // 07 (5.12, D-95): hidden = stalking, or pattern 1 before its warning roar -
        // quiet like stalking and heard only close. Off -> as before (stalking only, 15 m).
        bool hidden = hiddenBreathClose
            ? stalking || (state == BearState.RearPursuit && rearPursuit != null && !rearPursuit.WarningGiven)
            : stalking;
        ApplyRange(hiddenBreathClose && hidden);

        // Breathing: quiet while stalking, silent while a one-shot breathes for it.
        loopSource.volume = shotSource.isPlaying ? 0f : volume * (hidden ? stalkVolume : 1f);
        bool threat = state == BearState.FaceOff || state == BearState.CloseEncounter;
        bool running = runBreaths != null && runBreaths.Length > 0 &&
                       (state == BearState.Chase || state == BearState.Hunt || (threat && movement != null && movement.CurrentSpeed > runSpeed));
        if (catchBreath)
            running = UpdateEffort(running);                // 28.12
        if (state != BearState.Hunt || hunt == null || !hunt.Quiet)     // 26.12: the hunt goes quiet now and then (10 p. 5.1)
            UpdateBreathing(hidden, threat, running);

        // After a roar - the breath.
        if (afterRoarAt > 0f && Time.time >= afterRoarAt)
        {
            afterRoarAt = -1f;
            PlayShot(afterRoars[Random.Range(0, afterRoars.Length)]);
        }

        // After a run - panting.
        float speed = movement != null ? movement.CurrentSpeed : 0f;
        if (speed > runSpeed)
            fastFor += Time.deltaTime;
        else if (speed < walkSpeed)
        {
            if (fastFor >= runTime && !hidden && !catchBreath)
                PlayShot(pant);
            fastFor = 0f;
        }

        // Calm: a sniff or a grumble now and then.
        if (calm && Time.time >= nextCalmSound)
        {
            nextCalmSound = Time.time + Random.Range(calmSoundInterval.x, calmSoundInterval.y);
            if (roarWhenCalm && calmRoars != null && calmRoars.Length > 0 && Random.value < calmRoarChance)
            {
                AudioClip roar = calmRoars[Random.Range(0, calmRoars.Length)];
                BearVoice.On(gameObject).Play(roar, volume);
                AfterRoar(roar != null ? roar.length : 0f);
            }
            else if (calmSounds != null && calmSounds.Length > 0 && !shotSource.isPlaying)
                PlayShot(calmSounds[Random.Range(0, calmSounds.Length)]);
        }
    }

    // ---------------------------------------------------------------
    // 28.12 (D-150): out of breath by running, calm again by standing.
    // Returns: does it breathe as a running bear now? Only while it moves
    // fast; once it stops, the fast clip (4-5 s long) fades in ~1 s.
    // ---------------------------------------------------------------
    private bool UpdateEffort(bool runningState)
    {
        float speed = movement != null ? movement.CurrentSpeed : 0f;
        bool fast = speed > runSpeed;
        slowFor = fast ? 0f : slowFor + Time.deltaTime;
        effort = Mathf.Clamp01(effort + (fast ? Time.deltaTime / effortTime : -Time.deltaTime / recoverTime));

        // The clip does not fit any more: a fast one while it stands, a slow one while it runs again.
        bool wrong = runClip ? slowFor > 0.5f : fast && runningState && fastFor > 0.7f;
        if (wrong && breathSource.isPlaying)
        {
            breathSource.volume *= Mathf.Exp(-Time.deltaTime * 4f);
            if (breathSource.volume < 0.05f * volume)
            {
                breathSource.Stop();
                runClip = false;
                nextBreath = Time.time;                     // the first heavy breath right after it
            }
        }
        return runningState && slowFor < 0.5f;
    }

    private bool HasBreaths => breaths != null && breaths.Length > 0;

    // One breath at a time: the next starts after this one + a pause.
    // Face-off - tense breaths, a rumble now and then; else ordinary, a deep one now and then.
    private void UpdateBreathing(bool stalking, bool threat, bool running)
    {
        if (!HasBreaths || Time.time < nextBreath || shotSource.isPlaying)
            return;

        // 28.11: not over its voice - the next breath comes a moment after it.
        if (voice != null && Time.time < voice.BusyUntil)
        {
            nextBreath = voice.BusyUntil + Random.Range(afterVoiceGap.x, afterVoiceGap.y);
            return;
        }

        // 28.12: it has run and stands now - heavy breaths, the longer it stands the calmer.
        bool winded = catchBreath && !running && !stalking && effort > 0.15f;
        AudioClip[] set;
        if (winded)
            set = effort < 0.4f && deepBreaths != null && deepBreaths.Length > 0 ? deepBreaths
                : catchBreaths != null && catchBreaths.Length > 0 ? catchBreaths
                : pant != null ? new[] { pant } : breaths;
        else if (running)
            set = runBreaths;                               // 29.11: a chase - not the calm breathing
        else if (threat)
        {
            bool rumble = rumbleBreaths != null && rumbleBreaths.Length > 0 && Random.value < rumbleChance;
            set = rumble ? rumbleBreaths
                : tenseBreaths != null && tenseBreaths.Length > 0 ? tenseBreaths
                : breaths;
        }
        else
            set = deepBreaths != null && deepBreaths.Length > 0 && Random.value < deepChance ? deepBreaths : breaths;
        AudioClip clip = set[Random.Range(0, set.Length)];
        if (clip == lastBreath && set.Length > 1)
            clip = set[(System.Array.IndexOf(set, clip) + 1) % set.Length];
        lastBreath = clip;
        if (clip == null)
            return;

        breathSource.clip = clip;
        breathSource.volume = volume * (running ? 1f : stalking ? stalkVolume : threat ? threatBreathVolume : 1f);
        breathSource.pitch = Random.Range(0.95f, 1.05f);
        if (winded)
        {
            breathSource.volume = volume * Mathf.Lerp(0.5f, 1f, effort);
            breathSource.pitch *= Mathf.Lerp(0.88f, 1f, effort);        // slower, too
        }
        runClip = running;
        breathSource.Play();
        SoundJournal.Played(clip, winded ? "catches its breath " + Mathf.RoundToInt(effort * 100f) + "%" : "breath", breathSource.pitch);

        bool agitated = threat && display != null && display.Level >= 2;
        float pause = winded ? Mathf.Lerp(1.5f, 0.15f, effort)
                    : running ? Random.Range(runBreathGap.x, runBreathGap.y)
                    : threat ? Random.Range(threatBreathPause.x, threatBreathPause.y) * (agitated ? agitatedPauseScale : 1f)
                             : Random.Range(breathPause.x, breathPause.y) * (stalking ? 1.5f : 1f);
        nextBreath = Time.time + clip.length / breathSource.pitch + pause;
    }

    private void PlayShot(AudioClip clip)
    {
        if (clip == null)
            return;
        shotSource.clip = clip;
        shotSource.volume = volume;
        shotSource.pitch = Random.Range(0.96f, 1.04f);
        shotSource.Play();
        SoundJournal.Played(clip, "presence", shotSource.pitch);
    }

    // 5.12 (D-95): hidden - breathing (single breaths, the old loop, panting)
    // only within hiddenMinDistance..hiddenMaxDistance, linear; otherwise
    // the normal minDistance..maxDistance. Changed only when it switches.
    private void ApplyRange(bool close)
    {
        if (close == closeRange)
            return;
        closeRange = close;
        float min = close ? hiddenMinDistance : minDistance;
        float max = close ? hiddenMaxDistance : maxDistance;
        foreach (AudioSource s in new[] { breathSource, loopSource, shotSource })
        {
            s.minDistance = min;
            s.maxDistance = max;
        }
    }

    private AudioSource MakeSource(bool loop)
    {
        AudioSource s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = loop;
        s.spatialBlend = 1f;
        s.rolloffMode = AudioRolloffMode.Linear;            // really silent past maxDistance
        s.minDistance = minDistance;
        s.maxDistance = maxDistance;
        return s;
    }
}
