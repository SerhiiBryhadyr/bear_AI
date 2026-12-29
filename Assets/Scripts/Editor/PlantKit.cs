using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// =====================================================================
// PlantKit (30.12) - turns downloaded plants into prefabs for Scatter.
// Editor only. Commands come through HutInteriorBuilder (command.txt):
//   plant_facts in=path        what is inside a model: parts, sizes, materials
//   plant_tex only=a;b         copies prepared textures (Hut/tex/plants) into the kit
//   plant_source               moves the downloaded folders into Source
//   plant_make only=a;b        builds the prefabs of the table Plants(); without "only"
//                        also removes prefabs and meshes of the kit that left the table
//   plant_presets              Scatter presets for them (Bushes, Background, Tree_Presset, Grass_Presset)
//   plant_hide in=a;b size=    how much a plant of this height hides and up to what height
//                        (8 sides); write=1 - puts the number on the prefab (BushProfile)
//   plant_sheet in=a;b size= lod= cols= sun=   photos: from two sides, from the player's eye, from above
//
// The kit is Flora/Foliage/Bushes_29.12: 1_Best (near the paths),
// 2_Background (far from the player), 3_Ground (low plants), 4_Trees,
// Meshes, Materials, Textures, Source (the downloads, not used by the game).
//
// What a prefab gets: one mesh a level instead of dozens of cards, one or
// two materials (textures of one plant are in one atlas), LODs with a soft
// change, a trigger on the Foliage layer (rustle, hiding).
// =====================================================================
public static class PlantKit
{
    private const string Base = "Assets/BaseFolder/";
    private const string Kit = Base + "Flora/Foliage/Bushes_29.12";

    private static Action<string> say;

