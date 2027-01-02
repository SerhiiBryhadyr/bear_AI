using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// =====================================================================
// SceneDiet - what the small things of the paths cost, and how to make them cheap (1.01.2027).
// ---------------------------------------------------------------------
// WHY. The yard of the hut got ~2000 small things in one day (pebbles, twigs, tufts), each an object
// with its own LODGroup, draw call and shadow: 50 fps became 32. First measure, then merge.
// A "what" is  path~Name,Name : all things under this path whose name starts so; path * - the whole
// Zones_Hut_Shed; no ~ - everything under the path.
//   diet_rank   at=x,h,z yaw= [pitch=] [from=0] [r=90] [rounds=5] [frames=10] what=<label>:<what>;...
//               the player's camera with the flashlight on: milliseconds of a frame without each of them
//               (labels: shadow_<..> - only its shadows go; what=ROOTS - every root near by; GRASS, GRASS80, GRASS50, TREES, LAND, BASEMAP (60 m) - of the terrain; SUN - its shadow; FLASHLIGHT, FLASHSHADOW, COOKIE, RANGE (half), HARD, LAND1 (the ground in one pass), POST)
//   diet_list   what=<what>            every prefab: how many, triangles and metres of each level, shadows
//   diet_tris   at=x,h,z yaw=          whose triangles the player sees from here: objects by prefab, trees of the terrain by kind (levels by distance, 1 m = 1 m of the player)
//   diet_pipe                            the settings of the pipeline asset and of its renderer, every feature with its numbers (reads only)
//   diet_layers terrain=<name>           the layers of a terrain: pictures, sizes, numbers (reads only)
//   diet_ground terrain=<name> on=1|0    the component GroundOnePass on a terrain (its material is made when there is none); on=0 - the usual material back
//   diet_shader asset=<Assets/...shader>  what the compiler says about a shader
//   diet_mac                             what the Mac is busy with: heat, power, memory, graphics chip, top processes - before trusting a measurement
//   diet_merge  what=<path of a root>~Trail_ [to=Merged] [cell=6] [near=18] [mid=45] [least=80] [far=110]
//               its things become one mesh for a square of cell metres and a material, three levels; the things
//               are switched off (EditorOnly: not in a build), nothing is deleted
//   diet_split  under=<path of the root> [to=Merged]    the merged meshes go, the things come back
// =====================================================================
public static class SceneDiet
{
    private const string Root = "Zones_Hut_Shed";
    private const string Folder = "Assets/BaseFolder/Flora/Merged";
    private static Action<string> say;

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "diet_rank": Rank(a); return true;
            case "diet_list": List(a); return true;
            case "diet_tris": Tris(a); return true;
            case "diet_pipe": Pipe(); return true;
            case "diet_lights": Lights(int.Parse(a["n"])); return true;
            case "diet_layers": Layers(a); return true;
            case "diet_ground": Ground(a); return true;
            case "diet_shader": Errors(a["asset"]); return true;
            case "diet_mac": Mac(); return true;
            case "diet_merge": Merge(a); return true;
            case "diet_split": Split(a); return true;
        }
        return false;
    }

    private static string N(double v, string f = "0.0") { return v.ToString(f, CultureInfo.InvariantCulture); }

    private static GameObject Find(string path)
    {
        GameObject go = GameObject.Find("/" + path.TrimStart('/'));
        if (go == null)
            throw new Exception("nothing at " + path);
        return go;
    }

    // Every thing is one prefab instance: the nearest prefab root of a renderer.
    private static List<GameObject> Things(string what)
    {
        string[] p = what.Split('~');
        string[] names = p.Length > 1 ? p[1].Split(',') : null;
        GameObject root = Find(p[0] == "*" ? Root : p[0]);
        HashSet<GameObject> all = new HashSet<GameObject>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
        {
            GameObject go = PrefabUtility.GetNearestPrefabInstanceRoot(r.gameObject);
            if (go == null)
                go = r.gameObject;
            if (names == null || names.Any(n => go.name.StartsWith(n)))
                all.Add(go);
        }
        return all.ToList();
    }

    // ---------------------------------------------------------------
    private static void Rank(Dictionary<string, string> a)
    {
        float[] at = a["at"].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        int rounds = a.ContainsKey("rounds") ? int.Parse(a["rounds"]) : 5, frames = a.ContainsKey("frames") ? int.Parse(a["frames"]) : 10;
        float reach = a.ContainsKey("r") ? float.Parse(a["r"], CultureInfo.InvariantCulture) : 90f;
        FlashlightSetup.WithCamera(a, (camera, f) =>
        {
            float nearest = a.ContainsKey("from") ? float.Parse(a["from"], CultureInfo.InvariantCulture) : 0f;
            f.castShadows = true;
            f.SetLight(true);
            List<string> labels = new List<string> { "everything" };
            List<Action<bool>> off = new List<Action<bool>> { b => { } };
            Terrain[] land = Terrain.activeTerrains;
            float[] details = land.Select(t => t.detailObjectDistance).ToArray(), trees = land.Select(t => t.treeDistance).ToArray();
            Light sun = Object.FindObjectsOfType<Light>().FirstOrDefault(l => l.type == LightType.Directional && l.shadows != LightShadows.None);
            LightShadows soft = sun != null ? sun.shadows : LightShadows.None;
            string whats = a["what"];
            if (whats == "ROOTS")           // every root of the open scenes that has something to draw near by
                whats = string.Join(";", Object.FindObjectsOfType<Renderer>().Where(x => Vector2.Distance(new Vector2(x.bounds.center.x, x.bounds.center.z), new Vector2(at[0], at[2])) < reach).GroupBy(x => x.transform.root).Where(g => g.Count() > 3 && GameObject.Find("/" + g.Key.name) == g.Key.gameObject && !g.Key.name.Contains(":") && !g.Key.name.Contains(";")).OrderByDescending(g => g.Count()).Take(14).Select(g => g.Key.name.Replace(",", "") + ":" + g.Key.name));
            foreach (string one in whats.Split(';'))
            {
                string label = one.Split(':')[0];
                if (label == "GRASS") off.Add(b => { for (int i = 0; i < land.Length; i++) land[i].detailObjectDistance = b ? 0f : details[i]; });
                else if (label == "TREES") off.Add(b => { for (int i = 0; i < land.Length; i++) land[i].treeDistance = b ? 0f : trees[i]; });
                else if (label == "LAND") off.Add(b => { foreach (Terrain t in land) t.drawHeightmap = !b; });
                else if (label == "BASEMAP") { float[] basemap = land.Select(t => t.basemapDistance).ToArray(); off.Add(b => { for (int i = 0; i < land.Length; i++) land[i].basemapDistance = b ? 60f : basemap[i]; }); }
                else if (label == "GRASS80") off.Add(b => { for (int i = 0; i < land.Length; i++) land[i].detailObjectDistance = b ? Mathf.Min(80f, details[i]) : details[i]; });
                else if (label == "GRASS50") off.Add(b => { for (int i = 0; i < land.Length; i++) land[i].detailObjectDistance = b ? Mathf.Min(50f, details[i]) : details[i]; });
                else if (label == "FLASHLIGHT") off.Add(b => f.SetLight(!b));
                else if (label == "FLASHSHADOW") off.Add(b => { f.castShadows = !b; f.SetLight(true); });
                else if (label == "COOKIE") { Texture cookie = f.beam.cookie; off.Add(b => f.beam.cookie = b ? null : cookie); }
                else if (label == "RANGE") { float range = f.beam.range; say("range of the beam " + N(range) + " m, angle " + N(f.beam.spotAngle) + ", shadows " + f.beam.shadows); off.Add(b => f.beam.range = b ? range * 0.5f : range); }
                else if (label == "RING") off.Add(b => f.softBeam.Middle.enabled = !b);
                else if (label == "HARD") { LightShadows kind = f.beam.shadows; off.Add(b => f.beam.shadows = b ? LightShadows.Hard : kind); }
                else if (label == "LAND1")      // the ground in one pass with one picture: what all the passes over the layers cost
                {
                    Material[] own = land.Select(t => t.materialTemplate).ToArray();
                    Material plain = new Material(Shader.Find("Universal Render Pipeline/Lit")) { hideFlags = HideFlags.HideAndDontSave };
                    plain.SetTexture("_BaseMap", land[0].terrainData.terrainLayers[0].diffuseTexture);
                    off.Add(b => { for (int i = 0; i < land.Length; i++) land[i].materialTemplate = b ? plain : own[i]; });
                }
                else if (label == "ONEPASS") { GroundOnePass[] g = land.Select(t => t.GetComponent<GroundOnePass>()).Where(x => x != null).ToArray(); off.Add(b => { foreach (GroundOnePass x in g) { x.useOnePass = !b; x.Apply(); } }); }      // a minus here: how much dearer the usual material is
                else if (label == "POST") { var more = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(camera); off.Add(b => more.renderPostProcessing = !b); }
                else if (label == "SUN") off.Add(b => { if (sun != null) sun.shadows = b ? LightShadows.None : soft; });
                else
                {
                    Renderer[] r = Things(one.Substring(label.Length + 1)).SelectMany(g => g.GetComponentsInChildren<Renderer>()).Where(x => { float d = Vector2.Distance(new Vector2(x.bounds.center.x, x.bounds.center.z), new Vector2(at[0], at[2])); return d < reach && d >= nearest; }).ToArray();
                    ShadowCastingMode[] was = r.Select(x => x.shadowCastingMode).ToArray();
                    if (label.StartsWith("shadow"))
                        off.Add(b => { for (int i = 0; i < r.Length; i++) r[i].shadowCastingMode = b ? ShadowCastingMode.Off : was[i]; });
                    else
                        off.Add(b => { foreach (Renderer x in r) x.forceRenderingOff = b; });
                    label += " (" + r.Length + " renderers)";
                }
                labels.Add(label);
            }
            List<double>[] all = labels.Select(l => new List<double>()).ToArray();
            int[] tris = new int[labels.Count], calls = new int[labels.Count];
            Texture2D dot = new Texture2D(1, 1, TextureFormat.RGB24, false);
            RenderTexture before = RenderTexture.active;
            try
            {
                for (int round = 0; round <= rounds; round++)
                    for (int m = 0; m < labels.Count; m++)
                    {
                        off[m](true);
                        System.Diagnostics.Stopwatch w = null;
                        for (int i = 0; i <= frames; i++)
                        {
                            if (i == 1)
                                w = System.Diagnostics.Stopwatch.StartNew();    // the first frame pays for the change
                            camera.Render();
                            RenderTexture.active = camera.targetTexture;
                            dot.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);         // waits for the graphics card
                        }
                        if (round > 0)
                            all[m].Add(w.Elapsed.TotalMilliseconds / frames);
                        off[m](false);
                    }
            }
            finally
            {
                foreach (Action<bool> back in off)
                    back(false);
                RenderTexture.active = before;
                Object.DestroyImmediate(dot);
            }
            Func<List<double>, double> mid = q => q.OrderBy(v => v).ElementAt(q.Count / 2);
            double full = mid(all[0]);
            foreach (Terrain t in land)
                say("land " + t.name + " | details " + N(t.detailObjectDistance, "0") + " m, trees " + N(t.treeDistance, "0") + " m, basemap " + N(t.basemapDistance, "0") + " m, layers " + t.terrainData.terrainLayers.Length);
            say("a frame with everything: " + N(full) + " ms (best " + N(all[0].Min()) + ")");
            for (int m = 1; m < labels.Count; m++)
                say("  " + N(full - mid(all[m])).PadLeft(5) + " ms  by the best " + N(all[0].Min() - all[m].Min()).PadLeft(5) + "  " + labels[m]);
        });
    }

    // ---------------------------------------------------------------
    private static float Distance(LODGroup g, float height)
    {
        Vector3 s = g.transform.lossyScale;
        return height <= 0f ? 9999f : g.size * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)) / (2f * height * Mathf.Tan(30f * Mathf.Deg2Rad)) * QualitySettings.lodBias;
    }

    private static long Count(Renderer r)
    {
        MeshFilter f = r.GetComponent<MeshFilter>();
        return f == null || f.sharedMesh == null ? 0 : Enumerable.Range(0, f.sharedMesh.subMeshCount).Sum(i => (long)f.sharedMesh.GetIndexCount(i)) / 3;
    }

    private static void List(Dictionary<string, string> a)
    {
        foreach (string what in a["what"].Split(';'))
        {
            say(what);
            foreach (IGrouping<string, GameObject> g in Things(what).GroupBy(t => { GameObject p = PrefabUtility.GetCorrespondingObjectFromSource(t); return p == null ? t.name : p.name; }).OrderByDescending(g => g.Count()))
            {
                GameObject t = g.First();
                LODGroup lod = t.GetComponentInChildren<LODGroup>();
                Renderer[] r = t.GetComponentsInChildren<Renderer>();
                string levels = lod == null ? "no LOD " + r.Sum(x => Count(x)) + " tris" : string.Join(" / ", lod.GetLODs().Select(l => l.renderers.Where(x => x != null).Sum(x => Count(x)) + " to " + N(g.Average(x => Distance(x.GetComponentInChildren<LODGroup>(), l.screenRelativeTransitionHeight)), "0") + " m"));
                say("  " + g.Count() + " x " + g.Key + " | " + levels + " | shadows " + string.Join("/", r.Select(x => x.shadowCastingMode.ToString()).Distinct()) + " | " + string.Join(", ", r.SelectMany(x => x.sharedMaterials).Where(m => m != null).Select(m => m.name + " (" + m.shader.name + ")").Distinct()));
            }
        }
    }

    // ---------------------------------------------------------------
    private static void Tris(Dictionary<string, string> a)
    {
        FlashlightSetup.WithCamera(a, (camera, f) =>
        {
            Plane[] view = GeometryUtility.CalculateFrustumPlanes(camera);
            Vector3 eye = camera.transform.position;
            Dictionary<string, long> sum = new Dictionary<string, long>();
            Dictionary<string, int> many = new Dictionary<string, int>();
            Action<string, long> add = (k, n) => { sum.TryGetValue(k, out long s); sum[k] = s + n; many.TryGetValue(k, out int c); many[k] = c + 1; };
            HashSet<Renderer> inLod = new HashSet<Renderer>();
            foreach (LODGroup g in Object.FindObjectsOfType<LODGroup>())
            {
                LOD[] l = g.GetLODs();
                foreach (Renderer r in l.SelectMany(x => x.renderers)) if (r != null) inLod.Add(r);
                float d = Vector3.Distance(eye, g.transform.TransformPoint(g.localReferencePoint));
                if (d > 230f) continue;
                for (int i = 0; i < l.Length; i++)
                    if (d <= Distance(g, l[i].screenRelativeTransitionHeight))
                    {
                        long n = l[i].renderers.Where(r => r != null && r.enabled && GeometryUtility.TestPlanesAABB(view, r.bounds)).Sum(r => Count(r));
                        if (n > 0) add(Name(g.gameObject) + " L" + i, n);
                        break;
                    }
            }
            foreach (MeshRenderer r in Object.FindObjectsOfType<MeshRenderer>())
                if (!inLod.Contains(r) && r.enabled && Vector3.Distance(eye, r.bounds.center) < 230f && GeometryUtility.TestPlanesAABB(view, r.bounds))
                    add(Name(r.gameObject) + " no LOD", Count(r));
            long objects = sum.Values.Sum();
            say("objects: " + N(objects / 1e6) + " M triangles, " + many.Values.Sum() + " things");
            foreach (string k in sum.Keys.OrderByDescending(k => sum[k]).Take(a.ContainsKey("top") ? int.Parse(a["top"]) : 22))
                say("  " + N(sum[k] / 1000.0, "0").PadLeft(6) + " k  " + many[k] + " x " + k);
            sum.Clear(); many.Clear();
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TreePrototype[] kinds = t.terrainData.treePrototypes;
                foreach (TreeInstance tree in t.terrainData.treeInstances)
                {
                    Vector3 p = Vector3.Scale(tree.position, t.terrainData.size) + t.transform.position;
                    float d = Vector3.Distance(eye, p);
                    if (d > Mathf.Min(t.treeDistance, 230f) || !GeometryUtility.TestPlanesAABB(view, new Bounds(p + Vector3.up * 6f, new Vector3(9f, 14f, 9f)))) continue;
                    GameObject prefab = kinds[tree.prototypeIndex].prefab;
                    if (prefab == null) continue;
                    LODGroup g = prefab.GetComponentInChildren<LODGroup>();
                    if (g == null) { add(prefab.name + " no LOD", prefab.GetComponentsInChildren<Renderer>().Sum(r => Count(r))); continue; }
                    LOD[] l = g.GetLODs();
                    for (int i = 0; i < l.Length; i++)
                        if (d <= Distance(g, l[i].screenRelativeTransitionHeight) * tree.heightScale)
                        {
                            add(prefab.name + " L" + i, l[i].renderers.Where(r => r != null).Sum(r => Count(r)));
                            break;
                        }
                }
            }
            say("trees of the terrain: " + N(sum.Values.Sum() / 1e6) + " M triangles, " + many.Values.Sum() + " trees");
            foreach (string k in sum.Keys.OrderByDescending(k => sum[k]).Take(14))
                say("  " + N(sum[k] / 1000.0, "0").PadLeft(6) + " k  " + many[k] + " x " + k);
        });
    }

    private static void Layers(Dictionary<string, string> a)
    {
        Terrain t = Terrain.activeTerrains.First(x => x.name == a["terrain"]);
        Material m = t.materialTemplate;
        say(t.name + " | material " + AssetDatabase.GetAssetPath(m) + " | " + string.Join(" ", m.shaderKeywords) + " | instanced " + t.drawInstanced + " | size " + t.terrainData.size + " | holes " + t.terrainData.holesResolution);
        int i = 0;
        foreach (TerrainLayer l in t.terrainData.terrainLayers)
        {
            Func<Texture2D, string> p = x => x == null ? "-" : x.name + " " + x.width + "x" + x.height + " " + x.format + (UnityEngine.Experimental.Rendering.GraphicsFormatUtility.HasAlphaChannel(x.graphicsFormat) ? " alpha" : "");
            say("  " + i++ + " " + l.name + " | " + p(l.diffuseTexture) + " | normal " + p(l.normalMapTexture) + " x" + N(l.normalScale, "0.##") + " | mask " + p(l.maskMapTexture) + " | tile " + l.tileSize.ToString("F2") + " off " + l.tileOffset.ToString("F2") + " | smooth " + N(l.smoothness, "0.##") + " metal " + N(l.metallic, "0.##") + " | tint " + l.diffuseRemapMin.ToString("F2") + " " + l.diffuseRemapMax.ToString("F2") + " | mask " + l.maskMapRemapMin.ToString("F2") + " " + l.maskMapRemapMax.ToString("F2"));
        }
    }

    private static void Ground(Dictionary<string, string> a)
    {
        Terrain t = Terrain.activeTerrains.First(x => x.name == a["terrain"]);
        GroundOnePass g = t.GetComponent<GroundOnePass>();
        if (g == null)
        {
            const string path = "Assets/Scripts/World/Ground/TerrainOnePass.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Bear/Terrain One Pass")) { enableInstancing = true };
                m.EnableKeyword("_TERRAIN_INSTANCED_PERPIXEL_NORMAL");
                AssetDatabase.CreateAsset(m, path);
            }
            Material old = t.materialTemplate;
            g = t.gameObject.AddComponent<GroundOnePass>();
            g.usual = old;
            g.onePass = m;
        }
        g.useOnePass = !a.ContainsKey("on") || a["on"] == "1";
        g.Apply();
        EditorUtility.SetDirty(g);
        EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
        say(t.name + ": one pass " + g.useOnePass + ", material " + t.materialTemplate.name + ", before " + g.usual.name + ", layers " + t.terrainData.terrainLayers.Length);
    }

    private static void Mac()
    {
        int me = System.Diagnostics.Process.GetCurrentProcess().Id;
        MacStats.Sample(me);
        System.Threading.Thread.Sleep(1500);
        MacSnapshot s = MacStats.Sample(me);
        say("heat " + MacStats.ThermalState() + ", low power " + MacStats.LowPowerMode() + ", power " + MacStats.PowerSource() + " | CPU " + N(s.CpuTotalPercent, "0") + "%, GPU " + N(s.GpuPercent, "0") + "% | memory free " + N(s.FreePercent, "0") + "%, swap " + N(s.SwapUsedMB, "0") + " MB, in " + N(s.SwapInMB, "0") + " out " + N(s.SwapOutMB, "0") + " MB");
        say("  " + string.Join(", ", s.TopProcesses.Select(p => p.Name + " " + N(p.Cpu, "0") + "% " + N(p.RssMB, "0") + " MB")));
    }

    private static void Errors(string path)
    {
        Shader s = AssetDatabase.LoadAssetAtPath<Shader>(path);
        say(path + " | supported " + s.isSupported + " | errors " + ShaderUtil.ShaderHasError(s) + " | passes " + s.passCount);
        foreach (var m in ShaderUtil.GetShaderMessages(s).GroupBy(x => x.message + " | " + x.file + ":" + x.line + " | " + x.platform + " " + x.severity).Take(14))
            say("  " + m.Key + " x" + m.Count() + " " + m.First().messageDetails.Replace("\n", " ").Substring(0, Mathf.Min(300, m.First().messageDetails.Length)));
    }

    // How many lights besides the sun an object takes. For a trial: nothing is saved, but put it back.
    private static void Lights(int n)
    {
        SerializedObject s = new SerializedObject(GraphicsSettings.currentRenderPipeline);
        SerializedProperty p = s.FindProperty("m_AdditionalLightsPerObjectLimit");
        int was = p.intValue;
        p.intValue = n;
        s.ApplyModifiedPropertiesWithoutUndo();
        say("lights for an object: was " + was + ", now " + n);
    }

    private static void Pipe()
    {
        Object asset = GraphicsSettings.currentRenderPipeline;
        say("pipeline " + AssetDatabase.GetAssetPath(asset));
        Show(asset, "  ");
        SerializedProperty list = new SerializedObject(asset).FindProperty("m_RendererDataList");
        for (int i = 0; i < list.arraySize; i++)
        {
            Object renderer = list.GetArrayElementAtIndex(i).objectReferenceValue;
            if (renderer == null) continue;
            say("renderer " + i + " " + AssetDatabase.GetAssetPath(renderer));
            Show(renderer, "  ");
            foreach (Object feature in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(renderer)).Where(o => o != renderer && o != null))
            {
                say("  feature " + feature.name + " (" + feature.GetType().Name + ")");
                Show(feature, "    ");
            }
        }
    }

    private static void Show(Object o, string pad)
    {
        SerializedProperty p = new SerializedObject(o).GetIterator();
        List<string> row = new List<string>();
        for (bool deep = true; p.NextVisible(deep); deep = p.propertyType == SerializedPropertyType.Generic)
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: case SerializedPropertyType.LayerMask: row.Add(p.name + "=" + p.intValue); break;
                case SerializedPropertyType.Boolean: row.Add(p.name + "=" + (p.boolValue ? 1 : 0)); break;
                case SerializedPropertyType.Float: row.Add(p.name + "=" + N(p.floatValue, "0.###")); break;
                case SerializedPropertyType.Enum: row.Add(p.name + "=" + p.enumValueIndex + (p.enumValueIndex >= 0 && p.enumValueIndex < p.enumDisplayNames.Length ? "/" + p.enumDisplayNames[p.enumValueIndex] : "")); break;
            }
        say(pad + string.Join(" | ", row));
    }

    private static string Name(GameObject go)
    {
        GameObject root = PrefabUtility.GetNearestPrefabInstanceRoot(go), p = root == null ? null : PrefabUtility.GetCorrespondingObjectFromSource(root);
        return p == null ? go.name : p.name;
    }

    // Levels of a square (metres from its middle): up to near - the model the player saw before at 2-3 m; up to
    // mid and further - the same things with fewer triangles (points nearer than a tenth, then a sixth of the thing melt
    // into one). EVERY thing is in every level: on 1.01 the small ones were left out of the last one, so a whole square
    // of pebbles appeared 26 m before the player. A square is gone not nearer than least (a pebble of 8 cm is one pixel there).
    // Things with shadows keep them. The square lies inside the root that planted the things: kit_plant of that root takes
    // the merged meshes away too. After a merge: pop_walk.
    private static void Merge(Dictionary<string, string> a)
    {
        string root = a["what"].Split('~')[0], to = a.ContainsKey("to") ? a["to"] : "Merged";
        Func<string, float, float> number = (k, no) => a.ContainsKey(k) ? float.Parse(a[k], CultureInfo.InvariantCulture) : no;
        float cell = number("cell", 6f), near = number("near", 18f), mid = number("mid", 45f), least = number("least", 80f), far = number("far", 110f);
        Transform parent = Find(root).transform;
        if (parent.Find(to) != null)
            throw new Exception(root + "/" + to + " is there already: diet_split under=" + root + " | to=" + to);
        List<GameObject> things = Things(a["what"]).Where(t => t.GetComponentInChildren<Collider>() == null).ToList();
        if (things.Count == 0)
        {
            say(root + ": nothing to merge");
            return;
        }
        Transform home = new GameObject(to).transform;
        home.SetParent(parent, false);
        home.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        if (!AssetDatabase.IsValidFolder(Folder))
            AssetDatabase.CreateFolder("Assets/BaseFolder/Flora", "Merged");
        string path = Folder + "/" + parent.name + "_" + to + ".asset";
        AssetDatabase.DeleteAsset(path);
        Mesh shelf = null;
        long[] tris = new long[3];
        int squares = 0, drawn = 0;
        Dictionary<Mesh, Mesh> open = new Dictionary<Mesh, Mesh>(), half = new Dictionary<Mesh, Mesh>(), thin = new Dictionary<Mesh, Mesh>();
        foreach (IGrouping<Vector2Int, GameObject> square in things.GroupBy(t => new Vector2Int(Mathf.FloorToInt(t.transform.position.x / cell), Mathf.FloorToInt(t.transform.position.z / cell))))
        {
            GameObject chunk = new GameObject("Square_" + square.Key.x + "_" + square.Key.y);
            chunk.transform.SetParent(home, false);
            chunk.transform.position = new Vector3(square.Average(t => t.transform.position.x), square.Average(t => t.transform.position.y), square.Average(t => t.transform.position.z));
            float last = Mathf.Clamp(square.Max(t => Gone(t)), least, far);
            LOD[] lods = new LOD[3];
            for (int level = 0; level < 3; level++)
            {
                Dictionary<KeyValuePair<Material, bool>, List<CombineInstance>> parts = new Dictionary<KeyValuePair<Material, bool>, List<CombineInstance>>();
                foreach (GameObject t in square)
                {
                    foreach (Renderer r in Seen(t, 3f))
                    {
                        Mesh its = r.GetComponent<MeshFilter>().sharedMesh;
                        if (!open.ContainsKey(its)) { open[its] = Open(its); half[its] = Thin(open[its], 10f); thin[its] = Thin(open[its], 6f); }
                        Mesh m = level == 0 ? open[its] : level == 1 ? half[its] : thin[its];
                        for (int s = 0; s < m.subMeshCount; s++)
                        {
                            KeyValuePair<Material, bool> k = new KeyValuePair<Material, bool>(r.sharedMaterials[Mathf.Min(s, r.sharedMaterials.Length - 1)], r.shadowCastingMode != ShadowCastingMode.Off);
                            if (!parts.ContainsKey(k)) parts[k] = new List<CombineInstance>();
                            parts[k].Add(new CombineInstance { mesh = m, subMeshIndex = s, transform = chunk.transform.worldToLocalMatrix * r.transform.localToWorldMatrix });
                        }
                    }
                }
                List<Renderer> made = new List<Renderer>();
                foreach (KeyValuePair<KeyValuePair<Material, bool>, List<CombineInstance>> p in parts)
                {
                    Mesh m = new Mesh { name = square.Key.x + "_" + square.Key.y + "_L" + level + "_" + p.Key.Key.name, indexFormat = p.Value.Sum(c => c.mesh.vertexCount) < 65000 ? IndexFormat.UInt16 : IndexFormat.UInt32 };
                    m.CombineMeshes(p.Value.ToArray(), true, true, false);
                    if (shelf == null) { shelf = m; AssetDatabase.CreateAsset(m, path); }
                    else AssetDatabase.AddObjectToAsset(m, path);
                    GameObject go = new GameObject("LOD" + level + "_" + p.Key.Key.name);
                    go.transform.SetParent(chunk.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = m;
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = p.Key.Key;
                    mr.shadowCastingMode = p.Key.Value ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    made.Add(mr);
                    drawn++;
                    tris[level] += m.GetIndexCount(0) / 3;
                }
                lods[level] = new LOD(0.9f - level * 0.1f, made.ToArray());
            }
            LODGroup group = chunk.AddComponent<LODGroup>();
            group.SetLODs(lods);
            group.RecalculateBounds();
            float whole = group.size / (2f * Mathf.Tan(30f * Mathf.Deg2Rad));
            float[] metres = { near, mid, last };
            for (int i = 0; i < 3; i++)
                lods[i].screenRelativeTransitionHeight = Mathf.Min(0.97f - i * 0.01f, whole / metres[i]);
            group.SetLODs(lods);
            squares++;
        }
        foreach (Mesh m in open.Values.Concat(half.Values).Concat(thin.Values))
            Object.DestroyImmediate(m);
        foreach (GameObject t in things)
        {
            t.SetActive(false);
            t.tag = "EditorOnly";
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(parent.gameObject.scene);
        say(root + ": " + things.Count + " things -> " + squares + " squares, " + drawn + " meshes | triangles " + string.Join(" / ", tris));
    }

    // From how far the thing itself is not drawn any more.
    private static float Gone(GameObject t)
    {
        LODGroup g = t.GetComponentInChildren<LODGroup>();
        return g == null ? 999f : Distance(g, g.GetLODs().Last().screenRelativeTransitionHeight);
    }

    // What the player sees of a thing from so many metres.
    private static IEnumerable<Renderer> Seen(GameObject t, float metres)
    {
        LODGroup g = t.GetComponentInChildren<LODGroup>();
        if (g == null)
            return t.GetComponentsInChildren<Renderer>();
        LOD[] l = g.GetLODs();
        int at = 0;
        while (at < l.Length - 1 && Distance(g, l[at].screenRelativeTransitionHeight) < metres)
            at++;
        return l[at].renderers.Where(r => r != null);
    }

    // Models are imported without Read/Write: CombineMeshes gives nothing for them, so first a copy it may read.
    private static Mesh Open(Mesh m)
    {
        using (Mesh.MeshDataArray all = MeshUtility.AcquireReadOnlyMeshData(m))
        {
            Mesh.MeshData d = all[0];
            Mesh r = new Mesh { indexFormat = m.indexFormat };
            var three = new Unity.Collections.NativeArray<Vector3>(d.vertexCount, Unity.Collections.Allocator.Temp);
            var two = new Unity.Collections.NativeArray<Vector2>(d.vertexCount, Unity.Collections.Allocator.Temp);
            var four = new Unity.Collections.NativeArray<Vector4>(d.vertexCount, Unity.Collections.Allocator.Temp);
            d.GetVertices(three); r.SetVertices(three);
            if (d.HasVertexAttribute(VertexAttribute.Normal)) { d.GetNormals(three); r.SetNormals(three); }
            if (d.HasVertexAttribute(VertexAttribute.Tangent)) { d.GetTangents(four); r.SetTangents(four); }
            if (d.HasVertexAttribute(VertexAttribute.TexCoord0)) { d.GetUVs(0, two); r.SetUVs(0, two); }
            if (d.HasVertexAttribute(VertexAttribute.Color)) { var c = new Unity.Collections.NativeArray<Color32>(d.vertexCount, Unity.Collections.Allocator.Temp); d.GetColors(c); r.SetColors(c); c.Dispose(); }
            r.subMeshCount = d.subMeshCount;
            for (int s = 0; s < d.subMeshCount; s++)
            {
                var index = new Unity.Collections.NativeArray<int>(d.GetSubMesh(s).indexCount, Unity.Collections.Allocator.Temp);
                d.GetIndices(index, s);
                r.SetIndices(index, MeshTopology.Triangles, s);
                index.Dispose();
            }
            three.Dispose(); two.Dispose(); four.Dispose();
            return r;
        }
    }

    private static Mesh Thin(Mesh m, float parts)
    {
        Vector3[] v = m.vertices, n = m.normals;
        Vector2[] uv = m.uv;
        Vector4[] tangents = m.tangents;
        float step = Mathf.Max(m.bounds.size.x, m.bounds.size.y, m.bounds.size.z) / parts;
        Dictionary<Vector3Int, int> at = new Dictionary<Vector3Int, int>();
        int[] to = new int[v.Length];
        List<Vector3> nv = new List<Vector3>(), nn = new List<Vector3>();
        List<Vector2> nu = new List<Vector2>();
        List<Vector4> nt = new List<Vector4>();
        List<int> many = new List<int>();
        for (int i = 0; i < v.Length; i++)
        {
            Vector3Int k = Vector3Int.FloorToInt((v[i] - m.bounds.min) / step);
            if (!at.TryGetValue(k, out int j))
            {
                j = at[k] = nv.Count;
                nv.Add(Vector3.zero); nn.Add(Vector3.zero); many.Add(0);
                nu.Add(uv.Length > 0 ? uv[i] : Vector2.zero);
                nt.Add(tangents.Length > 0 ? tangents[i] : new Vector4(1f, 0f, 0f, 1f));
            }
            nv[j] += v[i]; nn[j] += n[i]; many[j]++;
            to[i] = j;
        }
        Mesh r = new Mesh { subMeshCount = m.subMeshCount };
        r.SetVertices(nv.Select((p, i) => p / many[i]).ToList());
        r.SetNormals(nn.Select(p => p.normalized).ToList());
        r.SetUVs(0, nu);
        r.SetTangents(nt);
        for (int s = 0; s < m.subMeshCount; s++)
        {
            int[] t = m.GetTriangles(s);
            List<int> o = new List<int>();
            for (int i = 0; i < t.Length; i += 3)
                if (to[t[i]] != to[t[i + 1]] && to[t[i + 1]] != to[t[i + 2]] && to[t[i]] != to[t[i + 2]])
                    o.AddRange(new[] { to[t[i]], to[t[i + 1]], to[t[i + 2]] });
            r.SetTriangles(o, s);
        }
        return r;
    }

    private static void Split(Dictionary<string, string> a)
    {
        Transform parent = Find(a["under"]).transform, home = parent.Find(a.ContainsKey("to") ? a["to"] : "Merged");
        int back = 0;
        foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
            if (t.CompareTag("EditorOnly") && !t.gameObject.activeSelf)
            {
                t.gameObject.SetActive(true);
                t.tag = "Untagged";
                back++;
            }
        EditorSceneManager.MarkSceneDirty(parent.gameObject.scene);
        if (home != null)
        {
            AssetDatabase.DeleteAsset(Folder + "/" + parent.name + "_" + home.name + ".asset");
            Object.DestroyImmediate(home.gameObject);
        }
        say(a["under"] + ": back " + back + " things");
    }
}
// (flashlight_photo before a measurement makes every frame 2.5 times longer until the scripts are loaded again: rf.sh first)
