using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// ============================================================
// Дерева Paint Trees для NavMesh: Tools → NavMesh.
//
// NavMeshSurface не бачить дерев, намальованих на terrain (їхні колайдери —
// частина TerrainCollider), тож ведмідь проходив крізь стовбури.
//   1. «Поставити капсули дерев» — на місці кожного такого дерева в зоні
//      NavMesh стає тимчасова капсула з шириною колайдера його префаба (капсула або коробка);
//   2. кнопка Bake на об'єкті NavMesh — у сітці з'являються дірки;
//   3. «Прибрати капсули» — вони більше не потрібні, дірки лишаються.
// Забув прибрати — самі зникнуть перед збереженням сцени і перед Play.
// Terrain і дерева НЕ змінює.
// ============================================================
[InitializeOnLoad]
public static class NavMeshTreeCapsules
{
    const string RootName = "NavMesh_TreeCapsules (temporary)";
    const float MinRadius = 0.25f;      // тонші сітка NavMesh (воксель ~0.23 м) може не помітити
    const float Height = 5f;            // вище за ведмедя, щоб він не «ходив» по верху капсули

    // ===== Щоб капсули не лишились у сцені й у грі =====
    static NavMeshTreeCapsules()
    {
        EditorSceneManager.sceneSaving += (scene, path) => Remove(true);
        EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.ExitingEditMode)
                Remove(true);
        };
    }

    [MenuItem("Tools/NavMesh/1. Поставити капсули дерев (перед Bake)")]
    static void Place()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[NavMesh] спершу вийди з Play");
            return;
        }

        Remove(true);

        List<Bounds> zones = FindZones(out int layers);
        if (zones.Count == 0)
        {
            Debug.LogWarning("[NavMesh] у сцені немає NavMeshSurface з Collect Objects = Volume — не знаю, де ставити капсули");
            return;
        }

        GameObject root = new GameObject(RootName);
        Dictionary<string, int> placed = new Dictionary<string, int>();
        Dictionary<string, int> skipped = new Dictionary<string, int>();
        Dictionary<string, float> widest = new Dictionary<string, float>();
        int total = 0;

        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if ((layers & (1 << terrain.gameObject.layer)) == 0)
                Debug.LogWarning("[NavMesh] шар terrain «" + terrain.name + "» не входить в Include Layers — капсули на ньому Bake не побачить");

            TerrainData data = terrain.terrainData;
            TreePrototype[] prototypes = data.treePrototypes;

            foreach (TreeInstance tree in data.treeInstances)
            {
                Vector3 position = terrain.transform.position + Vector3.Scale(tree.position, data.size);
                if (!InZones(zones, position) || tree.prototypeIndex >= prototypes.Length)
                    continue;

                GameObject prefab = prototypes[tree.prototypeIndex].prefab;
                if (prefab == null)
                    continue;

                // Кущі (шар Foliage) прохідні. Стовбур — капсула або коробка (хвойні, 22.12).
                Collider trunk = prefab.GetComponentInChildren<CapsuleCollider>(true);
                if (trunk == null)
                    trunk = prefab.GetComponentInChildren<BoxCollider>(true);
                if (trunk == null || trunk.gameObject.layer == LayerMask.NameToLayer("Foliage"))
                {
                    Collider other = prefab.GetComponentInChildren<Collider>(true);
                    string why = trunk != null ? "кущ" : other != null ? other.GetType().Name : "без колайдера";
                    Count(skipped, prefab.name + " (" + why + ")");
                    continue;
                }

                float radius = AddCapsule(root.transform, terrain.gameObject.layer, prefab, trunk, tree, position);
                widest.TryGetValue(prefab.name, out float before);
                widest[prefab.name] = Mathf.Max(before, radius);
                Count(placed, prefab.name);
                total++;
            }
        }

        // Найтовщі стовбури — щоб помітити завеликий колайдер (дірка ширша за дерево).
        string wide = "";
        foreach (KeyValuePair<string, float> pair in widest)
            if (pair.Value > 0.8f)
                wide += (wide == "" ? "" : ", ") + pair.Key + " " + pair.Value.ToString("F2") + " м";

        Physics.SyncTransforms();
        Selection.activeGameObject = FindSurfaceObject();
        Debug.Log("[NavMesh] капсул: " + total + " — " + Describe(placed) +
                  (skipped.Count > 0 ? ". Пропущено: " + Describe(skipped) : "") +
                  (wide != "" ? ". Завеликий радіус (перевір колайдер префаба): " + wide : "") +
                  ". Тепер Bake на об'єкті NavMesh, потім «2. Прибрати капсули»");
    }

    [MenuItem("Tools/NavMesh/2. Прибрати капсули (після Bake)")]
    static void RemoveMenu()
    {
        Remove(false);
    }

    // ===== Одна капсула: де стовбур, такий самий радіус =====
    static float AddCapsule(Transform root, int layer, GameObject prefab, Collider trunk, TreeInstance tree, Vector3 position)
    {
        CapsuleCollider round = trunk as CapsuleCollider;
        BoxCollider box = trunk as BoxCollider;
        Vector3 center = round != null ? round.center : box.center;

        // Центр стовбура відносно кореня префаба, з поворотом і розміром цього дерева.
        Vector3 local = prefab.transform.InverseTransformPoint(trunk.transform.TransformPoint(center));
        Vector3 scale = Vector3.Scale(prefab.transform.localScale, new Vector3(tree.widthScale, tree.heightScale, tree.widthScale));
        Vector3 offset = Quaternion.Euler(0f, tree.rotation * Mathf.Rad2Deg, 0f) * Vector3.Scale(local, scale);
        offset.y = 0f;

        Vector3 size = trunk.transform.lossyScale;
        // Коробка: половина ширшої сторони — капсула закриває її боки.
        float radius = round != null
            ? round.radius * Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.z))
            : 0.5f * Mathf.Max(Mathf.Abs(box.size.x * size.x), Mathf.Abs(box.size.z * size.z));
        radius *= tree.widthScale;

        GameObject capsule = new GameObject(prefab.name);
        capsule.layer = layer;
        capsule.transform.SetParent(root, false);
        capsule.transform.position = position + offset + Vector3.up * (Height * 0.5f - 1f);    // низ — на 1 м у землі

        CapsuleCollider collider = capsule.AddComponent<CapsuleCollider>();
        collider.radius = Mathf.Max(MinRadius, radius);
        collider.height = Mathf.Max(Height, collider.radius * 2f);
        return collider.radius;
    }

    // ===== Зона NavMesh. Компонент шукаю за назвою, щоб не залежати від пакета AI Navigation =====
    static List<Bounds> FindZones(out int layers)
    {
        List<Bounds> zones = new List<Bounds>();
        layers = 0;

        foreach (MonoBehaviour surface in Object.FindObjectsOfType<MonoBehaviour>())
        {
            if (surface == null || surface.GetType().Name != "NavMeshSurface")
                continue;

            SerializedObject data = new SerializedObject(surface);
            SerializedProperty size = data.FindProperty("m_Size");
            SerializedProperty center = data.FindProperty("m_Center");
            SerializedProperty mask = data.FindProperty("m_LayerMask");
            if (size == null || center == null)
                continue;

            zones.Add(new Bounds(surface.transform.TransformPoint(center.vector3Value), size.vector3Value));
            layers |= mask != null ? mask.intValue : ~0;
        }
        return zones;
    }

    static GameObject FindSurfaceObject()
    {
        foreach (MonoBehaviour surface in Object.FindObjectsOfType<MonoBehaviour>())
            if (surface != null && surface.GetType().Name == "NavMeshSurface")
                return surface.gameObject;
        return null;
    }

    static bool InZones(List<Bounds> zones, Vector3 point)
    {
        foreach (Bounds zone in zones)
            if (zone.Contains(point))
                return true;
        return false;
    }

    // ===== Прибирання =====
    static void Remove(bool quiet)
    {
        int removed = 0;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != RootName)
                    continue;
                removed += root.transform.childCount;
                Object.DestroyImmediate(root);
            }
        }

        if (removed > 0)
            Debug.Log("[NavMesh] капсули дерев прибрано: " + removed);
        else if (!quiet)
            Debug.Log("[NavMesh] капсул у сцені немає");
    }

    static void Count(Dictionary<string, int> counts, string name)
    {
        counts.TryGetValue(name, out int n);
        counts[name] = n + 1;
    }

    static string Describe(Dictionary<string, int> counts)
    {
        StringBuilder text = new StringBuilder();
        foreach (KeyValuePair<string, int> pair in counts)
            text.Append(text.Length > 0 ? ", " : "").Append(pair.Key).Append(" ").Append(pair.Value);
        return text.Length > 0 ? text.ToString() : "немає";
    }
}