    // true - it was a command of this class.
    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "plant_facts": Facts(a["in"]); return true;
            case "plant_tex": Textures(a.ContainsKey("only") ? a["only"].Split(';').Select(t => t.Trim()).ToArray() : null); return true;
            case "plant_make": Make(a.ContainsKey("only") ? a["only"].Split(';').Select(t => t.Trim()).ToArray() : null); return true;
            case "plant_sheet": Sheet(a); return true;
            case "plant_hide": Hide(a); return true;
            case "plant_source": Source(); return true;
            case "plant_presets": MakePresets(); return true;
        }
        return false;
    }

    // ---------------------------------------------------------------
    // The table of plants.
    // ---------------------------------------------------------------
    private class Plant
    {
        public string name, folder, source;
        public string[][] parts;                    // names of the parts, one list a level (null - everything)
        public Dictionary<string, Skin> skins;      // material of the model -> material of the kit + its place in the atlas
        public float height;                        // metres above the ground (0 - as in the model)
        public Vector3 turn;                        // extra turn of the model
        public bool keepTurn = true;                // take the turn of the model file
        public float round = 0f;                    // 0 - light as in the model, 1 - as on a round ball (hides flat cards)
        public MeshThinner.Level[] thin;            // lighter levels made from the first one
        public float[] ends = { 0.35f, 0.12f, 0.014f };
        public float sight = -1f;                   // how much of the view it takes; below zero - no trigger
        public float trunk = 0f;                    // radius of a solid trunk (trees), metres
        public bool trim = false;                   // cut the bare twigs that stick out of the leaves
        public int light = 0;                       // how many of the first levels to throw away
    }

    private struct Skin
    {
        public string material;
        public Rect cell;
        public Skin(string material, float x = 0f, float y = 0f, float w = 1f, float h = 1f)
        {
            this.material = material;
            cell = new Rect(x, y, w, h);
        }
    }

    private static MeshThinner.Level Thin(float leaf, int every = 1, float grow = 1f, float twigs = 1f, int leafMin = 2, float twig = 0.5f)
    {
        return new MeshThinner.Level { LeafRatio = leaf, LeafMin = leafMin, TwigRatio = twig, TwigMin = 4, KeepEveryLeaf = every, LeafGrow = grow, TwigShare = twigs };
    }

    private static string[] Objects(int from, int to)
    {
        return Enumerable.Range(from, to - from + 1).Select(i => "Object_" + i).ToArray();
    }

    private static List<Plant> Plants()
    {
        List<Plant> all = new List<Plant>();
        const string S = "Source/";

        // 1. Bush models pack (lolipop_1707): 15 bushes with their own levels.
        Dictionary<string, Skin> wild = new Dictionary<string, Skin> { { "Brunch_material", new Skin("Bush_Wild") }, { "Bark_material", new Skin("Bush_Wild_bark") } };
        foreach (string kind in new[] { "big", "medium", "small" })
            for (int i = 1; i <= 5; i++)
            {
                string node = "Bush_" + kind + "_00" + i;
                all.Add(new Plant
                {
                    name = "Bush_Wild_" + char.ToUpper(kind[0]) + kind.Substring(1) + "_" + i, folder = kind == "small" ? "3_Ground" : "1_Best",
                    source = S + "bush-models-pack-gameready-lods/source/Bush models pack.fbx", parts = new[] { new[] { node + "_LOD0" }, new[] { node + "_LOD1" }, new[] { node + "_LOD2" } },
                    skins = wild, round = 0.7f, sight = kind == "big" ? 0.8f : kind == "medium" ? 0.55f : -1f
                });
            }

        // 2. Simple Bush (marco.cossetti): two colours of one bush.
        foreach (string season in new[] { "summer", "spring" })
            all.Add(new Plant
            {
                name = "Bush_Round_" + (season == "summer" ? "Dark" : "Light"), folder = "1_Best", source = S + "Bush_Hero/Bush_Hero.fbx", height = 2f, round = 0.4f, sight = 0.85f,
                skins = new Dictionary<string, Skin>
                {
                    { "Large_Cluster_spring_Mat", new Skin("Bush_Round_" + season, 0f, 0.5f, 0.5f, 0.5f) }, { "Large_Cluster_summer_Mat", new Skin("Bush_Round_" + season, 0f, 0.5f, 0.5f, 0.5f) },
                    { "Small_Cluster_spring_Mat", new Skin("Bush_Round_" + season, 0.5f, 0.5f, 0.5f, 0.5f) }, { "Small_Cluster_summer_Mat", new Skin("Bush_Round_" + season, 0.5f, 0.5f, 0.5f, 0.5f) },
                    { "Branch_1_Mat", new Skin("Bush_Round_" + season, 0f, 0f, 0.5f, 0.5f) }, { "Branch_2_Mat", new Skin("Bush_Round_" + season, 0.5f, 0f, 0.5f, 0.5f) },
                    { "Bark_Mat", new Skin("Chestnut_bark") }
                },
                thin = new[] { Thin(1f, 2, 1.35f, 0.6f, 2, 1f), Thin(1f, 5, 2f, 0f) }
            });

        // 3. Dwarf horse chestnut (PlantCatalog).
        all.Add(new Plant
        {
            name = "Chestnut_Young", folder = "1_Best", source = S + "Aesculus pavia HD_Standard no flower mat 0/Aesculus pavia HD_Standard no flower mat 0_LOD0.fbx", height = 1.9f, round = 0.3f, sight = 0.75f,
            skins = new Dictionary<string, Skin>
            {
                { "Aesculus x carnea leaf 02", new Skin("Chestnut_leaf", 0f, 0f, 0.5f) }, { "Aesculus pav  leaf 03", new Skin("Chestnut_leaf", 0.5f, 0f, 0.5f) },
                { "Aesculus Leaf stalk 01", new Skin("Chestnut_bark") }, { "Aesculus twig", new Skin("Chestnut_bark") }, { "Aesculus bough", new Skin("Chestnut_bark") }, { "Aesculus branch", new Skin("Chestnut_bark") }
            },
            thin = new[] { Thin(0.4f, 1, 1f, 0.5f), Thin(0.2f, 2, 1.4f, 0.2f), Thin(0.1f, 4, 2f, 0f) }, ends = new[] { 0.5f, 0.25f, 0.1f, 0.014f }
        });

        // 4. Bush (7thFlare).
        all.Add(new Plant { name = "Bush_Broad", folder = "1_Best", source = S + "bush/source/Safcom__BUSHES.fbx", height = 1.6f, round = 0.5f, sight = 0.85f, skins = new Dictionary<string, Skin> { { "Leaves", new Skin("Bush_Broad") } }, thin = new[] { Thin(1f, 2, 1.35f), Thin(1f, 5, 2f) } });

        // 5. Bushes | Low Poly (Tangguh2107): a photo of a bush on many cards.
        for (int i = 1; i <= 4; i++)
            all.Add(new Plant { name = "Bush_Photo_" + i, folder = "2_Background", source = S + "Bushes/Bush1.fbx", parts = new[] { new[] { "Bush" + i } }, height = 2f, round = 0.6f, sight = 0.85f, skins = new Dictionary<string, Skin> { { "Bush1", new Skin("Bush_Photo") } }, thin = new[] { Thin(1f, 3, 1.4f), Thin(1f, 8, 2f) } });

        // 6. GameReady Bush (abhayexe): autumn.
        all.Add(new Plant
        {
            name = "Bush_Autumn", folder = "1_Best", trim = true, source = S + "gameready_bush/scene.gltf", height = 2.4f, round = 0.4f, sight = 0.75f,
            skins = new Dictionary<string, Skin> { { "leaves", new Skin("Bush_Autumn") }, { "branches", new Skin("Bush_Autumn_bark") } },
            thin = new[] { Thin(1f, 3, 1.5f, 1f), Thin(1f, 8, 2.1f, 0f), Thin(1f, 20, 2.9f, 0f) }, light = 1, ends = new[] { 0.35f, 0.12f, 0.014f }
        });

        // 7. Tall Bush (scadl): 96 triangles.
        all.Add(new Plant { name = "Bush_Far", folder = "2_Background", source = S + "tall-bush/source/ST_TallBush.fbx", height = 2.4f, round = 0.8f, sight = 0.7f, ends = new[] { 0.014f }, skins = new Dictionary<string, Skin> { { "ST_Blades_1_Mat", new Skin("Bush_Far", 0f, 0f, 0.5f) }, { "ST_Blades_2_Mat", new Skin("Bush_Far", 0.5f, 0f, 0.5f) } } });

        // 8. Some Foliage (soidev).
        for (int i = 1; i <= 3; i++)
            all.Add(new Plant { name = i == 3 ? "Branches_Ground" : "Bush_Dead_" + i, folder = "3_Ground", source = S + "SomeFoliage/Grass.fbx", parts = new[] { new[] { "SM_DeadBush_0" + i } }, skins = new Dictionary<string, Skin> { { "Dead_Bush", new Skin("Dry_Bush") } }, thin = new[] { Thin(0.4f, 1, 1f, 0.6f, 2, 0.4f) }, ends = new[] { 0.2f, 0.02f } });
        // One mesh, no levels: these go into the terrain as grass (ScatterDetails). Dry ones (4, 5) are not taken.
        for (int i = 1; i <= 2; i++)
            all.Add(new Plant { name = "Fern_Big_" + i, folder = "3_Ground", source = S + "SomeFoliage/Grass.fbx", parts = new[] { new[] { "SM_Fern_0" + i } }, height = i == 1 ? 0.75f : 0.6f, round = 0.6f, skins = new Dictionary<string, Skin> { { "Ferns", new Skin("Fern") } }, thin = i == 1 ? null : new[] { Thin(0.4f) }, light = i - 1, ends = new float[0] });
        string[] herbs = { "Grass_Short", "Grass_Tall", "Grass_Reed", null, null, "Grass_Red", "Plant_Clover", "Plant_Broad" };
        for (int i = 1; i <= 8; i++)
            if (herbs[i - 1] != null)
                all.Add(new Plant { name = herbs[i - 1], folder = "3_Ground", source = S + "SomeFoliage/Grass.fbx", parts = new[] { new[] { "SM_Grass_0" + i } }, round = 0.8f, skins = new Dictionary<string, Skin> { { "Grass", new Skin("Forest_Grass") } }, ends = new float[0] });

        // 9. Undergrowth pack (lolipop_1707).
        Dictionary<string, Skin> meadow = new Dictionary<string, Skin> { { "Lactuc_Mat", new Skin("Meadow", 0f, 0f, 0.5f) }, { "Dandelion_Mat", new Skin("Meadow", 0.5f, 0.5f, 0.5f, 0.5f) }, { "Plantain_Mat", new Skin("Meadow", 0.5f, 0f, 0.5f, 0.5f) } };
        foreach (string kind in new[] { "Dandelion", "Lactuca", "Plantain" })
            foreach (int i in new[] { 2, 3 })
                all.Add(new Plant { name = kind + "_" + (i - 1), folder = "3_Ground", source = S + "undergrowth-pack-lowpoly-game-ready/source/undergrowth.fbx", parts = new[] { new[] { kind + ".00" + i } }, round = 0.8f, skins = meadow, ends = new float[0] });

        // 10. Shapespark kit: trees A / B / C (three colours, four shapes each), a small tree, bushes.
        const string K = S + "shapespark_low_poly_exterior_plants_kit/scene.gltf";
        Dictionary<string, Skin> leaves = new Dictionary<string, Skin>();
        foreach (string[] v in new[] { new[] { "A", "branch-0{0}-1" }, new[] { "B", "branch-2-0{0}" }, new[] { "C", "branch-0{0}" } })
            for (int i = 1; i <= 5; i++)
                leaves[string.Format(v[1], i)] = i == 1 ? new Skin("Leaf_Tree_" + v[0], 0f, 0.5f, 0.5f, 0.5f) : i == 2 ? new Skin("Leaf_Tree_" + v[0], 0.5f, 0.5f, 0.5f, 0.5f) : new Skin("Leaf_Tree_" + v[0], i == 3 ? 0f : i == 4 ? 682f / 2048f : 1365f / 2048f, 0f, (i == 3 ? 682f : 683f) / 2048f, 0.5f);
        leaves["trunk-01"] = leaves["trunk-01-1"] = new Skin("Leaf_Tree_bark");
        string[] hedge = { "hedge-01", "hedge-01.001", "hedge-01.002", "hedge-01.003" };
        for (int i = 0; i < 4; i++)
        {
            leaves[hedge[i]] = new Skin("Hedge", i % 2 * 0.5f, i < 2 ? 0.5f : 0f, 0.5f, 0.5f);
            for (int k = 1; k <= 2; k++)
                leaves["shrubbery-" + k + "-0" + (i + 1)] = new Skin("Shrub_" + k, i % 2 * 0.5f, i < 2 ? 0.5f : 0f, 0.5f, 0.5f);
        }
        int[] first = { 4, 11, 18, 25, 32, 39, 46, 53, 60, 67, 74, 81 };
        for (int i = 0; i < 12; i++)
            all.Add(new Plant { name = "Leaf_Tree_" + "ABC"[i / 4] + (i % 4 + 1), folder = "4_Trees", source = K, parts = new[] { Objects(first[i], first[i] + 5) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, trunk = 0.16f });
        all.Add(new Plant { name = "Leaf_Tree_Small", folder = "2_Background", source = K, parts = new[] { Objects(115, 120) }, round = 0.7f, skins = leaves, ends = new[] { 0.014f }, sight = 0.7f });
        all.Add(new Plant { name = "Hedge_Wild", folder = "2_Background", source = K, parts = new[] { Objects(88, 91) }, round = 0.7f, skins = leaves, ends = new[] { 0.014f }, sight = 0.7f });
        all.Add(new Plant { name = "Shrub_Low_1", folder = "1_Best", source = K, parts = new[] { Objects(93, 97) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, sight = 0.6f });
        all.Add(new Plant { name = "Shrub_Low_2", folder = "1_Best", source = K, parts = new[] { Objects(105, 108) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, sight = 0.6f });
        all.Add(new Plant { name = "Shrub_Low_3", folder = "1_Best", source = K, parts = new[] { Objects(110, 113) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, sight = 0.6f });

        // 11. Spruce Trees (Cyber_Int).
        Dictionary<string, Skin> needles = new Dictionary<string, Skin> { { "Mat_tree_trunk", new Skin("Spruce_bark") } };
        string[] twigs = { "big_branch_1", "big_branch_2", "average_branch_1", "average_branch_2", "small_branch_1", "small_branch_2", "dry_branch" };
        for (int i = 0; i < twigs.Length; i++)
            needles[twigs[i]] = new Skin("Spruce", i % 4 * 0.25f, i < 4 ? 0.5f : 0f, 0.25f, 0.5f);
        const string P = S + "spruce_trees/scene.gltf";
        all.Add(new Plant { name = "Spruce_Low", folder = "4_Trees", source = P, parts = new[] { Objects(8, 174) }, height = 9f, round = 0.5f, skins = needles, ends = new[] { 0.02f }, trunk = 0.2f });
        all.Add(new Plant { name = "Spruce_Young", folder = "1_Best", source = P, parts = new[] { Objects(8, 174) }, height = 2.4f, round = 0.5f, skins = needles, ends = new[] { 0.014f }, sight = 0.7f });
        all.Add(new Plant { name = "Spruce_Sprout_1", folder = "2_Background", source = P, parts = new[] { new[] { "Object_4" } }, height = 1.2f, round = 0.7f, skins = needles, ends = new[] { 0.02f } });
        all.Add(new Plant { name = "Spruce_Sprout_2", folder = "2_Background", source = P, parts = new[] { new[] { "Object_6" } }, height = 1.2f, round = 0.7f, skins = needles, ends = new[] { 0.02f } });

        // 12. Locust Tree Pack (Jagobo).
        Dictionary<string, Skin> locust = new Dictionary<string, Skin> { { "foliage", new Skin("Locust") }, { "Tree_Bark", new Skin("Locust_bark") } };
        string[][] trees = { new[] { "Object_4", "Object_6" }, new[] { "Object_8", "Object_10" }, new[] { "Object_12", "Object_14" } };
        for (int i = 0; i < 3; i++)
            all.Add(new Plant { name = "Locust_" + (i + 1), folder = "4_Trees", source = S + "locust_tree_pack/scene.gltf", parts = new[] { trees[i] }, height = new[] { 6f, 7.5f, 8.5f }[i], round = 0.5f, skins = locust, trunk = 0.14f, thin = new[] { Thin(0.5f, 1, 1f, 0.5f), Thin(0.3f, 2, 1.4f, 0.2f) }, ends = new[] { 0.4f, 0.15f, 0.02f } });
        return all;
    }

    // ---------------------------------------------------------------
    // Textures and materials.
    // ---------------------------------------------------------------
    private static void Textures(string[] only)
    {
        string from = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "tex", "plants"), to = Kit + "/Textures";
        Folder(to);
        Folder(Kit + "/Materials");
        string[] files = Directory.GetFiles(from, "*.png").Where(f => only == null || only.Contains(Path.GetFileNameWithoutExtension(f))).OrderBy(f => f).ToArray();
        foreach (string file in files)
            File.Copy(file, to + "/" + Path.GetFileName(file), true);
        AssetDatabase.Refresh();
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            TextureImporter t = (TextureImporter)AssetImporter.GetAtPath(to + "/" + name + ".png");
            bool normal = name.EndsWith("_normal"), bark = name.Contains("bark");
            t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            t.sRGBTexture = !normal;
            t.maxTextureSize = 2048;
            t.npotScale = TextureImporterNPOTScale.ToNearest;
            t.alphaIsTransparency = !normal && !bark;
            t.mipmapEnabled = true;
            t.mipMapsPreserveCoverage = !normal && !bark;       // leaves do not melt away far off
            t.alphaTestReferenceValue = 0.5f;
            t.streamingMipmaps = true;
            t.anisoLevel = 2;
            t.wrapMode = bark ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            t.SaveAndReimport();
        }
        foreach (string file in files.Where(f => !f.EndsWith("_normal.png")))
        {
            string name = Path.GetFileNameWithoutExtension(file), path = Kit + "/Materials/" + name + ".mat";
            bool bark = name.Contains("bark");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = m == null;
            if (fresh)
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(to + "/" + name + ".png"));
            string relief = name.StartsWith("Bush_Round") ? "Bush_Round" : name;
            Texture2D bump = AssetDatabase.LoadAssetAtPath<Texture2D>(to + "/" + relief + "_normal.png");
            if (bump != null)
            {
                m.SetTexture("_BumpMap", bump);
                m.EnableKeyword("_NORMALMAP");
            }
            m.SetFloat("_Smoothness", 0.1f);
            m.SetFloat("_Metallic", 0f);
            m.enableInstancing = true;
            if (!bark)
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.5f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = (int)RenderQueue.AlphaTest;
                m.SetFloat("_Cull", 0f);
                m.doubleSidedGI = true;
            }
            if (fresh)
                AssetDatabase.CreateAsset(m, path);
            else
                EditorUtility.SetDirty(m);
            say("material " + name + (bump != null ? " + normal" : ""));
        }
        AssetDatabase.SaveAssets();
    }

    private static Material Mat(string name)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(Kit + "/Materials/" + name + ".mat");
        if (m == null)
            throw new Exception("no material " + name);
        return m;
    }

    private static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        Folder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    // ---------------------------------------------------------------
    // Geometry of one level.
    // ---------------------------------------------------------------
    private class Shape
    {
        public List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        public List<Vector4> t = new List<Vector4>();
        public List<Vector2> uv = new List<Vector2>();
        public List<string> materials = new List<string>();
        public List<List<int>> parts = new List<List<int>>();

        public int Triangles => parts.Sum(p => p.Count) / 3;

        public Bounds Box()
        {
            Bounds b = new Bounds();
            bool any = false;
            foreach (int i in parts.SelectMany(p => p))
            {
                if (any) b.Encapsulate(v[i]); else b = new Bounds(v[i], Vector3.zero);
                any = true;
            }
            return b;
        }
    }

    private static Shape Read(GameObject model, Plant plant, string[] names, HashSet<string> strange)
    {
        Shape s = new Shape();
        foreach (MeshFilter f in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.sharedMesh == null || names != null && !names.Contains(f.name))
                continue;
            Renderer r = f.GetComponent<Renderer>();
            Matrix4x4 place = Matrix4x4.Rotate(Quaternion.Euler(plant.turn)) * f.transform.localToWorldMatrix, turn = place.inverse.transpose;
            int first = s.v.Count;
            using (Mesh.MeshDataArray data = MeshUtility.AcquireReadOnlyMeshData(f.sharedMesh))
            {
                Mesh.MeshData d = data[0];
                int count = d.vertexCount;
                NativeArray<Vector3> three = new NativeArray<Vector3>(count, Allocator.Temp);
                NativeArray<Vector4> four = new NativeArray<Vector4>(count, Allocator.Temp);
                NativeArray<Vector2> two = new NativeArray<Vector2>(count, Allocator.Temp);
                d.GetVertices(three);
                foreach (Vector3 p in three)
                    s.v.Add(place.MultiplyPoint3x4(p));
                d.GetNormals(three);
                foreach (Vector3 p in three)
                    s.n.Add(turn.MultiplyVector(p).normalized);
                bool tangents = d.HasVertexAttribute(VertexAttribute.Tangent);
                if (tangents)
                    d.GetTangents(four);
                for (int i = 0; i < count; i++)
                {
                    Vector3 along = tangents ? place.MultiplyVector(four[i]).normalized : Vector3.right;
                    s.t.Add(new Vector4(along.x, along.y, along.z, tangents ? four[i].w : 1f));
                }
                d.GetUVs(0, two);
                foreach (Vector2 u in two)
                    s.uv.Add(u);
                HashSet<int> moved = new HashSet<int>();
                for (int k = 0; k < d.subMeshCount; k++)
                {
                    Material old = r.sharedMaterials[Mathf.Min(k, r.sharedMaterials.Length - 1)];
                    if (!plant.skins.TryGetValue(old.name, out Skin skin))
                    {
                        strange.Add("no skin for " + old.name);
                        continue;
                    }
                    NativeArray<int> ids = new NativeArray<int>(d.GetSubMesh(k).indexCount, Allocator.Temp);
                    d.GetIndices(ids, k);
                    int to = s.materials.IndexOf(skin.material);
                    if (to < 0)
                    {
                        to = s.materials.Count;
                        s.materials.Add(skin.material);
                        s.parts.Add(new List<int>());
                    }
                    bool whole = skin.cell.width == 1f && skin.cell.height == 1f;
                    foreach (int i in ids)
                    {
                        s.parts[to].Add(first + i);
                        if (whole || !moved.Add(i))
                            continue;
                        Vector2 u = s.uv[first + i];
                        if (u.x < -0.02f || u.y < -0.02f || u.x > 1.02f || u.y > 1.02f)
                            strange.Add("uv outside the picture: " + old.name);
                        s.uv[first + i] = new Vector2(skin.cell.x + Mathf.Clamp01(u.x) * skin.cell.width, skin.cell.y + Mathf.Clamp01(u.y) * skin.cell.height);
                    }
                }
            }
        }
        return s;
    }

    // What is really seen: cards have empty margins, so the box of the mesh lies.
    private struct Seen
    {
        public Bounds box;                          // of the visible leaves and twigs
        public float dense;                         // under this height - 88% of the leaves
        public float across;                        // width that holds 90% of the leaves
    }

    private static readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();

    private static Seen Look(Shape s)
    {
        Seen seen = new Seen();
        List<KeyValuePair<Vector3, float>> leaves = new List<KeyValuePair<Vector3, float>>();
        bool any = false;
        System.Random chance = new System.Random(7);
        for (int k = 0; k < s.parts.Count; k++)
        {
            bool leaf = Leafy(s.materials[k]);
            Texture2D picture = null;
            if (leaf && !pictures.TryGetValue(s.materials[k], out picture))
            {
                picture = new Texture2D(2, 2);
                picture.LoadImage(File.ReadAllBytes(Kit + "/Textures/" + s.materials[k] + ".png"));
                pictures[s.materials[k]] = picture;
            }
            List<int> p = s.parts[k];
            int tries = Mathf.Clamp(120000 / Mathf.Max(1, p.Count / 3), 3, 400);
            for (int i = 0; i < p.Count; i += 3)
            {
                float area = Vector3.Cross(s.v[p[i + 1]] - s.v[p[i]], s.v[p[i + 2]] - s.v[p[i]]).magnitude * 0.5f / tries;
                for (int t = 0; t < tries; t++)
                {
                    float a = (float)chance.NextDouble(), b = (float)chance.NextDouble();
                    if (a + b > 1f) { a = 1f - a; b = 1f - b; }
                    Vector3 at = s.v[p[i]] * (1f - a - b) + s.v[p[i + 1]] * a + s.v[p[i + 2]] * b;
                    if (leaf)
                    {
                        Vector2 u = s.uv[p[i]] * (1f - a - b) + s.uv[p[i + 1]] * a + s.uv[p[i + 2]] * b;
                        if (picture.GetPixel((int)(u.x * picture.width), (int)(u.y * picture.height)).a < 0.5f)
                            continue;
                        leaves.Add(new KeyValuePair<Vector3, float>(at, area));
                    }
                    if (any) seen.box.Encapsulate(at); else seen.box = new Bounds(at, Vector3.zero);
                    any = true;
                }
            }
        }
        if (!any)
            seen.box = s.Box();
        seen.dense = seen.box.max.y;
        seen.across = Mathf.Max(seen.box.size.x, seen.box.size.z);
        if (leaves.Count > 0)
        {
            seen.dense = Part(leaves, x => x.y, 0.88f);
            float wx = Part(leaves, x => x.x, 0.95f) - Part(leaves, x => x.x, 0.05f), wz = Part(leaves, x => x.z, 0.95f) - Part(leaves, x => x.z, 0.05f);
            seen.across = (wx + wz) * 0.5f;
        }
        return seen;
    }

    private static float Part(List<KeyValuePair<Vector3, float>> points, Func<Vector3, float> axis, float share)
    {
        float all = points.Sum(p => p.Value) * share, sum = 0f;
        foreach (KeyValuePair<Vector3, float> p in points.OrderBy(p => axis(p.Key)))
        {
            sum += p.Value;
            if (sum >= all)
                return axis(p.Key);
        }
        return axis(points[points.Count - 1].Key);
    }

    private static bool Leafy(string material)
    {
        return !material.Contains("bark");
    }

    // The light goes over the plant as over one round thing: single flat cards stop flashing.
    private static void Round(Shape s, float how)
    {
        if (how <= 0f)
            return;
        Bounds b = s.Box();
        Vector3 middle = new Vector3(b.center.x, b.min.y + b.size.y * 0.3f, b.center.z);
        HashSet<int> done = new HashSet<int>();
        for (int k = 0; k < s.parts.Count; k++)
            if (Leafy(s.materials[k]))
                foreach (int i in s.parts[k])
                    if (done.Add(i))
                    {
                        Vector3 p = s.v[i] - middle;
                        // Never from below: the lower leaves get the light of the sky too.
                        Vector3 ball = new Vector3(p.x / Mathf.Max(b.extents.x, 0.01f), Mathf.Max(0f, p.y / Mathf.Max(b.size.y * 0.7f, 0.01f)) + 0.45f, p.z / Mathf.Max(b.extents.z, 0.01f)).normalized;
                        Vector3 n = s.n[i];
                        if (Vector3.Dot(n, ball) < 0f)
                            n = -n;             // both sides of a card are lit alike
                        s.n[i] = Vector3.Slerp(n, ball, how).normalized;
                    }
    }

    private static void Trim(Shape s)
    {
        // Leaves by cells of 25 cm; a twig with no leaves around is dropped (above the lower third).
        HashSet<Vector3Int> green = new HashSet<Vector3Int>();
        Func<Vector3, Vector3Int> cell = p => Vector3Int.FloorToInt(p * 4f);
        for (int k = 0; k < s.parts.Count; k++)
            if (Leafy(s.materials[k]))
                foreach (int i in s.parts[k])
                    green.Add(cell(s.v[i]));
        float low = s.Box().size.y * 0.33f;
        for (int k = 0; k < s.parts.Count; k++)
        {
            if (Leafy(s.materials[k]))
                continue;
            List<int> kept = new List<int>();
            for (int i = 0; i < s.parts[k].Count; i += 3)
            {
                Vector3 p = s.v[s.parts[k][i]];
                Vector3Int c = cell(p);
                int near = 0;
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                            if (green.Contains(c + new Vector3Int(x, y, z)))
                                near++;
                if (p.y < low || near >= 6)
                    kept.AddRange(new[] { s.parts[k][i], s.parts[k][i + 1], s.parts[k][i + 2] });
            }
            s.parts[k] = kept;
        }
    }

    private static Shape Lighter(Shape s, MeshThinner.Level level)
    {
        Shape l = new Shape { v = new List<Vector3>(s.v), n = new List<Vector3>(s.n), t = new List<Vector4>(s.t), uv = new List<Vector2>(s.uv), materials = new List<string>(s.materials) };
        Dictionary<int, Vector3> moved = new Dictionary<int, Vector3>();
        Vector3[] all = s.v.ToArray();
        for (int k = 0; k < s.parts.Count; k++)
            // No twigs far away: a few long ones left alone stick out of the leaves.
            l.parts.Add(level.TwigShare <= 0f && !Leafy(s.materials[k]) ? new List<int>() : MeshThinner.Thin(all, s.parts[k].ToArray(), level, moved));
        foreach (KeyValuePair<int, Vector3> m in moved)
            l.v[m.Key] = m.Value;
        return l;
    }

    private static Mesh Save(Shape s, string path, Bounds seen)
    {
        for (int k = s.parts.Count - 1; k >= 0; k--)
            if (s.parts[k].Count == 0)
            {
                s.parts.RemoveAt(k);
                s.materials.RemoveAt(k);
            }
        int[] used = s.parts.SelectMany(p => p).Distinct().ToArray();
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
        m.SetVertices(used.Select(i => s.v[i]).ToArray());
        m.SetNormals(used.Select(i => s.n[i]).ToArray());
        m.SetTangents(used.Select(i => s.t[i]).ToArray());
        m.SetUVs(0, used.Select(i => s.uv[i]).ToArray());
        m.subMeshCount = s.parts.Count;
        for (int k = 0; k < s.parts.Count; k++)
            m.SetTriangles(s.parts[k].Select(i => to[i]).ToArray(), k);
        // The box of what is seen: Scatter puts its bottom on the ground, empty margins of the cards would lift the plant.
        m.bounds = seen;
        m.UploadMeshData(false);
        if (fresh)
            AssetDatabase.CreateAsset(m, path);
        else
            EditorUtility.SetDirty(m);
        return m;
    }

    // ---------------------------------------------------------------
    // Prefabs.
    // ---------------------------------------------------------------
    private static void Make(string[] only)
    {
        Folder(Kit + "/Meshes");
        foreach (Plant plant in Plants())
        {
            if (only != null && !only.Any(o => plant.name.StartsWith(o)))
                continue;
            try
            {
                Build(plant);
            }
            catch (Exception e)
            {
                say("ERROR " + plant.name + ": " + e.Message);
            }
        }
        if (only == null)
            Clean();
        AssetDatabase.SaveAssets();
    }

    private static readonly string[] Folders = { "1_Best", "2_Background", "3_Ground", "4_Trees" };

    private static void Clean()
    {
        HashSet<string> names = new HashSet<string>(Plants().Select(p => p.name));
        foreach (string f in Folders.Where(f => AssetDatabase.IsValidFolder(Kit + "/" + f)))
            foreach (string file in Directory.GetFiles(Kit + "/" + f, "*.prefab"))
                if (!names.Contains(Path.GetFileNameWithoutExtension(file)))
                {
                    AssetDatabase.DeleteAsset(file.Replace('\\', '/'));
                    say("removed " + Path.GetFileNameWithoutExtension(file));
                }
        HashSet<string> used = new HashSet<string>(Folders.Where(f => AssetDatabase.IsValidFolder(Kit + "/" + f)).SelectMany(f => Directory.GetFiles(Kit + "/" + f, "*.prefab"))
            .SelectMany(f => AssetDatabase.LoadAssetAtPath<GameObject>(f.Replace('\\', '/')).GetComponentsInChildren<MeshFilter>(true)).Where(m => m.sharedMesh != null).Select(m => m.sharedMesh.name));
        foreach (string file in Directory.GetFiles(Kit + "/Meshes", "*.asset"))
            if (!used.Contains(Path.GetFileNameWithoutExtension(file)))
                AssetDatabase.DeleteAsset(file.Replace('\\', '/'));
    }

    // The downloads stay whole, with their licences, in one place.
    private static void Source()
    {
        Folder(Kit + "/Source");
        HashSet<string> ours = new HashSet<string>(Folders.Concat(new[] { "Meshes", "Materials", "Textures", "Source" }));
        foreach (string f in AssetDatabase.GetSubFolders(Kit))
        {
            string name = Path.GetFileName(f);
            if (ours.Contains(name))
                continue;
            string error = AssetDatabase.MoveAsset(f, Kit + "/Source/" + name);
            say((error == "" ? "moved " : "ERROR " + error + " ") + name);
        }
    }

    // ---------------------------------------------------------------
    // Presets. The size is set in metres: how high the plant stands
    // above the ground, the scale of every shape is counted from it.
    // ---------------------------------------------------------------
    private static void MakePresets()
    {
        const string B = "Assets/Scripts/Scatter/Bush_Presset/Bushes/", F = "Assets/Scripts/Scatter/Bush_Presset/Background/", T = "Assets/Scripts/Scatter/Tree_Presset/", G = "Assets/Scripts/Scatter/Grass_Presset/";
        TerrainLayer trail = Terrain.activeTerrains.SelectMany(t => t.terrainData.terrainLayers).FirstOrDefault(l => l != null && l.name.Contains("1Stezka"));
        if (trail == null)
        {
            say("ERROR no layer 1Stezka in the open scene");
            return;
        }
        string[] five = { "1", "2", "3", "4", "5" };
        string[] big = five.Select(i => "Bush_Wild_Big_" + i).ToArray(), medium = five.Select(i => "Bush_Wild_Medium_" + i).ToArray(), small = five.Select(i => "Bush_Wild_Small_" + i).ToArray();

        // Tall: 2.2-2.6 m by the dense part, twigs not higher than 2.75 (11_Map_Planting p. 4).
        Preset(B + "17_wild_tall", big, 2.35f, 2.75f, 1.7f, 12f, 0.05f, trail);
        Preset(B + "18_round_dark_tall", new[] { "Bush_Round_Dark" }, 2.35f, 2.75f, 2.1f, 9f, 0.05f, trail);
        Preset(B + "19_round_light_tall", new[] { "Bush_Round_Light" }, 2.35f, 2.75f, 2.1f, 9f, 0.05f, trail);
        Preset(B + "20_chestnut_tall", new[] { "Chestnut_Young" }, 2.35f, 2.75f, 2.9f, 5f, 0.05f, trail);
        Preset(B + "21_broad_tall", new[] { "Bush_Broad" }, 2.4f, 2.75f, 3f, 5f, 0.2f, trail);
        Preset(B + "22_autumn_tall", new[] { "Bush_Autumn" }, 2.35f, 2.75f, 2.4f, 2f, 0.05f, trail);
        Preset(B + "23_spruce_young", new[] { "Spruce_Young" }, 1.8f, 3.2f, 1.6f, 6f, 0.08f, trail);
        // Low.
        Preset(B + "24_wild_low", big, 1f, 1.6f, 1.2f, 7f, 0.05f, trail);
        Preset(B + "25_wild_medium", medium, 0.7f, 1.3f, 0.9f, 8f, 0.03f, trail);
        Preset(B + "26_round_low", new[] { "Bush_Round_Dark", "Bush_Round_Light" }, 1f, 1.6f, 1.4f, 6f, 0.05f, trail);
        Preset(B + "27_broad_low", new[] { "Bush_Broad" }, 1.1f, 1.7f, 2.2f, 5f, 0.15f, trail);
        Preset(B + "28_shrub_dark", new[] { "Shrub_Low_1" }, 0.7f, 1.2f, 1.1f, 6f, 0.05f, trail);
        Preset(B + "29_shrub_olive", new[] { "Shrub_Low_2" }, 0.7f, 1.2f, 1.1f, 6f, 0.05f, trail);
        Preset(B + "30_shrub_light", new[] { "Shrub_Low_3" }, 0.7f, 1.2f, 1.1f, 6f, 0.05f, trail);
        Preset(B + "31_wild_small", small, 0.35f, 0.7f, 0.7f, 10f, 0.02f, trail);
        Preset(B + "32_dead_bush", new[] { "Bush_Dead_1", "Bush_Dead_2" }, 0.9f, 1.5f, 1.5f, 1.5f, 0.05f, trail);
        Preset(B + "33_branches_ground", new[] { "Branches_Ground" }, 0.3f, 0.5f, 1.8f, 1.5f, 0.02f, trail, 0.9f);
        // Far from the paths.
        Preset(F + "1_far_tall", new[] { "Bush_Far" }, 2.35f, 2.75f, 2.2f, 8f, 0.05f, trail);
        Preset(F + "2_hedge_tall", new[] { "Hedge_Wild" }, 2.2f, 2.6f, 2.6f, 6f, 0.05f, trail);
        Preset(F + "3_leaf_small_tall", new[] { "Leaf_Tree_Small" }, 2.3f, 2.75f, 3f, 5f, 0.05f, trail);
        Preset(F + "4_photo", new[] { "Bush_Photo_1", "Bush_Photo_2", "Bush_Photo_3", "Bush_Photo_4" }, 1.4f, 2.4f, 2f, 6f, 0.15f, trail);
        Preset(F + "5_spruce_sprout", new[] { "Spruce_Sprout_1", "Spruce_Sprout_2" }, 0.7f, 1.5f, 1f, 6f, 0.03f, trail);
        // Trees.
        string[] four = { "1", "2", "3", "4" };
        Preset(T + "1_leaf_green", four.Select(i => "Leaf_Tree_C" + i).ToArray(), 7f, 11f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "2_leaf_olive", four.Select(i => "Leaf_Tree_A" + i).ToArray(), 6.5f, 10f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "3_leaf_silver", four.Select(i => "Leaf_Tree_B" + i).ToArray(), 6.5f, 10f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "4_locust", new[] { "Locust_1", "Locust_2", "Locust_3" }, 6f, 9.5f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "5_spruce", new[] { "Spruce_Low" }, 6f, 12f, 3.5f, 4f, 0.1f, trail, 0f);
        // Into the terrain as grass.
        Herb(G + "13Dandelion", "Dandelion_2", 0.8f, 1.3f, 0.6f, 0.7f, trail);
        Herb(G + "14Plantain", "Plantain_1", 0.8f, 1.4f, 0.6f, 0.6f, trail);
        Herb(G + "15Grass_Lactuca", "Lactuca_1", 0.7f, 1.1f, 0.3f, 0.7f, trail);
        Herb(G + "16Grass_Fern_Big", "Fern_Big_1", 0.7f, 1.2f, 0.4f, 0.7f, trail);
        Herb(G + "17Grass_Tall", "Grass_Tall", 0.6f, 1f, 0.6f, 0.6f, trail);
        Herb(G + "18Grass_Red", "Grass_Red", 0.6f, 0.9f, 0.4f, 0.7f, trail);
        Herb(G + "19Plant_Broad", "Plant_Broad", 0.8f, 1.3f, 0.5f, 0.7f, trail);
        AssetDatabase.SaveAssets();
    }

    private static T Asset<T>(string path) where T : ScriptableObject
    {
        Folder(Path.GetDirectoryName(path).Replace('\\', '/'));
        T p = AssetDatabase.LoadAssetAtPath<T>(path);
        if (p == null)
        {
            p = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(p, path);
        }
        return p;
    }

    private static GameObject Prefab(string name)
    {
        string path = Where(name);
        if (path == null)
            throw new Exception("no plant " + name);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    private static void Preset(string path, string[] plants, float low, float high, float apart, float density, float sink, TerrainLayer trail, float align = 0.3f)
    {
        ScatterPreset p = Asset<ScatterPreset>(path + ".asset");
        p.items = new List<ScatterItem>();
        foreach (string name in plants)
        {
            GameObject prefab = Prefab(name);
            float tall = prefab.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.max.y;
            p.items.Add(new ScatterItem { prefab = prefab, weight = 1f, fitMode = ScatterFitMode.Rigid, footprintRadius = apart * 0.5f, scaleRange = new Vector2((low + sink) / tall, (high + sink) / tall), alignToSlope = align, sinkDepth = sink, maxBury = 0.6f, maxSlope = 35f });
        }
        bool tree = path.Contains("Tree_Presset");
        p.density = density;
        p.treeClearance = tree ? 3f : 1.2f;
        p.avoidColliders = true;
        p.obstacleLayers = ~0;
        p.avoidOtherZones = true;
        p.avoidPathLayer = true;
        p.pathLayer = trail;
        p.pathThreshold = 0.3f;
        EditorUtility.SetDirty(p);
        say("preset " + path.Replace("Assets/Scripts/Scatter/", "") + " | " + plants.Length + " | " + N(low) + "-" + N(high) + " m | x" + N(p.items[0].scaleRange.x) + "-" + N(p.items[0].scaleRange.y));
    }

    private static void Herb(string path, string plant, float low, float high, float density, float patches, TerrainLayer trail)
    {
        ScatterDetailPreset p = Asset<ScatterDetailPreset>(path + ".asset");
        p.items = new List<ScatterDetailItem> { new ScatterDetailItem { prefab = Prefab(plant), sizeFromPreset = true, scaleRange = new Vector2(low, high) } };
        p.density = density;
        p.patchiness = patches;
        p.avoidPathLayer = true;
        p.pathLayer = trail;
        EditorUtility.SetDirty(p);
        say("grass " + path.Replace("Assets/Scripts/Scatter/", "") + " | " + plant);
    }

    private static string Where(string name)
    {
        foreach (string f in Folders)
            if (File.Exists(Kit + "/" + f + "/" + name + ".prefab"))
                return Kit + "/" + f + "/" + name + ".prefab";
        return null;
    }

    private static void Build(Plant plant)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "/" + plant.source);
        if (asset == null)
            asset = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "/" + plant.source.Replace("Source/", ""));
        if (asset == null)
            throw new Exception("no model " + plant.source);

        HashSet<string> strange = new HashSet<string>();
        List<Shape> levels = new List<Shape>();
        GameObject model = Object.Instantiate(asset);
        model.hideFlags = HideFlags.HideAndDontSave;
        model.transform.position = Vector3.zero;
        if (!plant.keepTurn)
            model.transform.rotation = Quaternion.identity;
        try
        {
            foreach (string[] names in plant.parts ?? new string[][] { null })
                levels.Add(Read(model, plant, names, strange));
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
        if (levels[0].Triangles == 0)
            throw new Exception("nothing found");

        // Every level stands on the ground with its foot in the middle.
        Seen real = Look(levels[0]);
        Vector3 middle = Vector3.zero;
        float size = plant.height > 0f ? plant.height / real.box.size.y : 1f;
        Bounds b0 = levels[0].Box();
        Vector3 shift = Vector3.zero;
        foreach (Shape s in levels)
        {
            // Every own level of the pack lies at its own place in the file.
            Bounds b = s.Box();
            if (s != levels[0])
                shift = new Vector3(b.center.x - b0.center.x, 0f, b.center.z - b0.center.z);
            bool stem = s.materials.Any(m => !Leafy(m));
            Bounds e = real.box;
            Vector3[] low = levels[0].parts.Where((p, k) => !stem || !Leafy(levels[0].materials[k])).SelectMany(p => p).Select(i => levels[0].v[i]).ToArray();
            Vector3 foot = s == levels[0] ? new Vector3(e.center.x, e.min.y, e.center.z) : middle + shift;
            if (s == levels[0])
            {
                if (stem)
                {
                    low = low.Where(p => p.y < e.min.y + e.size.y * 0.12f).ToArray();
                    if (low.Length > 0)
                        foot = new Vector3(low.Average(p => p.x), e.min.y, low.Average(p => p.z));
                }
                middle = foot;
            }
            for (int i = 0; i < s.v.Count; i++)
                s.v[i] = (s.v[i] - foot) * size;
            Round(s, plant.round);
        }
        if (plant.trim)
            Trim(levels[0]);
        if (plant.thin != null)
        {
            Shape full = levels[0];
            foreach (MeshThinner.Level level in plant.thin)
                levels.Add(Lighter(full, level));
        }

        real = Look(levels[0]);
        if (plant.light > 0)
            levels.RemoveRange(0, plant.light);         // the full model is too heavy even near the player

        string old = Where(plant.name);
        Folder(Kit + "/" + plant.folder);
        string path = Kit + "/" + plant.folder + "/" + plant.name + ".prefab";
        if (old != null && old != path)
            AssetDatabase.MoveAsset(old, path);

        GameObject root = new GameObject(plant.name);
        try
        {
            List<Renderer> made = new List<Renderer>();
            for (int i = 0; i < levels.Count; i++)
            {
                bool single = plant.ends.Length == 0;
                GameObject part = single ? root : new GameObject(plant.name + "_LOD" + i);
                if (!single)
                    part.transform.SetParent(root.transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = Save(levels[i], Kit + "/Meshes/" + plant.name + "_LOD" + i + ".asset", real.box);
                MeshRenderer r = part.AddComponent<MeshRenderer>();
                r.sharedMaterials = levels[i].materials.Select(Mat).ToArray();
                r.shadowCastingMode = plant.folder == "3_Ground" ? ShadowCastingMode.Off : ShadowCastingMode.On;
                made.Add(r);
                if (single)
                    break;
            }
            if (plant.ends.Length > 0)
            {
                LODGroup group = root.AddComponent<LODGroup>();
                LOD[] lods = new LOD[levels.Count];
                float[] ends = plant.ends.Length == levels.Count ? plant.ends : plant.ends.Skip(plant.ends.Length - levels.Count).ToArray();
                for (int i = 0; i < lods.Length; i++)
                    lods[i] = new LOD(ends[i], new[] { made[i] });
                group.fadeMode = LODFadeMode.CrossFade;
                group.animateCrossFading = true;
                group.SetLODs(lods);
                group.RecalculateBounds();
            }

            Bounds box = real.box;
            if (plant.sight >= 0f)
            {
                root.layer = LayerMask.NameToLayer("Foliage");
                foreach (Renderer r in made)
                    r.gameObject.layer = root.layer;
                CapsuleCollider c = root.AddComponent<CapsuleCollider>();
                c.isTrigger = true;
                c.height = real.dense * 1.04f;
                c.radius = Mathf.Min(real.across * 0.5f, c.height * 0.5f);
                c.center = new Vector3(box.center.x, c.height * 0.5f, box.center.z);
                BushProfile profile = root.AddComponent<BushProfile>();
                profile.sightBlock = plant.sight;
            }
            if (plant.trunk > 0f)
            {
                CapsuleCollider c = root.AddComponent<CapsuleCollider>();
                c.radius = plant.trunk;
                c.height = Mathf.Min(box.size.y * 0.6f, 4f);
                c.center = new Vector3(0f, c.height * 0.5f, 0f);
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
            say("plant " + plant.folder + "/" + plant.name + " | " + N(box.size.x) + "x" + N(box.size.y) + "x" + N(box.size.z) + " m, dense to " + N(real.dense) + ", across " + N(real.across) + " | triangles " + string.Join("/", levels.Select(l => l.Triangles)) + " | materials " + levels[0].materials.Count + (strange.Count > 0 ? " | ! " + string.Join(", ", strange) : ""));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // ---------------------------------------------------------------
    // Photos. One row a plant: two sides, from the eye of the player
    // 5 m away, from above. The pole is 1.75 m - the eye of the player.
    // ---------------------------------------------------------------
    private static void Sheet(Dictionary<string, string> a)
    {
        const int W = 420, H = 340;
        string[] names = a["in"].Split(';').Select(t => t.Trim()).Where(t => t != "").ToArray();
        float height = a.ContainsKey("size") ? float.Parse(a["size"], CultureInfo.InvariantCulture) : 0f;
        int lod = a.ContainsKey("lod") ? int.Parse(a["lod"]) : 0;
        int columns = a.ContainsKey("cols") ? int.Parse(a["cols"]) : 1;
        int rows = Mathf.CeilToInt(names.Length / (float)columns);
        Texture2D all = new Texture2D(W * 4 * columns, H * rows, TextureFormat.RGB24, false);
        Scene studio = EditorSceneManager.NewPreviewScene();
        RenderTexture target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        RenderTexture before = RenderTexture.active;
        Material soil = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.3f, 0.29f, 0.19f) };
        Material red = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.8f, 0.1f, 0.08f) };
        soil.SetFloat("_Smoothness", 0f);
        try
        {
            Camera camera = Fresh("camera", studio).AddComponent<Camera>();
            camera.scene = studio;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.68f, 0.74f);
            camera.targetTexture = target;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 200f;
            foreach (Vector3 turn in new[] { new Vector3(48f, 35f, 0f), new Vector3(20f, 215f, 0f) })
            {
                Light light = Fresh("sun", studio).AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = (turn.x > 30f ? 1.2f : 0.35f) * (a.ContainsKey("sun") ? float.Parse(a["sun"], CultureInfo.InvariantCulture) : 1f);
                light.shadows = turn.x > 30f ? LightShadows.Soft : LightShadows.None;
                light.transform.rotation = Quaternion.Euler(turn);
            }
            GameObject plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            SceneManager.MoveGameObjectToScene(plane, studio);
            plane.GetComponent<Renderer>().sharedMaterial = soil;
            plane.transform.localScale = new Vector3(20f, 1f, 20f);
            GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            SceneManager.MoveGameObjectToScene(pole, studio);
            pole.GetComponent<Renderer>().sharedMaterial = red;
            pole.transform.localScale = new Vector3(0.04f, 0.875f, 0.04f);

            for (int i = 0; i < names.Length; i++)
            {
                string path = names[i].Contains("/") ? Base + names[i] : Where(names[i]);
                GameObject prefab = path == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    say("ERROR no prefab " + names[i]);
                    continue;
                }
                GameObject go = Object.Instantiate(prefab);
                SceneManager.MoveGameObjectToScene(go, studio);
                go.transform.position = Vector3.zero;
                foreach (LODGroup g in go.GetComponentsInChildren<LODGroup>())
                    g.ForceLOD(Mathf.Min(lod, g.lodCount - 1));
                Bounds b = Whole(go);
                if (height > 0f)
                    go.transform.localScale *= height / b.size.y;
                b = Whole(go);
                go.transform.position = new Vector3(-b.center.x, 0f, -b.center.z);
                b = Whole(go);
                float wide = Mathf.Max(b.size.x, b.size.z);
                bool small = b.size.y < 0.8f;
                pole.SetActive(!small);
                float away = Mathf.Max(b.size.y, wide * 0.8f) * 1.75f + wide * 0.5f;
                for (int k = 0; k < 4; k++)
                {
                    camera.fieldOfView = 40f;
                    Vector3 aim = new Vector3(0f, b.size.y * 0.5f, 0f);
                    Quaternion look = Quaternion.Euler(k == 3 ? 40f : 4f, k == 0 ? 0f : k == 1 ? 95f : k == 2 ? 200f : 50f, 0f);
                    Vector3 eye = aim - look * Vector3.forward * away;
                    if (k == 2 && !small)
                    {
                        // The player stands 2.5 m from the edge.
                        camera.fieldOfView = 60f;
                        eye = new Vector3(0f, 1.75f, 0f) - Quaternion.Euler(0f, 200f, 0f) * Vector3.forward * (wide * 0.5f + 2.5f);
                        look = Quaternion.Euler(0f, 200f, 0f);
                    }
                    pole.transform.position = Quaternion.Euler(0f, look.eulerAngles.y, 0f) * new Vector3(wide * 0.5f + 0.2f, 0f, 0f) + Vector3.up * 0.875f;
                    camera.transform.SetPositionAndRotation(eye, look);
                    camera.Render();
                    RenderTexture.active = target;
                    all.ReadPixels(new Rect(0, 0, W, H), (i % columns * 4 + k) * W, (rows - 1 - i / columns) * H);
                }
                say("   " + (i + 1) + " " + prefab.name + " " + b.size.ToString("F2"));
                Object.DestroyImmediate(go);
            }
            all.Apply();
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "shots", a["name"] + ".jpg"), all.EncodeToJPG(88));
        }
        finally
        {
            RenderTexture.active = before;
            EditorSceneManager.ClosePreviewScene(studio);
            target.Release();
            foreach (Object o in new Object[] { target, all, soil, red })
                Object.DestroyImmediate(o);
        }
    }

    // ---------------------------------------------------------------
    // How much it hides (as BushMeasure: the share of the picture that
    // is not background, from 8 sides, in the width of the trigger).
    // ---------------------------------------------------------------
    private static void Hide(Dictionary<string, string> a)
    {
        const int W = 128, H = 300;                 // 1 cm a row, 3 m high
        float[] sizes = a["size"].Split(',').Select(t => float.Parse(t.Trim(), CultureInfo.InvariantCulture)).ToArray();
        Scene studio = EditorSceneManager.NewPreviewScene();
        RenderTexture target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
        RenderTexture before = RenderTexture.active;
        Texture2D picture = new Texture2D(W, H, TextureFormat.RGB24, false);
        try
        {
            Camera camera = Fresh("camera", studio).AddComponent<Camera>();
            camera.scene = studio;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(1f, 0f, 1f);
            camera.targetTexture = target;
            camera.orthographic = true;
            camera.orthographicSize = 1.5f;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 60f;
            Light light = Fresh("sun", studio).AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, 30f, 0f);
            foreach (string name in a["in"].Split(';').Select(t => t.Trim()).Where(t => t != ""))
            {
                string path = name.Contains("/") ? Base + name : Where(name);
                GameObject prefab = path == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    say("ERROR no prefab " + name);
                    continue;
                }
                foreach (float size in sizes)
                {
                    GameObject go = Object.Instantiate(prefab);
                    SceneManager.MoveGameObjectToScene(go, studio);
                    go.transform.position = Vector3.zero;
                    foreach (LODGroup g in go.GetComponentsInChildren<LODGroup>())
                        g.ForceLOD(0);
                    Bounds b = Whole(go);
                    go.transform.localScale *= size / b.max.y;
                    b = Whole(go);
                    CapsuleCollider c = go.GetComponent<CapsuleCollider>();
                    float wide = c != null ? c.radius * 2f * go.transform.localScale.x : Mathf.Min(b.size.x, b.size.z) * 0.8f;
                    Vector3 middle = c != null ? go.transform.TransformPoint(c.center) : b.center;
                    camera.aspect = wide / 3f;
                    float[] rows = new float[H];
                    for (int side = 0; side < 8; side++)
                    {
                        Quaternion look = Quaternion.Euler(0f, side * 45f, 0f);
                        camera.transform.SetPositionAndRotation(new Vector3(middle.x, 1.5f, middle.z) - look * Vector3.forward * 20f, look);
                        camera.Render();
                        RenderTexture.active = target;
                        picture.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        Color32[] p = picture.GetPixels32();
                        for (int y = 0; y < H; y++)
                            for (int x = 0; x < W; x++)
                                if (p[y * W + x].g > 12 || p[y * W + x].r < 240 || p[y * W + x].b < 240)
                                    rows[y] += 1f / (W * 8);
                    }
                    float cover = rows.Skip(20).Take(160).Average();
                    int solid = 0;
                    for (int y = 0; y < H - 10; y++)
                        if (rows.Skip(y).Take(10).Average() >= 0.5f)
                            solid = y + 10;
                    say("   " + prefab.name + " | " + N(size) + " m high, " + N(wide) + " wide | hides " + N(cover) + " at 0.2-1.8 m | half covered up to " + N(solid * 0.01f) + " m | legs 0-0.6 m " + N(rows.Take(60).Average()));
                    if (a.ContainsKey("write") && prefab.TryGetComponent(out BushProfile profile) && !profile.setByHand)
                    {
                        profile.sightBlock = Mathf.Clamp(Mathf.Round(cover * 20f) / 20f, 0.1f, 0.95f);
                        profile.measuredCover = cover;
                        EditorUtility.SetDirty(prefab);
                    }
                    Object.DestroyImmediate(go);
                }
            }
            AssetDatabase.SaveAssets();
        }
        finally
        {
            RenderTexture.active = before;
            EditorSceneManager.ClosePreviewScene(studio);
            target.Release();
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(picture);
        }
    }

    private static GameObject Fresh(string name, Scene to)
    {
        GameObject go = new GameObject(name);
        SceneManager.MoveGameObjectToScene(go, to);
        return go;
    }

    private static Bounds Whole(GameObject go)
    {
        LODGroup g = go.GetComponentInChildren<LODGroup>();
        Renderer[] all = g != null ? g.GetLODs()[0].renderers : go.GetComponentsInChildren<Renderer>();
        Bounds b = all[0].bounds;
        foreach (Renderer r in all)
            b.Encapsulate(r.bounds);
        return b;
    }

    // ---------------------------------------------------------------
    // Facts about a model.
    // ---------------------------------------------------------------
    private static void Facts(string path)
    {
        GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(Base + path);
        if (go == null)
        {
            say("ERROR no model " + path);
            return;
        }
        GameObject copy = Object.Instantiate(go);
        copy.hideFlags = HideFlags.HideAndDontSave;
        copy.transform.position = Vector3.zero;
        say("MODEL " + path);
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
        {
            MeshFilter f = r.GetComponent<MeshFilter>();
            Mesh m = f != null ? f.sharedMesh : null;
            long tris = 0;
            for (int i = 0; m != null && i < m.subMeshCount; i++)
                tris += m.GetIndexCount(i) / 3;
            string at = r.name;
            for (Transform t = r.transform.parent; t != null && t != copy.transform; t = t.parent)
                at = t.name + "/" + at;
            say("  " + at + " | " + tris + " | " + V(r.bounds.min) + " .. " + V(r.bounds.max) + " | " + string.Join(", ", r.sharedMaterials.Select(k => k == null ? "NONE" : k.name)));
        }
        foreach (Material k in copy.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(k => k != null).Distinct())
            say("  MAT " + k.name + " | " + k.shader.name + " | " + string.Join(", ", k.GetTexturePropertyNames().Where(n => k.GetTexture(n) != null).Select(n => n + "=" + k.GetTexture(n).name + " " + k.GetTexture(n).width)) + " | " + AssetDatabase.GetAssetPath(k));
        Object.DestroyImmediate(copy);
    }

    private static string V(Vector3 v)
    {
        return N(v.x) + "," + N(v.y) + "," + N(v.z);
    }

    private static string N(float f)
    {
        return f.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
