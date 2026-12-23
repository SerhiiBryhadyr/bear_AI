// =====================================================================
// TreeLodFade - trees change their LOD smoothly (24.12)
// ---------------------------------------------------------------------
// Tools > Performance > Tree LODs > 1. Smooth change: in every tree
// prefab (BaseFolder/Flora/Trees) whose LOD Group jumps from level to
// level switches on Cross Fade with animation (~0.5 s). Distances, meshes,
// colliders and materials are not touched.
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
        var log = new StringBuilder("[TreeLOD] smooth change:\n");
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".prefab"))
                continue;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                bool changed = false;
                foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(group) || group.lodCount < 2 || SharesModels(group))
                        continue;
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
                log.Append("  ").Append(Path.GetFileNameWithoutExtension(path)).Append('\n');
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

    // One model on several levels (Tree 1, TREE_lod 1): nothing to change
    // into, a fade would only make the tree blink
    static bool SharesModels(LODGroup group)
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
        if (EditorApplication.isPlaying || !Directory.Exists(BackupFolder))
            return;
        int count = 0;
        foreach (string copy in Directory.GetFiles(BackupFolder, "*.prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(Path.GetFileNameWithoutExtension(copy));
            if (string.IsNullOrEmpty(path)) continue;
            File.Copy(copy, path, true);
            count++;
        }
        AssetDatabase.Refresh();
        Debug.Log($"[TreeLOD] restored prefabs: {count}");
    }
}
