using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// =====================================================================
// MapAudit (29.12) - looks at the map and at the Scatter presets, changes NOTHING.
// Commands come through HutInteriorBuilder (command.txt), the answers go to
// the same report:
//   presets              all Scatter presets: what is inside, sizes, triangles,
//                        LODs, colliders, broken materials, how many are in the scene
//   prefabs in=folder    the same facts about every prefab / model of a folder
//   terrain              layers and how much of each, trees, details
//   zones                Scatter zones of the open scene: where, preset, area, count
//   near at=x,z r=       objects around a place (world x, z) that have no collider
//   top at=x,z size= name=   a photo from above (world metres), day light
//   look at=x,y,z yaw= pitch= name=   a photo from a point of the world
//   sheet in=a;b;c name=  models one by one in an empty studio: from the side
//                        and from below (folders or files), two pictures each
//   frame_time at=x,z;x,z   how long one frame takes at a place (8 sides, the size of the
//                        Game window, the draw distances of the game) with grass and without
//   player_eyes          how high the camera of the player is above the ground
//   build_size           what the last build consists of (Library/LastBuild.buildreport,
//                        only read) and what the open scenes would add to it
//   bear                 the real height of the bear: every clip is sampled in
//                        Animation Mode (the pose comes back), skin measured
// =====================================================================
public static class MapAudit
{
    private static Action<string> say;

