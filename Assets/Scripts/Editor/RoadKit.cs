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
// RoadKit (31.12) - the shape of a road: ruts, raised edges, a road that sank into the ground.
// Editor only. Commands come through HutInteriorBuilder.
//
// WHY. A cell of the height map of the big terrain is 3.9 m, a rut is half a metre wide:
// the terrain cannot hold it. Here the ways to get ruts are compared on a separate piece of
// ground, far from the map, in a scene that is never saved. The map itself is not touched.
//
//   road_lab      file=lab.txt     builds the pieces (Hut/map/lab.txt), says what they weigh
//   road_lab_off                   takes everything away again
//
//   road_heights  at=x,z size=m    the real cells of the height map as numbers (reads only)
//   road_try      file=try.txt     pieces of the road in the open scene: object Road_Try, assets in HumanMakes/Road_Try
//   road_try_off                   the scene and the heights as they were before road_try
//   road_walk     way=x,z;x,z;...  a body with the sizes of the player walks there (4 m/s): where it stuck, how it shook (changes nothing)
//
// Lines of try.txt: piece | name | mesh= control= side= metres= corner=x,z layers=a;b;c;d
//                   hide  | x,z | r      plants of plot 14_Road_3_2 (made by Claude) are switched off, not deleted
//                   dig   | file.bin     cells of the height map: index x, index z, new height
//                   water | name | x,y,z | long,wide | yaw     a puddle: a flat sheet, the ground around it makes its shore
// Lines of lab.txt (numbers are made outside Unity, x and z are metres of the lab):
//   terrain | x,z | size=125 high=400 res=33 heights=A.bin paint=256 weights=Aw.bin layers=a;b;c
//   road    | x,z | mesh=D.bin control=Dc.bin side=256 metres=64 layers=a;b;c;d    the mesh wears the shader of the terrain
//   stand   | prefab under Assets/BaseFolder | x,y,z | yaw | scale | lean x,z [| soft]      soft - its colliders are off
// =====================================================================
public static class RoadKit
{
    private static readonly Vector3 Corner = new Vector3(10000f, 0f, 10000f);
    private const string RootName = "_RoadLab";

    private static Action<string> say;

