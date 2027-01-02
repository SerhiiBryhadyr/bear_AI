using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

// =====================================================================
// PopCheck (2.01.2027) - does something jump, appear or vanish before the eyes of the player.
// Editor only, changes nothing. Commands come through HutInteriorBuilder.
//
// WHY. Three times an optimisation or a new model made stones, twigs and branches pop up right in
// front of him, and he found it himself. So after every new model and every optimisation:
//
//   lod_check  in=<Assets/... folder or prefab>;... [scale=1] [top=40]
//   lod_check  scene=1 [under=<start of a path>] [top=40]       every kind of thing that stands in the scene, in its usual size
//              each level is compared with the next one from the distance where they change, in the pixels of
//              the game (1183 high): how many pixels of the outline change; "gone" - how many it still has when it vanishes
//   gone_list  [under=<start of a path>] [near=60] [px=3] [top=40]
//              everything in the scene that vanishes nearer than so many metres while it is still higher than px pixels.
//              A level is changed by the PART of the screen, so a small copy of a big stone (scale 0.2) is gone at 14 m:
//              the picture of the model itself (lod_check, scale 1) does not show it.
//   gone_far   under=<start of a path> names=<start of a name>,... [near=45] [to=80]
//              the small copies among these, that vanish nearer than near, are drawn up to so many metres (only in the
//              scene, the prefab stays as it is; Undo). For things with colliders; without - diet_merge is better.
//   pop_walk   name=<file> way=x,z;x,z;... [step=4] [part=1.05] [top=25] [pitch=4]
//              he walks there with the flashlight on; every picture is made three times: two the same (what differs is
//              the wind and does not count) and one as if everything were 5 % nearer. What differs are the jumps he would see: what, how many pixels, how far.
//              The whole list goes to Hut/pop_<name>.csv: compare before and after.
// =====================================================================
public static class PopCheck
{
    private const int High = 1183, Wide = 1876;                 // his window
    private static readonly float Half = Mathf.Tan(30f * Mathf.Deg2Rad);
    private static Action<string> say;

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "lod_check": Models(a); return true;
            case "pop_walk": Walk(a); return true;
            case "gone_list": Gone(a); return true;
            case "gone_far": Far(a); return true;
        }
        return false;
    }

    private static float Number(Dictionary<string, string> a, string key, float no) { return a.ContainsKey(key) ? float.Parse(a[key], CultureInfo.InvariantCulture) : no; }
    private static string N(float v, string f = "0") { return v.ToString(f, CultureInfo.InvariantCulture); }
    private static float Size(LODGroup g) { Vector3 s = g.transform.lossyScale; return g.size * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)); }
    private static float Metres(float size, float height) { return size / (2f * Half * Mathf.Max(height, 1e-5f)); }

    // ---------------------------------------------------------------
    // Model by model.
    // ---------------------------------------------------------------
    private static void Models(Dictionary<string, string> a)
    {
        Dictionary<GameObject, List<float>> kinds = new Dictionary<GameObject, List<float>>();
        if (a.ContainsKey("scene"))
        {
            string under = a.ContainsKey("under") ? a["under"] : "";
            foreach (LODGroup g in Object.FindObjectsOfType<LODGroup>())
            {
                GameObject own = PrefabUtility.GetCorrespondingObjectFromOriginalSource(g.gameObject);
                if (own == null || own.transform.parent != null || own.GetComponent<LODGroup>() == null || !PathOf(g.transform).StartsWith(under))
                    continue;
                if (!kinds.ContainsKey(own)) kinds[own] = new List<float>();
                kinds[own].Add(g.transform.lossyScale.y);
            }
        }
        else
            foreach (string place in a["in"].Split(';'))
                foreach (string path in place.EndsWith(".prefab") ? new[] { place } : AssetDatabase.FindAssets("t:Prefab", new[] { place }).Select(AssetDatabase.GUIDToAssetPath))
                {
                    GameObject own = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (own != null && own.GetComponent<LODGroup>() != null)
                        kinds[own] = new List<float> { Number(a, "scale", 1f) };
                }

        List<KeyValuePair<float, string>> rows = new List<KeyValuePair<float, string>>();
        GameObject eye = new GameObject("_PopCamera") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            Camera camera = eye.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(1f, 0f, 1f, 0f);
            camera.cullingMask = 1 << 31;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 400f;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            camera.GetUniversalAdditionalCameraData().renderShadows = false;
            bool fog = RenderSettings.fog;
            RenderSettings.fog = false;
            try
            {
                foreach (KeyValuePair<GameObject, List<float>> kind in kinds)
                    rows.AddRange(Model(camera, kind.Key, kind.Value.OrderBy(x => x).ElementAt(kind.Value.Count / 2), kind.Value.Count));
            }
            finally { RenderSettings.fog = fog; }
        }
        finally { Object.DestroyImmediate(eye); }
        say(kinds.Count + " kinds of things; the worst first: pixels of the outline that change at once");
        foreach (KeyValuePair<float, string> row in rows.OrderByDescending(r => r.Key).Take((int)Number(a, "top", 40f)))
            say("   " + row.Value);
    }

    private static IEnumerable<KeyValuePair<float, string>> Model(Camera camera, GameObject prefab, float scale, int many)
    {
        List<KeyValuePair<float, string>> rows = new List<KeyValuePair<float, string>>();
        GameObject go = Object.Instantiate(prefab, new Vector3(0f, 3000f, 0f), Quaternion.identity);
        try
        {
            go.transform.localScale = Vector3.one * scale;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.hideFlags = HideFlags.HideAndDontSave;
                t.gameObject.layer = 31;
            }
            LODGroup group = go.GetComponent<LODGroup>();
            LOD[] levels = group.GetLODs();
            Renderer[] all = levels.SelectMany(l => l.renderers).Where(r => r != null).Distinct().ToArray();
            if (all.Length == 0)
                return rows;
            Bounds box = all[0].bounds;
            foreach (Renderer r in all) box.Encapsulate(r.bounds);
            group.enabled = false;
            string head = prefab.name + (many > 1 ? " x" + many : "") + " (" + N(scale, "0.##") + ")";
            for (int i = 0; i < levels.Length; i++)
            {
                float far = Metres(Size(group), levels[i].screenRelativeTransitionHeight);
                float perMetre = High / (2f * far * Half);
                int side = Mathf.Clamp(Mathf.CeilToInt(box.size.magnitude * perMetre) + 6, 16, 1000);
                float worst = 0f, whole = 0f;
                for (int view = 0; view < 3; view++)
                {
                    camera.transform.rotation = Quaternion.Euler(6f, view * 60f, 0f);
                    camera.transform.position = box.center - camera.transform.forward * 200f;
                    camera.orthographicSize = side * 0.5f / perMetre;
                    bool[] one = Outline(camera, all, levels[i], side);
                    whole = Mathf.Max(whole, one.Count(x => x));
                    if (i + 1 < levels.Length)
                        worst = Mathf.Max(worst, Differ(one, Outline(camera, all, levels[i + 1], side), side));
                }
                if (i + 1 < levels.Length)
                    rows.Add(new KeyValuePair<float, string>(worst, N(worst) + " px of " + N(whole) + " | " + head + " | level " + i + " -> " + (i + 1) + " at " + N(far) + " m"));
                else
                    rows.Add(new KeyValuePair<float, string>(whole, N(whole) + " px | " + head + " | GONE at " + N(far) + " m"));
            }
        }
        finally { Object.DestroyImmediate(go); }
        return rows;
    }

    private static bool[] Outline(Camera camera, Renderer[] all, LOD level, int side)
    {
        foreach (Renderer r in all)
            r.enabled = level.renderers.Contains(r);
        RenderTexture to = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32);
        camera.targetTexture = to;
        camera.Render();
        Color32[] c = Read(to);
        camera.targetTexture = null;
        RenderTexture.ReleaseTemporary(to);
        return c.Select(x => !(x.r > 240 && x.g < 15 && x.b > 240)).ToArray();
    }

    private static Color32[] Read(RenderTexture from)
    {
        RenderTexture before = RenderTexture.active;
        RenderTexture.active = from;
        Texture2D t = new Texture2D(from.width, from.height, TextureFormat.RGBA32, false);
        t.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
        RenderTexture.active = before;
        Color32[] c = t.GetPixels32();
        Object.DestroyImmediate(t);
        return c;
    }

    // A pixel counts when nothing next to it is the same in the other picture: an edge that moves by one pixel is no jump.
    private static float Differ(bool[] a, bool[] b, int side)
    {
        int n = 0;
        for (int y = 1; y < side - 1; y++)
            for (int x = 1; x < side - 1; x++)
            {
                int i = y * side + x;
                if (a[i] && !Near(b, i, side) || b[i] && !Near(a, i, side))
                    n++;
            }
        return n;
    }

    private static bool Near(bool[] a, int i, int side)
    {
        return a[i] || a[i - 1] || a[i + 1] || a[i - side] || a[i + side] || a[i - side - 1] || a[i - side + 1] || a[i + side - 1] || a[i + side + 1];
    }

    private static void Gone(Dictionary<string, string> a)
    {
        string under = a.ContainsKey("under") ? a["under"] : "";
        float near = Number(a, "near", 60f), px = Number(a, "px", 3f);
        var bad = Object.FindObjectsOfType<LODGroup>().Where(g => g.lodCount > 0 && PathOf(g.transform).StartsWith(under)).Select(g =>
        {
            float h = g.GetLODs().Last().screenRelativeTransitionHeight, size = Size(g);
            string[] path = PathOf(g.transform).Split('/');
            return new { what = string.Join("/", path.Take(Mathf.Min(3, path.Length - 1))) + " | " + g.name, pixels = h * High, metres = Metres(size, h), size };
        }).Where(g => g.metres < near && g.pixels > px).GroupBy(g => g.what).OrderByDescending(k => k.Count()).ToList();
        say(bad.Sum(k => k.Count()) + " things of " + bad.Count + " kinds vanish nearer than " + N(near) + " m while they are higher than " + N(px) + " pixels");
        foreach (var k in bad.Take((int)Number(a, "top", 40f)))
            say("   " + k.Count() + " | " + k.Key + " | gone at " + N(k.Min(g => g.metres)) + "-" + N(k.Max(g => g.metres)) + " m, still " + N(k.Max(g => g.pixels)) + " px, size " + N(k.Min(g => g.size), "0.00") + "-" + N(k.Max(g => g.size), "0.00") + " m");
    }

    private static void Far(Dictionary<string, string> a)
    {
        string[] names = a["names"].Split(',');
        float near = Number(a, "near", 45f), to = Number(a, "to", 80f);
        int n = 0;
        foreach (LODGroup g in Object.FindObjectsOfType<LODGroup>())
        {
            if (g.lodCount == 0 || !PathOf(g.transform).StartsWith(a["under"]) || !names.Any(x => g.name.StartsWith(x)))
                continue;
            LOD[] l = g.GetLODs();
            float size = Size(g);
            if (Metres(size, l[l.Length - 1].screenRelativeTransitionHeight) >= near)
                continue;
            Undo.RecordObject(g, "gone_far");
            l[l.Length - 1].screenRelativeTransitionHeight = size / (2f * Half * to);
            g.SetLODs(l);
            PrefabUtility.RecordPrefabInstancePropertyModifications(g);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(g.gameObject.scene);
            n++;
        }
        say(a["under"] + ": " + n + " things are drawn up to " + N(to) + " m now");
    }

    // ---------------------------------------------------------------
    // The way of the player.
    // ---------------------------------------------------------------
    private static void Walk(Dictionary<string, string> a)
    {
        Vector2[] way = a["way"].Split(';').Select(t => new Vector2(float.Parse(t.Split(',')[0], CultureInfo.InvariantCulture), float.Parse(t.Split(',')[1], CultureInfo.InvariantCulture))).ToArray();
        float step = Number(a, "step", 4f), part = Number(a, "part", 1.05f), pitch = Number(a, "pitch", 4f);
        a["at"] = way[0].x.ToString(CultureInfo.InvariantCulture) + ",1.83," + way[0].y.ToString(CultureInfo.InvariantCulture);
        a["w"] = Wide.ToString();
        a["h"] = High.ToString();
        LODGroup[] groups = Object.FindObjectsOfType<LODGroup>();
        Vector3[] middle = groups.Select(g => g.transform.TransformPoint(g.localReferencePoint)).ToArray();
        float[] size = groups.Select(Size).ToArray();
        float[][] heights = groups.Select(g => g.GetLODs().Select(l => l.screenRelativeTransitionHeight).ToArray()).ToArray();
        List<string> file = new List<string> { "pixels;what;path;from_level;to_level;metres;x;z" };
        List<object[]> jumps = new List<object[]>();
        float bias = QualitySettings.lodBias;
        long total = 0, noise = 0;
        int pictures = 0;
        FlashlightSetup.WithCamera(a, (camera, f) =>
        {
            try
            {
                for (int i = 0; i + 1 < way.Length; i++)
                {
                    float length = Vector2.Distance(way[i], way[i + 1]);
                    Vector2 to = way[i + 1] - way[i];
                    for (float d = 0f; d < length; d += step)
                    {
                        Vector2 p = Vector2.Lerp(way[i], way[i + 1], d / length);
                        Vector3 at = new Vector3(p.x, 0f, p.y);
                        ScatterTerrain.SampleGround(at, out float ground, out _);
                        at.y = ground + 1.83f;
                        camera.transform.SetPositionAndRotation(at, Quaternion.Euler(pitch, Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg, 0f));
                        f.SetLight(true);
                        QualitySettings.lodBias = bias;
                        camera.Render();
                        Color32[] one = Read(camera.targetTexture);
                        camera.Render();
                        Color32[] still = Read(camera.targetTexture);          // the wind moves the grass: what differs here is not a jump
                        bool[] wind = new bool[one.Length];
                        for (int k = 2; k < one.Length - 2; k++)
                            if (Mathf.Abs(one[k].r - still[k].r) > 8 || Mathf.Abs(one[k].g - still[k].g) > 8 || Mathf.Abs(one[k].b - still[k].b) > 8)
                                for (int up = -2; up <= 2; up++)
                                    for (int side = -2; side <= 2; side++)
                                        if (k + up * Wide + side >= 0 && k + up * Wide + side < one.Length) wind[k + up * Wide + side] = true;
                        QualitySettings.lodBias = bias * part;
                        camera.Render();
                        Color32[] two = Read(camera.targetTexture);
                        bool[] other = new bool[one.Length];
                        int sum = 0;
                        for (int k = 0; k < one.Length; k++)
                            if (!wind[k] && (Mathf.Abs(one[k].r - two[k].r) > 14 || Mathf.Abs(one[k].g - two[k].g) > 14 || Mathf.Abs(one[k].b - two[k].b) > 14)) { other[k] = true; sum++; }
                        total += sum;
                        pictures++;
                        int known = 0;
                        for (int g = 0; g < groups.Length; g++)
                        {
                            float far = Vector3.Distance(middle[g], at);
                            if (far > 160f)
                                continue;
                            int l0 = Level(heights[g], size[g] * bias / (2f * Half * far)), l1 = Level(heights[g], size[g] * bias * part / (2f * Half * far));
                            if (l0 == l1)
                                continue;
                            Vector3 s = camera.WorldToScreenPoint(middle[g]);
                            float r = size[g] * 0.5f / (2f * Half * Mathf.Max(0.5f, s.z)) * High;
                            if (s.z < 0.5f || s.x + r < 0 || s.x - r > Wide || s.y + r < 0 || s.y - r > High)
                                continue;
                            int n = 0;
                            for (int y = Mathf.Max(0, (int)(s.y - r)); y < Mathf.Min(High, s.y + r); y++)
                                for (int x = Mathf.Max(0, (int)(s.x - r)); x < Mathf.Min(Wide, s.x + r); x++)
                                    if (other[y * Wide + x]) n++;
                            if (n < 6)
                                continue;
                            known += n;
                            string what = groups[g].name, path = PathOf(groups[g].transform);
                            jumps.Add(new object[] { n, path.Contains("/Merged/") ? "Merged" : what, l0, l1, far, p });
                            file.Add(n + ";" + what + ";" + path + ";" + l0 + ";" + l1 + ";" + N(far, "0.0") + ";" + N(p.x, "0.0") + ";" + N(p.y, "0.0"));
                        }
                        noise += Mathf.Max(0, sum - known);
                    }
                }
            }
            finally { QualitySettings.lodBias = bias; }
        });
        File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "pop_" + a["name"] + ".csv"), file);
        say("walk " + a["name"] + ": " + pictures + " pictures, pixels that jump in a picture " + N(total / Mathf.Max(1f, pictures)) + " (of them by nobody " + N(noise / Mathf.Max(1f, pictures)) + "), jumps " + jumps.Count);
        foreach (var kind in jumps.GroupBy(j => j[1] + (((int)j[3]) >= 0 && ((int)j[2]) < 0 ? " | APPEARS" : " | level " + j[2] + " -> " + j[3])).OrderByDescending(k => k.Sum(j => (int)j[0])).Take((int)Number(a, "top", 25f)))
            say("   " + kind.Sum(j => (int)j[0]) + " px in " + kind.Count() + " | the biggest " + kind.Max(j => (int)j[0]) + " px | " + kind.Key + " | " + N(kind.Min(j => (float)j[4])) + "-" + N(kind.Max(j => (float)j[4])) + " m");
    }

    // -1 - not drawn
    private static int Level(float[] heights, float h)
    {
        for (int i = 0; i < heights.Length; i++)
            if (h >= heights[i])
                return i;
        return -1;
    }

    private static string PathOf(Transform t)
    {
        string s = t.name;
        while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
        return s;
    }
}
