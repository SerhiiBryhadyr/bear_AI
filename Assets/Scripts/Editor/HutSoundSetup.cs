using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using Object = UnityEngine.Object;

// =====================================================================
// Tools -> Hut -> 4. Set Up Hut Sound: the object Hut_Sound in the open scene
// (component HutSound) and the mixer it needs. Again - the same object is
// measured again, the numbers of the user stay.
// Unity gives no public way to make a mixer, so its own editor code is called
// by name (Reflection).
// =====================================================================
public static class HutSoundSetup
{
    private const string MixerPath = "Assets/Scripts/World/HutSound.mixer";
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    [MenuItem("Tools/Hut/4. Set Up Hut Sound")]
    public static void SetUp()
    {
        Door[] doors = Object.FindObjectsOfType<Door>();
        if (doors.Length == 0)
        {
            Debug.LogWarning("[HutSound] no doors in the open scene - nothing done");
            return;
        }

        AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        if (mixer != null && mixer.FindMatchingGroups("Bear").Length == 0)
        {
            AssetDatabase.DeleteAsset(MixerPath);           // half made by an attempt that failed
            mixer = null;
        }
        if (mixer == null)
            mixer = MakeMixer();
        HutSound sound = Object.FindObjectOfType<HutSound>(true);
        if (sound == null)
        {
            GameObject go = new GameObject("Hut_Sound");
            Undo.RegisterCreatedObjectUndo(go, "Hut sound");
            sound = Undo.AddComponent<HutSound>(go);
        }
        Undo.RecordObjects(new Object[] { sound, sound.transform }, "Hut sound");

        // The room: along - from door to door, across - from window to window.
        Transform house = doors[0].transform;
        while (house.parent != null)
            house = house.parent;
        Transform[] all = house.GetComponentsInChildren<Transform>(true);
        Vector3 forward = doors[0].transform.forward;
        forward.y = 0f;
        sound.transform.SetPositionAndRotation(doors[0].transform.position, Quaternion.LookRotation(forward.normalized, Vector3.up));
        Vector3[] frame = doors.Select(d => d.transform.TransformPoint(d.closedCenter))
            .Concat(new[] { "FixedWindow003", "FixedWindow008" }.Select(n => all.First(t => t.name == n)).Select(t => t.GetComponent<Renderer>().bounds.center))
            .Select(p => sound.transform.InverseTransformPoint(p)).ToArray();
        Vector3 min = frame.Aggregate(Vector3.Min), max = frame.Aggregate(Vector3.Max);
        min.y -= 2f;
        max.y += 3f;
        sound.roomCenter = (min + max) * 0.5f;
        sound.roomSize = max - min;
        sound.doors = doors;
        sound.forestGroup = mixer.FindMatchingGroups("Forest").FirstOrDefault();
        sound.bearGroup = mixer.FindMatchingGroups("Bear").FirstOrDefault();
        EditorUtility.SetDirty(sound);
        EditorSceneManager.MarkSceneDirty(sound.gameObject.scene);
        Debug.Log("[HutSound] set up: doors " + doors.Length + ", room " + sound.roomSize.ToString("F2") + " m, groups " + sound.forestGroup + ", " + sound.bearGroup);
    }

