using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// BearThreatAnimator - plays the threat actions of the "Threat" group in
// the Animator (25.11, D-76). The group is built by Tools -> Bear ->
// Build Threat States (BearThreatStatesBuilder).
//
// Others ask for an action by its name (Lunge, PawSlam, AngryIn...);
// this crossfades into it and says whether it is still playing
// (IsBusy). An action is never cut (25.11): whoever asked waits until it
// ends. When an action ends, the Animator goes on by itself - to the
// angry stance (AngryIdle, loops) or back to Locomotion.
// The one exception - ToLocomotion(force): he ran into the bear.
//
// Safety: the bear starts moving while it stands in the angry stance ->
// back to Locomotion (a standing pose must not slide over the ground).
// No Threat group in the Animator (the tool was not run) -> nothing
// plays, IsBusy is false: everything works as before.
// QueueSound: a sound at a moment INSIDE an action (the paws hit the
// ground in PawSlam) - plays when the action reaches that point.
// =====================================================================
[RequireComponent(typeof(BearMovement))]
public class BearThreatAnimator : MonoBehaviour
{
    [Tooltip("Empty = the Animator on this object or on a child.")]
    public Animator animator;
    [Tooltip("Speed of the threat actions: 1 = like the walk (clips x1.26 longer - the bear is bigger), 1.26 = the clip's own speed. Can be changed in Play.")]
    public float actionSpeed = 1f;
    [Tooltip("Crossfade into an action (s).")]
    public float blend = 0.25f;
    [Tooltip("Moving faster than this (m/s) in the angry stance -> back to Locomotion.")]
    public float moveSpeed = 0.4f;
    [Tooltip("07 'on its hind legs it does not walk' (9.12), for every state at once (24.12): while it rears up, stands or comes down it does not move from the spot; then it goes on. Only a chase is not held. Off - as before 24.12 (test 24.12: rode off on its hind legs from the face-off to patrol and in stalking).")]
    public bool holdOnHindLegs = true;
    [Tooltip("Log every action: [ThreatAnim].")]
    public bool logActions = true;

    // Actions = state names in the Threat group (BearThreatStatesBuilder).
    public const string HindUp = "HindUp";
    public const string Startle = "Startle";
    public const string AngryIn = "AngryIn";
    public const string AngryPeer = "AngryPeer";
    public const string AngryOut = "AngryOut";
    public const string PawSlam = "PawSlam";
    public const string Lunge = "Lunge";
    // 27.12 (10_Bear_Hunt p. 5.3): on the run, asked for only by the hunt.
    public const string BurstStart = "BurstStart";
    public const string BurstLeap = "BurstLeap";

    private static readonly string[] OneShotNames = { "HindUp", "HindLook", "HindDown", "Startle", "AngryIn", "AngryPeer", "AngryOut", "PawSlam", "Lunge", "BurstStart", "BurstLeap" };
    private static readonly string[] AngryNames = { "AngryIn", "AngryIdle", "AngryPeer", "PawSlam", "Lunge" };   // end in the stance

    private static readonly string[] HindNames = { "HindUp", "HindLook", "HindDown" };

    private readonly HashSet<int> hind = new HashSet<int>();
    private bool requestedHind;
    private bool holdingStill;
    private float heldSince;
    private BearAI bearAI;

    private readonly HashSet<int> oneShots = new HashSet<int>();
    private readonly HashSet<int> angry = new HashSet<int>();
    private readonly HashSet<int> all = new HashSet<int>();
    private string prefix;                                  // "Base Layer.Threat."
    private int locomotionHash;
    private int speedId;
    private bool hasSpeed;
    private BearMovement movement;

    private float requestHold;                              // the Animator takes a request on its next update
    private bool requestedAngry;

    private BearVoice voice;

    // QueueSound: in which action, at which point (0-1), which sound.
    private struct Queued { public int hash; public float at; public AudioClip clip; public float volume; public System.Action onPlay; }
    private readonly List<Queued> queued = new List<Queued>();

    public bool Ready { get; private set; }

    // An action plays (it must not be cut).
    public bool IsBusy => Ready && (Time.time < requestHold || InState(oneShots));
    // In the angry stance or in an action that ends there.
    public bool InAngryStance => Ready && (Time.time < requestHold ? requestedAngry : InState(angry));
    // Anywhere in the Threat group - and not already blending out to Locomotion
    // (25.11: asking again every frame restarted the blend - the legs froze, it slid).
    public bool InThreat => Ready && !GoingToLocomotion && (Time.time < requestHold || InState(all));

    // On its hind legs: rising, standing, coming down (until it blends back to walking).
    public bool OnHindLegs => Ready && !GoingToLocomotion && (Time.time < requestHold ? requestedHind : InState(hind));

    private bool GoingToLocomotion => animator.IsInTransition(0) &&
                                      animator.GetNextAnimatorStateInfo(0).fullPathHash == locomotionHash;

