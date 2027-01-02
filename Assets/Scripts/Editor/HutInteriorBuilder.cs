using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AssetSetupTool;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// =====================================================================
// HutInteriorBuilder (29.12) - furniture inside the forester's hut.
// Editor only: nothing of it gets into the game.
//
// WHY. Claude cannot drag things in the Scene view. It writes a text file
// with places and sizes; this script puts the models there, takes photos
// from inside and saves the result. Claude looks at the photos and moves
// what is wrong.
//
// HOW.
//   Tools -> Hut -> 0. Listen - (30.12) for the map: the same reading of commands, but the
//        open scenes stay; furniture commands are refused there.
//   Tools -> Hut -> 1. Start  - asks to save the open scene, opens an EMPTY
//        scene with the hut prefab only. From then on it reads
//        ~/Library/Logs/Unity/Hut/command.txt (once a second).
//   Tools -> Hut -> 2. Stop   - it does not read the file any more.
//
// WHAT IT CHANGES. Only inside HumanMakes/Hut_Interior:
//   _Generated/Hut_Interior.prefab - all the furniture, one object;
//   House_(FBX).prefab             - gets that one object as a child, the grey
//                                    plate Box009 and the old Curtains are off,
//                                    the old doors too: ours open (Door.cs).
//   Tools -> Hut -> 3. Set Up Player - in the open scene of the game: puts
//        PlayerInteraction on the player, his camera sees from 0.1 m (was 0.3).
// Do not like it -> delete the child Hut_Interior in the hut prefab.
//
// THE ROOM (metres of the game, as one stands at the front door and looks in):
//   x - to the right, y - up from the floor, z - to the back wall.
//   0,0,0 - about the middle of the floor.
// =====================================================================
[InitializeOnLoad]
public static class HutInteriorBuilder
{
    private const string Folder = "Assets/BaseFolder/HumanMakes/Hut_Interior";
    private const string HumanMakes = "Assets/BaseFolder/HumanMakes";
    private const string HousePath = Folder + "/House_(FBX).prefab";
    private const string Generated = Folder + "/_Generated";
    private const string InteriorPath = Generated + "/Hut_Interior.prefab";
    private const string RootName = "Hut_Interior";
    private const string WorkName = "_Work (not saved)";
    private const string OnKey = "HutBuilder.On";
    private const string IdKey = "HutBuilder.LastId";
    private const string SceneKey = "HutBuilder.GameScene";
    private static readonly string[] HiddenParts = { "Box009", "Curtains" };

    private static double nextPoll;
    private static StringBuilder report = new StringBuilder();

    private static string Exchange => Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut");

    static HutInteriorBuilder()
    {
        EditorApplication.update += Poll;
    }

    // ---------------------------------------------------------------
    // Menu.
    // ---------------------------------------------------------------
    // For work on the map: the open scenes stay as they are, Claude only begins to listen.
    [MenuItem("Tools/Hut/0. Listen (map: stay in the open scenes)", false, 999)]
    private static void Listen()
    {
        // The last command of the day before must not run again.
        string file = Path.Combine(Exchange, "command.txt");
        if (File.Exists(file))
        {
            string first = File.ReadLines(file).FirstOrDefault(l => l.Trim().StartsWith("#"));
            if (first != null)
                SessionState.SetString(IdKey, first.Trim().Substring(1).Trim());
        }

        Directory.CreateDirectory(Exchange);
        SessionState.SetBool(OnKey, true);
        report = new StringBuilder();
        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            Say("scene " + EditorSceneManager.GetSceneAt(i).name + (EditorSceneManager.GetSceneAt(i).isDirty ? " (not saved)" : ""));
        WriteReport("listen");
        Debug.Log("[Hut] listening: reads " + Exchange + "/command.txt, the open scenes stay. Tools -> Hut -> 2. Stop ends it.\n" + report);
    }

    [MenuItem("Tools/Hut/1. Start (empty scene, Claude places the furniture)")]
    private static void StartWork()
    {
        StageUtility.GoToMainStage();                       // out of the prefab, if it is open
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        Directory.CreateDirectory(Exchange);
        report = new StringBuilder();
        OpenWorkScene();
        SessionState.SetBool(OnKey, true);
        WriteReport("start");
        Debug.Log("[Hut] started: reads " + Exchange + "/command.txt. Tools -> Hut -> 2. Stop ends it.\n" + report);
    }

    [MenuItem("Tools/Hut/2. Stop")]
    private static void StopWork()
    {
        SessionState.SetBool(OnKey, false);
        Debug.Log("[Hut] stopped");
    }

