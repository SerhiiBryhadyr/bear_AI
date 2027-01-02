using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

// =====================================================================
// FlashlightSetup (30.12) - makes the flashlight for the hand and gives it to the player.
// Editor only. Commands come through HutInteriorBuilder.
//
//   flashlight_info     what the render pipeline allows: lights, shadows, cookies (reads only)
//   flashlight_make     textures, materials, meshes and the prefab in HumanMakes/Flashlight_Hand
//                       (from ~/Library/Logs/Unity/Hut: tex/Flashlight_*.png, map/fl_*.txt)
//   flashlight_give     puts it under the camera of the player and adds PlayerHands (slot 1);
//                       the same - Tools > Player > Give the Flashlight
//   flashlight_tune     key= scale=x,y,z pos=x,y,z rot=x,y,z shift=x,y,z range= wide= inner= far= bright= cookie=0|1 - changes the prefab, the player keeps it
//   flashlight_photo    name= at=x,h,z yaw= pitch= [on=1] [none=1] [cookie=name of tex/*.png] - what the player sees with it, light of the open scene
//   flashlight_cost     at=x,h,z yaw= pitch= [frames=25] [nocookie=1] [rounds=8] - time of a frame without it, with light, with light and shadows
// =====================================================================
public static class FlashlightSetup
{
    private const string Folder = "Assets/BaseFolder/HumanMakes/Flashlight_Hand";
    private const string PrefabPath = Folder + "/Flashlight.prefab";

    private static Action<string> say = s => Debug.Log("[Flashlight] " + s);