    private static string Exchange => Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "map");

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "road_lab": Build(a); return true;
            case "road_lab_off": Off(); return true;
            case "road_heights": Heights(a); return true;
            case "road_try": Try(a); return true;
            case "road_try_off": TryOff(); return true;
            case "road_walk": Walk(a); return true;
        }
        return false;
    }

    private static float F(string s) => float.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static float[] Numbers(string s) => s.Split(',').Select(F).ToArray();

    private static Dictionary<string, string> Pairs(string s) =>
        s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(new[] { '=' }, 2)).ToDictionary(p => p[0], p => p[1]);

    // ---------------------------------------------------------------
    private static void Off()
    {
        int n = 0;
        for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
        {
            Scene s = SceneManager.GetSceneAt(i);
            if (s.path == "" && s.isLoaded && s.GetRootGameObjects().Any(g => g.name == RootName))
            {
                EditorSceneManager.CloseScene(s, true);
                n++;
            }
        }
        Resources.UnloadUnusedAssets();
        say("lab scenes closed: " + n);
    }

    private static void Build(Dictionary<string, string> a)
    {
        Off();
        Scene map = SceneManager.GetActiveScene();
        Terrain big = Big;
        TerrainLayer[] all = big.terrainData.terrainLayers;
        Scene place = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(map);
        GameObject root = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(root, place);
        root.transform.position = Corner;

        int plants = 0;
        foreach (string line in File.ReadAllLines(Path.Combine(Exchange, a["file"])))
        {
            string[] w = line.Split('|').Select(p => p.Trim()).ToArray();
            if (w[0] == "terrain")
                Ground(root.transform, Numbers(w[1]), Pairs(w[2]), all, big);
            else if (w[0] == "road")
                Road(root.transform, Numbers(w[1]), Pairs(w[2]), all);
            else if (w[0] == "stand")
            {
                Stand(root.transform, w);
                plants++;
            }
        }
        say("lab ready at " + Corner.ToString("F0") + ", plants " + plants);
    }

    private static TerrainLayer[] Pick(string names, TerrainLayer[] all) =>
        names.Split(';').Select(n => all.FirstOrDefault(l => l != null && l.name == n) ?? throw new Exception("no layer " + n)).ToArray();

    private static float[] Floats(string file)
    {
        byte[] b = File.ReadAllBytes(Path.Combine(Exchange, file));
        float[] f = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, f, 0, b.Length);
        return f;
    }

    // ---------------------------------------------------------------
    private static void Ground(Transform root, float[] at, Dictionary<string, string> k, TerrainLayer[] all, Terrain big)
    {
        int res = int.Parse(k["res"]), paint = int.Parse(k["paint"]);
        TerrainLayer[] layers = Pick(k["layers"], all);
        TerrainData d = new TerrainData { heightmapResolution = res, alphamapResolution = paint };
        d.size = new Vector3(F(k["size"]), F(k["high"]), F(k["size"]));
        float[] h = Floats(k["heights"]);
        float[,] map = new float[res, res];
        for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
                map[z, x] = Mathf.Clamp01(h[z * res + x] / d.size.y);
        d.SetHeights(0, 0, map);
        d.terrainLayers = layers;
        float[] f = Floats(k["weights"]);
        float[,,] mix = new float[paint, paint, layers.Length];
        for (int z = 0; z < paint; z++)
            for (int x = 0; x < paint; x++)
                for (int l = 0; l < layers.Length; l++)
                    mix[z, x, l] = f[(z * paint + x) * layers.Length + l];
        d.SetAlphamaps(0, 0, mix);
        GameObject go = Terrain.CreateTerrainGameObject(d);
        SceneManager.MoveGameObjectToScene(go, root.gameObject.scene);
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(at[0], 0f, at[1]);
        Terrain t = go.GetComponent<Terrain>();
        t.materialTemplate = big.materialTemplate;
        t.heightmapPixelError = big.heightmapPixelError;
        t.basemapDistance = big.basemapDistance;
        t.drawInstanced = big.drawInstanced;
        t.shadowCastingMode = big.shadowCastingMode;
        t.Flush();
        say("terrain at " + at[0] + "," + at[1] + ": heights " + res + ", cell " + (d.size.x / (res - 1)).ToString("F2", CultureInfo.InvariantCulture) + " m");
    }

    // ---------------------------------------------------------------
    // A mesh that wears the shader of the terrain: the same layers, the same size of the pictures, so the edge does not show.
    // ---------------------------------------------------------------
    private static void Road(Transform root, float[] at, Dictionary<string, string> k, TerrainLayer[] all)
    {
        Mesh m = Shape(Path.Combine(Exchange, k["mesh"]));
        int side = int.Parse(k["side"]);
        Texture2D control = new Texture2D(side, side, TextureFormat.RGBA32, true, true) { name = "control", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        control.LoadRawTextureData(WithMips(File.ReadAllBytes(Path.Combine(Exchange, k["control"])), side));
        control.Apply(false);
        Material paint = Dress(Pick(k["layers"], all), control, F(k["metres"]), root.position.x + at[0], root.position.z + at[1]);
        GameObject go = new GameObject("Road");
        SceneManager.MoveGameObjectToScene(go, root.gameObject.scene);
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(at[0], 0f, at[1]);
        go.AddComponent<MeshFilter>().sharedMesh = m;
        go.AddComponent<MeshRenderer>().sharedMaterial = paint;
        Wear(go, Pick(k["layers"], all));
        long bytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m) + UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(control);
        say("road at " + at[0] + "," + at[1] + ": points " + m.vertexCount + ", triangles " + m.triangles.Length / 3 + ", memory " + (bytes / 1048576f).ToString("F2", CultureInfo.InvariantCulture) + " MB");
    }

    private static byte[] WithMips(byte[] top, int side)
    {
        List<byte> all = new List<byte>(top);
        byte[] now = top;
        for (int s = side / 2; s >= 1; s /= 2)
        {
            byte[] next = new byte[s * s * 4];
            for (int z = 0; z < s; z++)
                for (int x = 0; x < s; x++)
                    for (int c = 0; c < 4; c++)
                        next[(z * s + x) * 4 + c] = (byte)((now[(z * 2 * s * 2 + x * 2) * 4 + c] + now[(z * 2 * s * 2 + x * 2 + 1) * 4 + c] + now[((z * 2 + 1) * s * 2 + x * 2) * 4 + c] + now[((z * 2 + 1) * s * 2 + x * 2 + 1) * 4 + c] + 2) / 4);
            all.AddRange(next);
            now = next;
        }
        return all.ToArray();
    }

    public static Material Dress(TerrainLayer[] layers, Texture2D control, float metres, float x, float z)
    {
        Material m = new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit"));
        m.SetTexture("_Control", control);
        m.SetFloat("_NumLayersCount", layers.Length);
        bool normal = false;
        for (int i = 0; i < 4; i++)
        {
            if (i >= layers.Length)
                continue;
            TerrainLayer l = layers[i];
            Vector2 scale = new Vector2(metres / l.tileSize.x, metres / l.tileSize.y);
            // The terrain counts the pictures from its own corner: here from the same place.
            Vector2 shift = new Vector2(Mathf.Repeat((x + l.tileOffset.x) / l.tileSize.x, 1f), Mathf.Repeat((z + l.tileOffset.y) / l.tileSize.y, 1f));
            m.SetTexture("_Splat" + i, l.diffuseTexture);
            m.SetTextureScale("_Splat" + i, scale);
            m.SetTextureOffset("_Splat" + i, shift);
            m.SetTexture("_Normal" + i, l.normalMapTexture);
            m.SetFloat("_NormalScale" + i, l.normalScale);
            m.SetFloat("_Metallic" + i, l.metallic);
            m.SetFloat("_Smoothness" + i, l.smoothness);
            m.SetVector("_DiffuseRemapScale" + i, l.diffuseRemapMax - l.diffuseRemapMin);
            m.SetVector("_MaskMapRemapScale" + i, l.maskMapRemapMax - l.maskMapRemapMin);
            m.SetVector("_MaskMapRemapOffset" + i, l.maskMapRemapMin);
            m.SetFloat("_LayerHasMask" + i, 0f);
            normal |= l.normalMapTexture != null;
        }
        if (normal)
            m.EnableKeyword("_NORMALMAP");
        return m;
    }

    private static void Wear(GameObject go, TerrainLayer[] layers)
    {
        RoadSurface wear = go.AddComponent<RoadSurface>();
        wear.layers = layers;
        wear.Apply();
    }

    private static Mesh Shape(string file)
    {
        using (BinaryReader b = new BinaryReader(File.OpenRead(file)))
        {
            int points = b.ReadInt32(), triangles = b.ReadInt32();
            Vector3[] v = new Vector3[points], n = new Vector3[points];
            Vector2[] uv = new Vector2[points];
            for (int i = 0; i < points; i++)
            {
                v[i] = new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
                n[i] = new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
                uv[i] = new Vector2(b.ReadSingle(), b.ReadSingle());
            }
            int[] t = new int[triangles * 3];
            for (int i = 0; i < t.Length; i++)
                t[i] = b.ReadInt32();
            Mesh m = new Mesh { indexFormat = points > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.vertices = v;
            m.normals = n;
            m.uv = uv;
            m.triangles = t;
            m.RecalculateBounds();
            return m;
        }
    }

    private static void Stand(Transform root, string[] w)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/BaseFolder/" + w[1]);
        if (prefab == null)
            throw new Exception("no prefab " + w[1]);
        float[] p = Numbers(w[2]), lean = Numbers(w[5]);
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.gameObject.scene);
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(p[0], p[1], p[2]);
        go.transform.localRotation = Quaternion.Euler(lean[0], 0f, lean[1]) * Quaternion.Euler(0f, F(w[3]), 0f);
        go.transform.localScale = prefab.transform.localScale * F(w[4]);
        if (w.Length > 6 && w[6] == "soft")                 // a small stone on the floor: the player must not stumble over it
            foreach (Collider c in go.GetComponentsInChildren<Collider>())
                c.enabled = false;
    }

    // ---------------------------------------------------------------
    // Pieces in the open scene
    // ---------------------------------------------------------------
    private const string TryName = "Road_Try", TryFolder = "Assets/BaseFolder/HumanMakes/Road_Try", Plot = "/Zones_Hut_Shed/14_Road_3_2";

    private static string Backup => Path.Combine(Path.GetDirectoryName(Exchange), "backup", "2026-12-31_road_try");

    // The terrain under the crossroads of the road 3 + 2.
    private static Terrain Big => ScatterTerrain.FindTerrain(new Vector3(785f, 0f, 1600f));

    private static void Heights(Dictionary<string, string> a)
    {
        Terrain t = Big;
        TerrainData d = t.terrainData;
        float[] at = Numbers(a["at"]);
        float cell = d.size.x / (d.heightmapResolution - 1), half = F(a["size"]) * 0.5f;
        Vector3 p = t.transform.position;
        int x0 = Mathf.Max(0, Mathf.FloorToInt((at[0] - half - p.x) / cell)), z0 = Mathf.Max(0, Mathf.FloorToInt((at[1] - half - p.z) / cell)), n = Mathf.CeilToInt(half * 2f / cell) + 1;
        float[,] h = d.GetHeights(x0, z0, n, n);
        using (BinaryWriter w = new BinaryWriter(File.Create(Path.Combine(Exchange, "road_heights.bin"))))
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    w.Write(h[z, x] * d.size.y + p.y);
        say("heights " + x0 + " " + z0 + " " + n + " cell " + cell.ToString("R", CultureInfo.InvariantCulture) + " corner " + p.x.ToString("R", CultureInfo.InvariantCulture) + " " + p.z.ToString("R", CultureInfo.InvariantCulture) + " of " + d.heightmapResolution);
    }

    private static void Dig(string file)
    {
        Terrain t = Big;
        TerrainData d = t.terrainData;
        byte[] b = File.ReadAllBytes(file);
        List<int[]> cells = new List<int[]>();
        List<float> high = new List<float>();
        for (int i = 0; i + 12 <= b.Length; i += 12)
        {
            cells.Add(new[] { BitConverter.ToInt32(b, i), BitConverter.ToInt32(b, i + 4) });
            high.Add(BitConverter.ToSingle(b, i + 8));
        }
        string old = Path.Combine(Backup, "heights_before.bin");
        bool first = !File.Exists(old);
        Directory.CreateDirectory(Backup);
        using (MemoryStream keep = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(keep))
        {
            for (int i = 0; i < cells.Count; i++)
            {
                float[,] one = d.GetHeights(cells[i][0], cells[i][1], 1, 1);
                w.Write(cells[i][0]);
                w.Write(cells[i][1]);
                w.Write(one[0, 0] * d.size.y + t.transform.position.y);
                one[0, 0] = (high[i] - t.transform.position.y) / d.size.y;
                d.SetHeightsDelayLOD(cells[i][0], cells[i][1], one);
            }
            if (first)
                File.WriteAllBytes(old, keep.ToArray());
        }
        d.SyncHeightmap();
        EditorUtility.SetDirty(d);
        say("cells of heights changed: " + cells.Count);
    }

    private static void Try(Dictionary<string, string> a)
    {
        TryOff();
        TerrainLayer[] all = Big.terrainData.terrainLayers;
        if (!AssetDatabase.IsValidFolder(TryFolder))
            AssetDatabase.CreateFolder(Path.GetDirectoryName(TryFolder).Replace('\\', '/'), Path.GetFileName(TryFolder));
        GameObject root = new GameObject(TryName);
        SceneManager.MoveGameObjectToScene(root, Big.gameObject.scene);
        Transform plot = GameObject.Find(Plot)?.transform;
        List<Transform> plants = plot == null ? new List<Transform>() : plot.GetComponentsInChildren<Transform>().Where(t => PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)).ToList();
        int hidden = 0, planted = 0;
        foreach (string line in File.ReadAllLines(Path.Combine(Exchange, a["file"])))
        {
            string[] w = line.Split('|').Select(p => p.Trim()).ToArray();
            if (w[0] == "dig")
                Dig(Path.Combine(Exchange, w[1]));
            else if (w[0] == "hide")
            {
                float[] p = Numbers(w[1]);
                float r = F(w[2]);
                foreach (Transform t in plants.Where(q => q.gameObject.activeSelf && new Vector2(q.position.x - p[0], q.position.z - p[1]).sqrMagnitude < r * r))
                {
                    t.gameObject.SetActive(false);
                    hidden++;
                }
            }
            else if (w[0] == "stand")
            {
                // stand | folder | prefab | x,y,z | yaw | scale | lean x,z      y is the real height: the mesh is higher or lower than the terrain
                Transform folder = root.transform.Find(w[1]);
                if (folder == null)
                {
                    folder = new GameObject(w[1]).transform;
                    folder.SetParent(root.transform, false);
                }
                Stand(folder, w.Skip(1).ToArray());
                planted++;
            }
            else if (w[0] == "water")
                Puddle(root.transform, w);
            else if (w[0] == "piece")
            {
                Dictionary<string, string> k = Pairs(w[2]);
                float[] c = Numbers(k["corner"]);
                int side = int.Parse(k["side"]);
                Mesh m = Shape(Path.Combine(Exchange, k["mesh"]));
                Texture2D control = new Texture2D(side, side, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                control.LoadRawTextureData(WithMips(File.ReadAllBytes(Path.Combine(Exchange, k["control"])), side));
                control.Apply(false);
                Vector3 land = Big.transform.position;
                Material paint = Dress(Pick(k["layers"], all), control, F(k["metres"]), c[0] - land.x, c[1] - land.z);
                AssetDatabase.CreateAsset(m, TryFolder + "/" + w[1] + ".asset");
                AssetDatabase.CreateAsset(control, TryFolder + "/" + w[1] + "_Paint.asset");
                AssetDatabase.CreateAsset(paint, TryFolder + "/" + w[1] + ".mat");
                GameObject go = new GameObject(w[1]);
                go.transform.SetParent(root.transform, false);
                go.transform.position = new Vector3(c[0], 0f, c[1]);
                go.AddComponent<MeshFilter>().sharedMesh = m;
                go.AddComponent<MeshRenderer>().sharedMaterial = paint;
                Wear(go, Pick(k["layers"], all));
                go.AddComponent<MeshCollider>().sharedMesh = m;
                say("piece " + w[1] + ": points " + m.vertexCount + ", triangles " + m.triangles.Length / 3);
            }
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(root.scene);
        say("plants switched off: " + hidden + ", planted " + planted);
    }

    // Still dark water. No collider and no shadow: the player walks on the ground under it.
    private static void Puddle(Transform root, string[] w)
    {
        string path = TryFolder + "/Puddle.asset", paint = TryFolder + "/Puddle.mat";
        Mesh sheet = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (sheet == null)
        {
            const int Sides = 24;
            Vector3[] v = new Vector3[Sides + 1], n = new Vector3[Sides + 1];
            int[] t = new int[Sides * 3];
            n[Sides] = Vector3.up;
            for (int i = 0; i < Sides; i++)
            {
                float a = i * Mathf.PI * 2f / Sides;
                v[i] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 0.5f;
                n[i] = Vector3.up;
                t[i * 3] = Sides;
                t[i * 3 + 1] = i;
                t[i * 3 + 2] = (i + 1) % Sides;
            }
            sheet = new Mesh { vertices = v, normals = n, uv = v.Select(p => new Vector2(p.x, p.z)).ToArray(), triangles = t };
            sheet.RecalculateBounds();
            AssetDatabase.CreateAsset(sheet, path);
        }
        Material water = AssetDatabase.LoadAssetAtPath<Material>(paint);
        if (water == null)
        {
            water = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            water.SetFloat("_Surface", 1f);
            water.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            water.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            water.SetFloat("_ZWrite", 0f);
            water.SetOverrideTag("RenderType", "Transparent");
            water.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            water.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            water.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(water, paint);
        }
        // Muddy water: the bottom is seen through it, or at night it looks like a black hole.
        water.SetColor("_BaseColor", new Color(0.115f, 0.100f, 0.078f, 0.52f));
        water.SetFloat("_Smoothness", 0.90f);
        Transform folder = root.Find("Water");
        if (folder == null)
        {
            folder = new GameObject("Water").transform;
            folder.SetParent(root, false);
        }
        float[] at = Numbers(w[2]), size = Numbers(w[3]);
        GameObject go = new GameObject(w[1]);
        go.transform.SetParent(folder, false);
        go.transform.position = new Vector3(at[0], at[1], at[2]);
        go.transform.rotation = Quaternion.Euler(0f, F(w[4]), 0f);
        go.transform.localScale = new Vector3(size[1], 1f, size[0]);
        go.AddComponent<MeshFilter>().sharedMesh = sheet;
        MeshRenderer r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = water;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static void Walk(Dictionary<string, string> a)
    {
        const float Dt = 0.02f, Speed = 4f;
        CharacterController his = Object.FindObjectOfType<PlayerController>().GetComponent<CharacterController>();
        float[][] way = a["way"].Split(';').Select(Numbers).ToArray();
        GameObject man = new GameObject("_Walker") { hideFlags = HideFlags.HideAndDontSave };
        bool sync = Physics.autoSyncTransforms;
        Physics.autoSyncTransforms = true;
        try
        {
            float top = Physics.RaycastAll(new Vector3(way[0][0], 600f, way[0][1]), Vector3.down, 900f, ~0, QueryTriggerInteraction.Ignore).Where(h => h.collider is TerrainCollider || h.collider.transform.parent != null && h.collider.transform.parent.name == TryName).Max(h => h.point.y);
            man.transform.position = new Vector3(way[0][0], top + his.height * 0.5f + 0.15f, way[0][1]);
            CharacterController body = man.AddComponent<CharacterController>();
            body.height = his.height;
            body.radius = his.radius;
            body.center = his.center;
            body.skinWidth = his.skinWidth;
            body.stepOffset = his.stepOffset;
            body.slopeLimit = his.slopeLimit;
            say("walker: height " + his.height + ", radius " + his.radius + ", slope " + his.slopeLimit + ", step " + his.stepOffset);
            Physics.IgnoreCollision(body, his);
            for (int i = 0; i < 25; i++)
                body.Move(Vector3.down * 0.05f);
            for (int i = 1; i < way.Length; i++)
            {
                Vector3 goal = new Vector3(way[i][0], 0f, way[i][1]), start = man.transform.position;
                float length = new Vector2(goal.x - start.x, goal.z - start.z).magnitude, time = 0f, jump = 0f, before = 0f;
                List<float> steps = new List<float>();
                while (time < length / Speed * 2f + 1f)
                {
                    Vector3 here = man.transform.position, to = new Vector3(goal.x - here.x, 0f, goal.z - here.z);
                    if (to.magnitude < 0.12f)
                        break;
                    body.Move(to.normalized * Speed * Dt + Vector3.down * 0.06f);
                    float rise = man.transform.position.y - here.y;
                    if (steps.Count > 0)
                        jump = Mathf.Max(jump, Mathf.Abs(rise - before));
                    steps.Add(Mathf.Abs(rise - before));
                    before = rise;
                    time += Dt;
                }
                Vector3 end = man.transform.position;
                float left = new Vector2(goal.x - end.x, goal.z - end.z).magnitude;
                say((left < 0.15f ? "ok    " : "STUCK ") + i + ": " + length.ToString("F1", CultureInfo.InvariantCulture) + " m in " + time.ToString("F1", CultureInfo.InvariantCulture) + " s, height " + start.y.ToString("F2", CultureInfo.InvariantCulture) + " -> " + end.y.ToString("F2", CultureInfo.InvariantCulture) + ", shake mean " + (steps.Count > 0 ? steps.Average() * 100f : 0f).ToString("F2", CultureInfo.InvariantCulture) + " cm, most " + (jump * 100f).ToString("F1", CultureInfo.InvariantCulture) + " cm" + (left < 0.15f ? "" : ", stands at " + end.x.ToString("F1", CultureInfo.InvariantCulture) + "," + end.z.ToString("F1", CultureInfo.InvariantCulture) + ", " + left.ToString("F1", CultureInfo.InvariantCulture) + " m left"));
            }
        }
        finally
        {
            Object.DestroyImmediate(man);
            Physics.autoSyncTransforms = sync;
        }
    }

    private static void TryOff()
    {
        GameObject root = GameObject.Find("/" + TryName);
        if (root != null)
            Object.DestroyImmediate(root);
        Transform plot = GameObject.Find(Plot)?.transform;
        int back = 0;
        if (plot != null)
            foreach (Transform t in plot.GetComponentsInChildren<Transform>(true).Where(q => !q.gameObject.activeSelf && PrefabUtility.IsOutermostPrefabInstanceRoot(q.gameObject)))
            {
                t.gameObject.SetActive(true);
                back++;
            }
        string old = Path.Combine(Backup, "heights_before.bin");
        if (File.Exists(old))
        {
            Dig(old);
            File.Delete(old);
        }
        say("road_try taken away, plants back " + back);
    }
}
