using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// =====================================================================
// BearSoundsSetup - puts all the bear's sounds into its components in
// one click (26.11). Clips by name from Assets/Audio/Bear (made 25-26.11,
// Audio_Licenses.md). Missing components (BearThreatDisplay,
// BearPresenceSounds) are added. Undo works; save the scene after.
//
// Use: select the bear in the scene, Tools -> Bear -> Assign Sounds.
// Not in Play mode (changes in Play are lost).
// =====================================================================
public static class BearSoundsSetup
{
    private const string Folder = "Assets/Audio/Bear/";

    [MenuItem("Tools/Bear/Assign Sounds")]
    private static void Assign()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[Sounds] Stop Play mode first - changes in Play are lost.");
            return;
        }

        GameObject bear = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<BearAI>()?.gameObject : null;
        if (bear == null)
        {
            Debug.LogWarning("[Sounds] Select the bear (the object with BearAI) in the Hierarchy.");
            return;
        }

        var missing = new List<string>();
        AudioClip C(string name)
        {
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(Folder + name + ".wav");
            if (clip == null)
                missing.Add(name);
            return clip;
        }
        AudioClip[] Many(params string[] names) => names.Select(C).Where(c => c != null).ToArray();

        // Threats in the face-off (D-76).
        BearThreatDisplay display = Get<BearThreatDisplay>(bear);
        display.huffClips = Many("Bear_Huff_01", "Bear_Huff_02").Concat(ByPrefix("Bear_Blow_")).ToArray();   // + nasal blows (27.11)
        display.growlClips = Many("Bear_Growl_01", "Bear_Growl_02", "Bear_Growl_03");  // short only (27.11: Bear_GrowlLow_01, 3.5 s - too long, crocodile)
        display.roarClips = Many("Bear_Roar_01", "Bear_Roar_02", "Bear_GrowlRoar_01");
        display.attackRoarClips = ByPrefix("Bear_RoarAttack_");      // sharp roars (26.11); none - ordinary
        display.jawClips = ByPrefix("Bear_JawClack_");              // 28.11: _01 (a human tongue click) removed; _02-04 - real teeth, pitched down
        display.debrisClips = ByPrefix("Bear_PawDebris_");          // 28.11: soil after the paw slam
        display.thudClip = C("Bear_PawThud_01");
        display.yawnClips = ByPrefix("Bear_Yawn_");                 // 29.11: the "side-on + yawn" ending (07 p. 2g)

        // The face-off's last warning; the close encounter.
        BearFaceOffState faceOff = bear.GetComponent<BearFaceOffState>();
        if (faceOff != null) { Undo.RecordObject(faceOff, "Assign bear sounds"); faceOff.warningRoarClip = C("Bear_Roar_01"); }
        BearCloseEncounterState close = bear.GetComponent<BearCloseEncounterState>();
        if (close != null)
        {
            Undo.RecordObject(close, "Assign bear sounds");
            close.huffClip = C("Bear_Woof_01");             // startled - a short sharp woof from the throat (28.11; the old woof sounded like a human voice)
            close.fearClip = C("Bear_Startle_01");          // startled and runs off
            close.warningClip = C("Bear_Roar_02");
        }

        // The hunt (26.12, 10_Bear_Hunt): bushes under a running bear. Adds the
        // component too; BearPatience (D-130) - so its settings are kept in the scene.
        BearHuntState hunt = Get<BearHuntState>(bear);
        hunt.brushClips = ByPrefix("Bear_BushBrush_");
        hunt.startRoars = ByPrefix("Bear_HuntRoar_");               // 28.12: the break-out; none - the attack roars
        hunt.runGrowls = ByPrefix("Bear_HuntGrowl_");               // 28.12: hoarse growls while it runs around him
        BearRearPursuitState pursuit = bear.GetComponent<BearRearPursuitState>();
        AudioClip[] warns = ByPrefix("Bear_WarnGrowl_");            // 28.12: pattern 1 - the warning before the face-off
        hunt.warnRoars = ByPrefix("Bear_HuntWarn_").Concat(display.attackRoarClips).ToArray();   // 28.12: "look at me" - as fierce as the break-out
        if (pursuit != null && warns.Length > 0)
        {
            Undo.RecordObject(pursuit, "Assign bear sounds");
            pursuit.warningRoarClip = warns[0];
            EditorUtility.SetDirty(pursuit);
        }
        Get<BearPatience>(bear);

        // Breathing, sniffing, panting (D-34). Single breaths - every file
        // with the prefix, so new variants are picked up by running it again.
        BearPresenceSounds presence = Get<BearPresenceSounds>(bear);
        presence.minDistance = 3f;                                  // 07 (28.11): quiet sounds are heard up to ~25 m
        presence.maxDistance = 25f;                                 // (was 15 m - the bear came close in silence, 29.11)
        presence.breaths = ByPrefix("Bear_Breath_");
        presence.deepBreaths = ByPrefix("Bear_BreathDeep_");
        presence.rumbleBreaths = new AudioClip[0];                  // 28.11: throaty rumbles ("crocodile") removed (Bear/_rejected~)
        presence.tenseBreaths = ByPrefix("Bear_BreathTense_");      // raspy face-off breaths (27.11)
        presence.runBreaths = ByPrefix("Bear_BreathRun_");          // 29.11: fast hoarse breathing in a chase / rush
        presence.breathLoop = C("Bear_BreathCalm_Loop_01");
        presence.pant = C("Bear_Pant_01");
        presence.catchBreaths = ByPrefix("Bear_Pant_");             // 28.12: heavy breaths after a run
        presence.afterRoars = ByPrefix("Bear_BreathAfterRoar_");    // 28.11: _01 (a V8 exhaust) removed - new ones get picked up
        presence.calmSounds = Many("Bear_Sniff_01", "Bear_Grumble_01").Concat(ByPrefix("Bear_Yawn_")).ToArray();   // + a calm drawn-out "yawn" (28.11)
        presence.calmRoars = Many("Bear_Roar_01", "Bear_Roar_02", "Bear_GrowlRoar_01");

        // The forest (28.11): calm beds only (Forest_Bed_Still_*) - half the plants do
        // not sway yet; wind one-shots stay (a gust now and then is fine). Volumes stay.
        ForestAmbience forest = Object.FindObjectOfType<ForestAmbience>();
        if (forest != null)
        {
            Undo.RecordObject(forest, "Assign bear sounds");
            AudioClip[] still = ByPrefix("Forest_Bed_Still_", "Assets/Audio/Forest/");
            if (still.Length > 0)
                forest.beds = still;
            EditorUtility.SetDirty(forest);
            Debug.Log("[Sounds] forest: beds " + forest.beds.Length +  " (still), one-shots " + (forest.oneShots != null ? forest.oneShots.Length : 0));
        }

        EditorUtility.SetDirty(bear);
        EditorSceneManager.MarkSceneDirty(bear.scene);
        Debug.Log("[Sounds] hunt: start roars " + hunt.startRoars.Length + ", warning roars " + hunt.warnRoars.Length + ", run growls " + hunt.runGrowls.Length);
        Debug.Log("[Sounds] attack roars " + display.attackRoarClips.Length + ", breaths " + presence.breaths.Length + ", deep " + presence.deepBreaths.Length + ", rumble " + presence.rumbleBreaths.Length + ", tense " + presence.tenseBreaths.Length + ", run " + presence.runBreaths.Length + ", huffs " + display.huffClips.Length);
        Debug.Log("[Sounds] assigned to " + bear.name + (missing.Count > 0 ? " - NOT found in " + Folder + ": " + string.Join(", ", missing) : " - all found") + ". Save the scene.");
    }

    // All clips in Folder whose names start with the prefix, sorted.
    private static AudioClip[] ByPrefix(string prefix, string folder = Folder)
    {
        return AssetDatabase.FindAssets(prefix + " t:AudioClip", new[] { folder.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => System.IO.Path.GetFileNameWithoutExtension(p).StartsWith(prefix))
            .OrderBy(p => p)
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .Where(c => c != null)
            .ToArray();
    }

    // The component on the bear (added if missing), ready for Undo.
    private static T Get<T>(GameObject bear) where T : Component
    {
        T c = bear.GetComponent<T>();
        if (c == null)
            c = Undo.AddComponent<T>(bear);
        Undo.RecordObject(c, "Assign bear sounds");
        EditorUtility.SetDirty(c);
        return c;
    }
}
