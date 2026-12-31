using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// =====================================================================
// ScatterKit (29.12) - prepares things for Scatter: repairs prefabs, makes new
// single objects (stones in threes and in piles, closed trunks, flat roots)
// and presets for them. Commands come through HutInteriorBuilder.
//   kit_look        what is wrong now (reads only)
//   kit_fix         repairs prefabs and the scene; copies of the old files go to
//                   ~/Library/Logs/Unity/Hut/backup first
//   kit_make        new prefabs (Flora/Scatter_Kit) and presets
//   kit_photo       photos of presets, smallest and largest size next to a pole
//   kit_test        plants presets on a small separate piece of ground far from the
//                   map, takes a photo and throws the ground away (his map stays as it is)
//   kit_map         writes heights, ground layers, trees and objects of an area to files (reads only)
//   kit_rock        sharp details for the blurred rock material (Rock_A)
//   kit_plant       plants a plan (Hut/map/plan.txt) with ordinary ScatterZones under one object
//   kit_unplant     takes that object away, its grass too
//   kit_paint       ground layers from a file; the old ones are kept next to it (restore=file)
//   kit_lod         stumps and dry trunks: no flat picture instead of the model from 9 m
//   kit_cover       how much cover the bear has along a path (its own rule: BearCoverFinder)
//   kit_move        puts everything of one object under a child of it
//   contour pts=    points of the Scene view picture (0..1, from the lower left)
//                   -> places on the ground
// =====================================================================
public static class ScatterKit
{
    private const string Base = "Assets/BaseFolder/";
    private const string Kit = Base + "Flora/Scatter_Kit";
    private const string Presets = "Assets/Scripts/Scatter/";

    // Stones lower than this lie under the feet: a collider would only shake the camera.
    private const float SmallStone = 0.4f;
    // Higher than this he must not walk through.
    private const float SolidStone = 0.5f;

    private static readonly string[] RocksWithoutCollider =
    {
        "Flora/Rocks/Rock_A_01.prefab", "Flora/Rocks/Rock_A_02.prefab", "Flora/Rocks/Rock_B_01.prefab",
        "Flora/Rocks/Rock_B_02.prefab", "Flora/Rocks/Rock_C_01.prefab", "Flora/Rocks/Rock_C_02.prefab"
    };
    private const string Moss = "Flora/Rocks/Rocks/MossyRocks/Meshes/";

