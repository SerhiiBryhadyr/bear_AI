using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================
// BushMeasure - how much each bush model really hides, from its look
// (09_Bushes.md p. 2, D-110, 10.12). Editor only.
//
// Why: a Foliage bush let 50% of the view through, whatever it looked
// like - a bush that is a solid wall on screen let the bear see the
// player (and the player "see" the bear) right through it.
//
// How:
//   1. Finds every bush in the open scene (a trigger collider on the
//      Foliage layer) and takes its prefab - every model once.
//   2. Puts the model alone into an empty "photo studio" (a preview
//      scene nobody sees) and photographs it from 8 sides with an
//      orthographic camera on a magenta background.
//   3. Each photo shows exactly the collider's window - its width from
//      that side, 0.2-1.8 m high (where the player's body points are).
//      Cover = the share of the photo that is not magenta: leaves and
//      twigs, with the real see-through gaps of the leaf textures.
//      The average of the 8 sides -> BushProfile.sightBlock on the
//      prefab (0.1-0.95), so every bush of that model gets it.
//   4. "Empty collider" = the share of the window the bush does not
//      reach at all (the collider sticks out of the bush) - unfair, fix it.
//   A contact sheet of the 8 photos per model is saved next to Editor.log
//   (~/Library/Logs/Unity/BushShots) - to check by eye.
//
// 10.12 (test 1): the user's numbers by eye (ByEye below) win over the
// photo for the main bush types - the player sees the bush lit, from afar,
// with its LODs, the photo sees it close-up; the photo stays as a check,
// for new bushes and for the colliders. Bushes inside group prefabs are
// counted under their own (original) prefab - not once per group.
// A number set by hand (BushProfile.setByHand) is never overwritten.
// Model files (.fbx used directly) cannot hold a component - listed, not written.
// Use: open the map scene, Tools -> Bear -> Measure Bushes. Not in Play.
// "Measure and write" changes prefabs - commit first.
// =====================================================================
public static class BushMeasure
{
    private const string FoliageLayer = "Foliage";
    private const float WindowBottom = 0.2f;                // knees of a crouched player
    private const float WindowTop = 1.8f;                   // head of a standing player
    private const int Sides = 8;
    private const int PixelHeight = 128;
    private const float MinBlock = 0.1f;
    private const float MaxBlock = 0.95f;                   // never 1: a bush always has gaps
    private static readonly Color Background = new Color(1f, 0f, 1f, 1f);

    // 10.12, the user by eye in the game (09 p. 2): prefab name starts with -> sightBlock.
    private static readonly (string prefix, float block)[] ByEye =
    {
        ("Bush_50", 0.92f),            // "a solid texture, nothing seen through" (90-95)
        ("Bush_A", 0.85f),             // tall, a lot of leaves (80-90)
        ("Bush_B", 0.90f),             // like A, wider and lower - hides more
        ("Bush1_realistic", 0.45f),    // big spreading bushes, see-through (30-50)
        ("Bush2_realistic", 0.45f),
        ("Bush3_realistic", 0.45f),
        ("Bush4_realistic", 0.45f),
        ("BushDry", 0.50f),            // a bit more than the realistic ones (~50)
        ("Bush_Red", 0.55f),           // very different from side to side (50-60)
    };

    private class Model
    {
        public GameObject asset;
        public string path;
        public readonly HashSet<GameObject> roots = new HashSet<GameObject>();
        public readonly List<Vector3> scales = new List<Vector3>();   // of the bushes in the scene
        public Vector3 scale = Vector3.one;                 // measured at the usual scene size
        public float cover;
        public float coverMin = 1f;
        public float coverMax;
        public float empty;
        public float inside;                                // density inside the bush's outline (row by row)
        public int windows;                                 // photos taken (colliders x sides)
        public float oldBlock = -1f;
        public float newBlock = -1f;
        public string note = "";
    }

