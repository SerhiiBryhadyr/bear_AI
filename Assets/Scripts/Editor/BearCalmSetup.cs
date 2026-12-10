using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

// =====================================================================
// BearCalmSetup - one click for the calm bear (10.12, 08 p. 5, D-109).
// Editor only.
//
//   1. Builds the "Calm" group in the bear's Animator Controller: the
//      clips the calm bear plays at a stop - sniffs the air, head to the
//      ground, on the hind legs looking around, turns the body. Run it again after
//      changing the list: the old "Calm" group is removed and built anew.
//      The "Threat" group and Locomotion are not touched.
//   2. Adds BearCalmLife to the bear (if missing) and gives it its
//      sounds from Assets/Audio/Bear.
//
// Inside the group every state is named after what it does (CalmSniff,
// CalmHindUp...) - BearCalmLife plays it by that name (D-08: another
// clip = a change in this list, not in the code). When a clip ends it
// goes on by itself: to the next one (up -> look -> down) or back to
// Locomotion.
//
// Speed: CalmSpeed (default 1) multiplies only these states; BearCalmLife
// sets it (1, or a bit faster on the way down when it leaves calm on the
// hind legs). All clips already play x1.26 slower (BearAnimator, size 1.6).
//
// Use: select the bear in the scene, Tools -> Bear -> Setup Calm.
// Not in Play mode. Commit first - the controller file changes.
// Save the scene after (the component and its sounds).
// =====================================================================
public static class BearCalmSetup
{
    private const string GroupName = "Calm";
    private const string Locomotion = "Locomotion";
    private const float Blend = 0.25f;                      // crossfade into the next state (s)
    private const string AudioFolder = "Assets/Audio/Bear/";

    // One state: its name, its clip, where it goes when the clip ends,
    // and where in the clip (s) it hands over (0 = at the end).
    private struct Action
    {
        public readonly string state, clip, next;
        public readonly float endAt, blend;
        public Action(string state, string clip, string next, float endAt = 0f, float blend = Blend)
        {
            this.state = state;
            this.clip = clip;
            this.next = next;
            this.endAt = endAt;
            this.blend = blend;
        }
    }

    private static readonly Action[] Actions =
    {
        // Sniffs the air: muzzle up ~1-3.5 s of the clip; back to walking at 4 s (~5 s in the game).
        // The yawn uses it too (muzzle up + Bear_Yawn_01, no open mouth - 08 p. 5.1).
        new Action(BearCalmLife.Sniff,    "Stand_Idle_02",            Locomotion, 4.0f),
        // "Eats something" (08 move 4): head to the ground ~1.3 s, takes it, head up, chews 3.5-6 s;
        // back at 6.5 s (~8 s in the game). 10.12: cut at 4 s it had no chewing and looked like
        // the start of rearing up (the same crouch, head to the ground) that never happened.
        new Action(BearCalmLife.Ground,   "Stand_Eating_01",          Locomotion, 6.5f),
        // On the hind legs: up (3 s) -> looks around, turns head and body (4 s) -> down (2.4 s).
        // ~9.4 s of clips = ~12 s in the game.
        new Action(BearCalmLife.HindUp,   "Trans_Stand_to_StandHind", BearCalmLife.HindLook),
        new Action(BearCalmLife.HindLook, "StandHind_Idle_02",        BearCalmLife.HindDown, 4.0f),
        new Action(BearCalmLife.HindDown, "Trans_StandHind_to_Stand", Locomotion, 2.4f),
        // Turns the body ~90 deg, stepping (2.67 s = ~3.4 s in the game). The turn is in the pose:
        // the hand-over to Locomotion is INSTANT (blend 0) - in that frame BearCalmLife turns
        // the GameObject by the same angle, so nothing jumps (move 11, 10.12).
        new Action(BearCalmLife.TurnL,    "Trans_TurnL",              Locomotion, 0f, 0f),
        new Action(BearCalmLife.TurnR,    "Trans_TurnR",              Locomotion, 0f, 0f),
    };

