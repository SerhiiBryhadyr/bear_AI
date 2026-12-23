// =====================================================================
// SceneCostReport - what the triangles are spent on (23.12)
// ---------------------------------------------------------------------
// Tools > Performance > Scene Cost Report (outside Play):
// stands at the Main Camera and at the M marks (or the slowest places) of the newest
// recorder report and counts, for 100 / 230 / 450 m around the point,
// how many triangles every model costs with the LOD it has at its
// distance: separate objects, Paint Trees and terrain grass.
// All directions are counted (a frame sees about a quarter of it), so
// compare the models with each other, not with the Stats window.
// Then - the heaviest models from inside: parts, separate leaf cards -
// needed to build real LODs for them.
// Reads only, changes nothing. The report: ~/Library/Logs/Unity/Perf/
// scene_cost_<date>.txt and the top lines in the Console.
// =====================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

public static class SceneCostReport
{
    static readonly float[] Radii = { 100f, 230f, 450f };

    class Cost
    {
        public string Name, Kind;
        public int[] Count = new int[3];
        public double[] Tris = new double[3];
        public long FullTris;
        public Mesh Biggest;
    }

    static Dictionary<string, Cost> costs;
    static Dictionary<int, long> trisOfMesh;

    [MenuItem("Tools/Performance/Scene Cost Report", false, 320)]
    static void Run()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[Cost] run it outside Play");
            return;
        }
        Camera cam = PlayerCamera();
        if (cam == null)
        {
            Debug.LogWarning("[Cost] no enabled camera in the scene");
            return;
        }

        trisOfMesh = new Dictionary<int, long>();
        // A LOD level is chosen by the height on the screen: size / distance * this
        float screen = QualitySettings.lodBias / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        List<Vector3> points = MarkedPoints();
        points.Insert(0, cam.transform.position);

        var text = new StringBuilder();
        text.AppendLine("=== Scene cost (Tools > Performance > Scene Cost Report) ===");
        text.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | camera '{cam.name}' | LOD bias {QualitySettings.lodBias.ToString("0.##", CultureInfo.InvariantCulture)}");
        text.AppendLine("Triangles in ALL directions around the point, with the LOD for the distance; shadows are not counted.");
        var heavy = new Dictionary<int, KeyValuePair<Mesh, string>>();
        string terrains = "";
        try
        {
            for (int i = 0; i < points.Count; i++)
            {
                EditorUtility.DisplayProgressBar("Scene cost", $"Point {i + 1} of {points.Count}", (i + 0.3f) / points.Count);
                costs = new Dictionary<string, Cost>();
                CountObjects(points[i], screen);
                terrains = CountTerrains(points[i], screen);
                WritePoint(text, points[i], i == 0 ? "the camera in the scene" : "place " + i + " (a mark or a slow place)", heavy);
            }
            EditorUtility.DisplayProgressBar("Scene cost", "Heavy models", 0.95f);
            WriteEnd(text, terrains, heavy);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            costs = null;
            trisOfMesh = null;
        }
    }

    // The places where M was pressed in the newest recorder report
    static List<Vector3> MarkedPoints()
    {
        var points = new List<Vector3>();
        if (!Directory.Exists(PerfRecorder.ReportFolder))
            return points;
        string[] files = Directory.GetFiles(PerfRecorder.ReportFolder, "perf_*_report.txt");
        if (files.Length == 0)
            return points;
        Array.Sort(files, StringComparer.Ordinal);
        string report = File.ReadAllText(files[files.Length - 1]);
        const string Place = @"camera \((-?\d+), (-?\d+), (-?\d+)\)";
        MatchCollection found = Regex.Matches(report, @"^M\d+ at .*" + Place, RegexOptions.Multiline);
        if (found.Count == 0)                       // no marks - the slowest places of the walk
            found = Regex.Matches(report, @"^[\d:]+ \| .* tris .*" + Place, RegexOptions.Multiline);
        foreach (Match m in found)
        {
            var p = new Vector3(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            if (points.Count < 4 && !points.Exists(q => Vector3.Distance(p, q) < 25f))
                points.Add(p);
        }
        return points;
    }

    // The player's camera: by the tag, else by the name, else any enabled one
    // (the Main Camera of this scene has no MainCamera tag).
    static Camera PlayerCamera()
    {
        if (Camera.main != null)
            return Camera.main;
        Camera any = null;
        foreach (Camera c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!c.enabled)
                continue;
            if (c.name == "Main Camera")
                return c;
            any = c;
        }
        return any;
    }

    // ---------------------------------------------------------------
    // Separate objects: with a LOD Group - the level for the distance,
    // without it - the full model at any distance.
    // ---------------------------------------------------------------
    static void CountObjects(Vector3 eye, float screen)
    {
        var inGroups = new HashSet<Renderer>();
        foreach (LODGroup group in UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            LOD[] lods = group.GetLODs();
            foreach (LOD lod in lods)
                foreach (Renderer r in lod.renderers)
                    if (r != null) inGroups.Add(r);
            if (!group.enabled)
                continue;
            Vector3 scale = group.transform.lossyScale;
            float size = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            float distance = Vector3.Distance(eye, group.transform.TransformPoint(group.localReferencePoint));
            AddLods(SourceName(group.gameObject), "object, LOD", lods, size, distance, screen);
        }

        foreach (MeshRenderer r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!r.enabled || inGroups.Contains(r))
                continue;
            Mesh mesh = MeshOf(r);
            if (mesh == null)
                continue;
            Cost cost = Get(SourceName(r.gameObject), "object, no LOD");
            Note(cost, mesh, Tris(mesh));
            Add(cost, Vector3.Distance(eye, r.bounds.center), Tris(mesh));
        }
    }

    // ---------------------------------------------------------------
    // Terrain: Paint Trees by prototype and grass by layer.
    // ---------------------------------------------------------------
    static string CountTerrains(Vector3 eye, float screen)
    {
        var info = new StringBuilder();
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = terrain.terrainData;
            if (data == null)
                continue;
            Vector3 origin = terrain.transform.position;
            TreePrototype[] prototypes = data.treePrototypes;
            info.Append($"{terrain.name} ({data.name}) at {origin}: trees {data.treeInstanceCount}, tree prototypes {prototypes.Length}, " +
                        $"grass kinds {data.detailPrototypes.Length}, grass distance {terrain.detailObjectDistance:0} m, tree distance {terrain.treeDistance:0.##} m\n");

            var lodsOf = new LOD[prototypes.Length][];
            var sizeOf = new float[prototypes.Length];
            var perPrototype = new int[prototypes.Length];
            for (int i = 0; i < prototypes.Length; i++)
            {
                GameObject prefab = prototypes[i].prefab;
                LODGroup group = prefab != null ? prefab.GetComponentInChildren<LODGroup>(true) : null;
                if (group == null)
                    continue;
                Vector3 s = group.transform.lossyScale;
                lodsOf[i] = group.GetLODs();
                sizeOf[i] = group.size * Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
            }

            foreach (TreeInstance tree in data.treeInstances)
            {
                int i = tree.prototypeIndex;
                if (i < 0 || i >= prototypes.Length || prototypes[i].prefab == null)
                    continue;
                perPrototype[i]++;
                Vector3 p = origin + Vector3.Scale(tree.position, data.size);
                float distance = Vector3.Distance(eye, p);
                string name = prototypes[i].prefab.name;
                if (lodsOf[i] != null)
                {
                    AddLods(name, "Paint Tree, LOD", lodsOf[i], sizeOf[i] * Mathf.Max(tree.heightScale, tree.widthScale), distance, screen);
                    continue;
                }
                Cost cost = Get(name, "Paint Tree, no LOD");
                long tris = 0;
                foreach (MeshRenderer r in prototypes[i].prefab.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Mesh mesh = MeshOf(r);
                    if (mesh == null) continue;
                    tris += Tris(mesh);
                    Note(cost, mesh, tris);
                }
                Add(cost, distance, tris);
            }
            for (int i = 0; i < prototypes.Length; i++)
                if (perPrototype[i] > 0)
                    info.Append($"    tree {i}: {(prototypes[i].prefab != null ? prototypes[i].prefab.name : "missing")} x{perPrototype[i]}\n");

            CountGrass(terrain, data, eye, info);
        }
        return info.ToString();
    }

    // Grass near the camera only: up to the terrain's own Detail Distance.
    // The method is called through reflection: if this Unity lacks it, the
    // report simply says so instead of breaking the project.
    static void CountGrass(Terrain terrain, TerrainData data, Vector3 eye, StringBuilder info)
    {
        DetailPrototype[] kinds = data.detailPrototypes;
        int patches = data.detailPatchCount;
        if (kinds.Length == 0 || patches <= 0)
            return;
        MethodInfo compute = typeof(TerrainData).GetMethod("ComputeDetailInstanceTransforms");
        if (compute == null)
        {
            info.Append("    grass: not counted (no ComputeDetailInstanceTransforms)\n");
            return;
        }

        Vector3 origin = terrain.transform.position;
        float patchX = data.size.x / patches, patchZ = data.size.z / patches;
        float reach = terrain.detailObjectDistance;
        for (int k = 0; k < kinds.Length; k++)
        {
            GameObject prefab = kinds[k].prototype;
            Mesh mesh = null;
            if (kinds[k].usePrototypeMesh && prefab != null)
            {
                MeshFilter filter = prefab.GetComponentInChildren<MeshFilter>(true);
                mesh = filter != null ? filter.sharedMesh : null;
            }
            long tris = mesh != null ? Tris(mesh) : 2;
            Cost cost = Get(prefab != null ? prefab.name : "texture grass " + k, "terrain grass");
            if (mesh != null) Note(cost, mesh, tris);

            for (int x = 0; x < patches; x++)
                for (int z = 0; z < patches; z++)
                {
                    float cx = origin.x + (x + 0.5f) * patchX, cz = origin.z + (z + 0.5f) * patchZ;
                    float distance = Mathf.Sqrt((cx - eye.x) * (cx - eye.x) + (cz - eye.z) * (cz - eye.z));
                    if (distance > reach + patchX * 0.5f)
                        continue;
                    object[] arguments = { x, z, k, terrain.detailObjectDensity, null };
                    Array instances;
                    try { instances = compute.Invoke(data, arguments) as Array; }
                    catch (Exception e)
                    {
                        info.Append("    grass: not counted - " + (e.InnerException ?? e).Message + "\n");
                        return;
                    }
                    int count = instances != null ? instances.Length : 0;
                    for (int i = 0; i < Radii.Length; i++)
                        if (distance <= Radii[i])
                        {
                            cost.Count[i] += count;
                            cost.Tris[i] += (double)count * tris;
                        }
                }
        }
    }

    // ---------------------------------------------------------------
    // The LOD level for a distance, as Unity chooses it.
    // ---------------------------------------------------------------
    static void AddLods(string name, string kind, LOD[] lods, float size, float distance, float screen)
    {
        Cost cost = Get(name, kind);
        if (cost.Biggest == null && lods.Length > 0)
            foreach (Renderer r in lods[0].renderers)
            {
                Mesh mesh = MeshOf(r);
                if (mesh != null) Note(cost, mesh, LodTris(lods[0]));
            }
        float height = size * screen / Mathf.Max(distance, 0.1f);
        foreach (LOD lod in lods)
            if (height >= lod.screenRelativeTransitionHeight)
            {
                Add(cost, distance, LodTris(lod));
                return;
            }
        // smaller than the last level - culled, costs nothing
    }

    static long LodTris(LOD lod)
    {
        long sum = 0;
        foreach (Renderer r in lod.renderers)
        {
            Mesh mesh = MeshOf(r);
            if (mesh != null) sum += Tris(mesh);
        }
        return sum;
    }

    static void Add(Cost cost, float distance, long tris)
    {
        for (int i = 0; i < Radii.Length; i++)
            if (distance <= Radii[i])
            {
                cost.Count[i]++;
                cost.Tris[i] += tris;
            }
    }

    static Cost Get(string name, string kind)
    {
        string key = name + "|" + kind;
        if (!costs.TryGetValue(key, out Cost cost))
            costs[key] = cost = new Cost { Name = name, Kind = kind };
        return cost;
    }

    static void Note(Cost cost, Mesh mesh, long fullTris)
    {
        if (cost.Biggest == null || Tris(mesh) > Tris(cost.Biggest))
            cost.Biggest = mesh;
        cost.FullTris = Math.Max(cost.FullTris, fullTris);
    }

    static Mesh MeshOf(Renderer r)
    {
        if (r == null)
            return null;
        MeshFilter filter = r.GetComponent<MeshFilter>();
        return filter != null ? filter.sharedMesh : null;
    }

    static long Tris(Mesh mesh)
    {
        int id = mesh.GetInstanceID();
        if (trisOfMesh.TryGetValue(id, out long known))
            return known;
        long sum = 0;
        for (int i = 0; i < mesh.subMeshCount; i++)
            sum += mesh.GetIndexCount(i) / 3;
        trisOfMesh[id] = sum;
        return sum;
    }

    // The prefab the object came from (the nearest one), else its own name
    static string SourceName(GameObject thing)
    {
        string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(thing);
        return string.IsNullOrEmpty(path) ? thing.name : Path.GetFileNameWithoutExtension(path);
    }

    // ---------------------------------------------------------------
    // The report.
    // ---------------------------------------------------------------
    static void WritePoint(StringBuilder text, Vector3 eye, string title, Dictionary<int, KeyValuePair<Mesh, string>> heavy)
    {
        CultureInfo inv = CultureInfo.InvariantCulture;
        var list = new List<Cost>(costs.Values);
        list.Sort((a, b) => b.Tris[1].CompareTo(a.Tris[1]));
        var total = new double[3];
        foreach (Cost c in list)
            for (int i = 0; i < 3; i++) total[i] += c.Tris[i];

        text.AppendLine();
        text.AppendLine($"=== {title}: {eye} ===");
        text.AppendLine(string.Format(inv, "Total: 100 m - {0:0.0} M | 230 m - {1:0.0} M | 450 m - {2:0.0} M", total[0] / 1e6, total[1] / 1e6, total[2] / 1e6));
        text.AppendLine("full model | 100 m: count, M tris | 230 m: count, M tris | 450 m: count, M tris | kind | name");
        for (int i = 0; i < list.Count && i < 40; i++)
        {
            Cost c = list[i];
            if (c.Count[2] == 0) continue;
            text.AppendLine(string.Format(inv, "{0,8} | {1,6} {2,7:0.00} | {3,6} {4,7:0.00} | {5,6} {6,7:0.00} | {7} | {8}",
                c.FullTris, c.Count[0], c.Tris[0] / 1e6, c.Count[1], c.Tris[1] / 1e6, c.Count[2], c.Tris[2] / 1e6, c.Kind, c.Name));
            if (i < 14 && c.Biggest != null && Tris(c.Biggest) >= 800)
                heavy[c.Biggest.GetInstanceID()] = new KeyValuePair<Mesh, string>(c.Biggest, c.Name);
        }
    }

    static void WriteEnd(StringBuilder text, string terrains, Dictionary<int, KeyValuePair<Mesh, string>> heavy)
    {
        string top = text.ToString();
        text.AppendLine();
        text.AppendLine("=== Terrains ===");
        text.Append(terrains);
        text.AppendLine();
        text.AppendLine("=== Heavy models from inside ===");
        foreach (KeyValuePair<Mesh, string> h in heavy.Values)
        {
            try { text.Append(Describe(h.Key, h.Value)); }
            catch (Exception e) { text.AppendLine(h.Value + ": not readable - " + e.Message); }
        }

        string folder = PerfRecorder.ReportFolder;
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "scene_cost_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".txt");
        File.WriteAllText(file, text.ToString());
        Debug.Log("[Cost] " + file + "\n" + top);
    }

    // One model: every material part - triangles and separate pieces.
    // Many small pieces = leaf cards (can be thinned out), one big piece = a trunk.
    static string Describe(Mesh mesh, string name)
    {
        var b = new StringBuilder();
        b.AppendLine($"{name}: mesh '{mesh.name}', {Tris(mesh)} tris, {mesh.vertexCount} verts, size {mesh.bounds.size}, asset {AssetDatabase.GetAssetPath(mesh)}");
        using (Mesh.MeshDataArray array = MeshUtility.AcquireReadOnlyMeshData(mesh))
        {
            Mesh.MeshData data = array[0];
            using (var positions = new Unity.Collections.NativeArray<Vector3>(data.vertexCount, Unity.Collections.Allocator.Temp))
            {
                data.GetVertices(positions);
                for (int s = 0; s < data.subMeshCount; s++)
                {
                    int indexCount = data.GetSubMesh(s).indexCount;
                    using (var indices = new Unity.Collections.NativeArray<int>(indexCount, Unity.Collections.Allocator.Temp))
                    {
                        data.GetIndices(indices, s);
                        b.AppendLine("    part " + s + ": " + indexCount / 3 + " tris, " + Pieces(positions.ToArray(), indices.ToArray()));
                    }
                }
            }
        }
        return b.ToString();
    }

    // Pieces: triangles joined through vertices at the same place.
    public static string Pieces(Vector3[] positions, int[] indices)
    {
        var atPlace = new Dictionary<Vector3, int>();
        var parent = new int[positions.Length];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
            if (atPlace.TryGetValue(positions[i], out int first)) parent[i] = first;
            else atPlace[positions[i]] = i;
        }
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            Join(parent, indices[i], indices[i + 1]);
            Join(parent, indices[i], indices[i + 2]);
        }
        var trisOfPiece = new Dictionary<int, int>();
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int root = Root(parent, indices[i]);
            trisOfPiece.TryGetValue(root, out int n);
            trisOfPiece[root] = n + 1;
        }
        var sizes = new List<int>(trisOfPiece.Values);
        sizes.Sort();
        if (sizes.Count == 0)
            return "empty";
        return $"{sizes.Count} pieces, tris per piece: median {sizes[sizes.Count / 2]}, 90% {sizes[(int)(sizes.Count * 0.9f)]}, max {sizes[sizes.Count - 1]}";
    }

    static int Root(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }
        return i;
    }

    static void Join(int[] parent, int a, int b)
    {
        int ra = Root(parent, a), rb = Root(parent, b);
        if (ra != rb) parent[rb] = ra;
    }
}