    // Without Play: he walks in through each door, the leaf open, half shut and shut. Numbers go to the log.
    [MenuItem("Tools/Hut/5. Test Hut Sound (numbers only)")]
    public static void Test()
    {
        HutSound sound = Object.FindObjectOfType<HutSound>(true);
        if (sound == null || EditorApplication.isPlaying)
            return;
        System.Text.StringBuilder log = new System.Text.StringBuilder("[HutSound] test, loudness for the ear at -1 / 0.1 / 1 / 2 / 3 / 5 m from the threshold\n");
        Quaternion[] was = sound.doors.Select(d => d.leaf.localRotation).ToArray();
        try
        {
            foreach (Door door in sound.doors)
                foreach (float angle in new[] { 90f, 30f, 15f, 0f })
                {
                    foreach (Door d in sound.doors)
                        d.leaf.localRotation = Quaternion.Euler(0f, d == door ? angle : 0f, 0f);
                    log.Append(door.name + ", leaf " + angle + ": ");
                    foreach (float way in new[] { -1f, 0.1f, 1f, 2f, 3f, 5f })
                    {
                        Vector3 point = door.transform.TransformPoint(door.closedCenter) - door.transform.forward * way + Vector3.up * 0.6f;
                        sound.Measure(point, out float open, out float far);
                        float loud = Mathf.Lerp(sound.doorsClosed, Mathf.Lerp(1f, sound.farFromOpenDoor, far), open);
                        log.Append((sound.Inside(point) ? "in " : "out ") + loud.ToString("F2") + " (" + (33.2f * Mathf.Log10(loud)).ToString("F0") + " dB)  ");
                    }
                    log.Append("\n");
                }
        }
        finally
        {
            for (int i = 0; i < was.Length; i++)
                sound.doors[i].leaf.localRotation = was[i];
        }
        Debug.Log(log);
    }

    // ---------------------------------------------------------------
    // Master <- Forest, Bear; each: Lowpass, its volume and cutoff open for scripts.
    // ---------------------------------------------------------------
    private static AudioMixer MakeMixer()
    {
        Type controllerType = Find("AudioMixerController"), effectType = Find("AudioMixerEffectController");
        object mixer = controllerType.GetMethod("CreateMixerControllerAtPath", Any).Invoke(null, new object[] { MixerPath });
        object master = controllerType.GetProperty("masterGroup", Any).GetValue(mixer);
        object snapshot = controllerType.GetProperty("TargetSnapshot", Any).GetValue(mixer);
        foreach (string name in new[] { "Forest", "Bear" })
        {
            object group = Call(mixer, "CreateNewGroup", name, false);
            Call(mixer, "AddChildToParent", group, master);

            object lowpass = Activator.CreateInstance(effectType, Any, null, new object[] { "Lowpass" }, null);
            Call(lowpass, "PreallocateGUIDs");
            ((Object)lowpass).hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset((Object)lowpass, (Object)mixer);
            Call(group, "InsertEffect", lowpass, 1);
            Call(lowpass, "SetValueForParameter", mixer, snapshot, "Cutoff freq", 22000f);

            Expose(mixer, name + "Volume", Activator.CreateInstance(Find("AudioGroupParameterPath"), Any, null, new[] { group, Call(group, "GetGUIDForVolume") }, null));
            Expose(mixer, name + "Cutoff", Activator.CreateInstance(Find("AudioEffectParameterPath"), Any, null, new[] { group, lowpass, Call(lowpass, "GetGUIDForParameter", "Cutoff freq") }, null));
        }
        EditorUtility.SetDirty((Object)mixer);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(MixerPath);
        return AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
    }

    private static void Expose(object mixer, string name, object path)
    {
        Call(mixer, "AddExposedParameter", path);
        PropertyInfo list = mixer.GetType().GetProperty("exposedParameters", Any);
        Array all = (Array)list.GetValue(mixer);
        object guid = path.GetType().GetField("parameter", Any).GetValue(path);
        for (int i = 0; i < all.Length; i++)
        {
            object one = all.GetValue(i);
            if (!one.GetType().GetField("guid", Any).GetValue(one).Equals(guid))
                continue;
            one.GetType().GetField("name", Any).SetValue(one, name);
            all.SetValue(one, i);
        }
        list.SetValue(mixer, all);
    }

    private static Type Find(string name)
    {
        return typeof(Editor).Assembly.GetType("UnityEditor.Audio." + name) ?? throw new Exception("no type " + name);
    }

    private static object Call(object on, string method, params object[] arguments)
    {
        MethodInfo found = on.GetType().GetMethods(Any).FirstOrDefault(m => m.Name == method && m.GetParameters().Length == arguments.Length)
                           ?? throw new Exception("no method " + method + " in " + on.GetType().Name);
        return found.Invoke(on, arguments);
    }
}
