// =====================================================================
// VisualCheck - finds models that will look broken in the game (24.12)
// ---------------------------------------------------------------------
// Tools > Performance > Visual Check (outside Play). Looks at everything
// in the open scene and at the Paint Trees prototypes, every prefab once:
//   BROKEN  - Cross Fade with the SpeedTree shader on an ordinary model
//             (the tree collapses, lines fly); no mesh; no material;
//             a shader error (pink); missing tree prefabs of the terrain;
//   JUMPS   - the size differs between LOD levels: the shape will jump;
//   FAKE    - one model on several LOD levels: never gets lighter;
//   HEAVY   - more than 20 000 triangles and no LOD at all.
// Reads only. The report: Console and ~/Library/Logs/Unity/Perf/
// visual_check_<date>.txt. It checks the setup, not the picture: how a
// thing looks still has to be seen in Play.
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class VisualCheck
{
    const int HeavyTris = 20000;
    const float SizeJump = 0.3f;            // levels may differ in size by this part

    static SortedDictionary<string, int> found;     // problem -> how many objects have it

    [MenuItem("Tools/Performance/Visual Check", false, 321)]
    static void Run()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[Check] run it outside Play");
            return;
        }
        found = new SortedDictionary<string, int>(StringComparer.Ordinal);
        try
        {
            EditorUtility.DisplayProgressBar("Visual check", "LOD Groups", 0.2f);
            var inGroups = new HashSet<Renderer>();
            foreach (LODGroup group in UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                CheckGroup(group, NameOf(group.gameObject), inGroups);

            EditorUtility.DisplayProgressBar("Visual check", "Objects", 0.5f);
            foreach (MeshRenderer r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (r.enabled)
                    CheckRenderer(r, NameOf(r.gameObject), !inGroups.Contains(r));

            EditorUtility.DisplayProgressBar("Visual check", "Terrain trees", 0.8f);
            foreach (Terrain terrain in Terrain.activeTerrains)
                CheckTerrain(terrain);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        var text = new StringBuilder();
        text.AppendLine($"=== Visual check, {DateTime.Now:yyyy-MM-dd HH:mm:ss}: problems {found.Count} ===");
        foreach (KeyValuePair<string, int> problem in found)
            text.AppendLine($"{problem.Key}  (x{problem.Value})");
        Directory.CreateDirectory(PerfRecorder.ReportFolder);
        string file = Path.Combine(PerfRecorder.ReportFolder, "visual_check_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".txt");
        File.WriteAllText(file, text.ToString());
        Debug.Log("[Check] " + file + "\n" + text);
        found = null;
    }

    static void CheckTerrain(Terrain terrain)
    {
        if (terrain.terrainData == null)
            return;
        TreePrototype[] prototypes = terrain.terrainData.treePrototypes;
        for (int i = 0; i < prototypes.Length; i++)
        {
            GameObject prefab = prototypes[i].prefab;
            if (prefab == null)
            {
                Add($"BROKEN  terrain '{terrain.name}': tree prefab {i} is missing");
                continue;
            }
            var inGroups = new HashSet<Renderer>();
            foreach (LODGroup group in prefab.GetComponentsInChildren<LODGroup>(true))
                CheckGroup(group, prefab.name + " (Paint Tree)", inGroups);
            foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
                CheckRenderer(r, prefab.name + " (Paint Tree)", !inGroups.Contains(r));
        }
    }

    static void CheckGroup(LODGroup group, string name, HashSet<Renderer> inGroups)
    {
        if (group.fadeMode == LODFadeMode.CrossFade && TreeLodFade.MovesVertices(group))
            Add($"BROKEN  {name}: Cross Fade + SpeedTree shader on an ordinary model - collapses while changing");
        if (TreeLodFade.SharesModels(group))
            Add($"FAKE    {name}: one model on several LOD levels");

        float first = 0f;
        LOD[] lods = group.GetLODs();
        for (int i = 0; i < lods.Length; i++)
        {
            float size = 0f;
            foreach (Renderer r in lods[i].renderers)
            {
                if (r == null)
                {
                    Add($"BROKEN  {name}: LOD {i} has an empty renderer");
                    continue;
                }
                inGroups.Add(r);
                MeshFilter filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Vector3 s = filter.sharedMesh.bounds.size, scale = r.transform.lossyScale;
                size = Mathf.Max(size, Mathf.Max(Mathf.Abs(s.x * scale.x), Mathf.Max(Mathf.Abs(s.y * scale.y), Mathf.Abs(s.z * scale.z))));
            }
            if (size <= 0f) continue;
            if (first <= 0f) first = size;
            else if (Mathf.Abs(size - first) > first * SizeJump)
                Add($"JUMPS   {name}: LOD {i} is {size:0.0} m, LOD 0 is {first:0.0} m");
        }
    }

    static void CheckRenderer(MeshRenderer r, string name, bool alone)
    {
        MeshFilter filter = r.GetComponent<MeshFilter>();
        if (filter == null)
            return;                                     // TextMesh and the like
        if (filter.sharedMesh == null)
        {
            Add($"BROKEN  {name}: no mesh on '{r.name}'");
            return;
        }
        foreach (Material m in r.sharedMaterials)
        {
            if (m == null)
                Add($"BROKEN  {name}: no material on '{r.name}'");
            else if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader")
                Add($"BROKEN  {name}: shader error in the material '{m.name}' (pink)");
        }
        if (!alone)
            return;
        long tris = 0;
        for (int i = 0; i < filter.sharedMesh.subMeshCount; i++)
            tris += filter.sharedMesh.GetIndexCount(i) / 3;
        if (tris > HeavyTris)
            Add($"HEAVY   {name}: {tris / 1000}k triangles, no LOD ('{r.name}')");
    }

    static void Add(string problem)
    {
        found.TryGetValue(problem, out int count);
        found[problem] = count + 1;
    }

    static string NameOf(GameObject thing)
    {
        string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(thing);
        return string.IsNullOrEmpty(path) ? thing.name : Path.GetFileNameWithoutExtension(path);
    }
}