    [MenuItem("Tools/Bear/Setup Calm")]
    private static void Setup()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[CalmSetup] Stop Play mode first.");
            return;
        }

        GameObject bear = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<BearAI>()?.gameObject : null;
        Animator animator = BearClipSpeeds.FindAnimator(bear);
        AnimatorController controller = animator != null ? animator.runtimeAnimatorController as AnimatorController : null;
        if (bear == null || controller == null)
        {
            Debug.LogWarning("[CalmSetup] Select the bear (the object with BearAI) in the Hierarchy.");
            return;
        }

        if (!EditorUtility.DisplayDialog("Setup Calm",
                "Rebuild the '" + GroupName + "' group in " + controller.name + " and give BearCalmLife its sounds?\n\nThe controller file changes - commit first.",
                "Build", "Cancel"))
            return;

        string groupResult = BuildGroup(controller);
        string soundResult = AssignSounds(bear);

        Debug.Log("[CalmSetup] " + groupResult + " " + soundResult + " Save the scene.");
    }

    // ---------------------------------------------------------------
    // 1. The "Calm" group.
    // ---------------------------------------------------------------
    private static string BuildGroup(AnimatorController controller)
    {
        AnimatorStateMachine root = controller.layers[0].stateMachine;
        AnimatorState locomotion = root.states.Select(s => s.state).FirstOrDefault(s => s.name == Locomotion);
        if (locomotion == null)
            return "State '" + Locomotion + "' not found in the Base Layer - group NOT built.";

        Dictionary<string, AnimationClip> clips = ModelClips(controller);

        // The speed knob of these states (default 1).
        if (!controller.parameters.Any(p => p.name == BearCalmLife.SpeedParam))
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = BearCalmLife.SpeedParam,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1f
            });

        // The old group out (a rebuild starts clean).
        foreach (ChildAnimatorStateMachine child in root.stateMachines)
            if (child.stateMachine.name == GroupName)
                root.RemoveStateMachine(child.stateMachine);

        // One state per action.
        AnimatorStateMachine group = root.AddStateMachine(GroupName, new Vector3(450f, 350f, 0f));
        var states = new Dictionary<string, AnimatorState>();
        var missing = new List<string>();

        foreach (Action action in Actions)
        {
            if (!clips.TryGetValue(action.clip, out AnimationClip clip))
            {
                missing.Add(action.clip);
                continue;
            }

            int n = states.Count;
            AnimatorState state = group.AddState(action.state, new Vector3(250f + (n % 3) * 230f, 60f + (n / 3) * 70f, 0f));
            state.motion = clip;
            state.writeDefaultValues = locomotion.writeDefaultValues;
            state.speedParameterActive = true;
            state.speedParameter = BearCalmLife.SpeedParam;
            states[action.state] = state;
        }

        // Where each one goes when its clip ends.
        foreach (Action action in Actions)
        {
            if (!states.TryGetValue(action.state, out AnimatorState from))
                continue;

            if (!states.TryGetValue(action.next, out AnimatorState to))
                to = locomotion;                            // Locomotion, or the next one is missing

            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = true;
            transition.exitTime = ExitTime((AnimationClip)from.motion, action.endAt, action.blend);
            transition.hasFixedDuration = true;
            transition.duration = action.blend;
        }

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();

        return "Built '" + GroupName + "' in " + controller.name + ": " + states.Count + " of " + Actions.Length +
               " (" + string.Join(", ", states.Keys) + ")" +
               (missing.Count > 0 ? ". Clips NOT found: " + string.Join(", ", missing) + "." : ".");
    }

    // The blend into the next state ends exactly at endAt (0 = the clip's end).
    private static float ExitTime(AnimationClip clip, float endAt, float blend)
    {
        if (clip == null || clip.length <= 0f)
            return 0.9f;
        float end = endAt > 0f ? Mathf.Min(endAt, clip.length) : clip.length;
        return Mathf.Clamp((end - blend) / clip.length, 0.05f, 0.99f);
    }

    // All clips of the model file the controller's clips come from, by name.
    private static Dictionary<string, AnimationClip> ModelClips(AnimatorController controller)
    {
        var result = new Dictionary<string, AnimationClip>();
        AnimationClip any = controller.animationClips.FirstOrDefault(c => c != null);
        if (any == null)
            return result;

        foreach (AnimationClip clip in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(any)).OfType<AnimationClip>())
            if (!clip.name.StartsWith("__preview__") && !result.ContainsKey(clip.name))
                result[clip.name] = clip;

        return result;
    }

    // ---------------------------------------------------------------
    // 2. BearCalmLife and its sounds.
    // ---------------------------------------------------------------
    private static string AssignSounds(GameObject bear)
    {
        BearCalmLife calm = bear.GetComponent<BearCalmLife>();
        if (calm == null)
            calm = Undo.AddComponent<BearCalmLife>(bear);
        Undo.RecordObject(calm, "Setup calm bear");

        var missing = new List<string>();
        AudioClip[] Clips(params string[] names)
        {
            var list = new List<AudioClip>();
            foreach (string name in names)
            {
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioFolder + name + ".wav");
                if (clip != null)
                    list.Add(clip);
                else if (!missing.Contains(name))
                    missing.Add(name);
            }
            return list.ToArray();
        }

        calm.snortClips = Clips("Bear_Sniff_01", "Bear_Blow_01");
        calm.sniffClips = Clips("Bear_Sniff_01");
        calm.yawnClips = Clips("Bear_Yawn_01");

        EditorUtility.SetDirty(calm);
        EditorSceneManager.MarkSceneDirty(bear.scene);

        return "BearCalmLife on " + bear.name + ": snort " + calm.snortClips.Length + ", sniff " + calm.sniffClips.Length +
               ", yawn " + calm.yawnClips.Length +
               (missing.Count > 0 ? " - NOT found in " + AudioFolder + ": " + string.Join(", ", missing) + "." : " - all found.");
    }
}
