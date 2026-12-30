using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// =====================================================================
// TextureDiet (30.12) - makes the heavy textures of the build lighter. Editor only.
// Commands come through HutInteriorBuilder (command.txt):
//   diet_size in=folder;folder | size=2048 | names=a;b
//        the import size of the textures (the picture files themselves are not touched);
//        what it was goes to Hut/backup/diet_sizes.txt
//   diet_back             gives the old import sizes back
//   diet_glb glb=path | from=folder in Hut/tex | size=2048
//        a .glb keeps its textures unpacked (the import has no settings for them):
//        the pictures taken out of it become ordinary compressed textures, the materials get
//        copies with them, the objects of the open scenes and the prefabs get the copies.
//        The .glb is not changed.  back=1 - the old materials return
//   diet_soft in=material names | bump=0.6 | colour=0.85    softer relief, darker colour
// =====================================================================
public static class TextureDiet
{
    private static Action<string> say;

    private static string Hut
    {
        get { return Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut"); }
    }

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "diet_size": Size(a); return true;
            case "diet_back": Back(); return true;
            case "diet_glb": Glb(a); return true;
            case "diet_soft": Soft(a); return true;
        }
        return false;
    }

    private static void Size(Dictionary<string, string> a)
    {
        int size = int.Parse(a["size"]);
        string[] names = a.ContainsKey("names") ? a["names"].Split(';').Select(t => t.Trim()).ToArray() : null;
        List<string> old = new List<string>();
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (string path in AssetDatabase.FindAssets("t:Texture2D", a["in"].Split(';').Select(t => t.Trim()).ToArray()).Select(AssetDatabase.GUIDToAssetPath).Distinct())
            {
                TextureImporter t = AssetImporter.GetAtPath(path) as TextureImporter;
                if (t == null || (names != null && !names.Any(n => Path.GetFileName(path).Contains(n))))
                    continue;
                Texture2D now = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (now == null || Mathf.Max(now.width, now.height) <= size)
                    continue;
                old.Add(path + "|" + t.maxTextureSize);
                t.maxTextureSize = size;
                TextureImporterPlatformSettings mac = t.GetPlatformTextureSettings("Standalone");
                if (mac.overridden)
                {
                    old[old.Count - 1] += "|" + mac.maxTextureSize;
                    mac.maxTextureSize = size;
                    t.SetPlatformTextureSettings(mac);
                }
                AssetDatabase.WriteImportSettingsIfDirty(path);
                say("   " + Path.GetFileName(path) + " " + now.width + "x" + now.height + " " + now.format + " -> " + size);
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }
        AssetDatabase.Refresh();
        File.AppendAllLines(Path.Combine(Hut, "backup", "diet_sizes.txt"), old);
        say("textures made lighter: " + old.Count);
    }

    private static void Back()
    {
        string list = Path.Combine(Hut, "backup", "diet_sizes.txt");
        int n = 0;
        foreach (string line in File.ReadAllLines(list).Reverse())
        {
            string[] p = line.Split('|');
            TextureImporter t = AssetImporter.GetAtPath(p[0]) as TextureImporter;
            if (t == null)
                continue;
            t.maxTextureSize = int.Parse(p[1]);
            if (p.Length > 2)
            {
                TextureImporterPlatformSettings mac = t.GetPlatformTextureSettings("Standalone");
                mac.maxTextureSize = int.Parse(p[2]);
                t.SetPlatformTextureSettings(mac);
            }
            t.SaveAndReimport();
            n++;
        }
        File.Move(list, list.Replace(".txt", "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".txt"));
        say("old sizes returned: " + n);
    }

    // ---------------------------------------------------------------
    // The textures inside a .glb.
    // ---------------------------------------------------------------
    private static void Glb(Dictionary<string, string> a)
    {
        string glb = a["glb"], home = Path.GetDirectoryName(Path.GetDirectoryName(glb)).Replace('\\', '/') + "/Light";
        Material[] was = AssetDatabase.LoadAllAssetsAtPath(glb).OfType<Material>().ToArray();
        Dictionary<Material, Material> swap = new Dictionary<Material, Material>();
        if (!a.ContainsKey("back"))
        {
            Directory.CreateDirectory(home);
            int size = int.Parse(a["size"]);
            foreach (string file in Directory.GetFiles(Path.Combine(Hut, "tex", a["from"])).Where(f => f.EndsWith(".png") || f.EndsWith(".jpg")))
                File.Copy(file, home + "/" + Path.GetFileName(file), true);
            AssetDatabase.Refresh();
            // Which picture is which: names in the glb are kept in the file names.
            string[] files = Directory.GetFiles(home).Where(f => f.EndsWith(".png") || f.EndsWith(".jpg")).Select(f => f.Replace('\\', '/')).ToArray();
            foreach (Material m in was)
            {
                string path = home + "/" + m.name + ".mat";
                Material light = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (light == null)
                {
                    light = new Material(m);
                    AssetDatabase.CreateAsset(light, path);
                }
                else
                    light.CopyPropertiesFromMaterial(m);
                foreach (string property in m.GetTexturePropertyNames())
                {
                    Texture t = m.GetTexture(property);
                    if (t == null)
                        continue;
                    string file = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == t.name);
                    say("   " + m.name + " " + property + ": " + t.name + " " + t.width + "x" + t.height + " -> " + (file ?? "NOT FOUND, stays"));
                    if (file == null)
                        continue;
                    TextureImporter i = (TextureImporter)AssetImporter.GetAtPath(file);
                    bool normal = property.ToLowerInvariant().Contains("normal") || property.ToLowerInvariant().Contains("bump");
                    bool colour = property.ToLowerInvariant().Contains("basecolor") || property.ToLowerInvariant().Contains("emissi") || property.ToLowerInvariant().Contains("diffuse");
                    i.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    i.sRGBTexture = colour;
                    i.maxTextureSize = size;
                    i.wrapMode = t.wrapMode;
                    i.textureCompression = TextureImporterCompression.Compressed;
                    i.SaveAndReimport();
                    light.SetTexture(property, AssetDatabase.LoadAssetAtPath<Texture2D>(file));
                }
                EditorUtility.SetDirty(light);
                swap[m] = light;
            }
            AssetDatabase.SaveAssets();
        }
        else
            foreach (Material m in was)
            {
                Material light = AssetDatabase.LoadAssetAtPath<Material>(home + "/" + m.name + ".mat");
                if (light != null)
                    swap[light] = m;
            }

        int objects = 0, prefabs = 0;
        HashSet<GameObject> places = new HashSet<GameObject>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
            foreach (GameObject root in SceneManager.GetSceneAt(i).GetRootGameObjects())
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    if (Change(r, swap))
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                        EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
                        objects++;
                        GameObject whole = PrefabUtility.GetOutermostPrefabInstanceRoot(r.gameObject) ?? r.gameObject;
                        if (places.Add(whole))
                            say("   in the scene: " + whole.name + " at " + r.bounds.center.ToString("F1"));
                    }
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/BaseFolder" }).Select(AssetDatabase.GUIDToAssetPath).Where(p => AssetDatabase.GetDependencies(p, false).Contains(glb)))
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            int n = root.GetComponentsInChildren<Renderer>(true).Count(r => Change(r, swap));
            if (n > 0)
            {
                PrefabUtility.SaveAsPrefabAsset(root, path);
                prefabs++;
                say("   prefab " + path + ": " + n);
            }
            PrefabUtility.UnloadPrefabContents(root);
        }
        say("materials " + swap.Count + " | parts in the open scenes " + objects + " | prefabs " + prefabs);
    }

    private static bool Change(Renderer r, Dictionary<Material, Material> swap)
    {
        Material[] all = r.sharedMaterials;
        bool changed = false;
        for (int i = 0; i < all.Length; i++)
            if (all[i] != null && swap.TryGetValue(all[i], out Material other))
            {
                all[i] = other;
                changed = true;
            }
        if (changed)
            r.sharedMaterials = all;
        return changed;
    }

    private static void Soft(Dictionary<string, string> a)
    {
        float bump = float.Parse(a["bump"], CultureInfo.InvariantCulture), colour = float.Parse(a["colour"], CultureInfo.InvariantCulture);
        string keep = Path.Combine(Hut, "backup", DateTime.Now.ToString("yyyy-MM-dd"), "materials");
        Directory.CreateDirectory(keep);
        // Materials by themselves or everything a prefab wears.
        foreach (string path in a["in"].Split(';').Select(t => t.Trim()).SelectMany(p => p.EndsWith(".prefab")
            ? AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(AssetDatabase.GetAssetPath)
            : new[] { p }).Distinct().ToArray())
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null || !m.HasProperty("_BumpScale") || !m.HasProperty("_BaseColor"))
                continue;
            if (!path.StartsWith("Assets/"))
            {
                // The common material of URP is not ours: it gets its own numbers back.
                if (m.name == "Lit")
                {
                    m.SetFloat("_BumpScale", 1f);
                    m.SetColor("_BaseColor", new Color(0.5f, 0.5f, 0.5f, 1f));
                    say("   " + m.name + " of the package: relief 1, colour 0.5 (as it was)");
                }
                continue;
            }
            string copy = Path.Combine(keep, Path.GetFileName(path));
            if (!File.Exists(copy))
                File.Copy(path, copy);
            say("   " + m.name + " | relief " + m.GetFloat("_BumpScale") + " -> " + bump + " | colour " + m.GetColor("_BaseColor") + " -> " + colour);
            m.SetFloat("_BumpScale", bump);
            Color c = m.GetColor("_BaseColor");
            m.SetColor("_BaseColor", new Color(colour, colour, colour * 0.97f, c.a));
            EditorUtility.SetDirty(m);
        }
        AssetDatabase.SaveAssets();
    }
}