    private static string Exchange => Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut");

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "flashlight_info": Info(); return true;
            case "flashlight_make": Make(); return true;
            case "flashlight_give": Give(); return true;
            case "flashlight_tune": Tune(a); return true;
            case "flashlight_photo": Photo(a); return true;
            case "flashlight_soft": Soft(a); return true;
            case "flashlight_walk": Walk(a); return true;
            case "flashlight_cost": TryAtlas(a, () => Cost(a)); return true;
        }
        return false;
    }

    private static void Info()
    {
        UniversalRenderPipelineAsset p = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        SerializedObject s = new SerializedObject(p);
        say("asset " + AssetDatabase.GetAssetPath(p));
        SerializedProperty q = s.GetIterator();
        while (q.NextVisible(true))
            if (q.propertyType == SerializedPropertyType.Integer || q.propertyType == SerializedPropertyType.Boolean || q.propertyType == SerializedPropertyType.Float || q.propertyType == SerializedPropertyType.Enum)
                say("   " + q.propertyPath + " = " + (q.propertyType == SerializedPropertyType.Boolean ? q.boolValue.ToString() : q.propertyType == SerializedPropertyType.Float ? q.floatValue.ToString(CultureInfo.InvariantCulture) : q.intValue.ToString()));
        SerializedProperty list = s.FindProperty("m_RendererDataList");
        for (int i = 0; i < list.arraySize; i++)
        {
            Object data = list.GetArrayElementAtIndex(i).objectReferenceValue;
            if (data == null)
                continue;
            SerializedProperty mode = new SerializedObject(data).FindProperty("m_RenderingMode");
            say("renderer " + data.name + ", mode " + (mode != null ? mode.intValue.ToString() : "?") + " (0 forward, 1 deferred, 2 forward+)");
        }
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        if (player == null)
            return;
        Camera eyes = player.GetComponentInChildren<Camera>();
        say("player " + player.name + ", prefab " + PrefabUtility.IsPartOfPrefabInstance(player) + ", components " + string.Join(", ", player.GetComponents<Component>().Select(c => c.GetType().Name)));
        say("camera " + eyes.name + " under " + eyes.transform.parent.name + ", near " + eyes.nearClipPlane + ", fov " + eyes.fieldOfView + ", scale " + eyes.transform.lossyScale.ToString("F3") + ", local " + eyes.transform.localPosition.ToString("F3") + ", children " + string.Join(", ", eyes.transform.Cast<Transform>().Select(t => t.name)));
        foreach (Light l in Object.FindObjectsOfType<Light>(true).Where(l => l.type == LightType.Directional))
            say("sun " + l.name + ", active " + l.isActiveAndEnabled + ", intensity " + l.intensity + ", colour " + l.color);
        say("ambient " + RenderSettings.ambientMode + " " + RenderSettings.ambientSkyColor + ", fog " + RenderSettings.fog);
    }

    // ---------------------------------------------------------------
    // The prefab: root = the grip (z - where it shines, y - the button), model, light.
    // ---------------------------------------------------------------
    private static void Make()
    {
        foreach (string f in new[] { Folder, Folder + "/Textures", Folder + "/Materials", Folder + "/Meshes" })
            if (!AssetDatabase.IsValidFolder(f))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(f), Path.GetFileName(f));

        Texture2D colour = Picture("Flashlight_Color", 2048, true, false), bumps = Picture("Flashlight_Normal", 2048, false, true),
                  mask = Picture("Flashlight_Mask", 1024, false, false), spot = Picture("Flashlight_Spot", 512, true, false);

        Material body = Lit("Flashlight_Body", m =>
        {
            m.SetTexture("_BaseMap", colour);
            m.SetTexture("_BumpMap", bumps);
            m.EnableKeyword("_NORMALMAP");
            m.SetTexture("_MetallicGlossMap", mask);          // R metallic, G AO, A smoothness
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetTexture("_OcclusionMap", mask);
            m.EnableKeyword("_OCCLUSIONMAP");
            m.SetFloat("_Smoothness", 1f);
            // At night the metal in the hand would be a black spot: a trace of its own colour.
            m.SetTexture("_EmissionMap", colour);
            m.SetColor("_EmissionColor", new Color(0.6f, 0.65f, 0.75f) * 0.2f);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        });
        Material glass = Lit("Flashlight_Glass", m =>
        {
            m.SetColor("_BaseColor", new Color(0.75f, 0.76f, 0.72f, 0.16f));
            m.SetFloat("_Smoothness", 0.92f);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        });
        Material off = Lit("Flashlight_Bulb_Off", m =>
        {
            m.SetColor("_BaseColor", new Color(0.62f, 0.60f, 0.52f));
            m.SetFloat("_Smoothness", 0.85f);
        });
        Material on = Lit("Flashlight_Bulb_On", m =>
        {
            m.SetColor("_BaseColor", Color.white);
            m.SetColor("_EmissionColor", new Color(1f, 0.82f, 0.55f) * 6f);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        });

        GameObject root = new GameObject("Flashlight");
        try
        {
            Part(root, "Body", "fl_body", body);
            Part(root, "Glass", "fl_glass", glass);
            Renderer bulb = Part(root, "Bulb", "fl_bulb", off);

            GameObject lamp = new GameObject("Beam");
            lamp.transform.SetParent(root.transform, false);
            lamp.transform.localPosition = new Vector3(0f, 0f, 0.17f);
            Light light = lamp.AddComponent<Light>();
            light.type = LightType.Spot;
            light.range = 45f;                                  // 30.12 evening: changed in the prefab, flashlight_tune
            light.spotAngle = 66f;                              // wide and soft: the ground near the feet does not burn out
            light.innerSpotAngle = 12f;
            light.color = new Color(1f, 0.94f, 0.83f);          // an old bulb; the night adds its own warmth to it
            light.cookie = spot;
            light.shadows = LightShadows.Hard;                  // the project has no soft shadows
            light.shadowNearPlane = 0.25f;
            light.shadowBias = 0.05f;
            light.shadowNormalBias = 0.4f;
            light.enabled = false;

            Flashlight f = root.AddComponent<Flashlight>();
            root.transform.localScale = new Vector3(1.8f, 1.8f, 1.2f);  // near the eyes a real size looks like a thin stick
            f.heldPosition = new Vector3(0.33f, -0.24f, 0.40f);         // the lower right corner, half of it is seen
            f.heldRotation = new Vector3(-10f, -13f, 0f);
            f.hiddenShift = new Vector3(0.03f, -0.34f, -0.08f);
            f.beam = light;
            f.bulb = bulb;
            f.bulbOff = off;
            f.bulbOn = on;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
        say("prefab " + PrefabPath);
    }

    private static Texture2D Picture(string name, int max, bool srgb, bool normal)
    {
        string path = Folder + "/Textures/" + name + ".png";
        File.Copy(Path.Combine(Exchange, "tex", name + ".png"), path, true);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        TextureImporter i = (TextureImporter)AssetImporter.GetAtPath(path);
        i.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        i.sRGBTexture = srgb && !normal;
        i.maxTextureSize = max;
        i.wrapMode = name.EndsWith("Spot") ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        i.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Material Lit(string name, Action<Material> set)
    {
        string path = Folder + "/Materials/" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool made = m == null;
        if (made)
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        set(m);
        if (made)
            AssetDatabase.CreateAsset(m, path);
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Renderer Part(GameObject root, string name, string file, Material material)
    {
        List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> tri = new List<int>();
        foreach (string line in File.ReadAllLines(Path.Combine(Exchange, "map", file + ".txt")))
        {
            string[] p = line.Split(' ');
            if (p[0] == "v")
            {
                float[] e = p.Skip(1).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                v.Add(new Vector3(e[0], e[1], e[2]));
                n.Add(new Vector3(e[3], e[4], e[5]));
                uv.Add(new Vector2(e[6], e[7]));
            }
            else if (p[0] == "t")
                tri.AddRange(p.Skip(1).Select(x => int.Parse(x, CultureInfo.InvariantCulture)));
        }
        string path = Folder + "/Meshes/Flashlight_" + name + ".asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool made = mesh == null;
        if (made)
            mesh = new Mesh();
        mesh.Clear();
        mesh.name = "Flashlight_" + name;
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        if (made)
            AssetDatabase.CreateAsset(mesh, path);
        EditorUtility.SetDirty(mesh);

        GameObject go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;            // it must not cover its own light
        return r;
    }

    // ---------------------------------------------------------------
    // To the player in the open scene. Cmd+Z takes it back; saving stays with the user.
    // ---------------------------------------------------------------
    [MenuItem("Tools/Player/Give the Flashlight")]
    private static void Give()
    {
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Camera eyes = player != null ? player.GetComponentInChildren<Camera>() : null;
        if (eyes == null || prefab == null)
        {
            say("! no player with a camera or no prefab");
            return;
        }
        Flashlight f = eyes.GetComponentInChildren<Flashlight>(true);
        if (f == null)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, eyes.transform);
            Undo.RegisterCreatedObjectUndo(go, "Flashlight");
            f = go.GetComponent<Flashlight>();
        }
        f.transform.localPosition = f.heldPosition;
        f.transform.localRotation = Quaternion.Euler(f.heldRotation);
        Undo.RecordObject(f.gameObject, "Flashlight");
        f.gameObject.SetActive(false);                          // PlayerHands shows it

        PlayerHands hands = player.GetComponent<PlayerHands>();
        if (hands == null)
            hands = Undo.AddComponent<PlayerHands>(player.gameObject);
        Undo.RecordObject(hands, "Flashlight");
        if (!hands.slots.Contains(f))
            hands.slots = hands.slots.Where(s => s != null).Append(f).ToArray();
        EditorUtility.SetDirty(hands);
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        say("given to " + player.name + " under " + eyes.name + ", slots " + hands.slots.Length + " (not saved yet)");
    }

    // Changes the prefab in its place, so the flashlight of the player and his slot stay.
    private static void Tune(Dictionary<string, string> a)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Flashlight f = root.GetComponent<Flashlight>();
            if (a.ContainsKey("key"))
                f.lightKey = (KeyCode)Enum.Parse(typeof(KeyCode), a["key"]);
            if (a.ContainsKey("scale"))
                root.transform.localScale = Three(a["scale"]);
            if (a.ContainsKey("pos"))
                f.heldPosition = Three(a["pos"]);
            if (a.ContainsKey("rot"))
                f.heldRotation = Three(a["rot"]);
            if (a.ContainsKey("shift"))
                f.hiddenShift = Three(a["shift"]);
            if (a.ContainsKey("range"))
                f.beam.range = float.Parse(a["range"], CultureInfo.InvariantCulture);
            if (a.ContainsKey("wide"))
                f.beam.spotAngle = float.Parse(a["wide"], CultureInfo.InvariantCulture);
            if (a.ContainsKey("inner"))
                f.beam.innerSpotAngle = float.Parse(a["inner"], CultureInfo.InvariantCulture);
            if (a.ContainsKey("far"))
                f.furthest = float.Parse(a["far"], CultureInfo.InvariantCulture);
            if (a.ContainsKey("bright"))
                f.brightness = float.Parse(a["bright"], CultureInfo.InvariantCulture);
            // The picture in the beam (Light > Cookie) costs 9-11 % of a frame, the shadows only 2-3 %: measured 30.12.
            if (a.ContainsKey("cookie"))
                f.beam.cookie = a["cookie"] == "0" ? null : Picture("Flashlight_Spot", 512, true, false);     // a fresh copy from tex/Flashlight_Spot.png
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        PlayerController player = Object.FindObjectOfType<PlayerController>();
        PlayerHands hands = player != null ? player.GetComponent<PlayerHands>() : null;
        Flashlight his = hands != null ? hands.slots.OfType<Flashlight>().FirstOrDefault() : null;
        if (his == null)
        {
            say("! the prefab is changed, but the player has no flashlight: flashlight_give");
            return;
        }
        say("the flashlight of " + player.name + ": key " + his.lightKey + ", scale " + his.transform.localScale.ToString("F2") + ", place " + his.heldPosition.ToString("F2") + ", turn " + his.heldRotation.ToString("F0") + ", shadows " + his.castShadows + ", bright " + his.brightness
            + " | beam " + his.beam.spotAngle + " / " + his.beam.innerSpotAngle + " degrees, range " + his.beam.range + " m, equally bright up to " + his.furthest + " m, picture in the beam " + (his.beam.cookie != null));
        foreach (PropertyModification m in PrefabUtility.GetPropertyModifications(his.gameObject).Where(m => !(m.target is Transform)))
            say("   changed in the scene by hand: " + m.propertyPath + " = " + m.value);
    }

    // flashlight_soft [set=field:number,...] [limit=2]: the new beam (1.01.2027) in the prefab and two lights for an object in the URP asset.
    private static void Soft(Dictionary<string, string> a)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Flashlight f = root.GetComponent<Flashlight>();
            SoftBeam soft = root.GetComponent<SoftBeam>();
            if (soft == null)
                soft = root.AddComponent<SoftBeam>();
            soft.wide = f.beam;
            soft.ringMaterial = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Materials/Flashlight_Bulb_Off.mat");
            f.softBeam = soft;
            if (a.ContainsKey("set"))
                foreach (string one in a["set"].Split(','))
                    typeof(SoftBeam).GetField(one.Split(':')[0].Trim()).SetValue(soft, float.Parse(one.Split(':')[1], CultureInfo.InvariantCulture));
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            say("beam children " + f.beam.transform.childCount + ", components " + string.Join(", ", f.beam.GetComponents<Component>().Select(c => c.GetType().Name)) + ", light layers " + f.beam.renderingLayerMask + ", mask " + f.beam.cullingMask);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            UniversalRenderPipelineAsset p = QualitySettings.GetRenderPipelineAssetAt(i) as UniversalRenderPipelineAsset;
            say("quality " + QualitySettings.names[i] + (i == QualitySettings.GetQualityLevel() ? " (now)" : "") + ": " + (p == null ? "no asset of its own" : AssetDatabase.GetAssetPath(p) + ", lights for an object " + p.maxAdditionalLightsCount + ", " + p.additionalLightsRenderingMode));
        }
        UniversalRenderPipelineAsset now = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (a.ContainsKey("limit"))
        {
            SerializedObject s = new SerializedObject(now);
            s.FindProperty("m_AdditionalLightsPerObjectLimit").intValue = int.Parse(a["limit"]);
            s.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(now);
            say("saved " + AssetDatabase.GetAssetPath(now) + ": lights for an object " + now.maxAdditionalLightsCount);
        }
        say("left over from the photos: " + Resources.FindObjectsOfTypeAll<Transform>().Count(t => t.name == "Beam_Ring" || t.name == "Beam_Middle" || t.name == "Mask" || t.name == "Ring" || t.name == "_FlashlightCamera"));
        Flashlight his = Object.FindObjectsOfType<Flashlight>(true).FirstOrDefault();
        say(his == null ? "! no flashlight in the scene" : "in the scene: " + his.name + ", soft " + (his.softBeam != null) + ", on " + his.useSoftBeam);
        foreach (Light l in Object.FindObjectsOfType<Light>(true).Where(l => l.type != LightType.Directional))
            say("   lamp " + string.Join("/", l.GetComponentsInParent<Transform>(true).Reverse().Select(t => t.name)) + ", " + l.type + ", active " + l.isActiveAndEnabled + ", range " + l.range + ", strength " + l.intensity + ", at " + l.transform.position.ToString("F0"));
    }

    // flashlight_walk at=x,1.83,z | way=x,z;x,z;... [speed=3]: he walks there with the light on. How much the strength of both lights jumps.
    private static void Walk(Dictionary<string, string> a)
    {
        Vector2[] way = a["way"].Split(';').Select(t => new Vector2(float.Parse(t.Split(',')[0], CultureInfo.InvariantCulture), float.Parse(t.Split(',')[1], CultureInfo.InvariantCulture))).ToArray();
        float speed = a.ContainsKey("speed") ? float.Parse(a["speed"], CultureInfo.InvariantCulture) : 3f;
        const float dt = 1f / 30f;
        System.Reflection.MethodInfo point = typeof(Flashlight).GetMethod("Point", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        WithCamera(a, (camera, f) =>
        {
            f.SetLight(true);
            List<float[]> log = new List<float[]>();
            System.Diagnostics.Stopwatch w = new System.Diagnostics.Stopwatch();
            float yaw = float.NaN, t = 0f;
            for (int i = 0; i + 1 < way.Length; i++)
            {
                float length = Vector2.Distance(way[i], way[i + 1]);
                for (float d = 0f; d < length; d += speed * dt, t += dt)
                {
                    Vector2 p = Vector2.Lerp(way[i], way[i + 1], d / length), to = way[i + 1] - way[i];
                    Vector3 at = new Vector3(p.x, 0f, p.y);
                    ScatterTerrain.SampleGround(at, out float ground, out _);
                    at.y = ground + 1.83f;
                    float want = Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg;
                    yaw = float.IsNaN(yaw) ? want : Mathf.MoveTowardsAngle(yaw, want, 120f * dt);
                    camera.transform.SetPositionAndRotation(at, Quaternion.Euler(4f + 2f * Mathf.Sin(t * 1.3f), yaw + 8f * Mathf.Sin(t * 0.7f), 0f));      // he looks around a little
                    w.Start();
                    point.Invoke(f, new object[] { t == 0f ? -1f : dt });
                    w.Stop();
                    log.Add(new[] { t, p.x, p.y, f.beam.intensity, f.useSoftBeam ? f.softBeam.Middle.intensity : 0f, f.useSoftBeam ? f.softBeam.WideFor : 0f, f.useSoftBeam ? f.softBeam.MiddleFor : 0f });
                }
            }
            File.WriteAllLines(Path.Combine(Exchange, "walk_" + a["name"] + ".csv"), log.Select(x => string.Join(";", x.Select(v => v.ToString("F2", CultureInfo.InvariantCulture)))));
            say("walk " + a["name"] + ": " + log.Count + " frames, rays and numbers " + (w.Elapsed.TotalMilliseconds / log.Count).ToString("F3", CultureInfo.InvariantCulture) + " ms a frame");
        });
    }

    private static Vector3 Three(string text)
    {
        float[] q = text.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        return new Vector3(q[0], q[1], q[2]);
    }

    // ---------------------------------------------------------------
    // What the player sees: a hidden camera like his, the flashlight in its place.
    // ---------------------------------------------------------------
    internal static void WithCamera(Dictionary<string, string> a, Action<Camera, Flashlight> work)
    {
        float[] at = a["at"].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        Func<string, float, float> number = (k, no) => a.ContainsKey(k) ? float.Parse(a[k], CultureInfo.InvariantCulture) : no;
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        Camera his = player.GetComponentInChildren<Camera>();
        GameObject go = new GameObject("_FlashlightCamera") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = new RenderTexture((int)number("w", 1280f), (int)number("h", 800f), 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
        GameObject held = null;
        Texture2D trial = null;
        try
        {
            Camera camera = go.AddComponent<Camera>();
            camera.CopyFrom(his);
            camera.targetTexture = target;
            UniversalAdditionalCameraData mine = camera.GetUniversalAdditionalCameraData(), from = his.GetUniversalAdditionalCameraData();
            mine.renderPostProcessing = from.renderPostProcessing;
            mine.volumeLayerMask = from.volumeLayerMask;
            Vector3 p = new Vector3(at[0], 0f, at[2]);
            ScatterTerrain.SampleGround(p, out float ground, out _);
            p.y = ground + at[1];
            camera.transform.SetPositionAndRotation(p, Quaternion.Euler(number("pitch", 8f), number("yaw", 0f), 0f));

            held = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), camera.transform);
            foreach (Transform t in held.GetComponentsInChildren<Transform>(true))
                t.gameObject.hideFlags = HideFlags.HideAndDontSave;
            Flashlight f = held.GetComponent<Flashlight>();
            if (a.ContainsKey("pos"))
            {
                float[] q = a["pos"].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                f.heldPosition = new Vector3(q[0], q[1], q[2]);
                f.heldRotation = new Vector3(q[3], q[4], q[5]);
            }
            f.transform.localPosition = f.heldPosition;
            f.transform.localRotation = Quaternion.Euler(f.heldRotation);
            if (a.ContainsKey("scale"))
                f.transform.localScale = Three(a["scale"]);
            f.beam.range = number("range", f.beam.range);
            f.brightness = number("bright", f.brightness);
            f.furthest = number("far", f.furthest);
            f.beam.spotAngle = number("wide", f.beam.spotAngle);
            f.beam.innerSpotAngle = number("inner", f.beam.innerSpotAngle);
            f.useSoftBeam = !a.ContainsKey("old") && !a.ContainsKey("nocookie") && !a.ContainsKey("cookie");      // old=1 - the beam with spots
            if (a.ContainsKey("soft"))                              // soft=wideAngle:55,middleBrightness:3 - to try other numbers
                foreach (string one in a["soft"].Split(','))
                    typeof(SoftBeam).GetField(one.Split(':')[0].Trim()).SetValue(f.softBeam, float.Parse(one.Split(':')[1], CultureInfo.InvariantCulture));
            if (a.ContainsKey("nocookie"))
                f.beam.cookie = null;
            if (a.ContainsKey("cookie"))                            // tex/<name>.png to try, the prefab stays as it is
            {
                trial = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                trial.LoadImage(File.ReadAllBytes(Path.Combine(Exchange, "tex", a["cookie"] + ".png")));
                f.beam.cookie = trial;
            }
            work(camera, f);
        }
        finally
        {
            if (held != null && held.GetComponent<SoftBeam>() != null)
                held.GetComponent<SoftBeam>().Clear();
            if (held != null)
                Object.DestroyImmediate(held);
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(target);
            if (trial != null)
                Object.DestroyImmediate(trial);
        }
    }

    private static void Photo(Dictionary<string, string> a)
    {
        WithCamera(a, (camera, f) =>
        {
            f.castShadows = !a.ContainsKey("noshadow");
            f.SetLight(a.ContainsKey("on"));
            f.gameObject.SetActive(!a.ContainsKey("none"));
            camera.Render();
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = camera.targetTexture;
            Texture2D picture = new Texture2D(camera.targetTexture.width, camera.targetTexture.height, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, picture.width, picture.height), 0, 0);
            picture.Apply();
            RenderTexture.active = before;
            File.WriteAllBytes(Path.Combine(Exchange, "shots", a["name"] + ".jpg"), picture.EncodeToJPG(90));
            Object.DestroyImmediate(picture);
            say("photo " + a["name"] + ", light " + f.IsLit + ", intensity " + f.beam.intensity.ToString("F1", CultureInfo.InvariantCulture));
        });
    }

    // The same frame with no light, a plain beam and a beam with the picture, one after another many times: the noise of the machine falls on all three.
    private static void CostInTurns(Camera camera, Flashlight f, Texture2D one, int rounds, int frames)
    {
        Texture picture = f.beam.cookie;
        string[] modes = { "no light", "plain beam", "beam with the picture" };
        List<double>[] all = modes.Select(m => new List<double>()).ToArray();
        for (int round = 0; round <= rounds; round++)
            for (int m = 0; m < modes.Length; m++)
            {
                f.beam.cookie = m == 2 ? picture : null;
                f.SetLight(m > 0);
                System.Diagnostics.Stopwatch w = null;
                for (int i = 0; i <= frames; i++)
                {
                    if (i == 1)
                        w = System.Diagnostics.Stopwatch.StartNew();        // the first frame pays for the change
                    camera.Render();
                    RenderTexture.active = camera.targetTexture;
                    one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                }
                if (round > 0)
                    all[m].Add(w.Elapsed.TotalMilliseconds / frames);
            }
        f.beam.cookie = picture;
        for (int m = 0; m < modes.Length; m++)
        {
            double[] q = all[m].OrderBy(v => v).ToArray();
            say(modes[m] + ": median " + q[q.Length / 2].ToString("F1", CultureInfo.InvariantCulture) + ", best " + q[0].ToString("F1", CultureInfo.InvariantCulture) + " ms");
        }
    }

    // [atlas=256 format=0] - the settings of the light cookies in the pipeline asset for this measurement only, then back; nothing is saved.
    private static void TryAtlas(Dictionary<string, string> a, Action work)
    {
        if (!a.ContainsKey("atlas") && !a.ContainsKey("format"))
        {
            work();
            return;
        }
        SerializedObject s = new SerializedObject(GraphicsSettings.currentRenderPipeline);
        SerializedProperty size = s.FindProperty("m_AdditionalLightsCookieResolution"), format = s.FindProperty("m_AdditionalLightsCookieFormat");
        int size0 = size.intValue, format0 = format.intValue;
        try
        {
            size.intValue = a.ContainsKey("atlas") ? int.Parse(a["atlas"]) : size0;
            format.intValue = a.ContainsKey("format") ? int.Parse(a["format"]) : format0;
            s.ApplyModifiedPropertiesWithoutUndo();
            work();
        }
        finally
        {
            s.Update();
            size.intValue = size0;
            format.intValue = format0;
            s.ApplyModifiedPropertiesWithoutUndo();
            say("cookie atlas back to " + size0 + ", format " + format0);
        }
    }

    // Only to compare: a frame here is not a frame of the game.
    private static void Cost(Dictionary<string, string> a)
    {
        WithCamera(a, (camera, f) =>
        {
            int Frames = a.ContainsKey("frames") ? int.Parse(a["frames"]) : 25;
            RenderTexture before = RenderTexture.active;
            Texture2D one = new Texture2D(1, 1, TextureFormat.RGB24, false);
            if (a.ContainsKey("rounds"))
            {
                CostInTurns(camera, f, one, int.Parse(a["rounds"]), Frames);
                RenderTexture.active = before;
                Object.DestroyImmediate(one);
                return;
            }
            foreach (string mode in new[] { "warm up", "without light", "light", "light and shadows", "without light", "light", "light and shadows", "without light", "light", "light and shadows" })
            {
                f.castShadows = mode == "light and shadows";
                f.SetLight(mode.StartsWith("light"));
                System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < Frames; i++)
                {
                    camera.Render();
                    RenderTexture.active = camera.targetTexture;
                    one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);         // waits for the graphics card
                }
                say(mode + ": " + (w.Elapsed.TotalMilliseconds / Frames).ToString("F1", CultureInfo.InvariantCulture) + " ms");
            }
            RenderTexture.active = before;
            Object.DestroyImmediate(one);
        });
    }
}
