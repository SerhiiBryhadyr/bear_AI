using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// =====================================================================
// GroundKit (30.12) - ground textures (terrain layers) near the player.
// Editor only. Commands come through HutInteriorBuilder.
//
// WHY. The layers of the user are stretched for mountains (tile 15-30 m): near
// the player such ground is blurred and its stones are huge. A smaller tile in
// the same layer would spoil the mountains, so the ground near the player gets
// COPIES of the layers with sizes of their own. His layers are never changed.
//
//   ground_layers [at=x,z]      every layer of the project: picture, size, tile, square metres
//                               on each terrain, normal maps lying next to it (reads only)
//   ground_copy   at= from= name= tile= [slot=]
//                               a copy of a layer goes into the terrain; only into an empty slot
//                               (0 m2 painted) or at the end of the list
//   ground_set    name= [tile=] [offset=x,z] [normal=path|none] [bump=] [smooth=] [tint=r,g,b]
//                               only the copies, never a layer of the user
//   ground_back   at= file=     the list of layers as it was before ground_copy
//   ground_photo  name= at=x,h,z yaw= pitch= | at=x,z size=   [bare=1] [sun=height,turn]
//                               bare - only the ground, nothing that stands or grows on it
//   ground_where  at= slot=     where on the terrain a layer is painted (reads only)
//   ground_dump   prefab= name= the first LOD of a prefab as text: points, triangles, material (reads only)
//   ground_model  file= name= material= [gone=0.012] [shadow=1] [tint=r,g,b]
//                               a small prefab in Flora/Ground_Near from such a text (twigs for the path)
//   ground_grass  at= [align=0..1] [only=part of a name] | at= back=file
//                               how much the terrain grass leans with the slope: 0 - always upright (one edge of a wide
//                               tuft hangs over the slope), 1 - lies as the ground does; without align - reads only
// =====================================================================
public static class GroundKit
{
    private const string Flora = "Assets/BaseFolder/Flora";
    private const string Near = Flora + "/Ground_Near";

    // Less than this on the whole terrain (m2) means that the slot is not used.
    private const double Nothing = 0.5;

    private static Action<string> say;

