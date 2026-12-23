// =====================================================================
// BushLodBuilder - real LODs for the heavy bushes (23.12)
// ---------------------------------------------------------------------
// One "realistic" bush was 214-439 thousand triangles at any distance.
// Tools > Performance > Bush LODs > 1. Build:
//   1. makes 3 light copies of every heavy mesh (MeshThinner) and keeps
//      them in the folder LOD next to the model;
//   2. in every prefab with such a mesh puts the copies under the bush as
//      children and fills the LOD Group: near - the original mesh, then
//      lighter and lighter, with a smooth change (Cross Fade).
// Colliders, layers, BushProfile and materials are not touched: for the
// bear and for the rustle the bush is the same.
// Before the change the prefabs are copied to Library/BushLodBackup;
// 2. Restore puts them back exactly as they were.
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class BushLodBuilder
{
    const string Model = "Assets/BaseFolder/Flora/Details/realistic-bushtree-collection-dwarf-umbrella/source/dwarf umbrella_Collection.fbx";
    const string MeshFolder = "Assets/BaseFolder/Flora/Details/realistic-bushtree-collection-dwarf-umbrella/LOD";
    const string BackupFolder = "Library/BushLodBackup";
    const int HeavyTris = 20000;            // lighter meshes stay as they are
    const string ChildMark = "_LightLOD";   // the names of our children: <bush>_LightLOD1..3

    // Prefabs that hold these meshes themselves (found 23.12)
    static readonly string[] Prefabs =
    {
        "Assets/BaseFolder/Flora/Details/Bushes/Bush1_realistic.prefab",
        "Assets/BaseFolder/Flora/Details/Bushes/Bush2_realistic.prefab",
        "Assets/BaseFolder/Flora/Details/Bushes/Bush3.prefab",
        "Assets/BaseFolder/Flora/Details/Bushes/Bush3_realistic 1.prefab",
        "Assets/BaseFolder/Flora/Details/Bushes/Bush4_realistic.prefab",
        "Assets/BaseFolder/Flora/Details/Bushes/tree.002.prefab",
        "Assets/BaseFolder/Group/Forest/10Forest.prefab",
        "Assets/BaseFolder/Group/Forest/11Forest.prefab"
    };
    // Prefabs around a bush from the list, with a LOD Group of their own for it:
    // that group would fight with the new one inside, so it is removed
    static readonly string[] Wrappers =
    {
        "Assets/BaseFolder/Flora/Details/Bushes/Bush1_realistic 1.prefab"
    };

    // How light every level is. Heights: the part of the screen height the
    // bush takes when the level ENDS (a bush of 8 m: 0.9 - 8 m away,
    // 0.35 - 20 m, 0.12 - 58 m; the last one - up to the camera's limit).
    public static readonly MeshThinner.Level[] Levels =
    {
        new MeshThinner.Level { LeafRatio = 0.15f, LeafMin = 4, TwigRatio = 0.12f, TwigMin = 12, KeepEveryLeaf = 1, LeafGrow = 1f, TwigShare = 1f },
        new MeshThinner.Level { LeafRatio = 0.05f, LeafMin = 4, TwigRatio = 0.04f, TwigMin = 6, KeepEveryLeaf = 1, LeafGrow = 1f, TwigShare = 0.6f },
        new MeshThinner.Level { LeafRatio = 0.02f, LeafMin = 2, TwigRatio = 0.015f, TwigMin = 4, KeepEveryLeaf = 3, LeafGrow = 1.6f, TwigShare = 0.25f }
    };
    static readonly float[] Heights = { 0.9f, 0.35f, 0.12f, 0.02f };

    // ---------------------------------------------------------------
    // 1. Build.
    // ---------------------------------------------------------------
    [MenuItem("Tools/Performance/Bush LODs/1. Build", false, 330)]
    static void Build()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[BushLOD] run it outside Play");
            return;
        }
        var log = new StringBuilder("[BushLOD] built\n");
        try
        {
            EditorUtility.DisplayProgressBar("Bush LODs", "Backup of the prefabs", 0.02f);
            Backup();
            Dictionary<Mesh, Mesh[]> light = MakeMeshes(log);
            if (light.Count == 0)
            {
                Debug.LogWarning("[BushLOD] no heavy meshes in " + Model);
                return;
            }
            foreach (string path in Prefabs)
            {
                EditorUtility.DisplayProgressBar("Bush LODs", Path.GetFileName(path), 0.92f);
                EditPrefab(path, root => FillPrefab(root, light, path, log));
            }
            foreach (string path in Wrappers)
                EditPrefab(path, root => ClearWrapper(root, path, log));
            AssetDatabase.SaveAssets();
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        Debug.Log(log.ToString());
    }

    // ---------------------------------------------------------------
    // 2. Restore: the prefabs from the first backup. The light meshes
    // stay in their folder - nobody uses them after that.
    // ---------------------------------------------------------------
    [MenuItem("Tools/Performance/Bush LODs/2. Restore the old bushes", false, 331)]
    static void Restore()
    {
        if (EditorApplication.isPlaying)
            return;
        int count = 0;
        foreach (string path in AllPrefabs())
        {
            string copy = Path.Combine(BackupFolder, Path.GetFileName(path));
            if (!File.Exists(copy)) continue;
            File.Copy(copy, path, true);
            count++;
        }
        AssetDatabase.Refresh();
        Debug.Log($"[BushLOD] restored prefabs: {count}");
    }

    static IEnumerable<string> AllPrefabs()
    {
        foreach (string p in Prefabs) yield return p;
        foreach (string p in Wrappers) yield return p;
    }

    // Only once: a second Build must not overwrite the originals
    static void Backup()
    {
        Directory.CreateDirectory(BackupFolder);
        foreach (string path in AllPrefabs())
        {
            string copy = Path.Combine(BackupFolder, Path.GetFileName(path));
            if (File.Exists(path) && !File.Exists(copy))
                File.Copy(path, copy);
        }
    }

    // ---------------------------------------------------------------
    // Light meshes: 3 per heavy mesh of the model, one file per level.
    // ---------------------------------------------------------------
    static Dictionary<Mesh, Mesh[]> MakeMeshes(StringBuilder log)
    {
        if (!AssetDatabase.IsValidFolder(MeshFolder))
            AssetDatabase.CreateFolder(Path.GetDirectoryName(MeshFolder).Replace('\\', '/'), Path.GetFileName(MeshFolder));

        var heavy = new List<Mesh>();
        foreach (UnityEngine.Object part in AssetDatabase.LoadAllAssetsAtPath(Model))
            if (part is Mesh mesh && TrisOf(mesh) >= HeavyTris)
                heavy.Add(mesh);

        var result = new Dictionary<Mesh, Mesh[]>();
        for (int m = 0; m < heavy.Count; m++)
        {
            Mesh source = heavy[m];
            var light = new Mesh[Levels.Length];
            log.Append($"  {source.name}: {TrisOf(source)} tris");
            for (int i = 0; i < Levels.Length; i++)
            {
                EditorUtility.DisplayProgressBar("Bush LODs", $"{source.name}, level {i + 1}",
                    0.05f + 0.85f * (m + i / (float)Levels.Length) / heavy.Count);
                string path = $"{MeshFolder}/{source.name}_LOD{i + 1}.asset";
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                bool isNew = mesh == null;
                if (isNew) mesh = new Mesh();
                FillMesh(source, Levels[i], mesh);
                mesh.name = $"{source.name}_LOD{i + 1}";
                if (isNew) AssetDatabase.CreateAsset(mesh, path);
                else EditorUtility.SetDirty(mesh);
                light[i] = mesh;
                log.Append($" -> {TrisOf(mesh)}");
            }
            log.Append('\n');
            result[source] = light;
        }
        AssetDatabase.SaveAssets();
        return result;
    }

    // The model has Read/Write off - MeshUtility reads it anyway
    static void FillMesh(Mesh source, MeshThinner.Level level, Mesh target)
    {
        Vector3[] positions, normals = null;
        Vector4[] tangents = null;
        Vector2[] uv = null;
        Color[] colors = null;
        var parts = new List<int[]>();
        using (Mesh.MeshDataArray array = MeshUtility.AcquireReadOnlyMeshData(source))
        {
            Mesh.MeshData data = array[0];
            int count = data.vertexCount;
            using (var a = new NativeArray<Vector3>(count, Allocator.Temp)) { data.GetVertices(a); positions = a.ToArray(); }
            if (data.HasVertexAttribute(VertexAttribute.Normal))
                using (var a = new NativeArray<Vector3>(count, Allocator.Temp)) { data.GetNormals(a); normals = a.ToArray(); }
            if (data.HasVertexAttribute(VertexAttribute.Tangent))
                using (var a = new NativeArray<Vector4>(count, Allocator.Temp)) { data.GetTangents(a); tangents = a.ToArray(); }
            if (data.HasVertexAttribute(VertexAttribute.TexCoord0))
                using (var a = new NativeArray<Vector2>(count, Allocator.Temp)) { data.GetUVs(0, a); uv = a.ToArray(); }
            if (data.HasVertexAttribute(VertexAttribute.Color))
                using (var a = new NativeArray<Color>(count, Allocator.Temp)) { data.GetColors(a); colors = a.ToArray(); }
            for (int s = 0; s < data.subMeshCount; s++)
                using (var a = new NativeArray<int>(data.GetSubMesh(s).indexCount, Allocator.Temp)) { data.GetIndices(a, s); parts.Add(a.ToArray()); }
        }

        // Every material part on its own, then only the vertices still in use
        var newIndex = new Dictionary<int, int>();
        var kept = new List<int>();
        var moved = new Dictionary<int, Vector3>();
        var lightParts = new List<int[]>();
        foreach (int[] part in parts)
        {
            List<int> light = MeshThinner.Thin(positions, part, level, moved);
            var indices = new int[light.Count];
            for (int i = 0; i < light.Count; i++)
            {
                if (!newIndex.TryGetValue(light[i], out int index))
                {
                    newIndex[light[i]] = index = kept.Count;
                    kept.Add(light[i]);
                }
                indices[i] = index;
            }
            lightParts.Add(indices);
        }

        var place = new Vector3[kept.Count];
        for (int i = 0; i < place.Length; i++)
            place[i] = moved.TryGetValue(kept[i], out Vector3 p) ? p : positions[kept[i]];

        target.Clear();
        target.indexFormat = kept.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        target.vertices = place;
        if (normals != null) target.normals = Pick(normals, kept);
        if (tangents != null) target.tangents = Pick(tangents, kept);
        if (uv != null) target.uv = Pick(uv, kept);
        if (colors != null) target.colors = Pick(colors, kept);
        target.subMeshCount = lightParts.Count;
        for (int s = 0; s < lightParts.Count; s++)
            target.SetTriangles(lightParts[s], s);
        target.RecalculateBounds();
    }

    static T[] Pick<T>(T[] all, List<int> kept)
    {
        var some = new T[kept.Count];
        for (int i = 0; i < some.Length; i++) some[i] = all[kept[i]];
        return some;
    }

    // ---------------------------------------------------------------
    // Prefabs.
    // ---------------------------------------------------------------
    static void EditPrefab(string path, Func<GameObject, bool> edit)
    {
        if (!File.Exists(path))
        {
            Debug.LogWarning("[BushLOD] no prefab " + path);
            return;
        }
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (edit(root))
                PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static bool FillPrefab(GameObject root, Dictionary<Mesh, Mesh[]> light, string path, StringBuilder log)
    {
        // Our children from the previous Build
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name.Contains(ChildMark) && !PrefabUtility.IsPartOfPrefabInstance(t.gameObject))
                UnityEngine.Object.DestroyImmediate(t.gameObject);

        int done = 0;
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || !light.TryGetValue(filter.sharedMesh, out Mesh[] meshes))
                continue;
            if (PrefabUtility.IsPartOfPrefabInstance(filter.gameObject))
                continue;                                   // done in its own prefab
            MeshRenderer original = filter.GetComponent<MeshRenderer>();
            if (original == null)
                continue;

            var levels = new LOD[meshes.Length + 1];
            levels[0] = new LOD(Heights[0], new Renderer[] { original });
            for (int i = 0; i < meshes.Length; i++)
            {
                var child = new GameObject(filter.name + ChildMark + (i + 1));
                child.layer = filter.gameObject.layer;      // the drawing distance goes by layers
                child.transform.SetParent(filter.transform, false);
                child.AddComponent<MeshFilter>().sharedMesh = meshes[i];
                MeshRenderer renderer = child.AddComponent<MeshRenderer>();
                EditorUtility.CopySerialized(original, renderer);   // materials, shadows - as on the bush
                levels[i + 1] = new LOD(Heights[i + 1], new Renderer[] { renderer });
            }

            LODGroup group = OwnGroup(original, root);
            if (group == null)
                group = original.gameObject.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            group.SetLODs(levels);
            group.RecalculateBounds();
            done++;
        }
        log.Append($"  {Path.GetFileName(path)}: bushes {done}\n");
        return done > 0;
    }

    // The LOD Group that already shows only this bush. A group shared with
    // other objects loses the bush and keeps the rest.
    static LODGroup OwnGroup(Renderer bush, GameObject root)
    {
        LODGroup own = null;
        foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            bool holds = false, others = false;
            foreach (LOD lod in lods)
                foreach (Renderer r in lod.renderers)
                {
                    if (r == null) continue;
                    if (r == bush) holds = true;
                    else others = true;
                }
            if (!holds) continue;
            if (!others) { own = group; continue; }
            for (int i = 0; i < lods.Length; i++)
                lods[i].renderers = Array.FindAll(lods[i].renderers, r => r != null && r != bush);
            group.SetLODs(lods);
        }
        return own;
    }

    static bool ClearWrapper(GameObject root, string path, StringBuilder log)
    {
        LODGroup outer = root.GetComponent<LODGroup>();
        if (outer == null || PrefabUtility.IsPartOfPrefabInstance(outer))
            return false;
        bool innerExists = false;
        foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
            if (group != outer) innerExists = true;
        if (!innerExists)
            return false;
        UnityEngine.Object.DestroyImmediate(outer);
        log.Append($"  {Path.GetFileName(path)}: its own LOD Group removed, the bush inside has one\n");
        return true;
    }

    static long TrisOf(Mesh mesh)
    {
        long sum = 0;
        for (int i = 0; i < mesh.subMeshCount; i++) sum += mesh.GetIndexCount(i) / 3;
        return sum;
    }
}