    // ---------------------------------------------------------------
    // The command file: "# id" first, "end" last (= written completely).
    // ---------------------------------------------------------------
    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll)
            return;
        nextPoll = EditorApplication.timeSinceStartup + 1.0;

        if (!SessionState.GetBool(OnKey, false) || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        string file = Path.Combine(Exchange, "command.txt");
        if (!File.Exists(file))
            return;
        string[] lines = File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length < 2 || !lines[0].StartsWith("#") || lines[lines.Length - 1] != "end")
            return;
        string id = lines[0].Substring(1).Trim();
        if (SessionState.GetString(IdKey, "") == id)
            return;
        SessionState.SetString(IdKey, id);

        report = new StringBuilder();
        Say("command " + id);
        for (int i = 1; i < lines.Length - 1; i++)
        {
            if (lines[i].StartsWith("//"))
                continue;
            try
            {
                Execute(lines[i]);
            }
            catch (Exception e)
            {
                Say("! ERROR in \"" + lines[i] + "\": " + e.GetType().Name + " " + e.Message + "\n" + e.StackTrace);
            }
        }
        WriteReport(id);
    }

    private static readonly string[] BuildsInScene =
    {
        "delete", "clear", "item", "box", "planks", "cyl", "curtain", "light", "ambient", "cam", "stats", "save",
        "solid", "keepout", "door", "swing", "walk", "stroll"
    };

    private static void Execute(string line)
    {
        int space = line.IndexOf(' ');
        string command = space < 0 ? line : line.Substring(0, space);
        Dictionary<string, string> a = Arguments(space < 0 ? "" : line.Substring(space + 1));

        // Things are built only in the empty work scene, never in a scene of the game.
        if (BuildsInScene.Contains(command) && EditorSceneManager.GetActiveScene().path != "")
        {
            Say("! " + command + " refused: a scene of the game is open (Tools > Hut > 1. Start)");
            return;
        }

        switch (command)
        {
            case "refresh": AssetDatabase.Refresh(); Say("refreshed"); break;
            case "open": OpenWorkScene(); break;
            case "catalog": Catalog(a); break;
            case "setup": SetupMaterials(a); break;
            case "maxsize": LimitTextures(a); break;
            case "tex": ImportTexture(a); break;
            case "texset": SetTexture(a); break;
            case "model": ImportModel(a); break;
            case "mat": MakeMaterial(a); break;
            case "bothsides": DrawBothSides(a); break;
            case "delete": DeleteThings(a); break;
            case "clear": ClearInterior(); break;
            case "item": BuildItem(a); break;
            case "box": BuildBox(a); break;
            case "planks": BuildPlanks(a); break;
            case "cyl": BuildCylinder(a); break;
            case "curtain": BuildCurtain(a); break;
            case "light": BuildLight(a); break;
            case "ambient": SetAmbient(a); break;
            case "cam": Photo(a); break;
            case "stats": Stats(); break;
            case "player": MeasurePlayer(); break;
            case "colliders": ListColliders(a); break;
            case "solid": BuildSolid(a); break;
            case "keepout": BuildKeepOut(a); break;
            case "navring": NavRings(a); break;
            case "door": BuildDoor(a); break;
            case "swing": SwingDoors(Number(a, "angle", 0f)); break;
            case "walk": WalkTest(a); break;
            case "stroll": StrollTest(a); break;
            case "game": OpenGameScene(); break;
            case "setupplayer": SetUpPlayer(); break;
            case "fitbox": FitBox(a); break;
            case "windows": WindowsFromAfar(); break;
            case "save": SaveInterior(Number(a, "hide", 35f), Text(a, "off", "")); break;
            default:
                // MapAudit looks at the map and the presets, ScatterKit prepares things for Scatter.
                if (!MapAudit.Run(command, a, Say) && !ScatterKit.Run(command, a, Say) && !PlantKit.Run(command, a, Say) && !TextureDiet.Run(command, a, Say) && !GroundKit.Run(command, a, Say) && !FlashlightSetup.Run(command, a, Say) && !PropKit.Run(command, a, Say) && !BearStage.Run(command, a, Say) && !RoadKit.Run(command, a, Say) && !SceneDiet.Run(command, a, Say) && !PopCheck.Run(command, a, Say))
                    Say("! unknown command " + command);
                break;
        }
    }

    // ---------------------------------------------------------------
    // The work scene: the hut prefab, straight, and nothing else.
    // ---------------------------------------------------------------
    private static void OpenWorkScene()
    {
        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
        {
            if (EditorSceneManager.GetSceneAt(i).isDirty && EditorSceneManager.GetSceneAt(i).path != "")
            {
                Say("! the open scene " + EditorSceneManager.GetSceneAt(i).name + " is not saved - nothing done");
                return;
            }
        }

        if (EditorSceneManager.GetActiveScene().path != "")
            SessionState.SetString(SceneKey, EditorSceneManager.GetActiveScene().path);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(HousePath);
        if (asset == null)
        {
            Say("! no hut prefab at " + HousePath);
            return;
        }
        GameObject house = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        house.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));
        HideOldParts(house.transform, true);

        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.52f);
        GameObject work = new GameObject(WorkName);
        Light sun = new GameObject("Sun").AddComponent<Light>();
        sun.transform.SetParent(work.transform, false);
        sun.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
        sun.type = LightType.Directional;
        sun.intensity = 0.8f;
        sun.shadows = LightShadows.Soft;

        Room room = ReadRoom(house.transform);
        Say("hut: scale " + house.transform.lossyScale.x.ToString("F4") + ", measured " + room.scale.ToString("F4") + ", the room looks right: " + room.fits +
            ", children " + house.transform.childCount + ", colliders " + house.GetComponentsInChildren<Collider>(true).Length);
        foreach (string part in new[] { "Rectangle001", "Plane004", "PivotDoor002", "PivotDoor004", "FixedWindow008", "FixedWindow003", "Cylinder002", "Cylinder004", "Cylinder003", "Cylinder005" })
        {
            Transform t = FindDeep(house.transform, part);
            if (t == null || t.GetComponent<Renderer>() == null)
            {
                Say("! no part " + part);
                continue;
            }
            Bounds b = t.GetComponent<Renderer>().bounds;
            Say("  " + part + ": from " + V(room.ToLocal(b.min)) + " to " + V(room.ToLocal(b.max)));
        }
    }

    private static void HideOldParts(Transform house, bool log)
    {
        HideParts(house, HiddenParts, log);
    }

    private static void HideParts(Transform house, string[] parts, bool log)
    {
        foreach (string part in parts)
        {
            Transform t = house.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == part && c.GetComponentInParent<Door>(true) == null);
            if (t != null)
                t.gameObject.SetActive(false);
            else if (log)
                Say("  no part " + part + " (already deleted)");
        }
    }

    // Where the room is: measured from the two doors and one window, so it
    // does not matter how the hut stands.
    private struct Room
    {
        public Vector3 origin;
        public Quaternion rotation;
        public float scale;
        public bool fits;

        public Vector3 ToWorld(Vector3 local) { return origin + rotation * local; }
        public Vector3 ToLocal(Vector3 world) { return Quaternion.Inverse(rotation) * (world - origin); }
    }

    private static Room ReadRoom(Transform house)
    {
        Vector3 front = Center(house, "PivotDoor002");
        Vector3 back = Center(house, "PivotDoor004");
        Vector3 window = Center(house, "FixedWindow008");
        float floor = FindDeep(house, "Rectangle001").GetComponent<Renderer>().bounds.max.y;

        // In the model (m): the doors at x -2.7013, z 3.6805 and -3.6601.
        Vector3 toPorch = front - back;
        toPorch.y = 0f;
        float scale = toPorch.magnitude / 7.3406f;
        toPorch.Normalize();
        Vector3 toRight = window - front;
        toRight.y = 0f;
        toRight = (toRight - toPorch * Vector3.Dot(toRight, toPorch)).normalized;

        Room room = new Room();
        room.scale = scale;
        room.origin = front - toPorch * (3.6805f * scale) + toRight * (2.7013f * scale);
        room.origin.y = floor;
        room.rotation = Quaternion.LookRotation(-toPorch, Vector3.up);
        room.fits = Vector3.Dot(room.rotation * Vector3.right, toRight) > 0.99f;
        return room;
    }

    private static Vector3 Center(Transform house, string part)
    {
        // From the mesh, not from Renderer.bounds: the old doors may be switched off.
        Transform t = FindDeep(house, part);
        return t.TransformPoint(t.GetComponent<MeshFilter>().sharedMesh.bounds.center);
    }

    private static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;
        return null;
    }

    private static Transform House()
    {
        foreach (GameObject go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (FindDeep(go.transform, "PivotDoor002") != null)
                return go.transform;
        throw new Exception("the hut is not in the scene - command open");
    }

    private static Transform Interior()
    {
        foreach (GameObject go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == RootName)
                return go.transform;

        Room room = ReadRoom(House());
        GameObject root = new GameObject(RootName);
        root.transform.SetPositionAndRotation(room.origin, room.rotation);
        return root.transform;
    }

    private static Transform Work()
    {
        foreach (GameObject go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == WorkName)
                return go.transform;
        return new GameObject(WorkName).transform;
    }

    private static void ClearInterior()
    {
        Transform root = Interior();
        for (int i = root.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(root.GetChild(i).gameObject);
        HideTwin();
        Say("cleared");
    }

    // delete names=Bed,Rug - from the work scene only; "Curtain*" - all that begin so.
    private static void DeleteThings(Dictionary<string, string> a)
    {
        Transform root = Interior();
        foreach (string name in a["names"].Split(','))
        {
            string n = name.Trim();
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                string child = root.GetChild(i).name;
                if (child == n || (n.EndsWith("*") && child.StartsWith(n.Substring(0, n.Length - 1))))
                    Object.DestroyImmediate(root.GetChild(i).gameObject);
            }
        }
        Say("deleted " + a["names"]);
    }

    // ---------------------------------------------------------------
    // Catalog: a photo and the real size of every downloaded model.
    // ---------------------------------------------------------------
    private static void Catalog(Dictionary<string, string> a)
    {
        string only = Text(a, "only", "");
        Vector3 place = new Vector3(300f, 0f, 0f);          // far from the hut
        foreach (string guid in AssetDatabase.FindAssets("t:GameObject", new[] { SafePath(Text(a, "in", ".")) }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path == HousePath || path.StartsWith(Generated) || (only != "" && path.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0))
                continue;
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null)
                continue;
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            try
            {
                go.transform.position = place;
                SwitchOffExtras(go);
                if (!TryBounds(go, out Bounds b))
                {
                    Say("  " + path + ": nothing to see in it");
                    continue;
                }
                Say(path + ": size " + V(b.size) + " m, root rotation " + V(go.transform.eulerAngles) + ", scale " + V(go.transform.localScale) + ", triangles " + Triangles(go));
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                    Say("    - " + r.name + ": " + V(r.bounds.size) + " at " + V(r.bounds.center - place) + " | " +
                        string.Join(", ", r.sharedMaterials.Select(m => m == null ? "NONE" : m.name + " (" + m.shader.name.Split('/').Last() + (HasColour(m) ? "" : ", no colour texture") + ")")));

                float radius = Mathf.Max(0.02f, b.extents.magnitude);
                string name = path.Substring(Folder.Length < path.Length && path.StartsWith(Folder) ? Folder.Length + 1 : HumanMakes.Length + 1).Replace('/', '_').Replace(' ', '_');
                Vector3[] from = { new Vector3(0.75f, 0.55f, -1f), Vector3.back, Vector3.right, Vector3.up };
                Texture2D sheet = new Texture2D(420 * from.Length, 420, TextureFormat.RGB24, false);
                for (int i = 0; i < from.Length; i++)
                {
                    Vector3 direction = from[i].normalized;
                    Quaternion look = Quaternion.LookRotation(-direction, i == 3 ? Vector3.forward : Vector3.up);
                    Texture2D shot = Render(b.center + direction * radius * 3.6f, look, 34f, 420, 420, radius * 0.05f);
                    sheet.SetPixels(420 * i, 0, 420, 420, shot.GetPixels());
                    Object.DestroyImmediate(shot);
                }
                WritePhoto("catalog_" + name, sheet);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }

    private static bool HasColour(Material m)
    {
        foreach (string property in new[] { "_BaseMap", "_MainTex", "baseColorTexture" })
            if (m.HasProperty(property) && m.GetTexture(property) != null)
                return true;
        return false;
    }

    // ---------------------------------------------------------------
    // Materials: our AssetSetup, one folder at a time, with its backup.
    // ---------------------------------------------------------------
    private static void SetupMaterials(Dictionary<string, string> a)
    {
        string folder = SafePath(a["in"]);
        AssetSetupPlan plan = AssetSetupPlan.Build(folder);
        if (plan.materials.Count == 0 || Text(a, "only", "") == "preview")
        {
            Say(plan.Report(false));
            return;
        }
        AssetSetupBackup backup = new AssetSetupBackup(folder);
        int imports = AssetSetupRunner.Run(plan, backup);
        EditorUtility.ClearProgressBar();
        Say(plan.Report(true) + "  imports fixed: " + imports);
    }

    // Textures not larger than n pixels: 8 GB of memory.
    private static void LimitTextures(Dictionary<string, string> a)
    {
        int n = int.Parse(a["n"]);
        int changed = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { SafePath(Text(a, "in", ".")) }))
        {
            TextureImporter importer = AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) as TextureImporter;
            if (importer == null || importer.maxTextureSize <= n)
                continue;
            importer.maxTextureSize = n;
            importer.SaveAndReimport();
            changed++;
        }
        Say("max size " + n + ": " + changed + " textures changed in " + Text(a, "in", "."));
    }

    // Our own pictures (the map, the diary): from the exchange folder.
    private static void ImportTexture(Dictionary<string, string> a)
    {
        string name = Path.GetFileName(a["src"]);
        MakeFolder(Generated + "/Textures");
        string path = Generated + "/Textures/" + name;
        File.Copy(Path.Combine(Exchange, "tex", name), path, true);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.maxTextureSize = (int)Number(a, "max", 1024f);
        if (Text(a, "type", "") == "normal")
            importer.textureType = TextureImporterType.NormalMap;
        importer.sRGBTexture = Text(a, "srgb", "1") == "1" && importer.textureType != TextureImporterType.NormalMap;
        importer.alphaIsTransparency = Text(a, "alpha", "") == "1";
        importer.SaveAndReimport();
        Say("texture " + path);
    }

    private static void ImportModel(Dictionary<string, string> a)
    {
        string name = Path.GetFileName(a["src"]);
        MakeFolder(Generated + "/Models");
        string path = Generated + "/Models/" + name;
        File.Copy(Path.Combine(Exchange, "tex", name), path, true);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        Say("model " + path);
    }

    // A downloaded texture with a name AssetSetup does not know: say what it is.
    private static void SetTexture(Dictionary<string, string> a)
    {
        TextureImporter importer = AssetImporter.GetAtPath(SafePath(a["in"])) as TextureImporter;
        if (importer == null)
        {
            Say("! no texture " + a["in"]);
            return;
        }
        if (Text(a, "type", "") == "normal")
            importer.textureType = TextureImporterType.NormalMap;
        if (a.ContainsKey("max"))
            importer.maxTextureSize = (int)Number(a, "max", 1024f);
        importer.SaveAndReimport();
        Say("texture set " + a["in"]);
    }

    private static void MakeMaterial(Dictionary<string, string> a)
    {
        MakeFolder(Generated);
        string path = Generated + "/" + a["name"] + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool isNew = m == null;
        if (isNew)
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        if (a.ContainsKey("copy"))
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(a["copy"].StartsWith("Assets/") ? a["copy"] : SafePath(a["copy"]));
            if (source == null)
                Say("! no material " + a["copy"]);
            else
            {
                m.shader = source.shader;
                m.CopyPropertiesFromMaterial(source);
            }
        }
        if (a.ContainsKey("color"))
        {
            float[] c = Numbers(a["color"]);
            m.SetColor("_BaseColor", new Color(c[0], c[1], c[2], c.Length > 3 ? c[3] : 1f));
        }
        if (a.ContainsKey("tex"))
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(SafePath(a["tex"])));
        if (a.ContainsKey("normal"))
        {
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(SafePath(a["normal"])));
            m.EnableKeyword("_NORMALMAP");
        }
        if (a.ContainsKey("mask"))                          // as AssetSetup: R metallic, G AO, A smoothness
        {
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(SafePath(a["mask"]));
            m.SetTexture("_MetallicGlossMap", mask);
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetFloat("_Smoothness", 1f);
        }
        if (a.ContainsKey("tile"))
        {
            float[] t = Numbers(a["tile"]);
            m.SetTextureScale("_BaseMap", new Vector2(t[0], t[1]));
        }
        if (a.ContainsKey("smooth"))
            m.SetFloat("_Smoothness", Number(a, "smooth", 0.2f));
        if (a.ContainsKey("metal"))
            m.SetFloat("_Metallic", Number(a, "metal", 0f));
        if (a.ContainsKey("clip"))
        {
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", Number(a, "clip", 0.5f));
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)RenderQueue.AlphaTest;
        }
        if (a.ContainsKey("cull"))
            m.SetFloat("_Cull", Number(a, "cull", 2f));
        if (a.ContainsKey("glow"))
        {
            float[] c = Numbers(a["glow"]);
            m.SetColor("_EmissionColor", new Color(c[0], c[1], c[2]));
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        if (Text(a, "clear", "") == "1")                    // see-through: water, glass
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }
        if (isNew)
            AssetDatabase.CreateAsset(m, path);
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
        Say("material " + a["name"]);
    }

    // ---------------------------------------------------------------
    // One thing: the model in a holder. The holder stands on the point "at"
    // (the middle of its bottom), the model inside is turned and scaled.
    // ---------------------------------------------------------------
    private static void BuildItem(Dictionary<string, string> a)
    {
        string path = SafePath(a["src"]);
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null)
        {
            Say("! no model " + path);
            return;
        }
        GameObject holder = new GameObject(a["name"]);
        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        model.transform.SetParent(holder.transform, false);
        model.transform.localPosition = Vector3.zero;
        SwitchOffExtras(model);

        // Only some parts of the model (one can of a set); "~box" - exactly this name.
        if (a.ContainsKey("part"))
        {
            string[] keep = a["part"].Split(',');
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                if (!keep.Any(k => k.Trim().StartsWith("~") ? r.name == k.Trim().Substring(1) : r.name.IndexOf(k.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
                    r.enabled = false;
        }
        // name of a part or of its material : our material
        if (a.ContainsKey("mats"))
        {
            foreach (string pair in a["mats"].Split(','))
            {
                string[] two = pair.Split(':');
                Material ours = AssetDatabase.LoadAssetAtPath<Material>(SafePath(two[1].Trim()));
                if (ours == null)
                    Say("! no material " + two[1]);
                foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] materials = r.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        string key = two[0].Trim();
                        bool same = key == "*" || r.name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    (materials[i] != null && materials[i].name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (same)
                            materials[i] = ours;
                    }
                    r.sharedMaterials = materials;
                }
            }
        }

        if (a.ContainsKey("rot"))
            model.transform.rotation = Quaternion.Euler(Point(a["rot"])) * model.transform.rotation;

        if (!TryBounds(model, out Bounds b))
        {
            Say("! " + a["name"] + ": nothing to see in the model");
            Object.DestroyImmediate(holder);
            return;
        }

        // fit: h - height, l - the longer side, w - width (x), d - depth (z), s - times.
        string fit = Text(a, "fit", "s1");
        float value = float.Parse(fit.Substring(1), CultureInfo.InvariantCulture);
        float size = fit[0] == 'h' ? b.size.y : fit[0] == 'l' ? Mathf.Max(b.size.x, b.size.z) : fit[0] == 'w' ? b.size.x : fit[0] == 'd' ? b.size.z : 1f;
        model.transform.localScale *= value / Mathf.Max(0.0001f, size);
        TryBounds(model, out b);
        model.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z);

        // A mug or a can: its shadow is not worth the cost.
        if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) < 0.36f)
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = ShadowCastingMode.Off;

        Place(holder, a, b.size);
        Say("item " + a["name"] + ": " + V(b.size) + " m, " + Triangles(holder) + " triangles");
    }

    private static void Place(GameObject holder, Dictionary<string, string> a, Vector3 size)
    {
        if (Text(a, "col", "") == "1")
        {
            BoxCollider box = holder.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, size.y * 0.5f, 0f);
            box.size = size;
        }
        else if (Text(a, "col", "") == "round")             // a barrel, a stove, a jug
        {
            CapsuleCollider round = holder.AddComponent<CapsuleCollider>();
            round.center = new Vector3(0f, size.y * 0.5f, 0f);
            round.height = size.y;
            round.radius = Mathf.Max(size.x, size.z) * 0.5f;
        }
        Vector3 tilt = a.ContainsKey("tilt") ? Point(a["tilt"]) : Vector3.zero;
        Transform twin = Interior().Find(a["name"]);        // built again = moved
        if (twin != null)
            Object.DestroyImmediate(twin.gameObject);
        holder.transform.SetParent(Interior(), false);
        holder.transform.localPosition = Point(a["at"]);
        holder.transform.localRotation = Quaternion.Euler(0f, Number(a, "yaw", 0f), 0f) * Quaternion.Euler(tilt);
    }

    // Model files may bring their own cameras and lights.
    private static void SwitchOffExtras(GameObject go)
    {
        foreach (Camera c in go.GetComponentsInChildren<Camera>(true))
            c.enabled = false;
        foreach (Light l in go.GetComponentsInChildren<Light>(true))
            l.enabled = false;
    }

    private static bool TryBounds(GameObject go, out Bounds bounds)
    {
        bounds = new Bounds();
        bool any = false;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(false))
        {
            if (!r.enabled)
                continue;
            if (any)
                bounds.Encapsulate(r.bounds);
            else
                bounds = r.bounds;
            any = true;
        }
        return any;
    }

    private static int Triangles(GameObject go)
    {
        long count = 0;
        foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>(false))
        {
            Renderer r = f.GetComponent<Renderer>();
            if (f.sharedMesh == null || r == null || !r.enabled)
                continue;
            for (int i = 0; i < f.sharedMesh.subMeshCount; i++)
                count += f.sharedMesh.GetIndexCount(i) / 3;
        }
        return (int)count;
    }

    // ---------------------------------------------------------------
    // Simple shapes of our own: ceiling, map, paper, stove pipe, curtains.
    // Texture: uv=N - so many times per metre, uv=fit - once on each side.
    // ---------------------------------------------------------------
    private static void BuildBox(Dictionary<string, string> a)
    {
        Vector3 s = Point(a["size"]);
        bool fit = Text(a, "uv", "1") == "fit";
        float k = fit ? 1f : Number(a, "uv", 1f);
        bool turned = Text(a, "turn", "") == "1";           // planks along the other side

        List<Vector3> v = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> t = new List<int>();
        AddBlock(v, uv, t, Vector3.zero, s, k, fit, turned);
        MakeThing(a, v, uv, t, s);
    }

    // A wall or a ceiling of separate boards: each a bit wider or thinner, with
    // its own piece of the texture. A wall - boards stand; "lying=1" - they lie
    // along x, one after another along z.
    private static void BuildPlanks(Dictionary<string, string> a)
    {
        Vector3 s = Point(a["size"]);
        float k = Number(a, "uv", 0.5f), wide = Number(a, "board", 0.19f);
        bool lying = Text(a, "lying", "") == "1";
        bool alongX = !lying && s.x >= s.z;
        float length = lying ? s.z : alongX ? s.x : s.z;
        System.Random random = new System.Random((int)Number(a, "seed", 1f));

        List<Vector3> v = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> t = new List<int>();
        for (float from = 0f; from < length - 0.01f;)
        {
            float w = Mathf.Min(wide * (0.85f + 0.3f * (float)random.NextDouble()), length - from);
            if (length - from - w < wide * 0.4f)
                w = length - from;                          // no sliver at the end
            float middle = from + w * 0.5f - length * 0.5f, gap = 0.006f, thin = 0.72f + 0.28f * (float)random.NextDouble();
            int first = uv.Count;
            if (lying)
                AddBlock(v, uv, t, new Vector3(0f, 0f, middle), new Vector3(s.x, s.y * thin, w - gap), k, false, false);
            else if (alongX)
                AddBlock(v, uv, t, new Vector3(middle, 0f, 0f), new Vector3(w - gap, s.y, s.z * thin), k, false, true);
            else
                AddBlock(v, uv, t, new Vector3(0f, 0f, middle), new Vector3(s.x * thin, s.y, w - gap), k, false, true);
            Vector2 shift = new Vector2((float)random.NextDouble(), (float)random.NextDouble());
            for (int i = first; i < uv.Count; i++)
                uv[i] += shift;
            from += w;
        }
        MakeThing(a, v, uv, t, s);
    }

    private static void AddBlock(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 at, Vector3 s, float k, bool fit, bool turned)
    {
        int firstPoint = v.Count;
        float x = s.x * 0.5f, z = s.z * 0.5f, y = s.y;
        // from the corner: a - to the right, b - up, as one looks at that side from outside
        AddSide(v, uv, t, new Vector3(-x, 0, -z), new Vector3(s.x, 0, 0), new Vector3(0, y, 0), k, fit, turned);
        AddSide(v, uv, t, new Vector3(x, 0, z), new Vector3(-s.x, 0, 0), new Vector3(0, y, 0), k, fit, turned);
        AddSide(v, uv, t, new Vector3(-x, 0, z), new Vector3(0, 0, -s.z), new Vector3(0, y, 0), k, fit, turned);
        AddSide(v, uv, t, new Vector3(x, 0, -z), new Vector3(0, 0, s.z), new Vector3(0, y, 0), k, fit, turned);
        AddSide(v, uv, t, new Vector3(-x, y, -z), new Vector3(s.x, 0, 0), new Vector3(0, 0, s.z), k, fit, turned);
        AddSide(v, uv, t, new Vector3(-x, 0, z), new Vector3(s.x, 0, 0), new Vector3(0, 0, -s.z), k, fit, turned);
        for (int i = firstPoint; i < v.Count; i++)
            v[i] += at;
    }

    private static void AddSide(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 corner, Vector3 right, Vector3 up, float k, bool fit, bool turned)
    {
        int n = v.Count;
        v.Add(corner);
        v.Add(corner + up);
        v.Add(corner + up + right);
        v.Add(corner + right);
        float w = fit ? 1f : right.magnitude * k, h = fit ? 1f : up.magnitude * k;
        Vector2[] c = { new Vector2(0, 0), new Vector2(0, h), new Vector2(w, h), new Vector2(w, 0) };
        foreach (Vector2 p in c)
            uv.Add(turned ? new Vector2(p.y, p.x) : p);
        t.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3 });
    }

    private static void BuildCylinder(Dictionary<string, string> a)
    {
        float[] s = Numbers(a["size"]);                     // diameter, height
        const int Sides = 20;
        List<Vector3> v = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> t = new List<int>();
        for (int i = 0; i <= Sides; i++)
        {
            float angle = i * Mathf.PI * 2f / Sides;
            Vector3 p = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * s[0] * 0.5f;
            v.Add(p);
            v.Add(p + Vector3.up * s[1]);
            float u = i * Mathf.PI * s[0] / Sides;
            uv.Add(new Vector2(u, 0f));
            uv.Add(new Vector2(u, s[1]));
            if (i == Sides)
                continue;
            int n = i * 2;
            t.AddRange(new[] { n, n + 1, n + 3, n, n + 3, n + 2 });
        }
        MakeThing(a, v, uv, t, new Vector3(s[0], s[1], s[0]));
    }

    // Cloth in folds, seen from both sides. Hangs along x, folds along z.
    private static void BuildCurtain(Dictionary<string, string> a)
    {
        float[] s = Numbers(a["size"]);                     // width, height
        float fold = Number(a, "fold", 0.05f);
        System.Random random = new System.Random((int)Number(a, "seed", 1f));
        float phase = (float)random.NextDouble() * 6f;
        int columns = Mathf.Max(8, Mathf.RoundToInt(s[0] / 0.03f));
        const int Rows = 6;
        List<Vector3> v = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> t = new List<int>();
        for (int side = 0; side < 2; side++)
        {
            int start = v.Count;
            for (int r = 0; r <= Rows; r++)
            {
                float down = 1f - r / (float)Rows;          // 1 at the bottom: the folds open there
                for (int c = 0; c <= columns; c++)
                {
                    float x = (c / (float)columns - 0.5f) * s[0];
                    float wave = Mathf.Sin(x * 38f + phase) * 0.7f + Mathf.Sin(x * 17f + phase * 2f) * 0.5f;
                    v.Add(new Vector3(x, r / (float)Rows * s[1], wave * fold * (0.55f + 0.45f * down)));
                    uv.Add(new Vector2(x * 1.6f, r / (float)Rows * s[1] * 1.6f));
                }
            }
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    int n = start + r * (columns + 1) + c, up = n + columns + 1;
                    if (side == 0)
                        t.AddRange(new[] { n, up, up + 1, n, up + 1, n + 1 });
                    else
                        t.AddRange(new[] { n, up + 1, up, n, n + 1, up + 1 });
                }
            }
        }
        MakeThing(a, v, uv, t, new Vector3(s[0], s[1], fold * 2f));
    }

    private static void MakeThing(Dictionary<string, string> a, List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 size)
    {
        Mesh mesh = new Mesh();
        mesh.name = a["name"];
        mesh.SetVertices(v);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(t, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        mesh = KeepMesh(mesh);

        GameObject go = new GameObject(a["name"]);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        string material = Text(a, "mat", "");
        renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(material.StartsWith("Assets/") ? material : SafePath(material));
        if (renderer.sharedMaterial == null)
            Say("! " + a["name"] + ": no material " + material);
        if (Text(a, "shadow", "1") == "0")                  // glass must let the moon in
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        Place(go, a, size);
        Say("made " + a["name"] + ": " + V(size));
    }

    // A thin model without walls inside (boots): its material is drawn from
    // inside too. In the Inspector it is Render Face = Both.
    private static void DrawBothSides(Dictionary<string, string> a)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(SafePath(a["src"]));
        if (m == null || !m.HasProperty("_Cull"))
        {
            Say("! no material " + a["src"]);
            return;
        }
        float before = m.GetFloat("_Cull");
        m.SetFloat("_Cull", (float)CullMode.Off);
        m.doubleSidedGI = true;
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
        Say("both sides: " + a["src"] + " (cull " + before + " -> 0)");
    }

    // Writes the mesh to _Generated/Meshes; the same name - the same file.
    private static Mesh KeepMesh(Mesh mesh)
    {
        MakeFolder(Generated + "/Meshes");
        string path = Generated + "/Meshes/" + mesh.name + ".asset";
        Mesh old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
        // Not CopySerialized: with another number of points the old picture stayed
        // on the screen (29.12, the door frames looked inside out).
        old.Clear();
        old.indexFormat = mesh.indexFormat;
        old.vertices = mesh.vertices;
        old.normals = mesh.normals;
        old.tangents = mesh.tangents;
        old.uv = mesh.uv;
        old.subMeshCount = mesh.subMeshCount;
        for (int i = 0; i < mesh.subMeshCount; i++)
            old.SetTriangles(mesh.GetTriangles(i), i);
        old.RecalculateBounds();
        old.UploadMeshData(false);
        EditorUtility.SetDirty(old);
        Object.DestroyImmediate(mesh);
        return old;
    }

    // ---------------------------------------------------------------
    // Colliders of our own: "solid" - an invisible box (walls of the hut).
    // ---------------------------------------------------------------
    private static void BuildSolid(Dictionary<string, string> a)
    {
        a["col"] = "1";
        Place(new GameObject(a["name"]), a, Point(a["size"]));
        Say("made " + a["name"]);
    }

    // Colliders the hut model has without us; off=A,B - switches them off here.
    private static void ListColliders(Dictionary<string, string> a)
    {
        Transform house = House();
        Room room = ReadRoom(house);
        Physics.SyncTransforms();
        Transform ours = house.Find(RootName);
        string[] off = Text(a, "off", "").Split(',').Select(n => n.Trim()).ToArray();
        foreach (Collider c in house.GetComponentsInChildren<Collider>(true))
        {
            if (ours != null && c.transform.IsChildOf(ours))
                continue;
            if (off.Contains(c.name))
                c.enabled = false;
            Vector3 p = room.ToLocal(c.bounds.min), q = room.ToLocal(c.bounds.max);
            MeshCollider m = c as MeshCollider;
            Say("  " + c.name + ": " + c.GetType().Name + (m != null ? (m.convex ? " convex" : "") + " " + (m.sharedMesh != null ? m.sharedMesh.triangles.Length / 3 + " tris" : "NO MESH") : "") +
                (c.enabled ? "" : " OFF") + (c.gameObject.activeInHierarchy ? "" : " (object off)") + (c.isTrigger ? " trigger" : "") + ", layer " + LayerMask.LayerToName(c.gameObject.layer) +
                ", from " + V(Vector3.Min(p, q)) + " to " + V(Vector3.Max(p, q)));
        }
    }

    // ---------------------------------------------------------------
    // Doors. In the model a door is one mesh: the frame and the leaf together.
    // Here the leaf is cut off (its triangles do not touch the frame) and
    // turns on the hinges - Door.cs.
    //   door name= src=PivotDoor002 handles=A,B hinge=1 out=-1 way=x0,x1
    //   hinge: 1 - on the side of greater x;  out: where the outside is along z.
    //   face=inner,outer frame=material: the frame of the model is thrown away
    //   (3 cm thin, the back one stands 20 cm out of the wall, both end exactly on
    //   the floor and flicker with it). Ours is of boards, as deep as the wall:
    //   sides, top and threshold hidden inside the wall, and casings that come out of
    //   the logs by 2 cm only. The leaf stands at z=leaf, 3.5 cm above the floor. uv - the texture so many times per metre,
    //   grain=u - the lines of the wood go along the texture's u, not v.
    // ---------------------------------------------------------------
    private static readonly string[] OldDoors =
    {
        "PivotDoor002", "Circle01", "Circle02", "Rectangle01", "PivotDoor004", "Circle003", "Circle004", "Rectangle002"
    };

    private static void BuildDoor(Dictionary<string, string> a)
    {
        Transform house = House();
        Room room = ReadRoom(house);
        Transform source = FindDeep(house, a["src"]);
        Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;
        Vector3[] points = mesh.vertices.Select(p => room.ToLocal(source.TransformPoint(p))).ToArray();
        Vector3[] normals = mesh.normals.Select(n => Quaternion.Inverse(room.rotation) * source.TransformDirection(n)).ToArray();
        int[] island = Islands(points, mesh.triangles);

        // The frame is the widest piece, all the rest is the leaf.
        int frame = island.Distinct().OrderByDescending(i => Box(points, island, k => k == i).size.x).First();
        Bounds leafBox = Box(points, island, k => k != frame);

        float hinge = Number(a, "hinge", 1f), outside = Number(a, "out", 1f);
        bool own = a.ContainsKey("face");
        float[] face = own ? Numbers(a["face"]) : null;
        float inset = own ? leafBox.size.z * 0.5f : 0f;     // turned by 90 it stays beside the frame, not in it
        Vector3 move = own ? new Vector3(0f, 0f, Number(a, "leaf", (face[0] + face[1]) * 0.5f) - leafBox.center.z) : Vector3.zero;
        Bounds frameBox = Box(points, island, k => k == frame);
        if (own)
        {
            const float Lift = 0.035f, Lower = 0.012f;      // the log over the door hangs just above the old leaf
            float low = leafBox.min.y, up = leafBox.max.y - Lower, shrink = (up - Lift) / leafBox.size.y;
            for (int i = 0; i < points.Length; i++)
                if (island[i] != frame)
                    points[i] = new Vector3(points[i].x, Lift + (points[i].y - low) * shrink, points[i].z) + move;
            leafBox.SetMinMax(new Vector3(leafBox.min.x, Lift, leafBox.min.z), new Vector3(leafBox.max.x, up, leafBox.max.z));
        }
        Vector3 at = new Vector3(hinge > 0f ? leafBox.max.x - inset : leafBox.min.x + inset, 0f, leafBox.center.z + move.z);
        float yaw = outside > 0f ? 0f : 180f;
        Quaternion toDoor = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f));
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = toDoor * (points[i] - at);
            normals[i] = toDoor * normals[i];
        }

        GameObject root = new GameObject(a["name"]);
        Material[] materials = source.GetComponent<MeshRenderer>().sharedMaterials;
        if (own)
            Frame(root.transform, a, frameBox, leafBox, face, outside, at, toDoor);
        else
            Piece(root.transform, a["name"] + "_Frame", mesh, points, normals, materials, i => island[i] == frame);
        GameObject leaf = Piece(root.transform, a["name"] + (own ? "_Leaf_Raised" : "_Leaf"), mesh, points, normals, materials, i => island[i] != frame);

        Bounds b = leaf.GetComponent<MeshFilter>().sharedMesh.bounds;
        BoxCollider box = leaf.AddComponent<BoxCollider>();
        Door door = root.AddComponent<Door>();
        door.leaf = leaf.transform;
        door.leafCollider = box;
        if (own)
        {
            door.outwardAngle = door.inwardAngle = 90f;     // it stands deep in the wall: more would go into the frame
            Core(leaf.transform, a["name"], b);
        }

        // way=x0,x1 - the opening between the colliders of the walls.
        float[] way = Numbers(a["way"]);
        float one = (toDoor * new Vector3(way[0] - at.x, 0f, 0f)).x, two = (toDoor * new Vector3(way[1] - at.x, 0f, 0f)).x;
        float atHinges = 0.3f;                // no collider there while it is open
        float thick = Mathf.Max(b.size.z, 0.06f), sign = Mathf.Sign(b.center.x), far = sign > 0f ? b.max.x : -b.min.x;
        door.closedCenter = new Vector3((one + two) * 0.5f, b.center.y, b.center.z);
        door.closedSize = new Vector3(Mathf.Abs(two - one), b.size.y, thick);
        door.openCenter = new Vector3(sign * (atHinges + far) * 0.5f, b.center.y, b.center.z);
        door.openSize = new Vector3(far - atHinges, b.size.y, thick);
        box.center = door.closedCenter;
        box.size = door.closedSize;

        a["at"] = at.x.ToString(CultureInfo.InvariantCulture) + ",0," + at.z.ToString(CultureInfo.InvariantCulture);
        a["yaw"] = yaw.ToString(CultureInfo.InvariantCulture);
        a.Remove("col");
        Place(root, a, b.size);

        // The handle: as in the model outside, and the same mirrored inside.
        Transform inside = new GameObject("Handle_Inside").transform;
        inside.SetParent(leaf.transform, false);
        foreach (string part in a["handles"].Split(','))
        {
            Transform old = FindDeep(house, part.Trim());
            GameObject copy = new GameObject("Handle_" + part.Trim());
            copy.AddComponent<MeshFilter>().sharedMesh = old.GetComponent<MeshFilter>().sharedMesh;
            copy.AddComponent<MeshRenderer>().sharedMaterials = old.GetComponent<MeshRenderer>().sharedMaterials;
            copy.transform.SetPositionAndRotation(old.position + room.rotation * move, old.rotation);
            copy.transform.localScale = old.lossyScale;
            copy.transform.SetParent(leaf.transform, true);
            Object.Instantiate(copy, inside, false).name = copy.name;
        }
        inside.localScale = new Vector3(1f, 1f, -1f);
        HideParts(house, OldDoors, false);
        Say("door " + a["name"] + ": hinge at " + V(at) + ", leaf " + V(b.size) + ", local from " + V(b.min) + " to " + V(b.max) + ", pieces " + island.Distinct().Count());
    }

    private static void Frame(Transform parent, Dictionary<string, string> a, Bounds hole, Bounds leaf, float[] face, float outside, Vector3 at, Quaternion toDoor)
    {
        List<Vector3> v = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> t = new List<int>();
        System.Random random = new System.Random(7);
        void Board(float x0, float x1, float y0, float y1, float z0, float z1, bool lying)
        {
            Vector3 middle = toDoor * (new Vector3((x0 + x1) * 0.5f, y0, (z0 + z1) * 0.5f) - at);
            int first = uv.Count;
            AddBlock(v, uv, t, middle, new Vector3(Mathf.Abs(x1 - x0), y1 - y0, Mathf.Abs(z1 - z0)), Number(a, "uv", 1f), false, Text(a, "grain", "v") == "v" ? lying : !lying);
            Vector2 shift = new Vector2((float)random.NextDouble(), (float)random.NextDouble());
            for (int i = first; i < uv.Count; i++)
                uv[i] += shift;
        }

        const float Under = -0.03f, Gap = 0.005f, Wide = 0.09f;
        float inner = face[0], outer = face[1], top = leaf.max.y;
        float left = leaf.min.x - Gap, right = leaf.max.x + Gap;
        Board(hole.min.x - 0.012f, left, Under, hole.max.y + 0.015f, inner, outer, false);
        Board(right, hole.max.x + 0.012f, Under, hole.max.y + 0.015f, inner, outer, false);
        Board(left, right, top + Gap, hole.max.y + 0.012f, inner, outer, true);
        Board(left, right, Under, 0.025f, inner + outside * 0.004f, outer - outside * 0.004f, true);
        foreach (float side in new[] { -1f, 1f })           // casings: inside the room, then outside
        {
            float wall = side < 0f ? inner : outer, way = side * outside;
            float back = wall - way * 0.012f, front = wall + way * 0.032f, over = wall + way * 0.038f;
            Board(left - 0.012f - Wide, left - 0.012f, Under, top + 0.017f, back, front, false);
            Board(right + 0.012f, right + 0.012f + Wide, Under, top + 0.017f, back, front, false);
            Board(left - 0.012f - Wide - 0.03f, right + 0.012f + Wide + 0.03f, top + 0.017f, top + 0.117f, back, over, true);
        }

        Mesh mesh = new Mesh { name = a["name"] + "_Boards" };
        mesh.SetVertices(v);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(t, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        GameObject go = new GameObject(a["name"] + "_Boards");
        go.AddComponent<MeshFilter>().sharedMesh = KeepMesh(mesh);
        go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(a["frame"].StartsWith("Assets/") ? a["frame"] : SafePath(a["frame"]));
        go.transform.SetParent(parent, false);
        Say("boards of " + a["name"] + ": hole " + V(hole.min) + " - " + V(hole.max) + ", leaf " + V(leaf.min) + " - " + V(leaf.max) + ", local " + V(mesh == null ? Vector3.zero : go.GetComponent<MeshFilter>().sharedMesh.bounds.min) + " - " + V(go.GetComponent<MeshFilter>().sharedMesh.bounds.max) + ", " + go.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3 + " tris");
    }

    // The model's leaf is a frame and a panel that only touch: a thin line of light
    // showed between them. A plate inside, of the same colour, closes it.
    private static void Core(Transform leaf, string name, Bounds b)
    {
        List<Vector3> v = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> t = new List<int>();
        AddBlock(v, uv, t, new Vector3(b.center.x, b.min.y + 0.004f, b.center.z), new Vector3(b.size.x - 0.008f, b.size.y - 0.008f, 0.012f), 1f, false, false);
        Mesh mesh = new Mesh { name = name + "_Core" };
        mesh.SetVertices(v);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(t, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        GameObject go = new GameObject(name + "_Core");
        go.AddComponent<MeshFilter>().sharedMesh = KeepMesh(mesh);
        go.AddComponent<MeshRenderer>().sharedMaterial = leaf.GetComponent<MeshRenderer>().sharedMaterial;
        go.transform.SetParent(leaf, false);
    }

    // ---------------------------------------------------------------
    // The bear keeps away from the hut (29.12): a hole in its NavMesh over the
    // hut, the porch and some metres around. Switch it off - as before.
    // ---------------------------------------------------------------
    private static void BuildKeepOut(Dictionary<string, string> a)
    {
        GameObject go = new GameObject(a["name"]);
        Vector3 size = Point(a["size"]);
        NavMeshObstacle hole = go.AddComponent<NavMeshObstacle>();
        hole.shape = NavMeshObstacleShape.Box;
        hole.center = new Vector3(0f, size.y * 0.5f, 0f);
        hole.size = size;
        hole.carving = true;
        hole.carveOnlyStationary = true;
        hole.carvingTimeToStationary = 0f;
        Place(go, a, size);
        Say("keep out " + a["name"] + ": " + V(size));
    }

    // Can the bear walk around the hut? Reads only: rings of points around it.
    private static void NavRings(Dictionary<string, string> a)
    {
        Room room = ReadRoom(House());
        Vector3 middle = new Vector3(0.5f, 0f, -1f);
        foreach (float r in Numbers(a["r"]))
        {
            const int Points = 24;
            StringBuilder ring = new StringBuilder();
            Vector3? first = null;
            int cut = 0;
            for (int i = 0; i < Points; i++)
            {
                float angle = i * Mathf.PI * 2f / Points;
                Vector3 p = room.ToWorld(middle + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * r);
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 4f, NavMesh.AllAreas) || Vector2.Distance(new Vector2(p.x, p.z), new Vector2(hit.position.x, hit.position.z)) > 0.7f)
                {
                    ring.Append('.');
                    continue;
                }
                NavMeshPath path = new NavMeshPath();
                if (first == null)
                    first = hit.position;
                bool ok = NavMesh.CalculatePath(first.Value, hit.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
                ring.Append(ok ? '#' : 'x');
                cut += ok ? 0 : 1;
            }
            Say("ring " + r + " m from the back wall clockwise: " + ring + " (# - can walk there, x - cut off, . - no NavMesh)" + (cut > 0 ? " CUT " + cut : ""));
        }
    }

    private static GameObject Piece(Transform parent, string name, Mesh source, Vector3[] points, Vector3[] normals, Material[] materials, Func<int, bool> mine)
    {
        List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        Vector2[] sourceUv = source.uv;
        Dictionary<int, int> place = new Dictionary<int, int>();
        List<List<int>> parts = new List<List<int>>();
        List<Material> used = new List<Material>();
        for (int sub = 0; sub < source.subMeshCount; sub++)
        {
            int[] t = source.GetTriangles(sub);
            List<int> ours = new List<int>();
            for (int i = 0; i < t.Length; i += 3)
            {
                if (!mine(t[i]))
                    continue;
                for (int c = 0; c < 3; c++)
                {
                    int old = t[i + c];
                    if (!place.TryGetValue(old, out int now))
                    {
                        now = v.Count;
                        place[old] = now;
                        v.Add(points[old]);
                        n.Add(normals[old]);
                        uv.Add(old < sourceUv.Length ? sourceUv[old] : Vector2.zero);
                    }
                    ours.Add(now);
                }
            }
            if (ours.Count == 0)
                continue;
            parts.Add(ours);
            used.Add(materials[Mathf.Min(sub, materials.Length - 1)]);
        }
        Mesh mesh = new Mesh { name = name };
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.SetUVs(0, uv);
        mesh.subMeshCount = parts.Count;
        for (int i = 0; i < parts.Count; i++)
            mesh.SetTriangles(parts[i], i);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        GameObject go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = KeepMesh(mesh);
        go.AddComponent<MeshRenderer>().sharedMaterials = used.ToArray();
        go.transform.SetParent(parent, false);
        return go;
    }

    // Which connected piece each point belongs to (points in one place count as one).
    private static int[] Islands(Vector3[] points, int[] triangles)
    {
        int[] up = Enumerable.Range(0, points.Length).ToArray();
        int Top(int i)
        {
            while (up[i] != i)
                i = up[i] = up[up[i]];
            return i;
        }
        Dictionary<Vector3Int, int> same = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < points.Length; i++)
        {
            Vector3Int key = Vector3Int.RoundToInt(points[i] * 5000f);
            if (same.TryGetValue(key, out int first))
                up[Top(i)] = Top(first);
            else
                same[key] = i;
        }
        for (int i = 0; i < triangles.Length; i += 3)
        {
            up[Top(triangles[i])] = Top(triangles[i + 1]);
            up[Top(triangles[i + 1])] = Top(triangles[i + 2]);
        }
        return points.Select((p, i) => Top(i)).ToArray();
    }

    private static Bounds Box(Vector3[] points, int[] island, Func<int, bool> which)
    {
        Bounds b = new Bounds();
        bool any = false;
        for (int i = 0; i < points.Length; i++)
        {
            if (!which(island[i]))
                continue;
            if (any)
                b.Encapsulate(points[i]);
            else
                b = new Bounds(points[i], Vector3.zero);
            any = true;
        }
        return b;
    }

    // For photos and the walk test: angle > 0 - to the outside, < 0 - inside.
    private static void SwingDoors(float angle)
    {
        foreach (Door d in Object.FindObjectsOfType<Door>())
        {
            d.leaf.localRotation = Quaternion.Euler(0f, (d.openCenter.x < 0f ? 1f : -1f) * angle, 0f);
            d.leafCollider.center = angle == 0f ? d.closedCenter : d.openCenter;
            d.leafCollider.size = angle == 0f ? d.closedSize : d.openSize;
        }
        Say("doors at " + angle);
    }

    // ---------------------------------------------------------------
    // Walk test: where a man of radius r can stand, starting from "from",
    // and what he would see "through": at each place a ball of radius "eye"
    // around his eyes must not touch anything visible.
    // ---------------------------------------------------------------
    private static void WalkTest(Dictionary<string, string> a)
    {
        const float Step = 0.1f, MinX = -6.5f, MinZ = -8f;
        const int W = 135, H = 155, SeenLayer = 31;
        float r = Number(a, "r", 0.5f), skin = Number(a, "skin", 0.08f), eyeRadius = Number(a, "eye", 0.16f);
        float tall = Number(a, "tall", 2f), eyeHeight = Number(a, "eyes", 1.75f);
        Room room = ReadRoom(House());

        // Everything visible as exact shapes on a layer of its own.
        List<GameObject> shapes = new List<GameObject>();
        foreach (MeshFilter f in Object.FindObjectsOfType<MeshFilter>())
        {
            Renderer seen = f.GetComponent<Renderer>();
            if (seen == null || !seen.enabled || f.sharedMesh == null || room.ToLocal(seen.bounds.min).y > 2.4f)
                continue;
            GameObject shape = new GameObject(f.name);
            shape.layer = SeenLayer;
            shape.transform.SetPositionAndRotation(f.transform.position, f.transform.rotation);
            shape.transform.localScale = f.transform.lossyScale;
            shape.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
            shapes.Add(shape);
        }
        Physics.SyncTransforms();
        try
        {
            int solid = ~(1 << SeenLayer);
            bool[,] free = new bool[W, H], reached = new bool[W, H];
            for (int i = 0; i < W; i++)
                for (int j = 0; j < H; j++)
                {
                    Vector3 p = new Vector3(MinX + i * Step, 0.06f, MinZ + j * Step);
                    free[i, j] = !Physics.CheckCapsule(room.ToWorld(p + Vector3.up * (r + skin)), room.ToWorld(p + Vector3.up * Mathf.Max(r + skin, tall - r)), r + skin * 0.9f, solid, QueryTriggerInteraction.Ignore);
                }

            float[] start = Numbers(a["from"]);
            Queue<Vector2Int> queue = new Queue<Vector2Int>();
            Vector2Int s = new Vector2Int(Mathf.RoundToInt((start[0] - MinX) / Step), Mathf.RoundToInt((start[1] - MinZ) / Step));
            if (!free[s.x, s.y])
                Say("! the start place itself is not free");
            reached[s.x, s.y] = true;
            queue.Enqueue(s);
            while (queue.Count > 0)
            {
                Vector2Int c = queue.Dequeue();
                foreach (Vector2Int d in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right })
                {
                    Vector2Int n = c + d;
                    if (n.x < 0 || n.y < 0 || n.x >= W || n.y >= H || reached[n.x, n.y] || !free[n.x, n.y])
                        continue;
                    reached[n.x, n.y] = true;
                    queue.Enqueue(n);
                }
            }

            Texture2D picture = new Texture2D(W * 6, H * 6, TextureFormat.RGB24, false);
            Dictionary<string, int> touched = new Dictionary<string, int>();
            int inRoom = 0, lost = 0, bad = 0;
            for (int i = 0; i < W; i++)
                for (int j = 0; j < H; j++)
                {
                    float x = MinX + i * Step, z = MinZ + j * Step;
                    bool isInside = x > -5f && x < 6f && z > -4f && z < 4.1f;
                    Color colour = free[i, j] ? (reached[i, j] ? new Color(0.45f, 0.75f, 0.45f) : new Color(0.9f, 0.8f, 0.2f)) : new Color(0.2f, 0.2f, 0.22f);
                    if (isInside && reached[i, j])
                        inRoom++;
                    if (isInside && free[i, j] && !reached[i, j])
                        lost++;
                    if (reached[i, j])
                    {
                        Collider[] close = Physics.OverlapSphere(room.ToWorld(new Vector3(x, eyeHeight, z)), eyeRadius, 1 << SeenLayer);
                        if (close.Length > 0)
                        {
                            bad++;
                            colour = Color.red;
                            foreach (Collider c in close)
                                touched[c.name] = touched.TryGetValue(c.name, out int k) ? k + 1 : 1;
                        }
                    }
                    for (int px = 0; px < 36; px++)
                        picture.SetPixel(i * 6 + px % 6, j * 6 + px / 6, colour);
                }
            picture.Apply();
            WritePhoto(a["name"], picture);
            Say("walk " + a["name"] + ": inside he reaches " + (inRoom * Step * Step).ToString("F1") + " m2, free but closed " + (lost * Step * Step).ToString("F1") + " m2, eyes too close in " + bad + " places" +
                (touched.Count > 0 ? ": " + string.Join(", ", touched.OrderByDescending(k => k.Value).Take(12).Select(k => k.Key + " " + k.Value)) : ""));
        }
        finally
        {
            foreach (GameObject shape in shapes)
                Object.DestroyImmediate(shape);
        }
    }

    // A body like the player's walks from point to point (way=x,z;x,z;...) and
    // opens the doors it meets as the player does: by a ray from the eyes.
    private static void StrollTest(Dictionary<string, string> a)
    {
        const float Dt = 0.02f, Speed = 4f;
        Room room = ReadRoom(House());
        float[][] way = a["way"].Split(';').Select(Numbers).ToArray();
        GameObject man = new GameObject("_Man");
        bool sync = Physics.autoSyncTransforms;
        Physics.autoSyncTransforms = true;
        try
        {
            man.transform.position = room.ToWorld(new Vector3(way[0][0], 1.1f, way[0][1]));
            CharacterController body = man.AddComponent<CharacterController>();
            body.height = 2f;
            body.radius = 0.5f;
            body.skinWidth = 0.08f;
            body.stepOffset = 0.3f;
            Door[] doors = Object.FindObjectsOfType<Door>();
            StringBuilder log = new StringBuilder();
            for (int i = 1; i < way.Length; i++)
            {
                Vector3 goal = new Vector3(way[i][0], 0f, way[i][1]);
                float time = 0f;
                Vector3 here = room.ToLocal(man.transform.position);
                while (true)
                {
                    here = room.ToLocal(man.transform.position);
                    Vector3 to = new Vector3(goal.x - here.x, 0f, goal.z - here.z);
                    if (to.magnitude < 0.08f || time > 6f)
                        break;
                    time += Dt;
                    Vector3 ahead = room.rotation * to.normalized;
                    if (Physics.Raycast(man.transform.position + Vector3.up * 0.75f, ahead, out RaycastHit hit, 1.2f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        Door d = hit.collider.GetComponentInParent<Door>();
                        if (d != null && !d.IsOpen && d.CanUse)
                        {
                            d.Use(man.transform);
                            log.Append(" [opens " + d.name + " at " + V(here) + "]");
                        }
                    }
                    foreach (Door d in doors)
                        d.Advance(Dt);
                    body.Move(ahead * Mathf.Min(Speed * Dt, to.magnitude) + Vector3.down * 0.1f);
                }
                log.Append(time > 6f ? " STUCK at " + V(here) + " on the way to " + way[i][0] + "," + way[i][1] : " ok " + time.ToString("F1") + "s");
                if (time > 6f)
                    break;
            }
            foreach (Door d in doors)                       // and closed behind him
            {
                if (d.IsOpen)
                    d.Use(man.transform);
                for (int k = 0; k < 100; k++)
                    d.Advance(Dt);
                log.Append(" | " + d.name + (d.IsOpen ? " open" : " closed") + ", leaf at " + d.leaf.localEulerAngles.y.ToString("F0") + ", solid " + !d.leafCollider.isTrigger);
            }
            Say("stroll:" + log);
        }
        finally
        {
            Physics.autoSyncTransforms = sync;
            Object.DestroyImmediate(man);
        }
    }

    // Back to the scene of the game that was open before.
    private static void OpenGameScene()
    {
        string path = SessionState.GetString(SceneKey, "");
        if (EditorSceneManager.GetActiveScene().path != "" || path == "")
        {
            Say("! game: nothing to go back to");
            return;
        }
        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        Say("opened " + path);
    }

    // A box collider by the size of the model on one object of the open scene
    // (path=Main_meadow/ladder). Cmd+Z takes it back; saving stays with the user.
    private static void FitBox(Dictionary<string, string> a)
    {
        GameObject go = GameObject.Find(a["path"]);
        MeshFilter[] models = go != null ? go.GetComponentsInChildren<MeshFilter>() : new MeshFilter[0];
        if (models.Length == 0)
        {
            Say("! nothing with a model at " + a["path"]);
            return;
        }
        if (go.GetComponentInChildren<Collider>() != null)
        {
            Say("! " + a["path"] + " has a collider already");
            return;
        }
        foreach (MeshFilter f in models)
        {
            BoxCollider box = Undo.AddComponent<BoxCollider>(f.gameObject);
            box.center = f.sharedMesh.bounds.center;
            box.size = f.sharedMesh.bounds.size;
            Vector3 size = Vector3.Scale(box.size, f.transform.lossyScale);
            Say("collider on " + f.name + ": " + V(size) + " m");
        }
        EditorSceneManager.MarkSceneDirty(go.scene);
    }

    // ---------------------------------------------------------------
    // The player: the click and the point (PlayerInteraction), and a camera
    // that sees from 0.1 m. With 0.3 m the corners of the picture began 0.44 m
    // away - a shelf in front of the eyes disappeared. Saving stays with the user.
    // ---------------------------------------------------------------
    [MenuItem("Tools/Hut/3. Set Up Player (click, point, near camera)")]
    private static void SetUpPlayer()
    {
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        Camera eyes = player != null ? player.GetComponentInChildren<Camera>() : null;
        if (eyes == null)
        {
            Say("! no player with a camera in the open scene");
            Debug.LogWarning("[Hut] no player with a camera in the open scene");
            return;
        }
        if (player.GetComponent<PlayerInteraction>() == null)
            Undo.AddComponent<PlayerInteraction>(player.gameObject);
        float before = eyes.nearClipPlane;
        Undo.RecordObject(eyes, "Near camera");
        eyes.nearClipPlane = 0.1f;
        if (PrefabUtility.IsPartOfPrefabInstance(eyes))
            PrefabUtility.RecordPrefabInstancePropertyModifications(eyes);
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        Say("player " + player.name + ": PlayerInteraction is on, camera " + eyes.name + " near " + before + " -> 0.1 (not saved yet)");
        Debug.Log("[Hut] player " + player.name + ": PlayerInteraction is on, camera near " + before + " -> 0.1. Save the scene (Cmd+S).");
    }

    // ---------------------------------------------------------------
    // Light: save=1 stays in the hut, else only for the photos.
    // ---------------------------------------------------------------
    private static void BuildLight(Dictionary<string, string> a)
    {
        bool keep = Text(a, "save", "") == "1";
        Transform parent = keep ? Interior() : Work();
        Transform old = parent.Find(a["name"]);
        if (old != null)
            Object.DestroyImmediate(old.gameObject);
        Light light = new GameObject(a["name"]).AddComponent<Light>();
        light.transform.SetParent(parent, false);
        light.transform.position = ReadRoom(House()).ToWorld(Point(a["at"]));
        light.type = LightType.Point;
        light.range = Number(a, "range", 6f);
        light.intensity = Number(a, "power", 1f);
        if (a.ContainsKey("color"))
        {
            float[] c = Numbers(a["color"]);
            light.color = new Color(c[0], c[1], c[2]);
        }
        light.shadows = Text(a, "shadows", "") == "1" ? LightShadows.Soft : LightShadows.None;
        Say("light " + a["name"]);
    }

    private static void SetAmbient(Dictionary<string, string> a)
    {
        float[] c = Numbers(a["color"]);
        RenderSettings.ambientLight = new Color(c[0], c[1], c[2]);
        foreach (Light l in Work().GetComponentsInChildren<Light>(true))
            if (l.type == LightType.Directional)
                l.intensity = Number(a, "sun", 0.8f);
        Say("ambient set");
    }

    // ---------------------------------------------------------------
    // Photos.
    // ---------------------------------------------------------------
    private static void Photo(Dictionary<string, string> a)
    {
        Room room = ReadRoom(House());
        Quaternion look = room.rotation * Quaternion.Euler(Number(a, "pitch", 0f), Number(a, "yaw", 0f), 0f);
        Texture2D shot = Render(room.ToWorld(Point(a["at"])), look, Number(a, "fov", 70f), (int)Number(a, "w", 1280f), (int)Number(a, "h", 800f), Number(a, "near", 0.05f));
        WritePhoto(a["name"], shot);
    }

    private static Texture2D Render(Vector3 position, Quaternion rotation, float fov, int width, int height, float near)
    {
        GameObject go = new GameObject("_Camera");
        RenderTexture target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        target.antiAliasing = 4;
        RenderTexture before = RenderTexture.active;
        try
        {
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.transform.SetPositionAndRotation(position, rotation);
            camera.fieldOfView = fov;
            camera.nearClipPlane = near;
            camera.farClipPlane = Mathf.Max(200f, near * 4000f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.68f, 0.74f);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            Texture2D shot = new Texture2D(width, height, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            shot.Apply();
            camera.targetTexture = null;
            return shot;
        }
        finally
        {
            RenderTexture.active = before;
            target.Release();
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(go);
        }
    }

    private static void WritePhoto(string name, Texture2D picture)
    {
        string folder = Path.Combine(Exchange, "shots");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), picture.EncodeToJPG(88));
        Object.DestroyImmediate(picture);
        Say("photo " + name);
    }

    // How tall the player is next to the hut. Reads only, changes nothing.
    private static void MeasurePlayer()
    {
        Say("scene " + EditorSceneManager.GetActiveScene().name + ", changed " + EditorSceneManager.GetActiveScene().isDirty);
        foreach (CharacterController c in Object.FindObjectsOfType<CharacterController>())
            Say("player " + c.name + ": height " + (c.height * c.transform.lossyScale.y).ToString("F2") + " m, radius " + (c.radius * c.transform.lossyScale.x).ToString("F2") +
                ", skin " + c.skinWidth.ToString("F3") + ", step " + c.stepOffset.ToString("F2") + ", slope " + c.slopeLimit.ToString("F0") + ", middle " + V(c.bounds.center) + ", bottom " + c.bounds.min.y.ToString("F2") + ", top " + c.bounds.max.y.ToString("F2"));
        foreach (Camera c in Object.FindObjectsOfType<Camera>())
            Say("camera " + c.name + ": at " + V(c.transform.position) + ", fov " + c.fieldOfView + ", near " + c.nearClipPlane);
        foreach (GameObject go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            Transform floor = FindDeep(go.transform, "Rectangle001");
            if (floor == null || FindDeep(go.transform, "PivotDoor002") == null)
                continue;
            Say("hut " + go.name + ": floor " + floor.GetComponent<Renderer>().bounds.max.y.ToString("F2") + ", scale " + go.transform.lossyScale.x.ToString("F4") + ", prefab " + PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go));
            foreach (PropertyModification m in PrefabUtility.GetPropertyModifications(go).Take(12))
                Say("   override " + m.propertyPath + " = " + m.value);
            foreach (string part in new[] { "FixedWindow01", "FixedWindow003", "FixedWindow008" })
            {
                Transform w = FindDeep(go.transform, part);
                if (w != null)
                    Say("   " + part + ": " + string.Join(", ", w.GetComponent<Renderer>().sharedMaterials.Select(m => m == null ? "NONE" : m.name + " (" + AssetDatabase.GetAssetPath(m) + ", queue " + m.renderQueue + (m.HasProperty("_BaseColor") ? ", colour " + m.GetColor("_BaseColor") : "") + ")")));
            }
        }
        BearVision vision = Object.FindObjectOfType<BearVision>();
        PlayerSightOfBear sight = Object.FindObjectOfType<PlayerSightOfBear>();
        Say("bear sees through layers not in " + (vision != null ? vision.blockingLayers.value.ToString() : "-") + ", player's sight " + (sight != null ? sight.blockingLayers.value.ToString() : "-") + ", Foliage layer " + LayerMask.NameToLayer("Foliage"));
        foreach (GameObject go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (FindDeep(go.transform, "Rectangle001") == null || FindDeep(go.transform, "PivotDoor002") == null)
                continue;
            Room room = ReadRoom(go.transform);
            int mesh = 0, all = 0;
            for (float x = -4.5f; x < 6f; x += 0.5f)
                for (float z = -3.5f; z < 4f; z += 0.5f, all++)
                    if (NavMesh.SamplePosition(room.ToWorld(new Vector3(x, 0f, z)), out NavMeshHit hit, 0.35f, NavMesh.AllAreas))
                        mesh++;
            Say("NavMesh inside the hut: " + mesh + " of " + all + " places");
        }
        UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp = UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
        if (urp != null)
            Say("URP " + urp.name + ": opaque texture " + urp.supportsCameraOpaqueTexture + ", depth texture " + urp.supportsCameraDepthTexture);
    }

    private static void Stats()
    {
        Transform root = Interior();
        Say("interior: " + root.childCount + " things, " + Triangles(root.gameObject) + " triangles, " +
            root.GetComponentsInChildren<Renderer>(false).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().Count() + " materials");
        foreach (Transform child in root)
            Say("  " + child.name + " at " + V(child.localPosition) + ", " + Triangles(child.gameObject) + " triangles");
    }

    // ---------------------------------------------------------------
    // Save: the furniture - its own prefab; the hut gets it as one child.
    // ---------------------------------------------------------------
    private static void SaveInterior(float hideBeyond, string collidersOff)
    {
        MakeFolder(Generated);
        Transform interior = Interior();
        Transform house = House();
        Vector3 position = house.InverseTransformPoint(interior.position);
        Quaternion rotation = Quaternion.Inverse(house.rotation) * interior.rotation;
        float scale = 1f / house.lossyScale.x;

        // Farther than hideBeyond m nothing of it is drawn: a LOD Group with one
        // level (Unity counts the share of the screen height, camera 60 deg).
        LODGroup lod = interior.GetComponent<LODGroup>();
        if (lod == null)
            lod = interior.gameObject.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(0.5f, interior.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && r.GetComponentInParent<Door>() == null && !SeenFromAfar(r)).ToArray()) });
        lod.RecalculateBounds();
        float share = Mathf.Clamp(lod.size / (2f * hideBeyond * Mathf.Tan(30f * Mathf.Deg2Rad)), 0.01f, 0.95f);
        lod.SetLODs(new[] { new LOD(share, lod.GetLODs()[0].renderers) });
        Say("hidden farther than " + hideBeyond + " m (LOD Group, " + (share * 100f).ToString("F0") + "% of the screen, size " + lod.size.ToString("F1") + ")");

        PrefabUtility.SaveAsPrefabAsset(interior.gameObject, InteriorPath, out bool saved);
        Say("furniture saved: " + saved + " " + InteriorPath);
        if (!saved)
            return;

        GameObject root = PrefabUtility.LoadPrefabContents(HousePath);
        try
        {
            HideOldParts(root.transform, false);
            if (interior.GetComponentInChildren<Door>() != null)
                HideParts(root.transform, OldDoors, false);
            foreach (string name in collidersOff.Split(',').Select(n => n.Trim()).Where(n => n != ""))
            {
                Transform t = FindDeep(root.transform, name);
                if (t == null)
                    Say("! no part " + name);
                else
                    foreach (Collider c in t.GetComponents<Collider>())
                        c.enabled = false;
            }
            Transform child = root.transform.Find(RootName);
            if (child == null)
            {
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(InteriorPath);
                child = ((GameObject)PrefabUtility.InstantiatePrefab(asset, root.transform)).transform;
                child.name = RootName;
            }
            child.localPosition = position;
            child.localRotation = rotation;
            child.localScale = Vector3.one * scale;
            PrefabUtility.SaveAsPrefabAsset(root, HousePath, out bool ok);
            Say("hut prefab saved: " + ok);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        HideTwin();
        AssetDatabase.SaveAssets();
    }

    // The glass and the curtains behind it stay at any distance: without them the windows turned into holes 35 m away.
    private static bool SeenFromAfar(Renderer r)
    {
        return r.name.StartsWith("Glass_") || r.name.StartsWith("Curtain_") || r.name.StartsWith("Rod_");
    }

    // windows - takes them out of the LOD Group of the saved furniture, nothing else changes.
    private static void WindowsFromAfar()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(InteriorPath);
        try
        {
            LODGroup lod = root.GetComponent<LODGroup>();
            LOD[] levels = lod.GetLODs();
            int before = levels[0].renderers.Length;
            levels[0].renderers = levels[0].renderers.Where(r => r != null && !SeenFromAfar(r)).ToArray();
            lod.SetLODs(levels);
            PrefabUtility.SaveAsPrefabAsset(root, InteriorPath, out bool ok);
            Say("windows stay at any distance: " + ok + ", hidden far away " + before + " -> " + levels[0].renderers.Length + " parts");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        foreach (LODGroup lod in UnityEngine.Object.FindObjectsOfType<LODGroup>(true).Where(l => l.name == RootName))
        {
            Renderer[] parts = lod.GetLODs()[0].renderers;
            Say("in the scene: " + parts.Length + " parts, windows among them " + parts.Count(r => r != null && SeenFromAfar(r)) + ", triangles of the windows " + lod.GetComponentsInChildren<Renderer>(false).Where(SeenFromAfar).Sum(r => Triangles(r.gameObject)));
        }
    }

    // The hut prefab has the saved furniture inside; while new furniture is built
    // in the work scene, the saved one must not stand in the same place.
    private static void HideTwin()
    {
        Transform twin = House().Find(RootName);
        if (twin != null)
            twin.gameObject.SetActive(false);
    }

    // ---------------------------------------------------------------
    // Small helpers. Arguments: "name=Bed | at=1,0,2 | yaw=90".
    // ---------------------------------------------------------------
    private static Dictionary<string, string> Arguments(string text)
    {
        Dictionary<string, string> result = new Dictionary<string, string>();
        foreach (string piece in text.Split('|'))
        {
            int equals = piece.IndexOf('=');
            if (equals > 0)
                result[piece.Substring(0, equals).Trim()] = piece.Substring(equals + 1).Trim();
        }
        return result;
    }

    // Only inside HumanMakes: "." = Hut_Interior, "../x" = a neighbour folder.
    private static string SafePath(string path)
    {
        if (path == "" || path == ".")
            return Folder;
        string full = path.StartsWith("../") ? HumanMakes + "/" + path.Substring(3) : Folder + "/" + path;
        if (full.Contains(".."))
            throw new Exception("path outside HumanMakes: " + path);
        return full;
    }

    private static void MakeFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;
        string parent = path.Substring(0, path.LastIndexOf('/'));
        MakeFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
    }

    private static string Text(Dictionary<string, string> a, string key, string otherwise)
    {
        return a.TryGetValue(key, out string value) ? value : otherwise;
    }

    private static float Number(Dictionary<string, string> a, string key, float otherwise)
    {
        return a.TryGetValue(key, out string value) ? float.Parse(value, CultureInfo.InvariantCulture) : otherwise;
    }

    private static float[] Numbers(string text)
    {
        return text.Split(',').Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
    }

    private static Vector3 Point(string text)
    {
        float[] n = Numbers(text);
        return new Vector3(n[0], n[1], n[2]);
    }

    private static string V(Vector3 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F2}, {1:F2}, {2:F2})", v.x, v.y, v.z);
    }

    private static void Say(string text)
    {
        report.AppendLine(text);
    }

    private static void WriteReport(string id)
    {
        Directory.CreateDirectory(Exchange);
        File.WriteAllText(Path.Combine(Exchange, "report_" + id + ".txt"), report.ToString());
    }
}