    // ---------------------------------------------------------------
    // Setup: is the Threat group there? State names -> hashes.
    // ---------------------------------------------------------------
    private void Start()
    {
        movement = GetComponent<BearMovement>();
        bearAI = GetComponent<BearAI>();
        voice = BearVoice.On(gameObject);
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
        if (animator == null)
            return;

        string layer = animator.GetLayerName(0);
        prefix = layer + ".Threat.";
        locomotionHash = Animator.StringToHash(layer + ".Locomotion");

        foreach (string name in OneShotNames)
            oneShots.Add(Hash(name));
        foreach (string name in AngryNames)
            angry.Add(Hash(name));
        foreach (string name in HindNames)
            hind.Add(Hash(name));
        all.UnionWith(oneShots);
        all.UnionWith(angry);

        Ready = animator.HasState(0, Hash("AngryIdle")) && animator.HasState(0, locomotionHash);
        if (!Ready)
        {
            Debug.LogWarning("[ThreatAnim] No 'Threat' group in the Animator - run Tools -> Bear -> Build Threat States. Threats stay logs.");
            return;
        }

        speedId = Animator.StringToHash("ThreatSpeed");
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.nameHash == speedId)
                hasSpeed = true;
    }

    private void Update()
    {
        if (!Ready)
            return;

        if (hasSpeed)
            animator.SetFloat(speedId, actionSpeed);

        UpdateQueuedSound();

        // Moving in a standing pose = sliding: back to Locomotion
        // (never in the middle of an action - it is not cut).
        if (movement.CurrentSpeed > moveSpeed && InThreat && !IsBusy)
            ToLocomotion();
    }

    // ---------------------------------------------------------------
    // 24.12 (07, 9.12): on its hind legs it does not walk - one place for all
    // states. After every Update: the state's MoveTo of this frame is done.
    // ---------------------------------------------------------------
    private void LateUpdate()
    {
        bool chase = bearAI != null && bearAI.StateMachine != null && bearAI.StateMachine.CurrentState == BearState.Chase;
        bool hold = holdOnHindLegs && !chase && OnHindLegs;

        if (hold)
        {
            if (!holdingStill)
                heldSince = Time.time;
            holdingStill = true;
            movement.HoldStill();
        }
        else if (holdingStill)
        {
            holdingStill = false;
            movement.ReleaseHold();
            if (logActions)
                Debug.Log("[ThreatAnim] down from its hind legs after " + (Time.time - heldSince).ToString("F1") + " s - may move" + (chase ? " (chase)" : ""));
        }
    }

    // ---------------------------------------------------------------
    // Requests.
    // ---------------------------------------------------------------
    public void Play(string action)
    {
        if (!Ready)
            return;

        int hash = Hash(action);
        if (!animator.HasState(0, hash))
        {
            Debug.LogWarning("[ThreatAnim] state '" + action + "' is not in the Threat group - rebuild it (Tools -> Bear -> Build Threat States).");
            return;
        }

        animator.CrossFadeInFixedTime(hash, blend, 0);
        requestHold = Time.time + 0.15f;
        requestedAngry = System.Array.IndexOf(AngryNames, action) >= 0;
        requestedHind = System.Array.IndexOf(HindNames, action) >= 0;

        if (logActions)
            Debug.Log("[ThreatAnim] " + action);
    }

    // Back to walking / standing. Not while an action plays - unless
    // force (contact: he ran into the bear, the attack cannot wait).
    public void ToLocomotion(bool force = false)
    {
        if (!InThreat || (IsBusy && !force))
            return;

        animator.CrossFadeInFixedTime(locomotionHash, blend, 0);
        requestHold = 0f;

        if (logActions)
            Debug.Log("[ThreatAnim] -> Locomotion" + (force ? " (cut: contact)" : ""));
    }

    // A sound at a point of an action (0-1 of its clip), e.g. the paws
    // hitting the ground. Dropped if the action ends before that point.
    // onPlay - called when it really plays (27.11: the breath after a roar starts from there).
    public void QueueSound(string action, float atNormalized, AudioClip clip, float volume, System.Action onPlay = null)
    {
        if (!Ready || clip == null)
            return;

        queued.Add(new Queued { hash = Hash(action), at = atNormalized, clip = clip, volume = volume, onPlay = onPlay });
    }

    private void UpdateQueuedSound()
    {
        if (queued.Count == 0)
            return;

        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        int next = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0).fullPathHash : 0;

        for (int i = queued.Count - 1; i >= 0; i--)
        {
            Queued q = queued[i];
            if (info.fullPathHash == q.hash)
            {
                if (info.normalizedTime >= q.at)
                {
                    voice.Play(q.clip, q.volume);
                    q.onPlay?.Invoke();
                    if (logActions)
                        Debug.Log("[ThreatAnim] plays " + q.clip.name);
                    queued.RemoveAt(i);
                }
            }
            else if (next != q.hash && Time.time > requestHold)
            {
                if (logActions)
                    Debug.Log("[ThreatAnim] dropped " + q.clip.name + " - the action ended before its point");
                queued.RemoveAt(i);                         // the action is over (or was never played)
            }
        }
    }

    // ---------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------
    private int Hash(string action)
    {
        return Animator.StringToHash(prefix + action);
    }

    // The current state, or the one it blends into, is in the set.
    private bool InState(HashSet<int> set)
    {
        if (set.Contains(animator.GetCurrentAnimatorStateInfo(0).fullPathHash))
            return true;
        return animator.IsInTransition(0) && set.Contains(animator.GetNextAnimatorStateInfo(0).fullPathHash);
    }
}