    private static Action<string> say;

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "kit_look": Look(); return true;
            case "contour": Contour(a); return true;
            case "kit_fix": Fix(); return true;
            case "kit_make": Make(); return true;
            case "kit_photo": Photo(a); return true;
            case "kit_test": Test(a); return true;
            case "kit_map": Map(a); return true;
            case "kit_rock": Rock(a); return true;
            case "kit_plant": Plant(a); return true;
            case "kit_unplant": Unplant(a["root"]); return true;
            case "kit_paint": Paint(a); return true;
            case "kit_lod": FarStumps(); return true;
            case "kit_cover": Cover(a); return true;
            case "kit_move": MoveUnder(a); return true;
        }
        return false;
    }

    // ---------------------------------------------------------------
    // What is wrong now.
    // ---------------------------------------------------------------
    private static void Look()
    {
        // Small stones with a solid collider inside the group prefabs.
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { Base + "Group" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                    if (IsRock(c.transform) && !c.isTrigger && c.enabled && HeightOf(c.transform) < SmallStone)
                        say("group " + Path.GetFileNameWithoutExtension(path) + ": " + c.name + " " + c.GetType().Name + ", height " + N(HeightOf(c.transform)));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // The same stones in the open scene, by model.
        Dictionary<string, int[]> count = new Dictionary<string, int[]>();
        foreach (GameObject go in RocksInScene())
        {
            string name = SourceName(go);
            if (!count.TryGetValue(name, out int[] n))
                count[name] = n = new int[6];
            float h = HeightOf(go.transform);
            bool solid = Solid(go);
            n[0]++;
            if (h < SmallStone && solid) n[1]++;
            if (h < SmallStone && !solid) n[2]++;
            if (h >= SolidStone && !solid) n[3]++;
            if (h >= SolidStone && solid) n[4]++;
            if (go.GetComponentInParent<ScatterZone>() != null) n[5]++;
        }
        foreach (KeyValuePair<string, int[]> k in count.OrderBy(k => k.Key))
            say("scene " + k.Key + ": " + k.Value[0] + " | low with collider " + k.Value[1] + ", low without " + k.Value[2] + " | high WITHOUT " + k.Value[3] + ", high with " + k.Value[4] + " | in Scatter zones " + k.Value[5]);

        say("rocks with two solid colliders of the same mesh: " + RocksInScene().Count(g => g.GetComponentsInChildren<MeshCollider>().Where(c => c.enabled && c.sharedMesh != null).GroupBy(c => c.sharedMesh).Any(m => m.Count() > 1 && m.Select(c => c.transform).Distinct().Count() < m.Count())));

        GameObject[] dry = Object.FindObjectsOfType<Transform>().Select(t => t.gameObject).Where(g => PrefabUtility.IsAnyPrefabInstanceRoot(g) && SourceName(g) == "BushDry_B").ToArray();
        say("BushDry_B in the scene: " + dry.Length + ", on Foliage " + dry.Count(g => g.layer == LayerMask.NameToLayer("Foliage")) + ", layer changed by hand " +
            dry.Count(g => (PrefabUtility.GetPropertyModifications(g) ?? new PropertyModification[0]).Any(m => m.propertyPath == "m_Layer")));

        foreach (string path in new[] { "Flora/Foliage/fallen Logs/Log1.prefab", "Flora/Foliage/fallen Logs/Log2.prefab", "Flora/Foliage/fallen Logs/Log3.prefab", "Flora/Foliage/fallen Logs/Stump_nobark_prefab.prefab", "Flora/Foliage/2Fallen Logs/Birch_stump_big_broken_prefab.prefab",
                                        "Flora/Foliage/2Fallen Logs/Birch_stump_cut_prefab.prefab", "Flora/Foliage/2Fallen Logs/Birch_stump_rotten_prefab.prefab", "Flora/Foliage/fallen Logs/Stump_old2_prefab.prefab", "Flora/Foliage/Roots/Nature_Shield_LOD.prefab" })
        {
            GameObject p = AssetDatabase.LoadAssetAtPath<GameObject>(Base + path);
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
            {
                MeshFilter f = r.GetComponent<MeshFilter>();
                say("model " + p.name + "/" + r.name + ": rot " + r.transform.localEulerAngles.ToString("F0") + " scale " + r.transform.lossyScale.ToString("F2") + " mesh " + (f != null && f.sharedMesh != null ? f.sharedMesh.bounds.size.ToString("F2") + " parts " + f.sharedMesh.subMeshCount + " readable " + f.sharedMesh.isReadable : "-") +
                    " | " + string.Join("; ", r.sharedMaterials.Select(m => m == null ? "none" : m.name + " [" + m.shader.name + "] " + (m.mainTexture != null ? AssetDatabase.GetAssetPath(m.mainTexture) : "no texture"))));
            }
        }
        SceneView view = SceneView.lastActiveSceneView;
        if (view != null)
            say("scene view: at " + view.camera.transform.position.ToString("F2") + " rot " + view.camera.transform.eulerAngles.ToString("F2") + " fov " + N(view.camera.fieldOfView) + " aspect " + N(view.camera.aspect));
    }

    private static bool IsRock(Transform t)
    {
        GameObject whole = PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject);
        string name = whole != null ? SourceName(whole) : t.name;
        return name.StartsWith("SM_Rocks") || name.StartsWith("Rock");
    }

    private static string SourceName(GameObject instance)
    {
        GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(instance);
        return source != null ? source.name : instance.name;
    }

    private static IEnumerable<GameObject> RocksInScene()
    {
        return Object.FindObjectsOfType<Transform>().Select(t => t.gameObject).Where(g => PrefabUtility.IsAnyPrefabInstanceRoot(g) && (SourceName(g).StartsWith("SM_Rocks") || SourceName(g).StartsWith("Rock")) && g.GetComponentInChildren<Renderer>() != null);
    }

    private static bool Solid(GameObject go)
    {
        return go.GetComponentsInChildren<Collider>().Any(c => c.enabled && !c.isTrigger && (!(c is MeshCollider m) || m.sharedMesh != null));
    }

    private static float HeightOf(Transform t)
    {
        GameObject whole = PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject);
        Renderer[] all = (whole != null ? whole : t.gameObject).GetComponentsInChildren<Renderer>();
        if (all.Length == 0)
            return 0f;
        Bounds b = all[0].bounds;
        foreach (Renderer r in all)
            b.Encapsulate(r.bounds);
        return b.size.y;
    }

    // ---------------------------------------------------------------
    // Points of the Scene view -> the ground (terrain only, trees do not count).
    // ---------------------------------------------------------------
    private static void Contour(Dictionary<string, string> a)
    {
        Vector3 at = Vector(a["at"]);
        Quaternion look = Quaternion.Euler(Vector(a["rot"]));
        float fov = float.Parse(a["fov"], CultureInfo.InvariantCulture), aspect = float.Parse(a["aspect"], CultureInfo.InvariantCulture);
        float h = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad), w = h * aspect;
        List<string> found = new List<string>();
        foreach (string piece in a["pts"].Split(';'))
        {
            string[] two = piece.Split(',');
            float u = float.Parse(two[0], CultureInfo.InvariantCulture), v = float.Parse(two[1], CultureInfo.InvariantCulture);
            Vector3 ray = (look * new Vector3((u * 2f - 1f) * w, (v * 2f - 1f) * h, 1f)).normalized;
            Vector3 p = at;
            bool hit = false;
            for (int i = 0; i < 4000 && !hit; i++)
            {
                p += ray * 0.25f;
                hit = ScatterTerrain.SampleGround(p, out float ground, out _) && p.y <= ground;
            }
            found.Add(hit ? N(p.x) + "," + N(p.z) : "-");
        }
        say("ground: " + string.Join(";", found));
    }

    // ---------------------------------------------------------------
    // Repairs.
    // ---------------------------------------------------------------
    private static string backup;

    private static void Keep(string path)
    {
        if (backup == null)
            backup = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "backup", DateTime.Now.ToString("yyyy-MM-dd_HHmm"));
        foreach (string file in new[] { path, path + ".meta" })
        {
            string to = Path.Combine(backup, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            if (File.Exists(file) && !File.Exists(to))
                File.Copy(file, to);
        }
    }

    private static void Fix()
    {
        backup = null;

        // 1. The dry bush: 09_Bushes p. 2, D-110 - hides 0.5, layer Foliage (slows down and rustles).
        string bush = Base + "Flora/Details/Bushes/BushDry_B.prefab";
        Keep(bush);
        Edit(bush, root =>
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = LayerMask.NameToLayer("Foliage");
            BushProfile profile = root.GetComponent<BushProfile>();
            profile.useOwnSightBlock = true;
            profile.sightBlock = 0.5f;
            profile.setByHand = true;
            return "layer Foliage, hides 0.5, set by hand";
        });

        // 2. Rocks he walks through.
        foreach (string name in RocksWithoutCollider)
        {
            string path = Base + name;
            Keep(path);
            Edit(path, root =>
            {
                // Run twice - still one collider.
                MeshCollider[] good = root.GetComponentsInChildren<MeshCollider>(true).Where(c => c.sharedMesh != null).ToArray();
                foreach (MeshCollider extra in good.Skip(1))
                    Object.DestroyImmediate(extra);
                return good.Length == 0 ? GiveCollider(root) : "has a collider" + (good.Length > 1 ? ", extra ones removed " + (good.Length - 1) : "");
            });
        }

        // 3. Groups: low stones are not solid, high mossy ones are.
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { Base + "Group" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                int off = 0, on = 0;
                foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                    if (IsRock(c.transform) && !c.isTrigger && c.enabled && HeightOf(c.transform) < SmallStone)
                    {
                        c.enabled = false;
                        off++;
                    }
                foreach (GameObject rock in MossyIn(root.GetComponentsInChildren<Transform>(true)))
                    if (HeightOf(rock.transform) >= SolidStone && !Solid(rock))
                    {
                        GiveCollider(rock);
                        on++;
                    }
                if (off + on == 0)
                    continue;
                Keep(path);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                say("fixed " + Path.GetFileNameWithoutExtension(path) + ": low stones not solid any more " + off + ", high stones solid now " + on);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // 4. The preset the walk-through big stones came from: the model without a collider stays under the knee.
        string stones = Presets + "Rocks_presset/1_roks_min.asset";
        Keep(stones);
        ScatterPreset preset = AssetDatabase.LoadAssetAtPath<ScatterPreset>(stones);
        foreach (ScatterItem i in preset.items)
            i.scaleRange = new Vector2(0.8f, 1.3f);
        EditorUtility.SetDirty(preset);
        AssetDatabase.SaveAssets();
        say("fixed 1_roks_min: size 0.8-1.3");

        // 5. The open scene: the new colliders must not make his low stones solid; high mossy stones get one.
        int low = 0, high = 0, stretched = 0;
        HashSet<string> repaired = new HashSet<string>(RocksWithoutCollider.Select(Path.GetFileNameWithoutExtension));
        foreach (GameObject rock in RocksInScene().ToArray())
        {
            string name = SourceName(rock);
            float h = HeightOf(rock.transform);
            if (repaired.Contains(name) && h < SmallStone)
                foreach (Collider c in rock.GetComponentsInChildren<Collider>())
                    if (c.enabled && !c.isTrigger)
                    {
                        Undo.RecordObject(c, "Low stones are not solid");
                        c.enabled = false;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                        low++;
                    }
            if (Mossy(name) && h >= SolidStone && !Solid(rock))
            {
                GiveCollider(rock);
                high++;
            }
            // A group stretched in the scene: the stone is low in the prefab but high here.
            if (h >= SolidStone && !Solid(rock) && (repaired.Contains(name) || name.StartsWith("Rock_")))
                foreach (Collider c in rock.GetComponentsInChildren<Collider>())
                    if (!c.enabled && !c.isTrigger)
                    {
                        Undo.RecordObject(c, "High stones are solid");
                        c.enabled = true;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                        stretched++;
                    }
        }
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        say("scene: low stones left soft " + low + ", high mossy stones solid now " + high + ", high stones of stretched groups solid " + stretched);
        say("old files: " + backup);
    }

    private static void Edit(string path, Func<GameObject, string> change)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            string what = change(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            say("fixed " + Path.GetFileNameWithoutExtension(path) + ": " + what);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static bool Mossy(string name)
    {
        return name == "Rock17" || name == "Rock18" || name == "Rock19";
    }

    private static IEnumerable<GameObject> MossyIn(Transform[] all)
    {
        return all.Select(t => t.gameObject).Where(g => PrefabUtility.IsAnyPrefabInstanceRoot(g) && Mossy(SourceName(g))).ToArray();
    }

    // The collider takes the simple mesh of a far LOD: the shape is the same, the count is ten times smaller.
    private static string GiveCollider(GameObject rock)
    {
        Renderer part = SimplePart(rock, 1000);
        Mesh mesh = part.GetComponent<MeshFilter>().sharedMesh;
        foreach (MeshCollider empty in rock.GetComponentsInChildren<MeshCollider>(true).Where(c => c.sharedMesh == null).ToArray())
            Object.DestroyImmediate(empty);
        MeshCollider made = part.gameObject.AddComponent<MeshCollider>();
        made.sharedMesh = mesh;
        return "collider from " + mesh.name + ", " + Triangles(part) + " triangles";
    }

    private static Renderer SimplePart(GameObject rock, int triangles)
    {
        LODGroup group = rock.GetComponentInChildren<LODGroup>(true);
        Renderer[] all = group != null ? group.GetLODs().SelectMany(l => l.renderers).Where(r => r != null && r.GetComponent<MeshFilter>() != null).ToArray() : rock.GetComponentsInChildren<MeshRenderer>(true);
        return all.FirstOrDefault(r => Triangles(r) <= triangles) ?? all.Last();
    }

    private static int Triangles(Renderer r)
    {
        Mesh m = r.GetComponent<MeshFilter>().sharedMesh;
        long n = 0;
        for (int i = 0; i < m.subMeshCount; i++)
            n += m.GetIndexCount(i);
        return (int)(n / 3);
    }

    // ---------------------------------------------------------------
    // Geometry: reads any mesh (also not readable ones) and writes a new one.
    // ---------------------------------------------------------------
    private class Shape
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector3> n = new List<Vector3>();
        public readonly List<Vector4> t = new List<Vector4>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<Material> materials = new List<Material>();
        public readonly List<List<int>> parts = new List<List<int>>();

        public List<int> Part(Material m)
        {
            int i = materials.IndexOf(m);
            if (i < 0)
            {
                i = materials.Count;
                materials.Add(m);
                parts.Add(new List<int>());
            }
            return parts[i];
        }

        public void Add(Renderer r, Matrix4x4 place, Material instead = null)
        {
            Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
            Matrix4x4 turn = place.inverse.transpose;
            int first = v.Count;
            using (Mesh.MeshDataArray data = MeshUtility.AcquireReadOnlyMeshData(mesh))
            {
                Mesh.MeshData d = data[0];
                int count = d.vertexCount;
                NativeArray<Vector3> three = new NativeArray<Vector3>(count, Allocator.Temp);
                NativeArray<Vector4> four = new NativeArray<Vector4>(count, Allocator.Temp);
                NativeArray<Vector2> two = new NativeArray<Vector2>(count, Allocator.Temp);
                d.GetVertices(three);
                for (int i = 0; i < count; i++)
                    v.Add(place.MultiplyPoint3x4(three[i]));
                d.GetNormals(three);
                for (int i = 0; i < count; i++)
                    n.Add(turn.MultiplyVector(three[i]).normalized);
                bool tangents = d.HasVertexAttribute(VertexAttribute.Tangent);
                if (tangents)
                    d.GetTangents(four);
                for (int i = 0; i < count; i++)
                {
                    Vector3 along = tangents ? place.MultiplyVector(four[i]).normalized : Vector3.right;
                    t.Add(new Vector4(along.x, along.y, along.z, tangents ? four[i].w : 1f));
                }
                d.GetUVs(0, two);
                for (int i = 0; i < count; i++)
                    uv.Add(two[i]);
                for (int s = 0; s < d.subMeshCount; s++)
                {
                    NativeArray<int> ids = new NativeArray<int>(d.GetSubMesh(s).indexCount, Allocator.Temp);
                    d.GetIndices(ids, s);
                    List<int> to = Part(instead != null ? instead : r.sharedMaterials[Mathf.Min(s, r.sharedMaterials.Length - 1)]);
                    foreach (int i in ids)
                        to.Add(first + i);
                }
            }
        }

        public int Copy(int a, int b, float k)
        {
            v.Add(Vector3.Lerp(v[a], v[b], k));
            n.Add(Vector3.Lerp(n[a], n[b], k).normalized);
            t.Add(Vector4.Lerp(t[a], t[b], k));
            uv.Add(Vector2.Lerp(uv[a], uv[b], k));
            return v.Count - 1;
        }

        // Cuts off everything below the height and closes the hole with wood.
        public void CloseBelow(float height, Material end)
        {
            List<int> cut = new List<int>();
            foreach (List<int> part in parts)
            {
                List<int> kept = new List<int>();
                for (int i = 0; i < part.Count; i += 3)
                {
                    int[] c = { part[i], part[i + 1], part[i + 2] };
                    int above = c.Count(k => v[k].y > height);
                    if (above == 3)
                        kept.AddRange(c);
                    if (above == 0 || above == 3)
                        continue;
                    // The odd corner first, the order around stays.
                    int odd = Array.FindIndex(c, k => (v[k].y > height) == (above == 1));
                    int a = c[odd], b = c[(odd + 1) % 3], d = c[(odd + 2) % 3];
                    int ab = Copy(a, b, (height - v[a].y) / (v[b].y - v[a].y)), ad = Copy(a, d, (height - v[a].y) / (v[d].y - v[a].y));
                    if (above == 1)
                        kept.AddRange(new[] { a, ab, ad });
                    else
                        kept.AddRange(new[] { ab, b, d, ab, d, ad });
                    cut.Add(ab);
                    cut.Add(ad);
                }
                part.Clear();
                part.AddRange(kept);
            }
            if (cut.Count == 0)
                return;

            Vector3 middle = cut.Aggregate(Vector3.zero, (sum, k) => sum + v[k]) / cut.Count;
            float wide = cut.Average(k => Vector3.Distance(v[k], middle));
            List<int> face = Part(end);
            int centre = Flat(middle + Vector3.up * wide * 0.12f, middle, wide);    // hollowed a little, as rotten wood is
            for (int i = 0; i < cut.Count; i += 2)
            {
                int p = Flat(v[cut[i]], middle, wide), q = Flat(v[cut[i + 1]], middle, wide);
                bool down = Vector3.Cross(v[p] - v[centre], v[q] - v[centre]).y < 0f;
                face.AddRange(down ? new[] { centre, p, q } : new[] { centre, q, p });
            }
        }

        private int Flat(Vector3 at, Vector3 middle, float wide)
        {
            v.Add(at);
            n.Add(Vector3.down);
            t.Add(new Vector4(1f, 0f, 0f, 1f));
            uv.Add(new Vector2(0.5f + (at.x - middle.x) / wide * 0.42f, 0.5f + (at.z - middle.z) / wide * 0.42f));
            return v.Count - 1;
        }

        public void Turn(Matrix4x4 m)
        {
            for (int i = 0; i < v.Count; i++)
            {
                v[i] = m.MultiplyPoint3x4(v[i]);
                n[i] = m.MultiplyVector(n[i]).normalized;
                Vector3 along = m.MultiplyVector(t[i]).normalized;
                t[i] = new Vector4(along.x, along.y, along.z, t[i].w);
            }
        }

        // Only the corners that are really used (cut parts leave empty ones).
        public IEnumerable<Vector3> Used()
        {
            return parts.SelectMany(p => p).Distinct().Select(i => v[i]);
        }

        public Mesh Build(string path)
        {
            int[] used = parts.SelectMany(p => p).Distinct().ToArray();
            Dictionary<int, int> to = new Dictionary<int, int>();
            for (int i = 0; i < used.Length; i++)
                to[used[i]] = i;
            Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool fresh = m == null;
            if (fresh)
                m = new Mesh();
            m.Clear();
            m.name = Path.GetFileNameWithoutExtension(path);
            m.indexFormat = used.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetVertices(used.Select(i => v[i]).ToArray());
            m.SetNormals(used.Select(i => n[i]).ToArray());
            m.SetTangents(used.Select(i => t[i]).ToArray());
            m.SetUVs(0, used.Select(i => uv[i]).ToArray());
            m.subMeshCount = parts.Count;
            for (int i = 0; i < parts.Count; i++)
                m.SetTriangles(parts[i].Select(k => to[k]).ToArray(), i);
            m.RecalculateBounds();
            m.UploadMeshData(false);
            if (fresh)
                AssetDatabase.CreateAsset(m, path);
            else
                EditorUtility.SetDirty(m);
            return m;
        }
    }

    // ---------------------------------------------------------------
    // New objects and presets.
    // ---------------------------------------------------------------
    private struct Stone
    {
        public string model;
        public Vector3 at, turn;
        public float size;
        public Stone(string model, float size, float x, float y, float z, float yaw, float tiltX = 0f, float tiltZ = 0f)
        {
            this.model = model;
            this.size = size;
            at = new Vector3(x, y, z);
            turn = new Vector3(tiltX, yaw, tiltZ);
        }
    }

    private static void Make()
    {
        foreach (string folder in new[] { Kit, Kit + "/Meshes", Kit + "/Materials" })
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), Path.GetFileName(folder));

        const string L1 = "Flora/Rocks/Rocks/SM_Rocks_min.prefab", L2 = "Flora/Rocks/Rocks/SM_Rocks_02_min.prefab", L5 = "Flora/Rocks/Rocks/SM_Rocks_05.prefab";
        const string D6 = "Flora/Rocks/Rocks/SM_Rocks_06_min.prefab", D7 = "Flora/Rocks/Rocks/SM_Rocks_07.prefab", D8 = "Flora/Rocks/Rocks/SM_Rocks_08.prefab";
        const string M7 = Moss + "Rock17.fbx", M8 = Moss + "Rock18.fbx", M9 = Moss + "Rock19.fbx";

        // Single small stones: no collider.
        GameObject light = Stones("Stone_Light", false, new Stone(L1, 0.75f, 0f, 0f, 0f, 0f));
        GameObject dark = Stones("Stone_Dark", false, new Stone(D7, 0.65f, 0f, 0f, 0f, 0f));
        GameObject mossy = Stones("Stone_Mossy", false, new Stone(M8, 2.4f, 0f, 0f, 0f, 0f));
        // By three.
        GameObject threeLight = Stones("Stones_3_Light", false, new Stone(L1, 0.95f, 0f, -0.02f, 0f, 20f), new Stone(L2, 0.45f, 0.42f, -0.02f, 0.16f, 215f), new Stone(L1, 0.45f, 0.06f, -0.02f, 0.42f, 250f, 0f, 8f));
        GameObject threeDark = Stones("Stones_3_Dark", false, new Stone(D7, 0.75f, 0f, 0f, 0f, 35f), new Stone(D6, 0.95f, -0.42f, -0.02f, 0.2f, 160f, 5f), new Stone(D6, 0.65f, -0.05f, -0.02f, 0.45f, 280f));
        GameObject threeMossy = Stones("Stones_3_Mossy", false, new Stone(M9, 2.9f, 0f, -0.02f, 0f, 10f), new Stone(M8, 2.1f, 0.45f, -0.03f, -0.16f, 130f, 0f, 8f), new Stone(M7, 1.5f, 0.2f, -0.02f, 0.38f, 240f));
        // Piles: a base and a few stones on top. Up to 0.55 m high - solid.
        GameObject pileLight = Stones("Pile_Light", true, new Stone(L1, 1.05f, 0f, -0.05f, 0f, 15f), new Stone(L1, 0.9f, 0.36f, -0.04f, 0.1f, 95f), new Stone(L2, 0.65f, -0.3f, -0.05f, 0.14f, 200f), new Stone(L1, 0.85f, 0.08f, -0.05f, 0.34f, 310f),
            new Stone(L1, 0.75f, 0.16f, -0.04f, -0.32f, 60f), new Stone(L1, 0.7f, 0.14f, 0.17f, 0.12f, 170f, 14f, -10f), new Stone(L1, 0.5f, -0.1f, 0.16f, 0.2f, 40f, -12f, 8f), new Stone(L1, 0.4f, 0.62f, -0.02f, 0.36f, 20f), new Stone(L1, 0.33f, -0.5f, -0.02f, -0.18f, 260f));
        GameObject pileDark = Stones("Pile_Dark", true, new Stone(D7, 0.95f, 0f, -0.05f, 0f, 0f), new Stone(D7, 0.75f, 0.37f, -0.05f, 0.1f, 120f), new Stone(D7, 0.7f, -0.33f, -0.05f, 0.14f, 220f, 6f), new Stone(D6, 1.3f, 0.06f, -0.05f, 0.36f, 300f),
            new Stone(D6, 1.15f, 0.12f, -0.04f, -0.34f, 45f), new Stone(D6, 1.15f, 0.17f, 0.2f, 0.08f, 75f, 14f, 12f), new Stone(D6, 0.85f, -0.12f, 0.2f, 0.12f, 160f, -10f, 6f), new Stone(D6, 0.7f, -0.56f, -0.02f, -0.12f, 190f), new Stone(D6, 0.6f, 0.58f, -0.02f, -0.2f, 330f));
        GameObject pileMossy = Stones("Pile_Mossy", true, new Stone(M9, 3.6f, 0f, -0.07f, 0f, 30f), new Stone(M9, 2.9f, 0.4f, -0.06f, 0.1f, 140f), new Stone(M8, 3f, -0.33f, -0.05f, 0.16f, 250f, 0f, 6f), new Stone(M8, 2.6f, 0.08f, -0.05f, 0.38f, 10f),
            new Stone(M9, 2.4f, 0.12f, -0.05f, -0.36f, 80f), new Stone(M8, 2.5f, 0.17f, 0.17f, 0.08f, 200f, 12f, -8f), new Stone(M9, 1.8f, -0.12f, 0.16f, 0.12f, 300f, 0f, 10f), new Stone(M7, 1.6f, -0.58f, -0.02f, -0.1f, 300f));
        // In the ground of a path: only the top is seen.
        GameObject path = Stones("Stone_Path", false, new Stone(L1, 1.25f, 0f, 0f, 0f, 0f));     // light, as the pebbles of the path are
        // Solid ones.
        GameObject rockMossy = Stones("Rock_Mossy", true, new Stone(M9, 6f, 0f, 0f, 0f, 0f));

        Material wood = EndOfTrunk();
        GameObject dry = Trunk("Trunk_Dry", "Flora/Foliage/fallen Logs/Stump_nobark_prefab.prefab", 0.2f, 87f, wood);
        GameObject dryUp = Trunk("Trunk_Dry_Leaning", "Flora/Foliage/fallen Logs/Stump_nobark_prefab.prefab", 0.2f, 48f, wood);
        GameObject birch = Trunk("Trunk_Birch", "Flora/Foliage/2Fallen Logs/Birch_stump_big_broken_prefab.prefab", 0.12f, 87f, wood);
        GameObject log = LogCut();
        GameObject roots = RootsFlat();

        TerrainLayer trail = Terrain.activeTerrains.SelectMany(t => t.terrainData.terrainLayers).FirstOrDefault(l => l != null && l.name.Contains("1Stezka"));
        say("path layer: " + (trail != null ? trail.name : "NOT FOUND"));
        const string R = "Rocks_presset/", G = "Group_presset/";
        //                               prefab     sizes        spacing density align sink  bury slope  tree  solid
        Preset(R + "2_Stone_Light", light, 0.6f, 1.4f, 0.5f, 3f, 0.8f, 0.05f, 0.25f, 40f, 0.5f, false, trail);
        Preset(R + "3_Stone_Dark", dark, 0.6f, 1.4f, 0.5f, 3f, 0.8f, 0.05f, 0.25f, 40f, 0.5f, false, trail);
        Preset(R + "4_Stone_Mossy", mossy, 0.6f, 1.5f, 0.5f, 3f, 0.8f, 0.05f, 0.25f, 40f, 0.5f, false, trail);
        Preset(R + "5_Stones_3_Light", threeLight, 0.7f, 1.2f, 1.2f, 0.8f, 1f, 0.06f, 0.3f, 35f, 0.8f, false, trail);
        Preset(R + "6_Stones_3_Dark", threeDark, 0.7f, 1.2f, 1.2f, 0.8f, 1f, 0.06f, 0.3f, 35f, 0.8f, false, trail);
        Preset(R + "7_Stones_3_Mossy", threeMossy, 0.7f, 1.2f, 1.2f, 0.8f, 1f, 0.06f, 0.3f, 35f, 0.8f, false, trail);
        Preset(R + "8_Pile_Light", pileLight, 0.7f, 1.1f, 2.5f, 0.3f, 1f, 0.07f, 0.35f, 30f, 1f, true, trail);
        Preset(R + "9_Pile_Dark", pileDark, 0.7f, 1.1f, 2.5f, 0.3f, 1f, 0.07f, 0.35f, 30f, 1f, true, trail);
        Preset(R + "10_Pile_Mossy", pileMossy, 0.7f, 1.1f, 2.5f, 0.3f, 1f, 0.07f, 0.35f, 30f, 1f, true, trail);
        Preset(R + "11_Stone_Path", path, 0.7f, 1.2f, 1f, 2f, 1f, 0.24f, 0.3f, 40f, 0.5f, false, trail);
        Preset(R + "12_Rock_Light", Model(L5), 0.6f, 1.1f, 2f, 0.5f, 0.6f, 0.12f, 0.45f, 35f, 1.2f, true, trail);
        Preset(R + "13_Rock_Grey", Model("Flora/Rocks/Rock_A_01.prefab"), 0.6f, 1.3f, 2f, 0.5f, 0.6f, 0.1f, 0.45f, 35f, 1.2f, true, trail);
        Preset(R + "14_Rock_Mossy", rockMossy, 0.9f, 1.8f, 2f, 0.5f, 0.7f, 0.1f, 0.45f, 35f, 1.2f, true, trail);
        Preset(R + "15_Boulder_Grey", Model("Flora/Rocks/Rock_A_02.prefab"), 0.45f, 0.9f, 4f, 0.12f, 0.8f, 0.2f, 1f, 30f, 2f, true, trail);
        Preset(R + "16_Boulder_Mossy", Model("Flora/Rocks/Rock_Overgrown_C.prefab"), 0.25f, 0.5f, 4f, 0.12f, 0.8f, 0.2f, 1f, 30f, 2f, true, trail);

        Preset(G + "2_Stump_Cut", Model("Flora/Foliage/fallen Logs/Stump_fresh_prefab.prefab"), 0.7f, 1f, 2.5f, 0.25f, 0.3f, 0.06f, 0.35f, 25f, 1.5f, true, trail);
        Preset(G + "3_Stump_Old", Model("Flora/Foliage/fallen Logs/Stump_old2_prefab.prefab"), 0.7f, 1.2f, 2f, 0.25f, 0.3f, 0.08f, 0.35f, 30f, 1.5f, true, trail);
        Preset(G + "4_Stump_Rotten", Model("Flora/Foliage/2Fallen Logs/Birch_stump_rotten2_prefab.prefab"), 0.7f, 1.2f, 2f, 0.25f, 0.3f, 0.08f, 0.35f, 30f, 1.5f, true, trail);
        Preset(G + "5_Trunk_Dry", dry, 0.8f, 1.8f, 3f, 0.2f, 1f, 0.08f, 0.5f, 25f, 1f, true, trail);
        Preset(G + "6_Trunk_Dry_Leaning", dryUp, 0.8f, 1.4f, 3f, 0.1f, 0.2f, 0.5f, 0.6f, 25f, 1f, true, trail);
        Preset(G + "7_Trunk_Birch", birch, 0.9f, 2f, 3f, 0.2f, 1f, 0.05f, 0.5f, 25f, 1f, true, trail);
        Preset(G + "8_Log_Cut", log, 0.8f, 1.2f, 3.5f, 0.1f, 1f, 0.08f, 0.5f, 20f, 1.5f, true, trail);
        Preset(G + "9_Roots", roots, 0.6f, 1.2f, 1.5f, 0.6f, 1f, 0.08f, 0.35f, 30f, 0.3f, false, trail);
        // Low copies of his bushes: his own presets (2.5-5 m high) stay as they are.
        const string B = "Bush_Presset/Bushes/";
        LowBush(B + "11_bush_dark_min", Model("Flora/Details/Bushes/Bush_50_LOD.prefab"), 0.35f, 0.75f, 1.6f, 5f, 0.2f, trail);
        LowBush(B + "12_bush_light_min", Model("Flora/Details/Bushes/Bush_light_LOD.prefab"), 0.3f, 0.6f, 1.8f, 1.5f, 0.15f, trail);
        // Thickets for the bear: BearCoverFinder does not count a lone bush, it wants about 5 x 5 m of cover.
        LowBush(B + "14_thicket_dark", Model("Flora/Details/Bushes/Bush_50_LOD.prefab"), 0.95f, 1.6f, 2.3f, 8f, 0.4f, trail);
        LowBush(B + "15_thicket_B", Model("Flora/Details/Bushes/Bush_B.prefab"), 2.6f, 4.2f, 2.1f, 8f, 0.5f, trail);
        LowBush(B + "16_thicket_A", Model("Flora/Details/Bushes/Bush_A.prefab"), 1.15f, 1.9f, 2f, 5f, 1f, trail);
        LowBush(B + "13_bush_B_min", Model("Flora/Details/Bushes/Bush_B.prefab"), 1.1f, 2.3f, 1.3f, 5f, 0.2f, trail);
        AssetDatabase.SaveAssets();
        say("kit is ready");
    }

    private static GameObject Model(string path)
    {
        GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(Base + path);
        if (go == null)
            throw new Exception("no model " + path);
        return go;
    }

    private static void Preset(string name, GameObject prefab, float min, float max, float apart, float density, float align, float sink, float bury, float slope, float tree, bool solid, TerrainLayer trail)
    {
        string path = Presets + name + ".asset";
        ScatterPreset p = AssetDatabase.LoadAssetAtPath<ScatterPreset>(path);
        bool fresh = p == null;
        if (fresh)
            p = ScriptableObject.CreateInstance<ScatterPreset>();
        p.items = new List<ScatterItem>
        {
            new ScatterItem { prefab = prefab, weight = 1f, fitMode = ScatterFitMode.Rigid, footprintRadius = apart * 0.5f, scaleRange = new Vector2(min, max), alignToSlope = align, sinkDepth = sink, maxBury = bury, maxSlope = slope }
        };
        p.density = density;
        p.treeClearance = tree;
        p.avoidColliders = true;
        // Small stones and roots may lie at the foot of a bush and on the path, solid things may not.
        p.obstacleLayers = solid ? ~0 : ~(1 << LayerMask.NameToLayer("Foliage"));
        p.avoidOtherZones = solid;
        p.avoidPathLayer = solid && trail != null;
        p.pathLayer = trail;
        p.pathThreshold = 0.3f;
        if (fresh)
            AssetDatabase.CreateAsset(p, path);
        else
            EditorUtility.SetDirty(p);
        say("preset " + name + " -> " + prefab.name);
    }

    private static void LowBush(string name, GameObject prefab, float min, float max, float apart, float density, float sink, TerrainLayer trail)
    {
        Preset(name, prefab, min, max, apart, density, 0.4f, sink, 0.6f, 35f, 1.2f, true, trail);
    }

    // Several stones as one object (one mesh - one thing for the computer to draw).
    private static GameObject Stones(string name, bool solid, params Stone[] stones)
    {
        Shape near = new Shape(), far = new Shape();
        foreach (Stone s in stones)
        {
            GameObject source = Model(s.model);
            Renderer one = SimplePart(source, 600), two = SimplePart(source, 300);
            // Every stone stands on the ground with its lowest point, then moves as asked.
            Matrix4x4 turned = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(s.turn), Vector3.one * s.size);
            Shape alone = new Shape();
            alone.Add(one, turned * Local(one, source));
            Bounds b = Box(alone.v);
            Matrix4x4 place = Matrix4x4.Translate(s.at - new Vector3(b.center.x, b.min.y, b.center.z)) * turned;
            near.Add(one, place * Local(one, source));
            far.Add(two, place * Local(two, source));
        }
        return Save(name, near, far, solid ? 0.012f : 0.008f, root =>
        {
            if (solid)
                root.AddComponent<MeshCollider>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(Kit + "/Meshes/" + name + "_LOD1.asset");
        });
    }

    private static Matrix4x4 Local(Renderer r, GameObject root)
    {
        return Matrix4x4.Rotate(root.transform.rotation) * Matrix4x4.Scale(root.transform.localScale) * root.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
    }

    private static Bounds Box(IEnumerable<Vector3> points)
    {
        Bounds b = new Bounds();
        bool any = false;
        foreach (Vector3 p in points)
        {
            if (any) b.Encapsulate(p); else b = new Bounds(p, Vector3.zero);
            any = true;
        }
        return b;
    }

    private static GameObject Save(string name, Shape near, Shape far, float gone, Action<GameObject> more)
    {
        GameObject root = new GameObject(name);
        try
        {
            LODGroup group = root.AddComponent<LODGroup>();
            Renderer[] made = new Renderer[2];
            for (int i = 0; i < 2; i++)
            {
                Shape shape = i == 0 ? near : far;
                GameObject part = new GameObject(name + "_LOD" + i);
                part.transform.SetParent(root.transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = shape.Build(Kit + "/Meshes/" + name + "_LOD" + i + ".asset");
                made[i] = part.AddComponent<MeshRenderer>();
                made[i].sharedMaterials = shape.materials.ToArray();
            }
            group.SetLODs(new[] { new LOD(0.12f, new[] { made[0] }), new LOD(gone, new[] { made[1] }) });
            group.RecalculateBounds();
            more?.Invoke(root);
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, Kit + "/" + name + ".prefab");
            Bounds b = made[0].bounds;
            say("object " + name + ": " + b.size.ToString("F2") + " m, triangles " + Triangles(made[0]) + "/" + Triangles(made[1]) + ", materials " + near.materials.Count + ", collider " + (Solid(root) ? "yes" : "no"));
            return saved;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // A standing broken trunk -> a lying (or leaning) one, the open end is closed with wood.
    private static GameObject Trunk(string name, string source, float cut, float lean, Material wood)
    {
        GameObject model = Model(source);
        LOD[] lods = model.GetComponentInChildren<LODGroup>(true).GetLODs();
        Material old = lods[1].renderers[0].sharedMaterial;
        Material bark = Plain(name.Replace("_Leaning", "") + "_Bark", old);
        Shape[] shapes = new Shape[2];
        Matrix4x4 turn = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, -lean));
        Vector3 middle = Vector3.zero;
        float radius = 0f, low = 0f, high = 0f;
        Matrix4x4 place = Matrix4x4.identity;
        for (int i = 0; i < 2; i++)
        {
            Renderer r = lods[i + 1].renderers[0];
            Shape s = new Shape();
            s.Add(r, Local(r, model), bark);
            s.CloseBelow(Box(s.v).min.y + cut, wood);
            if (i == 0)
            {
                Vector3[] all = s.Used().ToArray();
                Bounds up = Box(all);
                middle = new Vector3(all.Average(p => p.x), 0f, all.Average(p => p.z));
                radius = all.Average(p => new Vector2(p.x - middle.x, p.z - middle.z).magnitude);
                low = up.min.y;
                high = up.max.y;
                Bounds lying = Box(all.Select(p => turn.MultiplyPoint3x4(p)));
                // Lying: the middle over the pivot; leaning: the foot over the pivot.
                float x = lean > 70f ? lying.center.x : turn.MultiplyPoint3x4(new Vector3(middle.x, low, middle.z)).x;
                place = Matrix4x4.Translate(new Vector3(-x, -lying.min.y, -lying.center.z)) * turn;
            }
            s.Turn(place);
            shapes[i] = s;
        }
        return Save(name, shapes[0], shapes[1], 0.015f, root =>
        {
            GameObject body = new GameObject("Collider");
            body.transform.SetParent(root.transform, false);
            body.transform.localRotation = Quaternion.Euler(0f, 0f, -lean);
            body.transform.localPosition = place.MultiplyPoint3x4(new Vector3(middle.x, (low + high) * 0.5f, middle.z));
            CapsuleCollider c = body.AddComponent<CapsuleCollider>();
            c.radius = radius;
            c.height = high - low;
        });
    }

    private static GameObject LogCut()
    {
        GameObject model = Model("Flora/Foliage/fallen Logs/Log1.prefab");
        Renderer r = model.GetComponentInChildren<MeshRenderer>();
        // Its own axis is Z (0.1 long, 0.02 thick) -> 3.2 m along X.
        Bounds own = r.GetComponent<MeshFilter>().sharedMesh.bounds;
        float size = 3.2f / own.size.z;
        Matrix4x4 turn = Matrix4x4.Rotate(Quaternion.Euler(0f, 90f, 0f)) * Matrix4x4.Scale(Vector3.one * size) * Matrix4x4.Translate(-own.center);
        Shape a = new Shape(), b = new Shape();
        a.Add(r, turn);
        float bottom = Box(a.v).min.y;
        a.Turn(Matrix4x4.Translate(Vector3.down * bottom));
        b.Add(r, Matrix4x4.Translate(Vector3.down * bottom) * turn);
        return Save("Log_Cut", a, b, 0.015f, root =>
        {
            CapsuleCollider c = root.AddComponent<CapsuleCollider>();
            c.direction = 0;
            c.radius = own.extents.y * size * 0.9f;
            c.height = 3.2f;
            c.center = new Vector3(0f, c.radius, 0f);
        });
    }

    // The roots stand upright in their prefab; here they lie flat, thin and without colliders.
    private static GameObject RootsFlat()
    {
        GameObject root = new GameObject("Roots_Flat");
        try
        {
            GameObject inside = (GameObject)PrefabUtility.InstantiatePrefab(Model("Flora/Foliage/Roots/Nature_Shield_LOD.prefab"), root.transform);
            inside.transform.localScale = new Vector3(1f, 1f, 0.35f);
            inside.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            foreach (Collider c in inside.GetComponentsInChildren<Collider>(true))
                c.enabled = false;
            Bounds b = Box(inside.GetComponentsInChildren<Renderer>().SelectMany(r => new[] { r.bounds.min, r.bounds.max }));
            inside.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, Kit + "/Roots_Flat.prefab");
            say("object Roots_Flat: " + b.size.ToString("F2") + " m, collider " + (Solid(root) ? "yes" : "no"));
            return saved;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // The same picture of bark in an ordinary Lit material.
    private static Material Plain(string name, Material old)
    {
        Material m = MaterialAt(name);
        m.SetTexture("_BaseMap", old.mainTexture);
        Texture bump = old.HasProperty("_BumpMap") ? old.GetTexture("_BumpMap") : null;
        m.SetTexture("_BumpMap", bump);
        if (bump != null)
            m.EnableKeyword("_NORMALMAP");
        m.SetFloat("_Smoothness", 0.08f);
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material MaterialAt(string name)
    {
        string path = Kit + "/Materials/" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        return m;
    }

    // Old broken wood seen from the end: rings, cracks, darker in the middle.
    private static Material EndOfTrunk()
    {
        const int Side = 256;
        string path = Kit + "/Materials/Trunk_End.png";
        Texture2D t = new Texture2D(Side, Side, TextureFormat.RGB24, false);
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                float u = (x + 0.5f) / Side * 2f - 1f, v = (y + 0.5f) / Side * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v), angle = Mathf.Atan2(v, u);
                float wobble = Mathf.PerlinNoise(u * 2.5f + 7f, v * 2.5f + 3f) * 0.18f;
                float ring = Mathf.Sin((r + wobble) * 58f) * 0.5f + 0.5f;
                float grain = Mathf.PerlinNoise(x * 0.35f, y * 0.35f);
                float crack = Mathf.PerlinNoise(angle * 5f + 20f, r * 1.3f);
                float shade = 0.62f + ring * 0.16f + (grain - 0.5f) * 0.22f;
                shade *= Mathf.Lerp(0.55f, 1f, Mathf.SmoothStep(0.05f, 0.5f, r + (grain - 0.5f) * 0.2f));
                if (crack < 0.3f && r > 0.12f)
                    shade *= 0.55f;
                Color c = new Color(0.60f, 0.49f, 0.37f) * shade;
                c.a = 1f;
                t.SetPixel(x, y, c);
            }
        t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        Material m = MaterialAt("Trunk_End");
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        m.SetFloat("_Smoothness", 0.05f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // ---------------------------------------------------------------
    // Photos of presets: the smallest and the largest size next to a pole (red and white, 0.5 m each).
    //   kit_photo name=k in=preset;preset | view=yaw
    // ---------------------------------------------------------------
    private static void Photo(Dictionary<string, string> a)
    {
        const int W = 760, H = 460;
        string folder = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "shots");
        float yaw = a.TryGetValue("yaw", out string y) ? float.Parse(y, CultureInfo.InvariantCulture) : 0f;
        float pitch = a.TryGetValue("pitch", out string pt) ? float.Parse(pt, CultureInfo.InvariantCulture) : 16f;
        UnityEngine.SceneManagement.Scene studio = EditorSceneManager.NewPreviewScene();
        RenderTexture target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
        RenderTexture before = RenderTexture.active;
        Material soil = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.33f, 0.31f, 0.2f) };
        Material red = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.8f, 0.1f, 0.08f) };
        Material white = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.white };
        soil.SetFloat("_Smoothness", 0f);
        try
        {
            Camera camera = New("camera", studio).AddComponent<Camera>();
            camera.scene = studio;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.68f, 0.74f);
            camera.targetTexture = target;
            camera.fieldOfView = 30f;
            foreach (Vector3 turn in new[] { new Vector3(45f, 35f, 0f), new Vector3(20f, 215f, 0f) })
            {
                Light light = New("sun", studio).AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = turn.x > 30f ? 1.3f : 0.45f;
                light.shadows = turn.x > 30f ? LightShadows.Soft : LightShadows.None;
                light.transform.rotation = Quaternion.Euler(turn);
            }
            Primitive(PrimitiveType.Plane, studio, soil, Vector3.zero, new Vector3(20f, 1f, 20f));

            int k = 0;
            foreach (string piece in a["in"].Split(';').Select(t => t.Trim()).Where(t => t != ""))
            {
                List<GameObject> props = new List<GameObject>();
                List<Bounds> seen = new List<Bounds>();
                ScatterPreset p = AssetDatabase.LoadAssetAtPath<ScatterPreset>(Presets + piece + ".asset");
                GameObject prefab;
                float[] sizes;
                float sink = 0f;
                if (p != null)
                {
                    prefab = p.items[0].prefab;
                    sizes = new[] { p.items[0].scaleRange.x, p.items[0].scaleRange.y };
                    sink = p.items[0].sinkDepth;
                }
                else
                {
                    prefab = Model(piece);
                    sizes = new[] { 1f };
                }
                float edge = 0f;
                foreach (float size in sizes)
                {
                    GameObject go = Object.Instantiate(prefab);
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, studio);
                    go.transform.localScale *= size;
                    go.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * go.transform.rotation;
                    foreach (LODGroup g in go.GetComponentsInChildren<LODGroup>())
                        g.ForceLOD(0);
                    go.transform.position = Vector3.zero;
                    Bounds b = Whole(go);
                    float gap = Mathf.Max(0.2f, b.size.x * 0.25f);
                    go.transform.position = new Vector3(edge - b.min.x, -b.min.y - sink, -b.center.z);
                    edge += b.size.x + gap;
                    b = Whole(go);
                    seen.Add(b);
                    props.Add(go);
                }
                say("photo " + piece + ": " + string.Join(" -> ", seen.Select(b => N(b.size.x) + "x" + N(b.size.y - sink) + "x" + N(b.size.z))) + " m (wide x above ground x deep)");
                float top = seen.Max(b => b.max.y);
                int steps = Mathf.Clamp(Mathf.CeilToInt(top / 0.5f), 1, 4);
                for (int i = 0; i < steps; i++)
                    props.Add(Primitive(PrimitiveType.Cylinder, studio, i % 2 == 0 ? red : white, new Vector3(edge + 0.02f, 0.25f + i * 0.5f, 0f), new Vector3(0.035f, 0.25f, 0.035f)));
                Bounds all = seen[0];
                foreach (Bounds b in seen)
                    all.Encapsulate(b);
                all.Encapsulate(new Vector3(edge + 0.05f, steps * 0.5f, 0f));
                Quaternion look = Quaternion.Euler(pitch, 0f, 0f);
                float half = Mathf.Tan(15f * Mathf.Deg2Rad), wide = half * W / H;
                float away = Mathf.Max(all.extents.x * 1.12f / wide, (all.extents.y + all.extents.z * 0.35f) * 1.15f / half) + all.extents.z;
                camera.nearClipPlane = 0.02f;
                camera.farClipPlane = 200f;
                camera.transform.SetPositionAndRotation(all.center - look * Vector3.forward * away, look);
                camera.Render();
                RenderTexture.active = target;
                Texture2D picture = new Texture2D(W, H, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                picture.Apply();
                File.WriteAllBytes(Path.Combine(folder, a["name"] + (++k) + ".jpg"), picture.EncodeToJPG(90));
                Object.DestroyImmediate(picture);
                foreach (GameObject go in props)
                    Object.DestroyImmediate(go);
            }
        }
        finally
        {
            RenderTexture.active = before;
            EditorSceneManager.ClosePreviewScene(studio);
            target.Release();
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(soil);
            Object.DestroyImmediate(red);
            Object.DestroyImmediate(white);
        }
    }

    // ---------------------------------------------------------------
    // Planting by a plan. Lines:
    //   root  | name
    //   zone  | folder | name | preset | seed | x,z;x,z;...
    //   grass | folder | name | preset | seed | x,z;x,z;...
    //   place | folder | model | x,z | yaw | size | sink | align
    // ---------------------------------------------------------------
    private static void Plant(Dictionary<string, string> a)
    {
        string file = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "map", a.TryGetValue("file", out string f) ? f : "plan.txt");
        GameObject root = null;
        System.Reflection.MethodInfo sit = typeof(ScatterGenerator).GetMethod("SitOnGround", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        int bad = 0;
        foreach (string line in File.ReadAllLines(file))
        {
            string[] c = line.Split('|').Select(t => t.Trim()).ToArray();
            if (c[0] == "root")
            {
                Unplant(c[1]);
                string[] names = c[1].Split('/');
                root = new GameObject(names[names.Length - 1]);
                Undo.RegisterCreatedObjectUndo(root, "Plant");
                if (names.Length > 1)
                {
                    GameObject parent = GameObject.Find("/" + names[0]);
                    if (parent == null)
                    {
                        parent = new GameObject(names[0]);
                        Undo.RegisterCreatedObjectUndo(parent, "Plant");
                    }
                    root.transform.SetParent(parent.transform, false);
                }
            }
            if (c[0] == "zone" || c[0] == "grass")
            {
                Transform folder = Folder(root.transform, c[1]);
                Vector2[] pts = c[5].Split(';').Select(t => t.Split(',')).Select(t => new Vector2(float.Parse(t[0], CultureInfo.InvariantCulture), float.Parse(t[1], CultureInfo.InvariantCulture))).ToArray();
                Vector3 centre = new Vector3(pts.Average(p => p.x), 0f, pts.Average(p => p.y));
                ScatterTerrain.SampleGround(centre, out centre.y, out _);
                GameObject go = new GameObject(c[2]);
                Undo.RegisterCreatedObjectUndo(go, "Plant");
                go.transform.SetParent(folder, false);
                go.transform.position = centre;
                ScatterZone zone = go.AddComponent<ScatterZone>();
                zone.seed = int.Parse(c[4]);
                zone.showOutline = false;
                zone.points = pts.Select(p =>
                {
                    ScatterTerrain.SampleGround(new Vector3(p.x, 0f, p.y), out float y, out _);
                    return new Vector3(p.x, y, p.y) - centre;
                }).ToList();
                if (c[0] == "zone")
                {
                    zone.preset = AssetDatabase.LoadAssetAtPath<ScatterPreset>(Presets + c[3] + ".asset");
                    if (zone.preset == null)
                        throw new Exception("no preset " + c[3]);
                    ScatterGenerator.Generate(zone);
                    Transform made = zone.transform.Find(ScatterZone.GeneratedName);
                    say("   " + c[2] + ": " + (made == null ? 0 : made.childCount) + " on " + N(zone.AreaXZ()) + " m2");
                }
                else
                {
                    ScatterDetails grass = go.AddComponent<ScatterDetails>();
                    grass.preset = AssetDatabase.LoadAssetAtPath<ScatterDetailPreset>(Presets + c[3] + ".asset");
                    if (grass.preset == null)
                        throw new Exception("no preset " + c[3]);
                    grass.seed = zone.seed;
                    ScatterDetailsGenerator.Generate(grass);
                    say("   " + c[2] + ": " + (grass.lastReport ?? "").Replace("\n", " / "));
                }
            }
            // nograss | x,z,r;x,z,r... - no grass of any kind in the cells of these circles (under and round the bushes of this plan)
            if (c[0] == "nograss")
                NoGrass(c[1].Split(';').Select(t => t.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToArray());
            // Stands on its own foot: `place` measures the whole box with the crown, and a tree on a slope sinks by metres.
            if (c[0] == "stand")
            {
                GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(Model(c[2]), Folder(root.transform, c[1]));
                Undo.RegisterCreatedObjectUndo(go, "Plant");
                float[] at = c[3].Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                Vector3 p = new Vector3(at[0], 0f, at[1]);
                ScatterTerrain.SampleGround(p, out p.y, out Vector3 up);
                float size = float.Parse(c[5], CultureInfo.InvariantCulture), lean = float.Parse(c[7], CultureInfo.InvariantCulture);
                float slope = Mathf.Tan(Vector3.Angle(Vector3.up, up) * (1f - lean) * Mathf.Deg2Rad);
                go.transform.localScale *= size;
                p.y -= float.Parse(c[6], CultureInfo.InvariantCulture) + 0.35f * size * slope;      // the lower side of the foot touches the ground too
                go.transform.SetPositionAndRotation(p, Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, up), lean) * Quaternion.Euler(0f, float.Parse(c[4], CultureInfo.InvariantCulture), 0f) * go.transform.rotation);
                PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
                Physics.SyncTransforms();
            }
            if (c[0] == "place")
            {
                GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(Model(c[2]), Folder(root.transform, c[1]));
                Undo.RegisterCreatedObjectUndo(go, "Plant");
                float[] at = c[3].Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                Vector3 p = new Vector3(at[0], 0f, at[1]);
                ScatterTerrain.SampleGround(p, out p.y, out _);
                go.transform.localScale *= float.Parse(c[5], CultureInfo.InvariantCulture);
                ScatterItem item = new ScatterItem { sinkDepth = float.Parse(c[6], CultureInfo.InvariantCulture), alignToSlope = float.Parse(c[7], CultureInfo.InvariantCulture), maxBury = 3f };
                if (!(bool)sit.Invoke(null, new object[] { go.transform, p, Quaternion.Euler(0f, float.Parse(c[4], CultureInfo.InvariantCulture), 0f) * go.transform.rotation, item }))
                    bad++;
                PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
                Physics.SyncTransforms();
            }
        }
        if (root != null)
            say("planted " + root.name + ": " + root.GetComponentsInChildren<ScatterZone>().Length + " zones, " + root.GetComponentsInChildren<Transform>().Count(t => PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)) + " objects" + (bad > 0 ? ", did not sit: " + bad : ""));
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }

    private static void MoveUnder(Dictionary<string, string> a)
    {
        Transform root = GameObject.Find("/" + a["root"]).transform;
        Transform[] all = root.Cast<Transform>().ToArray();
        Transform to = Folder(root, a["to"]);
        foreach (Transform t in all)
            if (t != to)
                Undo.SetTransformParent(t, to, "Plant");
        say("moved " + all.Length + " folders under " + a["root"] + "/" + a["to"]);
    }

    // ---------------------------------------------------------------
    // Stumps: the last LOD is a flat picture (16 triangles), it came in at 9 m already.
    // Now the 1000-triangle model stays until the thing is gone from sight.
    // ---------------------------------------------------------------
    private static void FarStumps()
    {
        backup = null;
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { Base + "Flora/Foliage/fallen Logs", Base + "Flora/Foliage/2Fallen Logs" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                LODGroup group = root.GetComponent<LODGroup>();
                if (group == null)
                    continue;
                List<LOD> lods = group.GetLODs().ToList();
                LOD last = lods[lods.Count - 1];
                if (lods.Count < 3 || last.renderers.Length == 0 || last.renderers[0] == null || Triangles(last.renderers[0]) > 50)
                    continue;
                Keep(path);
                string was = string.Join("/", lods.Select(l => N(l.screenRelativeTransitionHeight * 100f)));
                foreach (Renderer r in last.renderers)
                    r.gameObject.SetActive(false);
                lods.RemoveAt(lods.Count - 1);
                LOD far = lods[lods.Count - 1];
                far.screenRelativeTransitionHeight = 0.012f;
                lods[lods.Count - 1] = far;
                group.SetLODs(lods.ToArray());
                PrefabUtility.SaveAsPrefabAsset(root, path);
                say("fixed " + Path.GetFileNameWithoutExtension(path) + ": LODs at " + was + "% -> " + string.Join("/", lods.Select(l => N(l.screenRelativeTransitionHeight * 100f))) + "%, far model " + Triangles(far.renderers[0]) + " triangles");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    // ---------------------------------------------------------------
    private static void NoGrass(float[][] circles)
    {
        int cells = 0;
        foreach (Terrain t in Terrain.activeTerrains)
        {
            TerrainData d = t.terrainData;
            Vector3 o = t.transform.position;
            float step = d.size.x / d.detailWidth;
            HashSet<Vector2Int> hit = new HashSet<Vector2Int>();
            foreach (float[] c in circles)
                for (int z = Mathf.FloorToInt((c[1] - c[2] - o.z) / step); z <= (c[1] + c[2] - o.z) / step; z++)
                    for (int x = Mathf.FloorToInt((c[0] - c[2] - o.x) / step); x <= (c[0] + c[2] - o.x) / step; x++)
                        if (x >= 0 && z >= 0 && x < d.detailWidth && z < d.detailHeight && Vector2.Distance(new Vector2(o.x + (x + 0.5f) * step, o.z + (z + 0.5f) * step), new Vector2(c[0], c[1])) <= c[2])
                            hit.Add(new Vector2Int(x, z));
            if (hit.Count == 0)
                continue;
            Undo.RegisterCompleteObjectUndo(d, "No grass");
            int x0 = hit.Min(h => h.x), z0 = hit.Min(h => h.y), w = hit.Max(h => h.x) - x0 + 1, l = hit.Max(h => h.y) - z0 + 1;
            for (int p = 0; p < d.detailPrototypes.Length; p++)
            {
                int[,] layer = d.GetDetailLayer(x0, z0, w, l, p);
                bool changed = false;
                foreach (Vector2Int h in hit)
                    if (layer[h.y - z0, h.x - x0] != 0)
                    {
                        layer[h.y - z0, h.x - x0] = 0;
                        changed = true;
                    }
                if (changed)
                    d.SetDetailLayer(x0, z0, p, layer);
            }
            EditorUtility.SetDirty(d);
            cells += hit.Count;
        }
        say("no grass in " + cells + " cells under the bushes");
    }

    // Cover along a path, by the bear's own rules (BearStalkState.VisibleFromPlayer,
    // BearCoverFinder: the place 85% hidden, with 2.5 m around it 70%).
    //   kit_cover path=x,z;x,z | step=8 | near=15 | far=35
    // ---------------------------------------------------------------
    private static void Cover(Dictionary<string, string> a)
    {
        Vector2[] line = a["path"].Split(';').Select(t => t.Split(',')).Select(t => new Vector2(float.Parse(t[0], CultureInfo.InvariantCulture), float.Parse(t[1], CultureInfo.InvariantCulture))).ToArray();
        float step = a.TryGetValue("step", out string st) ? float.Parse(st, CultureInfo.InvariantCulture) : 8f;
        const float Near = 15f, Far = 35f, Grid = 2.5f;
        int foliage = 1 << LayerMask.NameToLayer("Foliage"), solid = ~(foliage | (1 << 2) | (1 << LayerMask.NameToLayer("UI")));
        Physics.SyncTransforms();

        List<Vector3> trunks = new List<Vector3>();
        foreach (Terrain t in Terrain.activeTerrains)
            foreach (TreeInstance tree in t.terrainData.treeInstances)
            {
                GameObject prefab = t.terrainData.treePrototypes[tree.prototypeIndex].prefab;
                CapsuleCollider c = prefab != null ? prefab.GetComponentInChildren<CapsuleCollider>() : null;
                Vector3 w = Vector3.Scale(tree.position, t.terrainData.size) + t.transform.position;
                trunks.Add(new Vector3(w.x, (c != null ? c.radius * c.transform.lossyScale.x : 0.3f) * tree.widthScale, w.z));
            }

        float walked = 0f, next = 0f;
        float sumLeft = 0f, sumRight = 0f;
        int count = 0, noLeft = 0, noRight = 0;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            float length = Vector2.Distance(line[i], line[i + 1]);
            while (next <= walked + length)
            {
                Vector2 at = Vector2.Lerp(line[i], line[i + 1], (next - walked) / length);
                Vector2 ahead = (line[i + 1] - line[i]).normalized;
                Vector3 player = new Vector3(at.x, 0f, at.y);
                ScatterTerrain.SampleGround(player, out player.y, out _);
                Vector3 eye = player + Vector3.up * 1.65f;
                Vector3[] around = trunks.Where(t => new Vector2(t.x - at.x, t.z - at.y).sqrMagnitude < (Far + 5f) * (Far + 5f)).ToArray();
                int n = Mathf.CeilToInt((Far + 3f) / Grid);
                Dictionary<Vector2Int, float> hidden = new Dictionary<Vector2Int, float>();
                for (int x = -n; x <= n; x++)
                    for (int z = -n; z <= n; z++)
                    {
                        Vector3 p = new Vector3(player.x + x * Grid, 0f, player.z + z * Grid);
                        float d = new Vector2(x, z).magnitude * Grid;
                        if (d < Near - 3f || d > Far + 3f || !ScatterTerrain.SampleGround(p, out p.y, out Vector3 up) || Vector3.Angle(up, Vector3.up) > 40f)
                            continue;
                        hidden[new Vector2Int(x, z)] = 1f - Seen(eye, p, around, solid, foliage);
                    }
                float left = 0f, right = 0f, closest = 99f;
                foreach (KeyValuePair<Vector2Int, float> h in hidden)
                {
                    float d = ((Vector2)h.Key).magnitude * Grid;
                    if (h.Value < 0.85f || d < Near || d > Far)
                        continue;
                    float area = h.Value;
                    foreach (Vector2Int o in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right })
                        area += hidden.TryGetValue(h.Key + o, out float v) ? v : 0f;
                    if (area / 5f < 0.7f)
                        continue;
                    closest = Mathf.Min(closest, d);
                    if (ahead.x * h.Key.y - ahead.y * h.Key.x > 0f) left += Grid * Grid; else right += Grid * Grid;
                }
                say("   " + N(at.x) + "," + N(at.y) + ": cover left " + N(left) + " m2, right " + N(right) + " m2, nearest " + (closest < 90f ? N(closest) + " m" : "NONE"));
                sumLeft += left;
                sumRight += right;
                count++;
                if (left < 12f) noLeft++;
                if (right < 12f) noRight++;
                next += step;
            }
            walked += length;
        }
        say("cover along " + N(walked) + " m: left avg " + N(sumLeft / count) + " m2 (none at " + noLeft + " of " + count + "), right avg " + N(sumRight / count) + " m2 (none at " + noRight + " of " + count + ")");
    }

    private static readonly RaycastHit[] rayHits = new RaycastHit[48];

    private static float Seen(Vector3 eye, Vector3 place, Vector3[] trunks, int solid, int foliage)
    {
        Vector3 to = place - eye;
        to.y = 0f;
        Vector3 along = Vector3.Cross(Vector3.up, to.normalized) * 1.2f, body = place + Vector3.up * 1.25f;
        float sum = 0f;
        foreach (Vector3 point in new[] { body + along + Vector3.up * 0.1f, body, body - along })
        {
            Vector3 ray = point - eye;
            float length = ray.magnitude, visible = 1f;
            foreach (Vector3 t in trunks)
            {
                Vector2 a = new Vector2(t.x - eye.x, t.z - eye.z), dir = new Vector2(ray.x, ray.z);
                float k = Mathf.Clamp01(Vector2.Dot(a, dir) / dir.sqrMagnitude);
                if ((a - dir * k).sqrMagnitude < t.y * t.y)
                {
                    visible = 0f;
                    break;
                }
            }
            if (visible > 0f)
            {
                int count = Physics.RaycastNonAlloc(eye, ray / length, rayHits, length, solid | foliage, QueryTriggerInteraction.Collide);
                for (int i = 0; i < count && visible > 0f; i++)
                {
                    Collider c = rayHits[i].collider;
                    if (c.GetComponentInParent<CharacterController>() != null || c.GetComponentInParent<UnityEngine.AI.NavMeshAgent>() != null)
                        continue;
                    if (((1 << c.gameObject.layer) & foliage) != 0)
                    {
                        BushProfile bush = c.GetComponentInParent<BushProfile>();
                        visible *= 1f - (bush != null && bush.useOwnSightBlock ? bush.sightBlock : 0.5f);
                    }
                    else if (!c.isTrigger)
                        visible = 0f;
                }
            }
            sum += visible;
        }
        return sum / 3f;
    }

    private static Transform Folder(Transform root, string name)
    {
        Transform t = root.Find(name);
        if (t != null)
            return t;
        t = new GameObject(name).transform;
        t.SetParent(root, false);
        return t;
    }

    private static void Unplant(string name)
    {
        GameObject old = GameObject.Find("/" + name);
        if (old == null)
            return;
        foreach (ScatterDetails grass in old.GetComponentsInChildren<ScatterDetails>(true))
            ScatterDetailsGenerator.Clear(grass);
        Undo.DestroyObjectImmediate(old);
        say("taken away: " + name);
    }

    // ---------------------------------------------------------------
    // Ground layers. File: int x, z, width, height, layers, then bytes (row by row, layer by layer).
    // ---------------------------------------------------------------
    private static void Paint(Dictionary<string, string> a)
    {
        string folder = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "map");
        string[] at = a["at"].Split(',');
        TerrainData d = ScatterTerrain.FindTerrain(new Vector3(float.Parse(at[0], CultureInfo.InvariantCulture), 0f, float.Parse(at[1], CultureInfo.InvariantCulture))).terrainData;
        string from = Path.Combine(folder, a.TryGetValue("restore", out string r) ? r : a.TryGetValue("file", out string f) ? f : "paint.bin");
        using (BinaryReader b = new BinaryReader(File.OpenRead(from)))
        {
            int x0 = b.ReadInt32(), z0 = b.ReadInt32(), w = b.ReadInt32(), h = b.ReadInt32(), layers = b.ReadInt32();
            if (layers != d.alphamapLayers)
                throw new Exception("the terrain has " + d.alphamapLayers + " layers, the file " + layers);
            if (r == null)
            {
                float[,,] was = d.GetAlphamaps(x0, z0, w, h);
                string keep = Path.Combine(folder, "ground_before_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".bin");
                using (BinaryWriter o = new BinaryWriter(File.Create(keep)))
                {
                    foreach (int i in new[] { x0, z0, w, h, layers })
                        o.Write(i);
                    for (int z = 0; z < h; z++)
                        for (int x = 0; x < w; x++)
                            for (int l = 0; l < layers; l++)
                                o.Write((byte)Mathf.RoundToInt(was[z, x, l] * 255f));
                }
                say("old ground: " + Path.GetFileName(keep));
            }
            float[,,] map = new float[h, w, layers];
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float sum = 0f;
                    for (int l = 0; l < layers; l++)
                        sum += map[z, x, l] = b.ReadByte();
                    for (int l = 0; l < layers; l++)
                        map[z, x, l] /= Mathf.Max(1f, sum);
                }
            d.SetAlphamaps(x0, z0, map);
            say("painted " + w + "x" + h + " cells");
        }
    }

    // ---------------------------------------------------------------
    // The area as numbers: kit_map from=x,z size=m
    // ---------------------------------------------------------------
    private static void Map(Dictionary<string, string> a)
    {
        string[] f = a["from"].Split(',');
        float x0 = float.Parse(f[0], CultureInfo.InvariantCulture), z0 = float.Parse(f[1], CultureInfo.InvariantCulture);
        int size = int.Parse(a["size"], CultureInfo.InvariantCulture);
        string folder = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "map");
        Directory.CreateDirectory(folder);
        Terrain t = ScatterTerrain.FindTerrain(new Vector3(x0 + size * 0.5f, 0f, z0 + size * 0.5f));
        TerrainData d = t.terrainData;
        Vector3 p = t.transform.position;

        using (BinaryWriter w = new BinaryWriter(File.Create(Path.Combine(folder, "height.bin"))))
            for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                    w.Write(t.SampleHeight(new Vector3(x0 + x, 0f, z0 + z)) + p.y);

        float step = d.size.x / d.alphamapWidth;
        int px = Mathf.FloorToInt((x0 - p.x) / step), pz = Mathf.FloorToInt((z0 - p.z) / step), n = Mathf.CeilToInt(size / step);
        float[,,] map = d.GetAlphamaps(px, pz, n, n);
        int layers = map.GetLength(2);
        using (BinaryWriter w = new BinaryWriter(File.Create(Path.Combine(folder, "splat.bin"))))
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    for (int l = 0; l < layers; l++)
                        w.Write((byte)Mathf.RoundToInt(map[z, x, l] * 255f));

        List<string> lines = new List<string> { "splat " + N(p.x + px * step) + " " + N(p.z + pz * step) + " " + step.ToString("0.#####", CultureInfo.InvariantCulture) + " " + n + " " + layers };
        for (int l = 0; l < layers; l++)
            lines.Add("layer " + l + " " + d.terrainLayers[l].name.Replace(' ', '_'));
        foreach (TreeInstance tree in d.treeInstances)
        {
            Vector3 w = Vector3.Scale(tree.position, d.size) + p;
            if (w.x >= x0 && w.x < x0 + size && w.z >= z0 && w.z < z0 + size)
                lines.Add("tree " + N(w.x) + " " + N(w.z) + " " + N(tree.heightScale) + " " + d.treePrototypes[tree.prototypeIndex].prefab.name.Replace(' ', '_'));
        }
        foreach (GameObject go in Object.FindObjectsOfType<Transform>().Select(o => o.gameObject).Where(PrefabUtility.IsOutermostPrefabInstanceRoot))
        {
            Vector3 w = go.transform.position;
            Renderer[] all = go.GetComponentsInChildren<Renderer>();
            if (all.Length == 0 || w.x < x0 || w.x >= x0 + size || w.z < z0 || w.z >= z0 + size)
                continue;
            Bounds b = all[0].bounds;
            foreach (Renderer r in all)
                b.Encapsulate(r.bounds);
            ScatterZone zone = go.GetComponentInParent<ScatterZone>();
            lines.Add("object " + N(b.center.x) + " " + N(b.center.z) + " " + N(b.size.x) + " " + N(b.size.y) + " " + N(b.size.z) + " " + SourceName(go).Replace(' ', '_') + " " + (zone != null ? zone.name.Replace(' ', '_') : go.transform.parent != null ? go.transform.root.name.Replace(' ', '_') : "-"));
        }
        foreach (ScatterZone zone in Object.FindObjectsOfType<ScatterZone>(true).Where(q => q.points.Count > 2))
        {
            Bounds b = zone.GetBoundsXZ();
            if (b.max.x > x0 && b.min.x < x0 + size && b.max.z > z0 && b.min.z < z0 + size)
                lines.Add("zone " + zone.name.Replace(' ', '_') + " " + (zone.preset != null ? zone.preset.name.Replace(' ', '_') : zone.GetComponent<ScatterDetails>() != null && zone.GetComponent<ScatterDetails>().preset != null ? "GRASS:" + zone.GetComponent<ScatterDetails>().preset.name.Replace(' ', '_') : "-") + " " +
                          zone.transform.root.name.Replace(' ', '_') + "/" + (zone.transform.parent != null ? zone.transform.parent.name.Replace(' ', '_') : "-") + " " + string.Join(";", Enumerable.Range(0, zone.points.Count).Select(i => N(zone.GetWorldPoint(i).x) + "," + N(zone.GetWorldPoint(i).z))));
        }
        File.WriteAllLines(Path.Combine(folder, "map.txt"), lines);
        say("map: " + lines.Count + " lines, splat " + n + "x" + n + "x" + layers + ", trees drawn " + t.drawTreesAndFoliage);
    }

    // ---------------------------------------------------------------
    // Rock_A: its own picture is only 512 px for a five-metre rock. The pack has fine
    // details for it (Rock_Details), but the material never got them.
    //   kit_rock tile=6 albedo=1 normal=1
    // ---------------------------------------------------------------
    private static void Rock(Dictionary<string, string> a)
    {
        const string Folder = Base + "Flora/Rocks/";
        string path = Folder + "Materials/Rock_A.mat";
        backup = null;
        Keep(path);
        // The two pictures are made from Rock_Details_01 of the same pack (Hut/map) and copied into the project once.
        string from = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "map");
        foreach (string name in new[] { "Rock_Detail_Colour.png", "Rock_Detail_Normal.png" })
            if (File.Exists(Path.Combine(from, name)))
                File.Copy(Path.Combine(from, name), Kit + "/Materials/" + name, true);
        Texture2D colour = Import(Kit + "/Materials/Rock_Detail_Colour.png", false), bump = Import(Kit + "/Materials/Rock_Detail_Normal.png", true);
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        float tile = float.Parse(a["tile"], CultureInfo.InvariantCulture);
        m.SetTexture("_DetailAlbedoMap", colour);
        m.SetTexture("_DetailNormalMap", bump);
        m.SetTextureScale("_DetailAlbedoMap", Vector2.one * tile);
        float strong = float.Parse(a["albedo"], CultureInfo.InvariantCulture);
        m.SetFloat("_DetailAlbedoMapScale", strong);
        m.SetFloat("_DetailNormalMapScale", float.Parse(a["normal"], CultureInfo.InvariantCulture));
        if (a.TryGetValue("smooth", out string smooth))
            m.SetFloat("_Smoothness", float.Parse(smooth, CultureInfo.InvariantCulture));
        CoreKeyword(m, "_DETAIL_MULX2", strong == 1f);
        CoreKeyword(m, "_DETAIL_SCALED", strong != 1f);
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
        say("Rock_A: details " + colour.width + " px, repeated " + N(tile) + " times, keywords " + string.Join(" ", m.shaderKeywords) + ", shader " + m.shader.name);
    }

    private static void CoreKeyword(Material m, string word, bool on)
    {
        if (on) m.EnableKeyword(word); else m.DisableKeyword(word);
    }

    private static Texture2D Import(string path, bool normal)
    {
        AssetDatabase.ImportAsset(path);
        TextureImporter t = (TextureImporter)AssetImporter.GetAtPath(path);
        t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        t.sRGBTexture = false;      // grey 0.5 = "do not change"
        t.maxTextureSize = 1024;
        t.anisoLevel = 4;
        t.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ---------------------------------------------------------------
    // A real Generate on a separate piece of ground, 20 km away from the map.
    //   kit_test name=t side=10 in=preset;preset+preset
    // ---------------------------------------------------------------
    private static void Test(Dictionary<string, string> a)
    {
        int W = a.ContainsKey("big") ? 1600 : 760, H = a.ContainsKey("big") ? 900 : 460;
        float side = a.TryGetValue("side", out string sd) ? float.Parse(sd, CultureInfo.InvariantCulture) : 10f;
        float land = side + 30f;
        string folder = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "shots");
        TerrainLayer[] layers = Terrain.activeTerrains.SelectMany(t => t.terrainData.terrainLayers).Where(l => l != null).Distinct().ToArray();
        UnityEngine.SceneManagement.Scene map = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        UnityEngine.SceneManagement.Scene place = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        UnityEngine.SceneManagement.SceneManager.SetActiveScene(map);
        TerrainData ground = new TerrainData { heightmapResolution = 65, alphamapResolution = 64 };
        RenderTexture target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        RenderTexture before = RenderTexture.active;
        Material red = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.8f, 0.1f, 0.08f) };
        Material white = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.white };
        try
        {
            Vector3 corner = new Vector3(20000f, 0f, 20000f), centre = corner + new Vector3(land * 0.5f, 0f, land * 0.5f);
            ground.size = new Vector3(land, 4f, land);
            float[,] h = new float[65, 65];
            for (int i = 0; i < 65; i++)
                for (int j = 0; j < 65; j++)
                    h[i, j] = Mathf.PerlinNoise(i / 65f * land * 0.09f + 3f, j / 65f * land * 0.09f + 8f) * 0.35f;
            ground.SetHeights(0, 0, h);
            TerrainLayer moss = layers.FirstOrDefault(l => l.name.Contains("Grass_Moss_A")) ?? layers[0];
            ground.terrainLayers = new[] { moss };
            GameObject land3 = Terrain.CreateTerrainGameObject(ground);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(land3, place);
            land3.transform.position = corner;
            Terrain live = land3.GetComponent<Terrain>();
            live.materialTemplate = Terrain.activeTerrains.First(t => t != live).materialTemplate;
            live.Flush();
            ScatterTerrain.SampleGround(centre, out float middle, out _);

            Camera camera = New("camera", place).AddComponent<Camera>();
            camera.targetTexture = target;
            camera.fieldOfView = 45f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 300f;
            Quaternion look = Quaternion.Euler(a.TryGetValue("pitch", out string pt) ? float.Parse(pt, CultureInfo.InvariantCulture) : 38f, 0f, 0f);
            float away = a.TryGetValue("away", out string aw) ? float.Parse(aw, CultureInfo.InvariantCulture) : side * 1.12f;
            camera.transform.SetPositionAndRotation(centre + Vector3.up * middle - look * Vector3.forward * away, look);
            Vector3 pole = centre + new Vector3(side * 0.5f, 0f, -side * 0.15f);
            ScatterTerrain.SampleGround(pole, out float foot, out _);
            for (int i = 0; i < 4; i++)
                Primitive(PrimitiveType.Cylinder, place, i % 2 == 0 ? red : white, new Vector3(pole.x, foot + 0.25f + i * 0.5f, pole.z), new Vector3(0.06f, 0.25f, 0.06f));

            int k = 0;
            foreach (string piece in a["in"].Split(';').Select(t => t.Trim()).Where(t => t != ""))
            {
                List<GameObject> zones = new List<GameObject>();
                List<string> count = new List<string>();
                foreach (string one in piece.Split('+').Select(t => t.Trim()))
                {
                    GameObject go = New(one, place);
                    go.transform.position = centre;
                    ScatterZone zone = go.AddComponent<ScatterZone>();
                    zone.preset = AssetDatabase.LoadAssetAtPath<ScatterPreset>(Presets + one + ".asset");
                    zone.seed = 7 + k * 13 + zones.Count;
                    float e = side * 0.5f;
                    zone.points = new List<Vector3> { new Vector3(-e, 0f, -e), new Vector3(e, 0f, -e), new Vector3(e, 0f, e), new Vector3(-e, 0f, e) };
                    ScatterGenerator.Generate(zone);
                    Transform made = go.transform.Find(ScatterZone.GeneratedName);
                    count.Add(one + " " + (made == null ? 0 : made.childCount));
                    zones.Add(go);
                }
                camera.Render();
                RenderTexture.active = target;
                Texture2D picture = new Texture2D(W, H, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                picture.Apply();
                File.WriteAllBytes(Path.Combine(folder, a["name"] + (++k) + ".jpg"), picture.EncodeToJPG(90));
                Object.DestroyImmediate(picture);
                foreach (GameObject go in zones)
                    Object.DestroyImmediate(go);
                say("test " + k + ": " + string.Join(", ", count));
            }
        }
        finally
        {
            RenderTexture.active = before;
            EditorSceneManager.CloseScene(place, true);
            Object.DestroyImmediate(ground);
            target.Release();
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(red);
            Object.DestroyImmediate(white);
        }
    }

    private static GameObject New(string name, UnityEngine.SceneManagement.Scene to)
    {
        GameObject go = new GameObject(name);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, to);
        return go;
    }

    private static GameObject Primitive(PrimitiveType type, UnityEngine.SceneManagement.Scene to, Material m, Vector3 at, Vector3 scale)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, to);
        go.GetComponent<Renderer>().sharedMaterial = m;
        go.transform.position = at;
        go.transform.localScale = scale;
        return go;
    }

    private static Bounds Whole(GameObject go)
    {
        LODGroup group = go.GetComponentInChildren<LODGroup>();
        Renderer[] all = group != null ? group.GetLODs()[0].renderers.Where(r => r != null).ToArray() : go.GetComponentsInChildren<Renderer>();
        Bounds b = all[0].bounds;
        foreach (Renderer r in all)
            b.Encapsulate(r.bounds);
        return b;
    }

    private static Vector3 Vector(string text)
    {
        float[] f = text.Split(',').Select(t => float.Parse(t.Trim(), CultureInfo.InvariantCulture)).ToArray();
        return new Vector3(f[0], f[1], f[2]);
    }

    private static string N(float f)
    {
        return f.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
