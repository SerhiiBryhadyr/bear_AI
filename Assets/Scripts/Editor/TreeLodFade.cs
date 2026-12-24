// =====================================================================
// TreeLodFade - trees change their LOD smoothly (24.12)
// ---------------------------------------------------------------------
// Tools > Performance > Tree LODs > 1. Smooth change: in every tree
// prefab (BaseFolder/Flora/Trees) whose LOD Group jumps from level to
// level switches on Cross Fade with animation (~0.5 s). Meshes, colliders
// and materials are not touched.
// Exception - ordinary models with the SpeedTree8 shader (Apple, Dry...):
// that shader does not dissolve a tree, it moves its vertices to the next
// level, and an ordinary model has no such data: the tree collapsed into
// a point and lines flew through the air (24.12). They stay without the
// fade, but change farther away, where the jump is smaller.
// A skipped level (Conifer, Cypress: LOD 1 ended exactly where it began,
// so the tree jumped from LOD 0 straight to the rough LOD 2) gets its own
// distance back.
// Before the change the prefabs are copied to Library/TreeLodBackup;
// 2. Restore puts them back exactly as they were.
// =====================================================================
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class TreeLodFade
{
    const string Folder = "Assets/BaseFolder/Flora/Trees";
    const string BackupFolder = "Library/TreeLodBackup";

    [MenuItem("Tools/Performance/Tree LODs/1. Smooth change", false, 340)]
    static void Smooth()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[TreeLOD] run it outside Play");
            return;
        }
        Directory.CreateDirectory(BackupFolder);
        CopyBack();                                 // always from the originals
        AssetDatabase.Refresh();
        var log = new StringBuilder("[TreeLOD] smooth change:\n");
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".prefab"))
                continue;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                bool changed = false, later = false;
                foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(group) || group.lodCount < 2 || SharesModels(group))
                        continue;
                    if (MovesVertices(group))
                    {
                        ChangeLater(group);
                        changed = later = true;
                        continue;
                    }
                    if (FillSkipped(group))
                    {
                        changed = true;
                        log.Append("  ").Append(Path.GetFileNameWithoutExtension(path)).Append(": the skipped level is back, heights ");
                        foreach (LOD lod in group.GetLODs())
                            log.Append(lod.screenRelativeTransitionHeight.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
                        log.Append('\n');
                    }
                    if (group.fadeMode == LODFadeMode.CrossFade && group.animateCrossFading)
                        continue;
                    group.fadeMode = LODFadeMode.CrossFade;
                    group.animateCrossFading = true;
                    changed = true;
                }
                if (!changed)
                    continue;
                string copy = Path.Combine(BackupFolder, guid + ".prefab");
                if (!File.Exists(copy))
                    File.Copy(path, copy);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Append("  ").Append(Path.GetFileNameWithoutExtension(path))
                   .Append(later ? " - no fade (SpeedTree shader on an ordinary model), changes farther\n" : "\n");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        foreach (Terrain terrain in Terrain.activeTerrains)
            if (terrain.terrainData != null) terrain.terrainData.RefreshPrototypes();
        Debug.Log(log.ToString());
    }

    // The SpeedTree8 shader on a mesh that is not a SpeedTree file (.st)
    public static bool MovesVertices(LODGroup group)
    {
        foreach (LOD lod in group.GetLODs())
            foreach (Renderer r in lod.renderers)
            {
                MeshFilter filter = r != null ? r.GetComponent<MeshFilter>() : null;
                if (filter == null || filter.sharedMesh == null)
                    continue;
                if (AssetDatabase.GetAssetPath(filter.sharedMesh).EndsWith(".st", System.StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name.Contains("SpeedTree"))
                        return true;
            }
        return false;
    }

    // A level that ends where the previous one ends is never seen: move its
    // end to the middle between its neighbours
    static bool FillSkipped(LODGroup group)
    {
        LOD[] lods = group.GetLODs();
        bool filled = false;
        for (int i = 1; i < lods.Length - 1; i++)
        {
            float before = lods[i - 1].screenRelativeTransitionHeight, after = lods[i + 1].screenRelativeTransitionHeight;
            if (lods[i].screenRelativeTransitionHeight < before * 0.98f || after >= before * 0.9f || lods[i].renderers.Length == 0)
                continue;
            lods[i].screenRelativeTransitionHeight = Mathf.Sqrt(before * after);
            filled = true;
        }
        if (filled)
            group.SetLODs(lods);
        return filled;
    }

    // Every change ~1.7 times farther; the last height (disappears) stays
    static void ChangeLater(LODGroup group)
    {
        LOD[] lods = group.GetLODs();
        float last = lods[lods.Length - 1].screenRelativeTransitionHeight;
        for (int i = lods.Length - 2; i >= 0; i--)
        {
            lods[i].screenRelativeTransitionHeight = Mathf.Max(lods[i].screenRelativeTransitionHeight * 0.6f, last + 0.005f);
            last = lods[i].screenRelativeTransitionHeight;
        }
        group.SetLODs(lods);
        group.fadeMode = LODFadeMode.None;
        group.animateCrossFading = false;
    }

    // One model on several levels (Tree 1, TREE_lod 1): nothing to change
    // into, a fade would only make the tree blink
    public static bool SharesModels(LODGroup group)
    {
        var seen = new HashSet<Renderer>();
        foreach (LOD lod in group.GetLODs())
            foreach (Renderer r in lod.renderers)
                if (r != null && !seen.Add(r))
                    return true;
        return false;
    }

    [MenuItem("Tools/Performance/Tree LODs/2. Restore the old trees", false, 341)]
    static void Restore()
    {
        if (EditorApplication.isPlaying)
            return;
        int count = CopyBack();
        AssetDatabase.Refresh();
        Debug.Log($"[TreeLOD] restored prefabs: {count}");
    }

    static int CopyBack()
    {
        if (!Directory.Exists(BackupFolder))
            return 0;
        int count = 0;
        foreach (string copy in Directory.GetFiles(BackupFolder, "*.prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(Path.GetFileNameWithoutExtension(copy));
            if (string.IsNullOrEmpty(path)) continue;
            File.Copy(copy, path, true);
            count++;
        }
        return count;
    }
}