    private static string Exchange => Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut");

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "ground_layers": Layers(a); return true;
            case "ground_copy": Copy(a); return true;
            case "ground_set": Set(a); return true;
            case "ground_back": Back(a); return true;
            case "ground_photo": Photo(a); return true;
            case "ground_where": Where(a); return true;
            case "ground_dump": Dump(a); return true;
            case "ground_model": Model(a); return true;
            case "ground_grass": Grass(a); return true;
        }
        return false;
    }

    // ---------------------------------------------------------------
    // Terrain grass on slopes. Only the lean is changed: neither the kinds nor the painted cells.
    // ---------------------------------------------------------------
    private static void Grass(Dictionary<string, string> a)
    {
        TerrainData d = At(a).terrainData;
        DetailPrototype[] kinds = d.detailPrototypes;
        string folder = Path.Combine(Exchange, "map");
        if (a.ContainsKey("back"))
        {
            string[] old = File.ReadAllLines(Path.Combine(folder, a["back"]));
            if (old.Length != kinds.Length) { say("the list has " + old.Length + " kinds, the terrain " + kinds.Length + ": nothing is changed"); return; }
            for (int i = 0; i < kinds.Length; i++)
                kinds[i].alignToGround = float.Parse(old[i].Split('|')[1], CultureInfo.InvariantCulture);
        }
        else if (a.ContainsKey("align"))
        {
            string file = "grass_align_before_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".txt";
            File.WriteAllLines(Path.Combine(folder, file), kinds.Select(k => Kind(k) + "|" + k.alignToGround.ToString(CultureInfo.InvariantCulture)));
            say("old values: " + file);
            float lean = Mathf.Clamp01(float.Parse(a["align"], CultureInfo.InvariantCulture));
            foreach (DetailPrototype k in kinds.Where(k => k.usePrototypeMesh && (!a.ContainsKey("only") || Kind(k).Contains(a["only"]))))
                k.alignToGround = lean;
        }
        if (a.ContainsKey("back") || a.ContainsKey("align"))
        {
            Undo.RegisterCompleteObjectUndo(d, "Grass on slopes");
            d.detailPrototypes = kinds;
            EditorUtility.SetDirty(d);
        }
        for (int i = 0; i < kinds.Length; i++)
            say("   " + i + " " + Kind(kinds[i]) + " | align " + N(kinds[i].alignToGround) + " | instancing " + kinds[i].useInstancing + " | " + kinds[i].renderMode + " | jitter " + N(kinds[i].positionJitter));
    }

    private static string Kind(DetailPrototype k)
    {
        return k.prototype != null ? k.prototype.name : k.prototypeTexture != null ? k.prototypeTexture.name : "-";
    }

    // ---------------------------------------------------------------
    // What there is. Changes nothing.
    // ---------------------------------------------------------------
    private static void Layers(Dictionary<string, string> a)
    {
        Terrain[] terrains = a.ContainsKey("at") ? new[] { At(a) } : Terrain.activeTerrains;
        Dictionary<TerrainLayer, List<string>> used = new Dictionary<TerrainLayer, List<string>>();
        foreach (Terrain t in terrains)
        {
            TerrainData d = t.terrainData;
            double[] metres = Metres(d);
            say("TERRAIN " + t.name + " at " + t.transform.position.ToString("F0") + ", cells " + d.alphamapWidth + " of " + N(d.size.x / d.alphamapWidth) + " m, layers " + d.alphamapLayers +
                ", sharp up to " + N(t.basemapDistance) + " m, material " + (t.materialTemplate != null ? t.materialTemplate.shader.name : "none") + ", asset " + AssetDatabase.GetAssetPath(d));
            Texture2D[] maps = d.alphamapTextures;
            if (maps.Length > 0)
                say("   paint maps: " + maps.Length + " of " + maps[0].width + "x" + maps[0].height + ", " + maps[0].format + ", mips " + maps[0].mipmapCount + ", memory " + N(maps.Sum(m => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m)) / 1048576f) + " MB; heights " + d.heightmapResolution + ", grass " + d.detailResolution);
            for (int i = 0; i < metres.Length; i++)
            {
                TerrainLayer l = d.terrainLayers[i];
                say("   slot " + i + " | " + (l != null ? l.name : "EMPTY") + " | " + metres[i].ToString("F1", CultureInfo.InvariantCulture) + " m2");
                if (l == null)
                    continue;
                if (!used.ContainsKey(l))
                    used[l] = new List<string>();
                used[l].Add(t.name + " " + metres[i].ToString("F0", CultureInfo.InvariantCulture));
            }
        }
        say("quality: mip limit " + QualitySettings.globalTextureMipmapLimit + ", streaming " + QualitySettings.streamingMipmapsActive + ", aniso " + QualitySettings.anisotropicFiltering);

        string folder = Path.Combine(Exchange, "layers");
        Directory.CreateDirectory(folder);
        int n = 0;
        foreach (string path in AssetDatabase.FindAssets("t:TerrainLayer").Select(g => AssetDatabase.GUIDToAssetPath(g)).Where(p => p.StartsWith("Assets/")).Distinct().OrderBy(p => p))
        {
            TerrainLayer l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (l == null)
                continue;
            n++;
            Texture2D colour = l.diffuseTexture;
            string where = used.ContainsKey(l) ? string.Join("; ", used[l]) : "-";
            say("LAYER " + n + " | " + l.name + " | tile " + N(l.tileSize.x) + " | " + About(colour) + " | normal " + (l.normalMapTexture != null ? About(l.normalMapTexture) + " x" + N(l.normalScale) : "no") +
                " | smooth " + N(l.smoothness) + " | on " + where + " | " + path);
            if (colour == null)
                continue;
            say("      beside: " + Beside(AssetDatabase.GetAssetPath(colour)));
            SavePicture(colour, 640, Path.Combine(folder, n.ToString("000") + ".jpg"));
        }
        say(n + " layers, pictures in Hut/layers");
    }

    // Square metres of every layer, all the cells counted.
    private static double[] Metres(TerrainData d)
    {
        int w = d.alphamapWidth, h = d.alphamapHeight;
        double[] sum = new double[d.alphamapLayers];
        const int Rows = 64;
        for (int y = 0; y < h; y += Rows)
        {
            float[,,] map = d.GetAlphamaps(0, y, w, Mathf.Min(Rows, h - y));
            int rows = map.GetLength(0);
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < w; i++)
                    for (int l = 0; l < sum.Length; l++)
                        sum[l] += map[j, i, l];
        }
        double cell = (double)d.size.x / w * d.size.z / h;
        for (int l = 0; l < sum.Length; l++)
            sum[l] *= cell;
        return sum;
    }

    private static string About(Texture2D t)
    {
        if (t == null)
            return "no texture";
        TextureImporter i = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
        return t.name + " " + t.width + "x" + t.height + (i != null ? " (max " + i.maxTextureSize + ", " + t.format + ", mips " + (i.mipmapEnabled ? "yes" : "NO") + ")" : "");
    }

    // Other pictures of the same set, that lie next to the colour (normal, roughness).
    private static string Beside(string asset)
    {
        string folder = Path.GetDirectoryName(asset);
        string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), folder);
        if (!Directory.Exists(full))
            return folder;
        string[] signs = { "nor", "nrm", "rough", "_arm", "disp", "height", "_ao", "bump" };
        string[] files = Directory.GetFiles(full).Select(f => Path.GetFileName(f)).Where(f => !f.EndsWith(".meta") && signs.Any(s => f.ToLowerInvariant().Contains(s))).Take(12).ToArray();
        return folder + ": " + (files.Length > 0 ? string.Join(", ", files) : "nothing");
    }

    private static void SavePicture(Texture t, int size, string file)
    {
        RenderTexture target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture before = RenderTexture.active;
        Graphics.Blit(t, target);
        RenderTexture.active = target;
        Texture2D picture = new Texture2D(size, size, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
        picture.Apply();
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(target);
        File.WriteAllBytes(file, picture.EncodeToJPG(90));
        Object.DestroyImmediate(picture);
    }

    // ---------------------------------------------------------------
    // A copy of a layer for the ground near the player.
    // ---------------------------------------------------------------
    private static void Copy(Dictionary<string, string> a)
    {
        TerrainData d = At(a).terrainData;
        TerrainLayer[] list = d.terrainLayers;
        TerrainLayer from = FindLayer(a["from"]);
        string path = Near + "/" + a["name"] + ".terrainlayer";
        TerrainLayer copy = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
        if (copy != null && Array.IndexOf(list, copy) >= 0)
        {
            say("! " + a["name"] + " is already in slot " + Array.IndexOf(list, copy) + ": ground_set changes it");
            return;
        }

        int slot = a.ContainsKey("slot") ? int.Parse(a["slot"], CultureInfo.InvariantCulture) : list.Length;
        if (slot < 0 || slot > list.Length)
        {
            say("! slot " + slot + ": the terrain has " + list.Length);
            return;
        }
        if (slot < list.Length)
        {
            double there = Metres(d)[slot];
            if (there > Nothing)
            {
                say("! slot " + slot + " is used: " + (list[slot] != null ? list[slot].name : "empty") + " " + there.ToString("F1", CultureInfo.InvariantCulture) + " m2 - nothing done");
                return;
            }
        }

        // The old list is kept: ground_back returns it.
        string keep = "layers_before_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".txt";
        Directory.CreateDirectory(Path.Combine(Exchange, "map"));
        File.WriteAllLines(Path.Combine(Exchange, "map", keep), list.Select(l => l != null ? AssetDatabase.GetAssetPath(l) : "-"));

        if (copy == null)
        {
            if (!AssetDatabase.IsValidFolder(Near))
                AssetDatabase.CreateFolder(Flora, "Ground_Near");
            if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(from), path))
            {
                say("! could not copy " + from.name);
                return;
            }
            copy = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
        }
        float tile = float.Parse(a["tile"], CultureInfo.InvariantCulture);
        copy.tileSize = new Vector2(tile, tile);
        copy.tileOffset = Vector2.zero;
        EditorUtility.SetDirty(copy);
        AssetDatabase.SaveAssetIfDirty(copy);

        string old = slot < list.Length && list[slot] != null ? list[slot].name : "nothing";
        List<TerrainLayer> now = list.ToList();
        if (slot == list.Length)
            now.Add(copy);
        else
            now[slot] = copy;
        d.terrainLayers = now.ToArray();
        EditorUtility.SetDirty(d);
        say("slot " + slot + ": " + copy.name + " (copy of " + from.name + ", tile " + N(tile) + ") instead of " + old + "; layers " + d.alphamapLayers + "; old list: " + keep);
    }

    private static void Set(Dictionary<string, string> a)
    {
        TerrainLayer l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(Near + "/" + a["name"] + ".terrainlayer");
        if (l == null)
        {
            say("! no copy named " + a["name"] + " in " + Near + " (layers of the user are not changed)");
            return;
        }
        if (a.ContainsKey("tile"))
        {
            float tile = float.Parse(a["tile"], CultureInfo.InvariantCulture);
            l.tileSize = new Vector2(tile, tile);
        }
        if (a.ContainsKey("offset"))
        {
            float[] o = Numbers(a["offset"]);
            l.tileOffset = new Vector2(o[0], o[1]);
        }
        if (a.TryGetValue("normal", out string normal))
        {
            Texture2D bumps = normal == "none" ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(normal);
            if (normal != "none" && bumps == null)
            {
                say("! no picture " + normal);
                return;
            }
            TextureImporter i = bumps != null ? AssetImporter.GetAtPath(normal) as TextureImporter : null;
            if (i != null && i.textureType != TextureImporterType.NormalMap)
                say("! " + bumps.name + " is not imported as a normal map: it will look wrong");
            l.normalMapTexture = bumps;
        }
        if (a.ContainsKey("bump"))
            l.normalScale = float.Parse(a["bump"], CultureInfo.InvariantCulture);
        if (a.ContainsKey("smooth"))
            l.smoothness = float.Parse(a["smooth"], CultureInfo.InvariantCulture);
        if (a.ContainsKey("tint"))
        {
            float[] c = Numbers(a["tint"]);
            l.diffuseRemapMin = Vector4.zero;
            l.diffuseRemapMax = new Vector4(c[0], c[1], c[2], l.diffuseRemapMax.w);
        }
        EditorUtility.SetDirty(l);
        AssetDatabase.SaveAssetIfDirty(l);
        say(l.name + ": tile " + N(l.tileSize.x) + ", normal " + (l.normalMapTexture != null ? l.normalMapTexture.name + " x" + N(l.normalScale) : "no") + ", smooth " + N(l.smoothness) + ", tint " + l.diffuseRemapMax.ToString("F2"));
    }

    // The list of layers from a file. The ground must be repainted first: a slot that is still painted would change its look.
    private static void Back(Dictionary<string, string> a)
    {
        TerrainData d = At(a).terrainData;
        string[] paths = File.ReadAllLines(Path.Combine(Exchange, "map", a["file"])).Where(p => p.Trim().Length > 0).ToArray();
        TerrainLayer[] list = paths.Select(p => p == "-" ? null : AssetDatabase.LoadAssetAtPath<TerrainLayer>(p)).ToArray();
        double[] metres = Metres(d);
        TerrainLayer[] now = d.terrainLayers;
        for (int i = 0; i < now.Length; i++)
        {
            if ((i >= list.Length || list[i] != now[i]) && metres[i] > Nothing)
            {
                say("! slot " + i + " (" + (now[i] != null ? now[i].name : "empty") + ") is still painted: " + metres[i].ToString("F1", CultureInfo.InvariantCulture) + " m2 - restore the ground first");
                return;
            }
        }
        d.terrainLayers = list;
        EditorUtility.SetDirty(d);
        say("layers as in " + a["file"] + ": " + d.alphamapLayers);
    }

    // ---------------------------------------------------------------
    // Photos of the ground: repeats and blur are seen only without the grass.
    // ---------------------------------------------------------------
    private static void Photo(Dictionary<string, string> a)
    {
        float[] at = Numbers(a["at"]);
        bool top = at.Length == 2, bare = a.ContainsKey("bare");
        int w = a.ContainsKey("w") ? (int)Numbers(a["w"])[0] : 1400, h = a.ContainsKey("h") ? (int)Numbers(a["h"])[0] : top ? 1400 : 875;
        float[] light = a.ContainsKey("sun") ? Numbers(a["sun"]) : new[] { 50f, 40f };
        GameObject go = new GameObject("_GroundCamera") { hideFlags = HideFlags.HideAndDontSave };
        GameObject sunObject = new GameObject("_GroundSun") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        RenderTexture before = RenderTexture.active;
        bool fog = RenderSettings.fog;
        List<Renderer> hidden = new List<Renderer>();
        List<Terrain> cleared = new List<Terrain>();
        try
        {
            Unsupported.SetRenderSettingsUseFogNoDirty(false);
            if (bare)
            {
                foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
                {
                    if (r.forceRenderingOff)
                        continue;
                    r.forceRenderingOff = true;                 // is not saved with the scene
                    hidden.Add(r);
                }
                foreach (Terrain t in Terrain.activeTerrains)
                {
                    if (!t.drawTreesAndFoliage)
                        continue;
                    t.drawTreesAndFoliage = false;
                    cleared.Add(t);
                }
            }
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.4f;
            sun.shadows = LightShadows.None;
            sun.transform.rotation = Quaternion.Euler(light[0], light[1], 0f);
            Camera camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.7f, 0.78f);
            camera.targetTexture = target;
            Vector3 p = top ? new Vector3(at[0], 0f, at[1]) : new Vector3(at[0], 0f, at[2]);
            ScatterTerrain.SampleGround(p, out float ground, out _);
            if (top)
            {
                camera.orthographic = true;
                camera.orthographicSize = (a.ContainsKey("size") ? Numbers(a["size"])[0] : 60f) * 0.5f;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 400f;
                camera.transform.SetPositionAndRotation(new Vector3(p.x, ground + 120f, p.z), Quaternion.Euler(90f, 0f, 0f));
            }
            else
            {
                camera.fieldOfView = a.ContainsKey("fov") ? Numbers(a["fov"])[0] : 65f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 600f;
                p.y = ground + at[1];
                camera.transform.SetPositionAndRotation(p, Quaternion.Euler(a.ContainsKey("pitch") ? Numbers(a["pitch"])[0] : 20f, a.ContainsKey("yaw") ? Numbers(a["yaw"])[0] : 0f, 0f));
            }
            camera.Render();
            RenderTexture.active = target;
            Texture2D picture = new Texture2D(w, h, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            picture.Apply();
            string folder = Path.Combine(Exchange, "shots");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, a["name"] + ".jpg"), picture.EncodeToJPG(90));
            Object.DestroyImmediate(picture);
            say("photo " + a["name"]);
        }
        finally
        {
            foreach (Renderer r in hidden)
                if (r != null)
                    r.forceRenderingOff = false;
            foreach (Terrain t in cleared)
                t.drawTreesAndFoliage = true;
            Unsupported.SetRenderSettingsUseFogNoDirty(fog);
            RenderTexture.active = before;
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(sunObject);
            Object.DestroyImmediate(target);
        }
    }

    // ---------------------------------------------------------------
    // Where a layer is painted: squares of 50 m with more than 1 m2 of it.
    // ---------------------------------------------------------------
    private static void Where(Dictionary<string, string> a)
    {
        Terrain t = At(a);
        TerrainData d = t.terrainData;
        int slot = int.Parse(a["slot"], CultureInfo.InvariantCulture), w = d.alphamapWidth, h = d.alphamapHeight;
        float cell = d.size.x / w;
        Dictionary<Vector2Int, Vector2> found = new Dictionary<Vector2Int, Vector2>();
        const int Rows = 64;
        for (int y = 0; y < h; y += Rows)
        {
            float[,,] map = d.GetAlphamaps(0, y, w, Mathf.Min(Rows, h - y));
            for (int j = 0; j < map.GetLength(0); j++)
                for (int i = 0; i < w; i++)
                {
                    float v = map[j, i, slot];
                    if (v <= 0f)
                        continue;
                    Vector2Int k = new Vector2Int(Mathf.FloorToInt((t.transform.position.x + i * cell) / 50f) * 50, Mathf.FloorToInt((t.transform.position.z + (y + j) * cell) / 50f) * 50);
                    found.TryGetValue(k, out Vector2 was);
                    found[k] = new Vector2(was.x + v * cell * cell, Mathf.Max(was.y, v));
                }
        }
        foreach (KeyValuePair<Vector2Int, Vector2> f in found.Where(q => q.Value.x > 1f).OrderByDescending(q => q.Value.x).Take(20))
            say("   x " + f.Key.x + ".." + (f.Key.x + 50) + ", z " + f.Key.y + ".." + (f.Key.y + 50) + ": " + N(f.Value.x) + " m2, at most " + N(f.Value.y * 100f) + "%");
        say("slot " + slot + ": " + found.Count + " squares");
    }

    // ---------------------------------------------------------------
    // A model as text and back. Python cuts it into pieces in between.
    // ---------------------------------------------------------------
    private static void Dump(Dictionary<string, string> a)
    {
        GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/BaseFolder/" + a["prefab"]);
        if (go == null)
            throw new Exception("no prefab " + a["prefab"]);
        LODGroup group = go.GetComponentInChildren<LODGroup>(true);
        Renderer[] parts = group != null ? group.GetLODs()[0].renderers : go.GetComponentsInChildren<Renderer>();
        List<string> lines = new List<string>();
        int first = 0;
        foreach (Renderer r in parts)
        {
            MeshFilter f = r.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null)
                continue;
            Mesh m = f.sharedMesh;
            Matrix4x4 to = go.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
            Vector3[] v = m.vertices, n = m.normals;
            Vector2[] uv = m.uv;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 p = to.MultiplyPoint3x4(v[i]), q = to.MultiplyVector(n[i]).normalized;
                lines.Add("v " + string.Join(" ", new[] { p.x, p.y, p.z, q.x, q.y, q.z, uv[i].x, uv[i].y }.Select(e => e.ToString("0.#####", CultureInfo.InvariantCulture))));
            }
            int[] tri = m.triangles;
            for (int i = 0; i < tri.Length; i += 3)
                lines.Add("t " + (first + tri[i]) + " " + (first + tri[i + 1]) + " " + (first + tri[i + 2]));
            first += v.Length;
            say("part " + r.name + ": points " + v.Length + ", triangles " + tri.Length / 3 + ", material " + string.Join("; ", r.sharedMaterials.Select(x => AssetDatabase.GetAssetPath(x))));
        }
        File.WriteAllLines(Path.Combine(Exchange, "map", a["name"] + ".txt"), lines);
    }

    private static void Model(Dictionary<string, string> a)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(a["material"]);
        if (material == null)
            throw new Exception("no material " + a["material"]);
        if (a.ContainsKey("tint"))
        {
            // Dry wood of its own colour: a copy, the material of the bushes stays as it is.
            string copy = Near + "/Twigs/Twig_Wood.mat";
            Material mine = AssetDatabase.LoadAssetAtPath<Material>(copy);
            if (mine == null)
            {
                AssetDatabase.CopyAsset(a["material"], copy);
                mine = AssetDatabase.LoadAssetAtPath<Material>(copy);
            }
            float[] c = Numbers(a["tint"]);
            mine.SetColor("_BaseColor", new Color(c[0], c[1], c[2], 1f));
            EditorUtility.SetDirty(mine);
            AssetDatabase.SaveAssetIfDirty(mine);
            material = mine;
        }
        List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> tri = new List<int>();
        foreach (string line in File.ReadAllLines(Path.Combine(Exchange, "map", a["file"])))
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

        string folder = Near + "/Twigs";
        if (!AssetDatabase.IsValidFolder(folder))
            AssetDatabase.CreateFolder(Near, "Twigs");
        string meshPath = folder + "/" + a["name"] + "_mesh.asset", prefabPath = folder + "/" + a["name"] + ".prefab";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        bool made = mesh == null;
        if (made)
            mesh = new Mesh();
        mesh.Clear();
        mesh.name = a["name"];
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        if (made)
            AssetDatabase.CreateAsset(mesh, meshPath);
        else
            EditorUtility.SetDirty(mesh);

        GameObject go = new GameObject(a["name"]);
        try
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = a.ContainsKey("shadow") ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            LODGroup group = go.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(a.ContainsKey("gone") ? Numbers(a["gone"])[0] : 0.012f, new Renderer[] { r }) });
            group.RecalculateBounds();
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
        say("prefab " + prefabPath + ": " + mesh.bounds.size.ToString("F2") + " m, triangles " + tri.Count / 3);
    }

    // ---------------------------------------------------------------
    // Small things.
    // ---------------------------------------------------------------
    private static Terrain At(Dictionary<string, string> a)
    {
        float[] at = Numbers(a["at"]);
        Terrain t = ScatterTerrain.FindTerrain(new Vector3(at[0], 0f, at[at.Length - 1]));
        if (t == null)
            throw new Exception("no terrain at " + a["at"]);
        return t;
    }

    // By the name of the asset or by its whole path.
    private static TerrainLayer FindLayer(string name)
    {
        if (name.StartsWith("Assets/"))
            return AssetDatabase.LoadAssetAtPath<TerrainLayer>(name) ?? throw new Exception("no layer " + name);
        TerrainLayer[] found = AssetDatabase.FindAssets("t:TerrainLayer").Select(g => AssetDatabase.GUIDToAssetPath(g)).Where(p => !p.StartsWith(Near)).Select(p => AssetDatabase.LoadAssetAtPath<TerrainLayer>(p)).Where(l => l != null && l.name == name).ToArray();
        if (found.Length != 1)
            throw new Exception(found.Length + " layers named " + name + ": give the path");
        return found[0];
    }

    private static float[] Numbers(string text)
    {
        return text.Split(',').Select(s => float.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
    }

    private static string N(float f)
    {
        return f.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