    [MenuItem("Tools/Bear/Measure Bushes")]
    private static void Run()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[Bushes] Stop Play mode first.");
            return;
        }

        Dictionary<GameObject, Model> models = CollectModels(out int notPrefab);
        if (models.Count == 0)
        {
            Debug.LogWarning("[Bushes] No bushes (trigger colliders on the '" + FoliageLayer + "' layer) that are prefabs in the open scene.");
            return;
        }

        int choice = EditorUtility.DisplayDialogComplex("Measure Bushes",
            models.Count + " bush models in the scene" + (notPrefab > 0 ? " (" + notPrefab + " bush colliders are not prefabs - skipped)" : "") +
            ".\n\n'Measure and write' puts the numbers into BushProfile on each prefab - commit first.\n'Only report' changes nothing.",
            "Measure and write", "Cancel", "Only report");
        if (choice == 1)
            return;
        bool write = choice == 0;

        string shots = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "BushShots");
        Directory.CreateDirectory(shots);

        Scene studio = EditorSceneManager.NewPreviewScene();
        try
        {
            Camera camera = MakeCamera(studio);
            int i = 0;
            foreach (Model model in models.Values)
            {
                EditorUtility.DisplayProgressBar("Measure Bushes", model.asset.name, (float)i++ / models.Count);
                Measure(model, studio, camera, shots);
                if (write)
                    Write(model);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            EditorSceneManager.ClosePreviewScene(studio);
        }

        Report(models.Values, write, shots, notPrefab);
    }

    // ---------------------------------------------------------------
    // 1. Every bush model in the open scene.
    // ---------------------------------------------------------------
    private static Dictionary<GameObject, Model> CollectModels(out int notPrefab)
    {
        var result = new Dictionary<GameObject, Model>();
        notPrefab = 0;
        int foliage = LayerMask.NameToLayer(FoliageLayer);
        if (foliage < 0)
            return result;

        foreach (Collider collider in Object.FindObjectsOfType<Collider>(true))
        {
            if (collider.gameObject.layer != foliage || !collider.isTrigger)
                continue;

            // 10.12: the bush's OWN prefab, also when it sits inside a group prefab
            // (before: every group gave its own "Bush_B" - 90 models instead of ~12).
            GameObject root = PrefabUtility.GetNearestPrefabInstanceRoot(collider.gameObject);
            // The prefab where this COLLIDER was added (not the model file the bush mesh
            // comes from: Bush_50 wraps the model bush-01 - the collider lives in Bush_50).
            Collider source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(collider);
            GameObject asset = source != null ? source.transform.root.gameObject : null;
            if (asset == null || root == null)
            {
                notPrefab++;
                continue;
            }

            if (!result.TryGetValue(asset, out Model model))
            {
                model = new Model { asset = asset, path = AssetDatabase.GetAssetPath(asset) };
                result[asset] = model;
            }
            if (model.roots.Add(root))
                model.scales.Add(root.transform.lossyScale);
        }
        return result;
    }

    // ---------------------------------------------------------------
    // 2-3. The photo studio: one camera, the model alone, 8 sides.
    // ---------------------------------------------------------------
    private static Camera MakeCamera(Scene studio)
    {
        var holder = new GameObject("BushMeasureCamera");
        SceneManager.MoveGameObjectToScene(holder, studio);
        Camera camera = holder.AddComponent<Camera>();
        camera.scene = studio;
        camera.enabled = false;
        camera.orthographic = true;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Background;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        return camera;
    }

    private static void Measure(Model model, Scene studio, Camera camera, string shots)
    {
        GameObject bush = Object.Instantiate(model.asset);
        SceneManager.MoveGameObjectToScene(bush, studio);
        bush.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);   // pivot on the ground, as Scatter puts it
        // 10.12: at the size the bushes really have in the scene (median) - Bush_50 is
        // tiny as a prefab and scaled up on the map; at x1 its collider was below 0.2 m.
        model.scale = Median(model.scales);
        bush.transform.localScale = model.scale;

        var photos = new List<Texture2D>();
        int foliage = LayerMask.NameToLayer(FoliageLayer);
        Bounds look = LookBounds(bush);

        try
        {
            foreach (Collider collider in bush.GetComponentsInChildren<Collider>(true))
            {
                if (collider.gameObject.layer != foliage || !collider.isTrigger)
                    continue;

                Vector3[] corners = Corners(collider);
                float bottom = Mathf.Max(corners.Min(c => c.y), WindowBottom);
                float top = Mathf.Min(corners.Max(c => c.y), WindowTop);
                if (top - bottom < 0.1f)
                {
                    model.note += " collider below " + WindowBottom + " m;";
                    continue;
                }

                for (int side = 0; side < Sides; side++)
                {
                    Vector3 view = Quaternion.Euler(0f, side * 360f / Sides, 0f) * Vector3.forward;
                    Texture2D photo = Photograph(camera, corners, look, view, bottom, top, out float cover, out float empty, out float inside);
                    if (photo == null)
                        continue;

                    model.cover += cover;
                    model.empty += empty;
                    model.inside += inside;
                    model.coverMin = Mathf.Min(model.coverMin, cover);
                    model.coverMax = Mathf.Max(model.coverMax, cover);
                    model.windows++;
                    if (photos.Count < Sides)
                        photos.Add(photo);                  // the sheet: the first collider's 8 sides
                    else
                        Object.DestroyImmediate(photo);
                }
            }

            if (model.windows > 0)
            {
                model.cover /= model.windows;
                model.empty /= model.windows;
                model.inside /= model.windows;
                if (model.cover <= 0.001f && bush.GetComponentsInChildren<Renderer>(true).Length > 0)
                    model.note += " nothing seen on the photos - did the render work?;";
            }
            SaveSheet(photos, Path.Combine(shots, Safe(model.asset.name) + ".png"));
        }
        finally
        {
            foreach (Texture2D photo in photos)
                Object.DestroyImmediate(photo);
            Object.DestroyImmediate(bush);
        }
    }

    // One side: the camera frames exactly the collider's window from there.
    private static Texture2D Photograph(Camera camera, Vector3[] corners, Bounds look, Vector3 view,
                                        float bottom, float top, out float cover, out float empty, out float inside)
    {
        cover = 0f;
        empty = 1f;
        inside = 0f;
        Vector3 right = Vector3.Cross(Vector3.up, view).normalized;

        float left = corners.Min(c => Vector3.Dot(c, right));
        float rightEdge = corners.Max(c => Vector3.Dot(c, right));
        float width = rightEdge - left;
        float height = top - bottom;
        if (width < 0.05f)
            return null;

        // Depth: the whole bush along the view (leaves outside the collider hide too).
        Vector3[] lookCorners = Corners(look);
        float near = Mathf.Min(corners.Min(c => Vector3.Dot(c, view)), lookCorners.Min(c => Vector3.Dot(c, view)));
        float far = Mathf.Max(corners.Max(c => Vector3.Dot(c, view)), lookCorners.Max(c => Vector3.Dot(c, view)));

        Vector3 position = right * ((left + rightEdge) * 0.5f) + Vector3.up * ((bottom + top) * 0.5f) + view * (near - 1f);
        camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(view, Vector3.up));
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = far - near + 2f;
        camera.orthographicSize = height * 0.5f;

        int pixelWidth = Mathf.Clamp(Mathf.RoundToInt(PixelHeight * width / height), 8, 1024);
        RenderTexture target = RenderTexture.GetTemporary(pixelWidth, PixelHeight, 24, RenderTextureFormat.ARGB32);
        RenderTexture before = RenderTexture.active;
        Texture2D photo = new Texture2D(pixelWidth, PixelHeight, TextureFormat.RGBA32, false);
        try
        {
            camera.targetTexture = target;
            camera.aspect = (float)pixelWidth / PixelHeight;
            camera.Render();

            RenderTexture.active = target;
            photo.ReadPixels(new Rect(0, 0, pixelWidth, PixelHeight), 0, 0);
            photo.Apply();
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
        }

        // Count: not magenta = leaves and twigs. And their bounding box (for "empty").
        Color32[] pixels = photo.GetPixels32();
        int covered = 0;
        int minX = pixelWidth, maxX = -1, minY = PixelHeight, maxY = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            Color32 p = pixels[i];
            if (p.r > 235 && p.g < 20 && p.b > 235)
                continue;                                   // background
            covered++;
            int x = i % pixelWidth, y = i / pixelWidth;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        cover = (float)covered / pixels.Length;
        empty = covered == 0 ? 1f : 1f - (float)((maxX - minX + 1) * (maxY - minY + 1)) / pixels.Length;

        // Inside the outline: row by row, from the first to the last leaf pixel -
        // how much of that is leaves (holes between leaves count, the empty
        // corners of the collider do not).
        int span = 0, filled = 0;
        for (int y = 0; y < PixelHeight; y++)
        {
            int first = -1, last = -1, count = 0;
            for (int x = 0; x < pixelWidth; x++)
            {
                Color32 p = pixels[y * pixelWidth + x];
                if (p.r > 235 && p.g < 20 && p.b > 235)
                    continue;
                if (first < 0) first = x;
                last = x;
                count++;
            }
            if (first < 0)
                continue;
            span += last - first + 1;
            filled += count;
        }
        inside = span > 0 ? (float)filled / span : 0f;
        return photo;
    }

    // ---------------------------------------------------------------
    // Shapes.
    // ---------------------------------------------------------------
    // The collider's 8 corners in the world (a Box - exactly, others - their bounds).
    private static Vector3[] Corners(Collider collider)
    {
        if (collider is BoxCollider box)
        {
            var result = new Vector3[8];
            Vector3 half = box.size * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 local = box.center + new Vector3((i & 1) == 0 ? -half.x : half.x,
                                                         (i & 2) == 0 ? -half.y : half.y,
                                                         (i & 4) == 0 ? -half.z : half.z);
                result[i] = box.transform.TransformPoint(local);
            }
            return result;
        }
        return Corners(collider.bounds);
    }

    private static Vector3[] Corners(Bounds b)
    {
        var result = new Vector3[8];
        for (int i = 0; i < 8; i++)
            result[i] = new Vector3((i & 1) == 0 ? b.min.x : b.max.x,
                                    (i & 2) == 0 ? b.min.y : b.max.y,
                                    (i & 4) == 0 ? b.min.z : b.max.z);
        return result;
    }

    // Everything visible of the model.
    private static Bounds LookBounds(GameObject bush)
    {
        Renderer[] renderers = bush.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return new Bounds(bush.transform.position, Vector3.one);
        Bounds b = renderers[0].bounds;
        foreach (Renderer r in renderers)
            b.Encapsulate(r.bounds);
        return b;
    }

    // ---------------------------------------------------------------
    // 3. Into the prefab.
    // ---------------------------------------------------------------
    private static void Write(Model model)
    {
        PrefabAssetType type = PrefabUtility.GetPrefabAssetType(model.asset);
        if (type != PrefabAssetType.Regular && type != PrefabAssetType.Variant)
        {
            model.note += " a model file, not a prefab - not written (make a prefab);";
            return;
        }
        if (model.windows == 0 && ByEyeFor(model.asset.name) < 0f)
        {
            model.note += " nothing measured - not written;";
            return;                                         // by eye - written even without a photo
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(model.path);
        try
        {
            BushProfile profile = contents.GetComponentInChildren<BushProfile>(true);
            if (profile != null)
                model.oldBlock = profile.useOwnSightBlock ? profile.sightBlock : 0.5f;
            else
                profile = contents.AddComponent<BushProfile>();

            profile.measuredCover = Round2(model.cover);
            profile.emptyCollider = Round2(model.empty);
            float eye = ByEyeFor(model.asset.name);
            if (eye >= 0f)
            {
                profile.useOwnSightBlock = true;
                profile.sightBlock = eye;
                profile.setByHand = true;                   // the user's number - later runs keep it
                model.newBlock = eye;
                model.note += " by eye;";
            }
            else if (profile.setByHand)
            {
                model.note += " set by hand - kept " + profile.sightBlock.ToString("F2") + ";";
            }
            else
            {
                profile.useOwnSightBlock = true;
                profile.sightBlock = Mathf.Clamp(Round2(model.cover), MinBlock, MaxBlock);
                model.newBlock = profile.sightBlock;
            }
            PrefabUtility.SaveAsPrefabAsset(contents, model.path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // ---------------------------------------------------------------
    // Report: one line per model, most used first.
    // ---------------------------------------------------------------
    private static void Report(IEnumerable<Model> models, bool written, string shots, int notPrefab)
    {
        var lines = new List<string>();
        foreach (Model m in models.OrderByDescending(x => x.roots.Count))
        {
            string block = m.newBlock >= 0f
                ? "sightBlock " + (m.oldBlock >= 0f ? m.oldBlock.ToString("F2") : "0.50 (no profile)") + " -> " + m.newBlock.ToString("F2")
                : "sightBlock would be " + (ByEyeFor(m.asset.name) >= 0f ? ByEyeFor(m.asset.name).ToString("F2") + " (by eye)" : Mathf.Clamp(Round2(m.cover), MinBlock, MaxBlock).ToString("F2"));
            lines.Add("[Bushes] " + m.asset.name + ": in scene " + m.roots.Count + " (size x" + m.scale.y.ToString("F2") + ")" +
                      (m.windows > 0
                          ? ", cover " + m.cover.ToString("F2") + " (sides " + m.coverMin.ToString("F2") + "-" + m.coverMax.ToString("F2") + ")" +
                            ", inside the outline " + m.inside.ToString("F2") +
                            ", empty collider " + Mathf.RoundToInt(m.empty * 100f) + "%, " + block
                          : ", not measured" + (ByEyeFor(m.asset.name) >= 0f ? ", " + block : "")) +
                      (m.note.Length > 0 ? " |" + m.note : ""));
        }
        foreach (string line in lines)
            Debug.Log(line);
        Debug.Log("[Bushes] " + lines.Count + " models " + (written ? "measured and written" : "measured (report only, nothing written)") +
                  (notPrefab > 0 ? ", " + notPrefab + " bush colliders are not prefabs (skipped)" : "") +
                  ". Photos: " + shots + (written ? ". Save the project (prefabs changed)." : ""));
    }

    private static void SaveSheet(List<Texture2D> photos, string file)
    {
        if (photos.Count == 0)
            return;
        const int gap = 4;
        int width = photos.Sum(p => p.width) + gap * (photos.Count - 1);
        var sheet = new Texture2D(width, PixelHeight, TextureFormat.RGBA32, false);
        var white = new Color32[width * PixelHeight];
        for (int i = 0; i < white.Length; i++)
            white[i] = new Color32(255, 255, 255, 255);
        sheet.SetPixels32(white);

        int x = 0;
        foreach (Texture2D photo in photos)
        {
            sheet.SetPixels32(x, 0, photo.width, photo.height, photo.GetPixels32());
            x += photo.width + gap;
        }
        sheet.Apply();
        File.WriteAllBytes(file, sheet.EncodeToPNG());
        Object.DestroyImmediate(sheet);
    }

    private static float Round2(float v) => Mathf.Round(v * 100f) / 100f;

    private static Vector3 Median(List<Vector3> scales)
    {
        if (scales.Count == 0)
            return Vector3.one;
        float Mid(IEnumerable<float> v) { var sorted = v.OrderBy(x => x).ToList(); return sorted[sorted.Count / 2]; }
        return new Vector3(Mid(scales.Select(v => v.x)), Mid(scales.Select(v => v.y)), Mid(scales.Select(v => v.z)));
    }

    private static float ByEyeFor(string prefabName)
    {
        foreach ((string prefix, float block) in ByEye)
            if (prefabName.StartsWith(prefix))
                return block;
        return -1f;
    }

    private static string Safe(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