    // true - it was a command of this class.
    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "presets": Presets(); return true;
            case "prefabs": Prefabs(a["in"], a.ContainsKey("deep")); return true;
            case "terrain": Terrains(); return true;
            case "zones": Zones(); return true;
            case "near": Near(a); return true;
            case "top": Photo(a, true); return true;
            case "look": Photo(a, false); return true;
            case "sheet": Sheet(a); return true;
            case "bear": MeasureBear(); return true;
            case "build_size": BuildSize(); return true;
            case "frame_time": FrameTime(a); return true;
            case "player_eyes": PlayerEyes(); return true;
        }
        return false;
    }

    private static void PlayerEyes()
    {
        foreach (PlayerController p in Object.FindObjectsOfType<PlayerController>(true))
        {
            CharacterController body = p.GetComponent<CharacterController>();
            Camera eyes = p.GetComponentInChildren<Camera>(true);
            float feet = body.transform.TransformPoint(body.center - Vector3.up * body.height * 0.5f).y - body.skinWidth;
            say("player " + p.name + " | scale " + p.transform.lossyScale.ToString("F2") + " | body " + N(body.height * p.transform.lossyScale.y) + " m | camera " + eyes.name + " " + N(eyes.transform.position.y - feet) + " m above the feet, field of view " + N(eyes.fieldOfView));
            if (ScatterTerrain.SampleGround(p.transform.position, out float ground, out _))
                say("   now the feet are " + N(feet - ground) + " m above the ground, the camera " + N(eyes.transform.position.y - ground) + " m");
        }
    }

    // ---------------------------------------------------------------
    // Frame time without Play: only to compare places and versions with each other.
    // ---------------------------------------------------------------
    private static void FrameTime(Dictionary<string, string> a)
    {
        GameObject go = new GameObject("_AuditCamera") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = new RenderTexture(1854, 1183, 24, RenderTextureFormat.DefaultHDR) { antiAliasing = 2 };
        RenderTexture before = RenderTexture.active;
        Texture2D dot = new Texture2D(1, 1, TextureFormat.RGBAHalf, false);
        Terrain[] ground = Terrain.activeTerrains;
        float[] density = ground.Select(t => t.detailObjectDensity).ToArray();
        try
        {
            Camera camera = go.AddComponent<Camera>();
            camera.targetTexture = target;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 230f;
            float[] far = new float[32];
            far[LayerMask.NameToLayer("Foliage")] = 150f;
            camera.layerCullDistances = far;
            camera.layerCullSpherical = true;
            foreach (string place in a["at"].Split(';'))
            {
                float[] at = Numbers(place);
                Vector3 p = new Vector3(at[0], 0f, at[1]);
                ScatterTerrain.SampleGround(p, out float y, out _);
                p.y = y + 1.75f;
                string line = "   " + place.Trim();
                foreach (bool grass in new[] { true, false })
                {
                    for (int i = 0; i < ground.Length; i++)
                        ground[i].detailObjectDensity = grass ? density[i] : 0f;
                    double sum = 0, worst = 0;
                    for (int side = 0; side < 8; side++)
                    {
                        camera.transform.SetPositionAndRotation(p, Quaternion.Euler(3f, side * 45f, 0f));
                        System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
                        for (int frame = 0; frame < 9; frame++)
                        {
                            if (frame == 5)
                                clock.Start();
                            camera.Render();
                            RenderTexture.active = target;
                            dot.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);              // waits for the graphics chip
                        }
                        double ms = clock.Elapsed.TotalMilliseconds / 4.0;
                        sum += ms / 8.0;
                        worst = Math.Max(worst, ms);
                    }
                    line += (grass ? " | with grass " : " | without ") + sum.ToString("0.0", CultureInfo.InvariantCulture) + " ms (worst side " + worst.ToString("0.0", CultureInfo.InvariantCulture) + ")";
                }
                say(line);
            }
        }
        finally
        {
            for (int i = 0; i < ground.Length; i++)
                ground[i].detailObjectDensity = density[i];
            RenderTexture.active = before;
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(dot);
        }
    }

    // ---------------------------------------------------------------
    // The size of the build.
    // ---------------------------------------------------------------
    private static void BuildSize()
    {
        BuildReport report = UnityEditorInternal.InternalEditorUtility.LoadSerializedFileAndForget("Library/LastBuild.buildreport").OfType<BuildReport>().First();
        BuildSummary sum = report.summary;
        say("BUILD " + sum.buildEndedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm") + " | " + sum.platform + " | " + Mb(sum.totalSize) + " | options " + sum.options + " | " + sum.outputPath);
        foreach (BuildFile f in report.GetFiles().OrderByDescending(f => f.size).Take(12))
            say("   file " + System.IO.Path.GetFileName(f.path) + " | " + f.role + " | " + Mb(f.size));

        Dictionary<string, ulong> assets = new Dictionary<string, ulong>(), types = new Dictionary<string, ulong>(), folders = new Dictionary<string, ulong>(), kinds = new Dictionary<string, ulong>();
        foreach (PackedAssets pack in report.packedAssets)
            foreach (PackedAssetInfo c in pack.contents)
            {
                string path = c.sourceAssetPath == "" ? "(no path)" : c.sourceAssetPath;
                Add(types, c.type.Name, c.packedSize);
                Add(assets, path, c.packedSize);
                string[] p = path.Split('/');
                Add(folders, string.Join("/", p.Take(Mathf.Min(p.Length - 1, 4))), c.packedSize);
                if (c.type == typeof(Texture2D))
                    Add(kinds, "." + p[p.Length - 1].Split('.').Last().ToLowerInvariant(), c.packedSize);
            }
        foreach (KeyValuePair<string, ulong> t in types.OrderByDescending(t => t.Value).Take(10))
            say("   type " + t.Key + " | " + Mb(t.Value));
        foreach (KeyValuePair<string, ulong> t in folders.OrderByDescending(t => t.Value).Take(40))
            say("   folder " + t.Key + " | " + Mb(t.Value));
        foreach (KeyValuePair<string, ulong> t in assets.OrderByDescending(t => t.Value).Take(90))
        {
            Texture2D x = AssetDatabase.LoadAssetAtPath<Texture2D>(t.Key);
            say("   asset " + t.Key + " | " + Mb(t.Value) + (x != null ? " | " + x.width + "x" + x.height + " " + x.format : ""));
        }
        if (true)
        {
            // Textures by size: how much is in the 4K and 2K ones.
            Dictionary<string, ulong> bySide = new Dictionary<string, ulong>();
            Dictionary<string, int> many = new Dictionary<string, int>();
            foreach (KeyValuePair<string, ulong> t in assets)
            {
                Texture2D x = AssetDatabase.LoadAssetAtPath<Texture2D>(t.Key);
                if (x == null)
                    continue;
                string key = Mathf.Max(x.width, x.height) + " " + x.format;
                Add(bySide, key, t.Value);
                many[key] = (many.TryGetValue(key, out int m) ? m : 0) + 1;
            }
            foreach (KeyValuePair<string, ulong> t in bySide.OrderByDescending(t => t.Value).Take(20))
                say("   textures " + t.Key + " | " + many[t.Key] + " | " + Mb(t.Value));
        }

        // What the open scenes use now and the last build did not have.
        System.Reflection.MethodInfo stored = typeof(EditorWindow).Assembly.GetType("UnityEditor.TextureUtil").GetMethod("GetStorageMemorySizeLong", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        List<Object> roots = new List<Object>();
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            roots.AddRange(UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).GetRootGameObjects());
        Dictionary<string, ulong> fresh = new Dictionary<string, ulong>(), freshFolders = new Dictionary<string, ulong>();
        ulong textures = 0, meshes = 0, all = 0;
        foreach (Object o in EditorUtility.CollectDependencies(roots.ToArray()))
        {
            Texture2D t = o as Texture2D;
            Mesh m = o as Mesh;
            if (t == null && m == null)
                continue;
            string path = AssetDatabase.GetAssetPath(o);
            if (!path.StartsWith("Assets/"))
                continue;
            ulong size = t != null ? (ulong)(long)stored.Invoke(null, new object[] { t }) : MeshSize(m);
            all += size;
            if (assets.ContainsKey(path))
                continue;
            if (t != null) textures += size; else meshes += size;
            Add(fresh, path, size);
            string[] p = path.Split('/');
            Add(freshFolders, string.Join("/", p.Take(Mathf.Min(p.Length - 1, 5))), size);
        }
        say("NOW the open scenes use textures and meshes: " + Mb(all) + " | not in the last build: textures " + Mb(textures) + ", meshes " + Mb(meshes));
        foreach (KeyValuePair<string, ulong> t in freshFolders.OrderByDescending(t => t.Value).Take(25))
            say("   new folder " + t.Key + " | " + Mb(t.Value));
        foreach (KeyValuePair<string, ulong> t in fresh.OrderByDescending(t => t.Value).Take(30))
            say("   new " + t.Key + " | " + Mb(t.Value));
    }

    private static void Add(Dictionary<string, ulong> d, string key, ulong v)
    {
        d[key] = (d.TryGetValue(key, out ulong old) ? old : 0) + v;
    }

    private static string Mb(ulong bytes)
    {
        return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }

    private static ulong MeshSize(Mesh m)
    {
        ulong size = 0;
        for (int i = 0; i < m.vertexBufferCount; i++)
            size += (ulong)m.vertexCount * (ulong)m.GetVertexBufferStride(i);
        for (int i = 0; i < m.subMeshCount; i++)
            size += m.GetIndexCount(i) * (m.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16 ? 2u : 4u);
        return size;
    }

    // ---------------------------------------------------------------
    // Presets.
    // ---------------------------------------------------------------
    private static void Presets()
    {
        ScatterZone[] zones = Object.FindObjectsOfType<ScatterZone>(true);
        ScatterDetails[] grass = Object.FindObjectsOfType<ScatterDetails>(true);

        foreach (string path in AssetDatabase.FindAssets("t:ScatterPreset").Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
        {
            ScatterPreset p = AssetDatabase.LoadAssetAtPath<ScatterPreset>(path);
            ScatterZone[] mine = zones.Where(z => z.preset == p).ToArray();
            int placed = mine.Sum(z => Placed(z));
            say("PRESET " + Short(path) + " | density " + N(p.density) + " | tree " + N(p.treeClearance) + " | colliders " + p.avoidColliders + " zones " + p.avoidOtherZones +
                " path " + (p.avoidPathLayer ? (p.pathLayer != null ? p.pathLayer.name : "NO LAYER") : "-") +
                " | scene: " + mine.Length + " zones, " + N(mine.Sum(z => z.AreaXZ())) + " m2, " + placed + " placed" + (mine.Any(z => !z.gameObject.activeInHierarchy) ? ", some switched off" : ""));
            foreach (ScatterItem i in p.items)
                say("   " + (i.prefab == null ? "NO PREFAB" : i.prefab.name) + " | w " + N(i.weight) + " " + i.fitMode + " r " + N(i.footprintRadius) + " size " + N(i.scaleRange.x) + "-" + N(i.scaleRange.y) +
                    " align " + N(i.alignToSlope) + " sink " + N(i.sinkDepth) + " bury " + N(i.maxBury) + " slope " + N(i.maxSlope) + (i.prefab != null ? " || " + Facts(i.prefab) : ""));
        }

        foreach (string path in AssetDatabase.FindAssets("t:ScatterDetailPreset").Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
        {
            ScatterDetailPreset p = AssetDatabase.LoadAssetAtPath<ScatterDetailPreset>(path);
            ScatterDetails[] mine = grass.Where(g => g.preset == p).ToArray();
            say("GRASS " + Short(path) + " | density " + N(p.density) + " patch " + N(p.patchiness) + "/" + N(p.patchSize) + " m, clump " + N(p.clumpSize) + ", edge " + N(p.edgeFade) +
                " | path " + (p.avoidPathLayer ? (p.pathLayer != null ? p.pathLayer.name : "NO LAYER") : "-") + " objects " + p.avoidObjects +
                " | scene: " + mine.Length + " zones, " + N(mine.Sum(g => g.Zone.AreaXZ())) + " m2");
            foreach (ScatterDetailItem i in p.items)
                say("   " + (i.prefab == null ? "NO PREFAB" : i.prefab.name) + " | w " + N(i.weight) + (i.sizeFromPreset ? " size " + N(i.scaleRange.x) + "-" + N(i.scaleRange.y) : "") + (i.clumped ? " clumped" : "") +
                    " slope " + N(i.maxSlope) + (i.prefab != null ? " || " + Facts(i.prefab) : ""));
        }
    }

    private static int Placed(ScatterZone z)
    {
        Transform g = z.transform.Find(ScatterZone.GeneratedName);
        return g == null ? 0 : g.childCount;
    }

    private static void Prefabs(string folder, bool deep)
    {
        string root = folder.StartsWith("Assets/") ? folder : "Assets/BaseFolder/" + folder;
        foreach (string path in AssetDatabase.FindAssets("t:GameObject", new[] { root }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(p => p))
        {
            if (!deep && path.Substring(root.Length + 1).Contains("/"))
                continue;
            GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null)
                say(path.Substring(root.Length + 1) + " || " + Facts(go));
        }
    }

    // Size, triangles by LOD, colliders, materials that will be pink.
    private static string Facts(GameObject go)
    {
        StringBuilder s = new StringBuilder();
        Renderer[] all = go.GetComponentsInChildren<Renderer>(true);
        LODGroup group = go.GetComponentInChildren<LODGroup>(true);
        Renderer[] first = group != null && group.GetLODs().Length > 0 ? group.GetLODs()[0].renderers.Where(r => r != null).ToArray() : all.Where(r => r.enabled && r.gameObject.activeSelf).ToArray();
        Bounds b = new Bounds();
        bool any = false;
        foreach (Renderer r in first)
        {
            Bounds one = BoundsOf(r, go.transform);
            if (any) b.Encapsulate(one); else b = one;
            any = true;
        }
        Vector3 scale = go.transform.localScale;
        s.Append(N(b.size.x * scale.x) + "x" + N(b.size.y * scale.y) + "x" + N(b.size.z * scale.z) + " m");
        if (Vector3.Distance(go.transform.localEulerAngles, Vector3.zero) > 0.5f)
            s.Append(" rot " + go.transform.localEulerAngles.ToString("F0"));
        s.Append(", tris ");
        if (group != null)
            s.Append(string.Join("/", group.GetLODs().Select(l => l.renderers.Where(r => r != null).Sum(Tris).ToString())) + " (LODs at " + string.Join("/", group.GetLODs().Select(l => (l.screenRelativeTransitionHeight * 100f).ToString("F0"))) + "%" +
                     (group.GetLODs().Any(l => l.renderers.Any(r => r == null)) ? ", MISSING RENDERER" : "") + ")");
        else
            s.Append(first.Sum(Tris) + " no LOD");
        if (go.transform.childCount > 0 && group == null)
            s.Append(", parts " + go.transform.childCount);

        Collider[] colliders = go.GetComponentsInChildren<Collider>(true);
        s.Append(" | COL " + (colliders.Length == 0 ? "none" : string.Join("; ", colliders.Take(8).Select(c => Describe(c, go.transform))) + (colliders.Length > 8 ? "; +" + (colliders.Length - 8) : "")));
        s.Append(" | layer " + LayerMask.LayerToName(go.layer));

        List<string> bad = new List<string>();
        foreach (Renderer r in all)
            foreach (Material m in r.sharedMaterials)
                if (m == null)
                    bad.Add(r.name + ": no material");
                else if (m.shader == null || !m.shader.isSupported || m.shader.name.Contains("InternalError") || !UrpShader(m.shader))
                    bad.Add(r.name + ": " + m.name + " (" + (m.shader != null ? m.shader.name : "no shader") + ")");
        if (bad.Count > 0)
            s.Append(" | !! MATERIAL " + string.Join("; ", bad.Distinct().Take(6)));
        return s.ToString();
    }

    private static bool UrpShader(Shader shader)
    {
        string n = shader.name;
        return n.StartsWith("Universal") || n.StartsWith("Shader Graphs") || n.StartsWith("glTF") || n.StartsWith("TextMeshPro") || n.StartsWith("Hidden") ||
               new ShaderTagIdCheck(shader).urp;
    }

    // A shader made for URP says so in its tags.
    private struct ShaderTagIdCheck
    {
        public bool urp;

        public ShaderTagIdCheck(Shader shader)
        {
            urp = false;
            UnityEngine.Rendering.ShaderTagId tag = new UnityEngine.Rendering.ShaderTagId("RenderPipeline");
            for (int i = 0; i < shader.subshaderCount && !urp; i++)
                urp = shader.FindSubshaderTagValue(i, tag).name.StartsWith("Universal");
        }
    }

    private static string Describe(Collider c, Transform root)
    {
        string s = c.GetType().Name.Replace("Collider", "") + (c.isTrigger ? " TRIGGER" : "") + (c.enabled ? "" : " off");
        Vector3 k = c.transform.lossyScale;
        if (c is BoxCollider box)
            s += " " + N(Mathf.Abs(box.size.x * k.x)) + "x" + N(Mathf.Abs(box.size.y * k.y)) + "x" + N(Mathf.Abs(box.size.z * k.z));
        if (c is CapsuleCollider capsule)
            s += " r " + N(capsule.radius * Mathf.Max(k.x, k.z)) + " h " + N(capsule.height * k.y);
        if (c is SphereCollider ball)
            s += " r " + N(ball.radius * k.x);
        if (c is MeshCollider mesh)
            s += (mesh.convex ? " convex" : "") + (mesh.sharedMesh != null ? " " + mesh.sharedMesh.bounds.size.ToString("F1") : " NO MESH");
        if (c.gameObject.layer != root.gameObject.layer)
            s += " [" + LayerMask.LayerToName(c.gameObject.layer) + "]";
        return s;
    }

    private static Bounds BoundsOf(Renderer r, Transform root)
    {
        MeshFilter f = r.GetComponent<MeshFilter>();
        Bounds local = f != null && f.sharedMesh != null ? f.sharedMesh.bounds : r is SkinnedMeshRenderer skin && skin.sharedMesh != null ? skin.sharedMesh.bounds : new Bounds();
        Matrix4x4 to = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
        Bounds b = new Bounds(to.MultiplyPoint3x4(local.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
            b.Encapsulate(to.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
        return b;
    }

    private static int Tris(Renderer r)
    {
        MeshFilter f = r.GetComponent<MeshFilter>();
        Mesh m = f != null ? f.sharedMesh : null;
        if (m == null)
            return 0;
        long n = 0;
        for (int i = 0; i < m.subMeshCount; i++)
            n += m.GetIndexCount(i) / 3;
        return (int)n;
    }

    // ---------------------------------------------------------------
    // The scene.
    // ---------------------------------------------------------------
    private static void Zones()
    {
        foreach (ScatterZone z in Object.FindObjectsOfType<ScatterZone>(true).OrderBy(z => z.transform.parent != null ? z.transform.parent.name : "").ThenBy(z => z.name))
        {
            if (z.points.Count < 3)
                continue;
            Bounds b = z.GetBoundsXZ();
            ScatterDetails d = z.GetComponent<ScatterDetails>();
            say((z.transform.parent != null ? z.transform.parent.name : "-") + " / " + z.name + (z.gameObject.activeInHierarchy ? "" : " (off)") + " | " + (z.preset != null ? z.preset.name : "-") + (d != null && d.preset != null ? " + grass " + d.preset.name : "") +
                " | " + b.min.x.ToString("F0") + ".." + b.max.x.ToString("F0") + ", " + b.min.z.ToString("F0") + ".." + b.max.z.ToString("F0") + " | " + z.AreaXZ().ToString("F0") + " m2, " + Placed(z));
        }
    }

    private static void Terrains()
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            TerrainData d = t.terrainData;
            say("TERRAIN " + t.name + " at " + t.transform.position.ToString("F0") + " size " + d.size.ToString("F0") + ", splat " + d.alphamapWidth + ", details " + d.detailWidth + " " + d.detailScatterMode + ", trees " + d.treeInstanceCount);
            int w = d.alphamapWidth, h = d.alphamapHeight, layers = d.alphamapLayers;
            double[] sum = new double[layers];
            const int Step = 4;
            for (int y = 0; y < h; y += 256)
            {
                float[,,] map = d.GetAlphamaps(0, y, w, Mathf.Min(256, h - y));
                for (int j = 0; j < map.GetLength(0); j += Step)
                    for (int i = 0; i < w; i += Step)
                        for (int l = 0; l < layers; l++)
                            sum[l] += map[j, i, l];
            }
            double all = sum.Sum();
            for (int l = 0; l < layers; l++)
            {
                TerrainLayer layer = d.terrainLayers[l];
                say("   layer " + l + " " + (layer != null ? layer.name + " (" + (layer.diffuseTexture != null ? layer.diffuseTexture.name : "no texture") + ", tile " + N(layer.tileSize.x) + ", normal " + (layer.normalMapTexture != null ? "yes" : "no") + ")" : "EMPTY") + ": " + (sum[l] / all * 100.0).ToString("F2") + "%");
            }
            int[] trees = new int[d.treePrototypes.Length];
            foreach (TreeInstance i in d.treeInstances)
                trees[i.prototypeIndex]++;
            for (int i = 0; i < trees.Length; i++)
            {
                GameObject p = d.treePrototypes[i].prefab;
                say("   tree " + i + " " + (p != null ? p.name : "MISSING") + ": " + trees[i]);
            }
            for (int i = 0; i < d.detailPrototypes.Length; i++)
            {
                DetailPrototype p = d.detailPrototypes[i];
                int[,] map = d.GetDetailLayer(0, 0, d.detailWidth, d.detailHeight, i);
                int cells = 0;
                foreach (int v in map)
                    cells += v > 0 ? 1 : 0;
                float cell = d.size.x / d.detailWidth;
                say("   detail " + i + " " + (p.prototype != null ? p.prototype.name : p.prototypeTexture != null ? p.prototypeTexture.name : "MISSING") + ": " + (cells * cell * cell).ToString("F0") + " m2, density " + N(p.density) + ", size " + N(p.minHeight) + "-" + N(p.maxHeight));
            }
        }
    }

    // What stands around and has no collider at all (whole prefabs, not their parts).
    private static void Near(Dictionary<string, string> a)
    {
        float[] at = Numbers(a["at"]);
        float r = a.ContainsKey("r") ? Numbers(a["r"])[0] : 8f;
        Dictionary<GameObject, Bounds> things = new Dictionary<GameObject, Bounds>();
        foreach (Renderer e in Object.FindObjectsOfType<Renderer>())
        {
            Vector3 c = e.bounds.center;
            if (new Vector2(c.x - at[0], c.z - at[1]).magnitude > r)
                continue;
            GameObject whole = PrefabUtility.GetNearestPrefabInstanceRoot(e.gameObject);
            if (whole == null)
                whole = e.gameObject;
            if (things.TryGetValue(whole, out Bounds b))
                b.Encapsulate(e.bounds);
            else
                b = e.bounds;
            things[whole] = b;
        }
        foreach (KeyValuePair<GameObject, Bounds> t in things.OrderBy(t => t.Key.name))
        {
            int colliders = t.Key.GetComponentsInChildren<Collider>().Count(c => !c.isTrigger && c.enabled);
            if (colliders == 0 || a.ContainsKey("all"))
                say("   " + PathOf(t.Key.transform) + " | colliders " + colliders + " | " + t.Value.size.ToString("F2") + " m at " + t.Value.center.ToString("F2") + " rot " + t.Key.transform.eulerAngles.ToString("F0") + " scale " + t.Key.transform.lossyScale.ToString("F2") + " | " + PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.Key));
        }
    }

    private static string PathOf(Transform t)
    {
        string s = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            s = t.name + "/" + s;
        }
        return s;
    }

    // ---------------------------------------------------------------
    // Photos: a camera and a sun of our own, hidden from the scene.
    // ---------------------------------------------------------------
    private static void Photo(Dictionary<string, string> a, bool top)
    {
        float[] at = Numbers(a["at"]);
        int w = a.ContainsKey("w") ? (int)Numbers(a["w"])[0] : 1400, h = a.ContainsKey("h") ? (int)Numbers(a["h"])[0] : top ? 1400 : 875;
        GameObject go = new GameObject("_AuditCamera") { hideFlags = HideFlags.HideAndDontSave };
        GameObject sunObject = new GameObject("_AuditSun") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        RenderTexture before = RenderTexture.active;
        bool fog = RenderSettings.fog;
        GameObject stick = null;
        try
        {
            Unsupported.SetRenderSettingsUseFogNoDirty(false);
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = a.ContainsKey("sun") ? Numbers(a["sun"])[0] : 1.4f;
            sun.shadows = LightShadows.None;
            sun.transform.rotation = Quaternion.Euler(55f, 40f, 0f);
            Camera camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.7f, 0.78f);
            camera.targetTexture = target;
            if (top)
            {
                float size = a.ContainsKey("size") ? Numbers(a["size"])[0] : 60f;
                Vector3 p = new Vector3(at[0], 0f, at[1]);
                ScatterTerrain.SampleGround(p, out float ground, out _);
                camera.orthographic = true;
                camera.orthographicSize = size * 0.5f;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 400f;
                camera.transform.SetPositionAndRotation(new Vector3(at[0], ground + 120f, at[1]), Quaternion.Euler(90f, 0f, 0f));
            }
            else
            {
                camera.fieldOfView = 65f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 600f;
                Vector3 p = new Vector3(at[0], at[1], at[2]);
                if (at[1] < 5f && ScatterTerrain.SampleGround(p, out float ground, out _))
                    p.y = ground + at[1];                   // small y - above the ground
                camera.transform.SetPositionAndRotation(p, Quaternion.Euler(a.ContainsKey("pitch") ? Numbers(a["pitch"])[0] : 5f, a.ContainsKey("yaw") ? Numbers(a["yaw"])[0] : 0f, 0f));
            }
            if (a.ContainsKey("fov"))
                camera.fieldOfView = Numbers(a["fov"])[0];
            if (a.ContainsKey("stick"))
            {
                // A stick of one metre with marks of 10 cm: to see how tall the grass and the flowers are.
                float[] s = Numbers(a["stick"]);
                ScatterTerrain.SampleGround(new Vector3(s[0], 0f, s[1]), out float foot, out _);
                stick = new GameObject("_AuditStick") { hideFlags = HideFlags.HideAndDontSave };
                for (int i = 0; i < 10; i++)
                {
                    GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    part.hideFlags = HideFlags.HideAndDontSave;
                    part.transform.SetParent(stick.transform, false);
                    part.transform.position = new Vector3(s[0], foot + 0.05f + i * 0.1f, s[1]);
                    part.transform.localScale = new Vector3(0.025f, 0.1f, 0.025f);
                    part.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = i % 2 == 0 ? new Color(0.9f, 0.05f, 0.05f) : Color.white, hideFlags = HideFlags.HideAndDontSave };
                }
            }
            camera.Render();
            RenderTexture.active = target;
            Texture2D picture = new Texture2D(w, h, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            picture.Apply();
            string folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.consoleLogPath), "Hut", "shots");
            System.IO.Directory.CreateDirectory(folder);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, a["name"] + ".jpg"), picture.EncodeToJPG(88));
            Object.DestroyImmediate(picture);
            say("photo " + a["name"]);
        }
        finally
        {
            Unsupported.SetRenderSettingsUseFogNoDirty(fog);
            RenderTexture.active = before;
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(sunObject);
            Object.DestroyImmediate(target);
            if (stick != null)
                Object.DestroyImmediate(stick);
        }
    }

    // ---------------------------------------------------------------
    // The studio: a preview scene nobody sees, one model at a time.
    // ---------------------------------------------------------------
    private static void Sheet(Dictionary<string, string> a)
    {
        List<GameObject> models = new List<GameObject>();
        foreach (string piece in a["in"].Split(';').Select(t => t.Trim()).Where(t => t != ""))
        {
            string path = piece.StartsWith("Assets/") ? piece : "Assets/BaseFolder/" + piece;
            if (AssetDatabase.IsValidFolder(path))
                models.AddRange(AssetDatabase.FindAssets("t:GameObject", new[] { path }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(p => p)
                    .Where(p => !p.Substring(path.Length + 1).Contains("/")).Select(AssetDatabase.LoadAssetAtPath<GameObject>));
            else
                models.Add(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        }
        models = models.Where(m => m != null).ToList();

        const int Side = 300;
        int columns = 5, rows = Mathf.CeilToInt(models.Count / (float)columns);
        Texture2D all = new Texture2D(columns * Side * 2, rows * Side, TextureFormat.RGB24, false);
        UnityEngine.SceneManagement.Scene studio = EditorSceneManager.NewPreviewScene();
        RenderTexture target = new RenderTexture(Side, Side, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        RenderTexture before = RenderTexture.active;
        try
        {
            GameObject eye = new GameObject("camera");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(eye, studio);
            Camera camera = eye.AddComponent<Camera>();
            camera.scene = studio;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.75f, 0.78f, 0.82f);
            camera.targetTexture = target;
            camera.orthographic = true;
            camera.nearClipPlane = 0.01f;
            foreach (Vector3 turn in new[] { new Vector3(40f, 30f, 0f), new Vector3(-30f, 200f, 0f) })
            {
                GameObject lamp = new GameObject("sun");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lamp, studio);
                Light light = lamp.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = turn.x > 0f ? 1.3f : 0.7f;
                lamp.transform.rotation = Quaternion.Euler(turn);
            }
            for (int i = 0; i < models.Count; i++)
            {
                GameObject go = Object.Instantiate(models[i]);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, studio);
                go.transform.position = Vector3.zero;
                foreach (LODGroup g in go.GetComponentsInChildren<LODGroup>())
                    g.ForceLOD(0);
                Renderer[] seen = go.GetComponentsInChildren<Renderer>();
                Bounds b = seen.Length > 0 ? seen[0].bounds : new Bounds();
                foreach (Renderer r in seen)
                    b.Encapsulate(r.bounds);
                float radius = Mathf.Max(0.05f, b.extents.magnitude);
                camera.orthographicSize = radius * 0.85f;
                camera.farClipPlane = radius * 6f;
                int x = i % columns * Side * 2, y = (rows - 1 - i / columns) * Side;
                for (int view = 0; view < 2; view++)
                {
                    Quaternion look = view == 0 ? Quaternion.Euler(18f, 35f, 0f) : Quaternion.Euler(-35f, 215f, 0f);
                    camera.transform.SetPositionAndRotation(b.center - look * Vector3.forward * radius * 3f, look);
                    camera.Render();
                    RenderTexture.active = target;
                    all.ReadPixels(new Rect(0, 0, Side, Side), x + view * Side, y);
                }
                say("   " + (i + 1) + " " + models[i].name + " " + b.size.ToString("F2"));
                Object.DestroyImmediate(go);
            }
            all.Apply();
            string folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.consoleLogPath), "Hut", "shots");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, a["name"] + ".jpg"), all.EncodeToJPG(88));
            say("sheet " + a["name"] + ": " + models.Count + " models, " + columns + " in a row, each from the side and from below");
        }
        finally
        {
            RenderTexture.active = before;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(all);
            EditorSceneManager.ClosePreviewScene(studio);
        }
    }

    private static string Short(string path)
    {
        return path.Replace("Assets/Scripts/Scatter/", "").Replace(".asset", "");
    }

    // ---------------------------------------------------------------
    // How tall the bear really is: the skin, not the box of the model.
    // Ten slices from the tail to the nose, the highest point of each.
    // ---------------------------------------------------------------
    private static void MeasureBear()
    {
        Animator bear = Object.FindObjectsOfType<Animator>(true).FirstOrDefault(x => x.runtimeAnimatorController != null && x.name.StartsWith("Bear"));
        if (bear == null)
        {
            say("ERROR no bear in the open scenes");
            return;
        }
        Transform root = bear.transform;
        SkinnedMeshRenderer[] skins = bear.GetComponentsInChildren<SkinnedMeshRenderer>().Where(k => k.sharedMesh != null).ToArray();
        say("BEAR " + PathOf(root) + " scale " + N(root.lossyScale.x) + ", skins " + string.Join(", ", skins.Select(k => k.name + " " + k.sharedMesh.vertexCount)));

        Mesh baked = new Mesh();
        AnimationMode.StartAnimationMode();
        try
        {
            foreach (AnimationClip clip in bear.runtimeAnimatorController.animationClips.Where(c => c != null).Distinct().OrderBy(c => c.name))
            {
                const int slices = 10;
                float[] average = new float[slices];
                float top = 0f, topMin = float.MaxValue, length = 0f;
                int frames = 12;
                for (int f = 0; f < frames; f++)
                {
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(root.gameObject, clip, clip.length * f / frames);
                    AnimationMode.EndSampling();

                    List<Vector3> skin = new List<Vector3>();
                    foreach (SkinnedMeshRenderer k in skins)
                    {
                        k.BakeMesh(baked, true);
                        Matrix4x4 toWorld = k.transform.localToWorldMatrix;
                        foreach (Vector3 v in baked.vertices)
                            skin.Add(Quaternion.Inverse(root.rotation) * (toWorld.MultiplyPoint3x4(v) - root.position));
                    }
                    float ground = skin.Min(v => v.y), back = skin.Min(v => v.z), nose = skin.Max(v => v.z);
                    float[] high = new float[slices];
                    foreach (Vector3 v in skin)
                    {
                        int s = Mathf.Clamp((int)((v.z - back) / (nose - back) * slices), 0, slices - 1);
                        high[s] = Mathf.Max(high[s], v.y - ground);
                    }
                    for (int s = 0; s < slices; s++)
                        average[s] += high[s] / frames;
                    top = Mathf.Max(top, high.Max());
                    topMin = Mathf.Min(topMin, high.Max());
                    length = Mathf.Max(length, nose - back);
                }
                say("   " + clip.name + " | highest point " + N(topMin) + "-" + N(top) + " m, long " + N(length) + " | tail to nose: " + string.Join(" ", average.Select(N)));
            }
        }
        finally
        {
            AnimationMode.StopAnimationMode();   // the pose comes back
            Object.DestroyImmediate(baked);
        }
    }

    private static string N(float f)
    {
        return f.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static float[] Numbers(string text)
    {
        return text.Split(',').Select(t => float.Parse(t.Trim(), CultureInfo.InvariantCulture)).ToArray();
    }
}
