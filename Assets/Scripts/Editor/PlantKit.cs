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
//   plant_source               moves the downloaded folders into Source, marks their normal maps
//   plant_make only=a;b        builds the prefabs of the table Plants(); without "only"
//                        also removes prefabs and meshes of the kit that left the table
//   plant_low name= | low= | high= | presets=   a flower that is too tall: groups, scene, grass
//   plant_vary name= | by=1.5 | part=0.5 | below=0.205 | low= | high= | presets=   a part of the small ones grows
//   plant_grass from= | size=  how much of every terrain cell is under grass (Hut/map/grass.*)
//   plant_cost at=x,z;x,z      triangles of the grass around a place, by kinds
//   plant_thin kind=SC_a | by=0.4   less of one kind of grass on all terrains (what is planted now)
//   menu item=Tools/...        presses a menu
//   plant_clean                removes what left the table
//   plant_presets only=a;b     Scatter presets for them (Bushes, Background, Tree_Presset, Grass_Presset);
//                        without "only" makes the missing ones and leaves the rest as the user tuned them
//   plant_hide in=a;b size=    how much a plant of this height hides and up to what height
//                        (8 sides); write=1 - puts the number on the prefab (BushProfile)
//   plant_sheet in=a;b size= lod= cols= sun=   photos: from two sides, from the player's eye, from above
//
// Trees live in Flora/Trees/<name of the tree>: the prefabs, Materials,
// Textures and Meshes of that tree; the downloads - Flora/Trees/Source.
// The bushes are in Flora/Foliage/Bushes_29.12: 1_Best (near the paths),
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
    private const string Trees = Base + "Flora/Trees";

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
            case "plant_low": Low(a); return true;
            case "plant_vary": Vary(a); return true;
            case "plant_grass": GrassMap(a); return true;
            case "plant_cost": GrassCost(a); return true;
            case "plant_thin": ThinGrass(a); return true;
            case "menu": EditorApplication.ExecuteMenuItem(a["item"]); say("menu " + a["item"]); return true;
            case "plant_clean": Clean(); AssetDatabase.SaveAssets(); return true;
            case "plant_presets": wanted = a.ContainsKey("only") ? a["only"].Split(';').Select(t => t.Trim()).ToArray() : null; MakePresets(); return true;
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
        public string[] lower;                      // files with the lighter levels
        public float under = 0f;                    // metres of the trunk that go into the ground
        public bool solid = false;                  // the whole mesh is solid (a log)
        public string was;                          // old name of the prefab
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
                    skins = wild, round = 0.7f, sight = kind == "big" ? 0.65f : kind == "medium" ? 0.55f : -1f
                });
            }

        // 2. Simple Bush (marco.cossetti): two colours of one bush.
        foreach (string season in new[] { "summer", "spring" })
            all.Add(new Plant
            {
                name = "Bush_Round_" + (season == "summer" ? "Dark" : "Light"), folder = "1_Best", source = S + "Bush_Hero/Bush_Hero.fbx", height = 2f, round = 0.4f, sight = 0.8f,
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
            name = "Chestnut_Young", folder = "1_Best", source = S + "Aesculus pavia HD_Standard no flower mat 0/Aesculus pavia HD_Standard no flower mat 0_LOD0.fbx", height = 1.9f, round = 0.3f, sight = 0.7f,
            skins = new Dictionary<string, Skin>
            {
                { "Aesculus x carnea leaf 02", new Skin("Chestnut_leaf", 0f, 0f, 0.5f) }, { "Aesculus pav  leaf 03", new Skin("Chestnut_leaf", 0.5f, 0f, 0.5f) },
                { "Aesculus Leaf stalk 01", new Skin("Chestnut_bark") }, { "Aesculus twig", new Skin("Chestnut_bark") }, { "Aesculus bough", new Skin("Chestnut_bark") }, { "Aesculus branch", new Skin("Chestnut_bark") }
            },
            thin = new[] { Thin(0.4f, 1, 1f, 0.5f), Thin(0.2f, 2, 1.4f, 0.2f), Thin(0.1f, 4, 2f, 0f) }, ends = new[] { 0.5f, 0.25f, 0.1f, 0.014f }
        });

        // 4. Bush (7thFlare).
        all.Add(new Plant { name = "Bush_Broad", folder = "1_Best", source = S + "bush/source/Safcom__BUSHES.fbx", height = 1.6f, round = 0.5f, sight = 0.95f, skins = new Dictionary<string, Skin> { { "Leaves", new Skin("Bush_Broad") } }, thin = new[] { Thin(1f, 2, 1.35f), Thin(1f, 5, 2f) } });

        // 5. Bushes | Low Poly (Tangguh2107): a photo of a bush on many cards.
        for (int i = 1; i <= 4; i++)
            all.Add(new Plant { name = "Bush_Photo_" + i, folder = "2_Background", source = S + "Bushes/Bush1.fbx", parts = new[] { new[] { "Bush" + i } }, height = 2f, round = 0.6f, sight = 0.85f, skins = new Dictionary<string, Skin> { { "Bush1", new Skin("Bush_Photo") } }, thin = new[] { Thin(1f, 3, 1.4f), Thin(1f, 8, 2f) } });

        // 6. GameReady Bush (abhayexe): autumn.
        all.Add(new Plant
        {
            name = "Bush_Autumn", folder = "1_Best", trim = true, source = S + "gameready_bush/scene.gltf", height = 2.4f, round = 0.4f, sight = 0.9f,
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
            all.Add(new Plant { name = "Leaf_Tree_" + "ABC"[i / 4] + (i % 4 + 1), folder = "Trees/Broadleaf", source = K, parts = new[] { Objects(first[i], first[i] + 5) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, trunk = 0.16f });
        all.Add(new Plant { name = "Leaf_Tree_Small", folder = "2_Background", source = K, parts = new[] { Objects(115, 120) }, round = 0.7f, skins = leaves, ends = new[] { 0.014f }, sight = 0.7f });
        all.Add(new Plant { name = "Hedge_Wild", folder = "2_Background", source = K, parts = new[] { Objects(88, 91) }, round = 0.7f, skins = leaves, ends = new[] { 0.014f }, sight = 0.95f });
        all.Add(new Plant { name = "Shrub_Low_1", folder = "1_Best", source = K, parts = new[] { Objects(93, 97) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, sight = 0.6f });
        all.Add(new Plant { name = "Shrub_Low_2", folder = "1_Best", source = K, parts = new[] { Objects(105, 108) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, sight = 0.6f });
        all.Add(new Plant { name = "Shrub_Low_3", folder = "1_Best", source = K, parts = new[] { Objects(110, 113) }, round = 0.7f, skins = leaves, ends = new[] { 0.02f }, sight = 0.6f });

        // 11. Spruce Trees (Cyber_Int).
        Dictionary<string, Skin> needles = new Dictionary<string, Skin> { { "Mat_tree_trunk", new Skin("Spruce_bark") } };
        string[] twigs = { "big_branch_1", "big_branch_2", "average_branch_1", "average_branch_2", "small_branch_1", "small_branch_2", "dry_branch" };
        for (int i = 0; i < twigs.Length; i++)
            needles[twigs[i]] = new Skin("Spruce", i % 4 * 0.25f, i < 4 ? 0.5f : 0f, 0.25f, 0.5f);
        const string P = S + "spruce_trees/scene.gltf";
        all.Add(new Plant { name = "Spruce_A", was = "Spruce_Low", folder = "Trees/Spruce", source = P, parts = new[] { Objects(8, 174) }, height = 9f, round = 0.5f, skins = needles, ends = new[] { 0.02f }, trunk = 0.2f });
        all.Add(new Plant { name = "Spruce_Young", folder = "1_Best", source = P, parts = new[] { Objects(8, 174) }, height = 2.4f, round = 0.5f, skins = needles, ends = new[] { 0.014f }, sight = 0.7f });
        all.Add(new Plant { name = "Spruce_Sprout_1", folder = "2_Background", source = P, parts = new[] { new[] { "Object_4" } }, height = 1.2f, round = 0.7f, skins = needles, ends = new[] { 0.02f } });
        all.Add(new Plant { name = "Spruce_Sprout_2", folder = "2_Background", source = P, parts = new[] { new[] { "Object_6" } }, height = 1.2f, round = 0.7f, skins = needles, ends = new[] { 0.02f } });

        // 12. Locust Tree Pack (Jagobo).
        Dictionary<string, Skin> locust = new Dictionary<string, Skin> { { "foliage", new Skin("Locust") }, { "Tree_Bark", new Skin("Locust_bark") } };
        string[][] trees = { new[] { "Object_4", "Object_6" }, new[] { "Object_8", "Object_10" }, new[] { "Object_12", "Object_14" } };
        for (int i = 0; i < 3; i++)
            all.Add(new Plant { name = "Locust_" + (i + 1), folder = "Trees/Locust", source = S + "locust_tree_pack/scene.gltf", parts = new[] { trees[i] }, height = new[] { 6f, 7.5f, 8.5f }[i], round = 0.5f, skins = locust, trunk = 0.14f, thin = new[] { Thin(0.5f, 1, 1f, 0.5f), Thin(0.3f, 2, 1.4f, 0.2f) }, ends = new[] { 0.4f, 0.15f, 0.02f } });
        AddTrees(all);
        return all;
    }

    // Trees_30.29.
    private static void AddTrees(List<Plant> all)
    {
        const string X = "Flora/Trees/Source/Trees_30.29/";
        MeshThinner.Level[] two = { Thin(0.5f, 1, 1f, 0.85f, 2, 0.5f), Thin(0.3f, 2, 1.4f, 0.6f, 2, 0.3f) };
        float[] far = { 0.4f, 0.15f, 0.015f };

        // Beech Trees FREE (LadyLionStudios) and Beech tree (evolveduk).
        Dictionary<string, Skin> beech = new Dictionary<string, Skin>
        {
            { "ewgewrgrwelkogw4reoitg34jn", new Skin("Beech_leaf") }, { "rthrthrtjhgre5biureg5b4u9g", new Skin("Beech_twig") },
            { "vrwsfgrwegrewlkoiferuifhuihf4", new Skin("Beech_bark_moss") }, { "rgrgrheoihewoieeee", new Skin("Beech_bark") }
        };
        for (int i = 0; i < 3; i++)
            all.Add(new Plant { name = "Beech_" + (i + 1), folder = "Trees/Beech", source = X + "beech_trees_free_low_poly/scene.gltf", parts = new[] { Objects(12 + i * 4, 14 + i * 4) }, height = new[] { 13f, 12f, 11f }[i], round = 0.6f, skins = beech, trunk = 0.25f, trim = i == 1, thin = two, ends = far });
        all.Add(new Plant { name = "Beech_Slim", folder = "Trees/Beech", source = X + "beech/beech.fbx", height = 10f, round = 0.6f, trunk = 0.2f, thin = two, ends = far, skins = new Dictionary<string, Skin> { { "Tree_0Mat", new Skin("Beech_slim_bark") }, { "Tree_1Mat", new Skin("Beech_slim_leaf") } } });

        // oak trees (bumstrum).
        Dictionary<string, Skin> oak = new Dictionary<string, Skin> { { "bark1", new Skin("Oak_bark") }, { "leaf1", new Skin("Oak_leaf") } };
        string[] oaks = { "treelarge", "Treemedium", "Treesmall" }, sizes = { "Large", "Medium", "Small" };
        for (int i = 0; i < 3; i++)
            all.Add(new Plant { name = "Oak_" + sizes[i], folder = "Trees/Oak", source = X + "oak-trees/source/oaktrees.fbx", parts = new[] { new[] { "@" + oaks[i] } }, height = new[] { 12f, 9f, 5.5f }[i], round = 0.6f, skins = oak, trunk = 0.25f, thin = two, ends = far });

        // Scots Pine Trees Set (c3posw01); number 8 has no needles.
        Dictionary<string, Skin> scots = new Dictionary<string, Skin> { { "Mat_Trunk", new Skin("Scots_Pine_bark") }, { "Mat_Foliage_1", new Skin("Scots_Pine_needles", 0f, 0f, 0.5f) }, { "Material #28", new Skin("Scots_Pine_needles", 0.5f, 0f, 0.5f) } };
        for (int i = 1; i <= 9; i++)
            all.Add(new Plant { name = i == 8 ? "Dead_Scots_Pine" : "Scots_Pine_" + i, folder = i == 8 ? "Trees/Dead_Trees" : "Trees/Scots_Pine", source = X + "scots-pine-trees-set/source/1234.fbx", parts = new[] { new[] { i + "_Brunch", i + "_Foliage_mat1", i + "_Foliage_mat2", i + "_Trunk" } }, height = i == 8 ? 9f : 12f + i % 3, round = 0.4f, skins = scots, trunk = 0.2f, thin = two, ends = far });

        // Pine Tree [Game-ready] (Wenedi) - looks like an ordinary spruce.
        all.Add(new Plant { name = "Spruce_B", folder = "Trees/Spruce", source = X + "pine-tree-game-ready/source/Tree_test.fbx", height = 9f, round = 0.4f, trunk = 0.2f, ends = new[] { 0.12f, 0.015f }, thin = new[] { Thin(1f, 2, 1.35f, 1f) }, skins = new Dictionary<string, Skin> { { "M_TreeAtlas", new Skin("Spruce_B_needles") }, { "Trunk", new Skin("Spruce_B_bark") } } });

        // Fir tree (intice184), with its own lighter level.
        all.Add(new Plant { name = "Fir_A", folder = "Trees/Fir", source = X + "Fir/SM_Fir.fbx", lower = new[] { X + "Fir/SM_Fir_.fbx" }, height = 12f, under = 1.4f, round = 0.4f, trunk = 0.25f, thin = new[] { Thin(0.5f, 3, 1.6f, 0.6f, 2, 0.4f) }, ends = far, skins = new Dictionary<string, Skin> { { "M_Branch.007", new Skin("Fir_needles") }, { "M_Bark.007", new Skin("Fir_bark") } } });

        // Coniferous Forest Assets Pack (dariiiii): thick bark branches, lighter from the start.
        Dictionary<string, Skin> pack = new Dictionary<string, Skin>();
        foreach (string n in new[] { "", ".001", ".002", ".003" })
        {
            pack["BarkMat" + n] = new Skin("Forest_Pine_bark");
            pack["BranchMat" + n] = new Skin("Forest_Pine_needles");
        }
        MeshThinner.Level[] three = { Thin(1f, 1, 1f, 0.9f, 2, 0.4f), Thin(1f, 2, 1.35f, 0.7f, 2, 0.25f), Thin(1f, 3, 1.7f, 0.5f, 2, 0.15f) };
        const string C = X + "coniferous_forest_assets_pack/scene.gltf";
        all.Add(new Plant { name = "Forest_Pine", folder = "Trees/Forest_Pine", source = C, parts = new[] { Objects(7, 8) }, height = 15f, round = 0.4f, skins = pack, trunk = 0.3f, thin = three, light = 1, ends = far });
        all.Add(new Plant { name = "Fir_Forest", folder = "Trees/Fir", source = C, parts = new[] { Objects(4, 5) }, height = 14f, round = 0.4f, skins = pack, trunk = 0.3f, thin = three, light = 1, ends = far });
        all.Add(new Plant { name = "Fir_Noble", folder = "Trees/Fir", source = C, parts = new[] { Objects(10, 11) }, height = 7f, round = 0.4f, skins = pack, trunk = 0.2f, thin = three, light = 1, ends = far });
        all.Add(new Plant { name = "Fir_Sapling", folder = "Trees/Fir", source = C, parts = new[] { Objects(16, 17) }, height = 3f, round = 0.4f, skins = pack, trunk = 0.08f, thin = new[] { Thin(1f, 2, 1.35f, 0.3f, 2, 0.3f) }, ends = new[] { 0.15f, 0.015f } });
        all.Add(new Plant { name = "Fir_Shrub", folder = "Trees/Fir", source = C, parts = new[] { Objects(13, 14) }, height = 5f, round = 0.5f, skins = pack, thin = three, light = 1, ends = far, sight = 0.7f });
        all.Add(new Plant { name = "Dead_Tree_A", folder = "Trees/Dead_Trees", source = C, parts = new[] { Objects(21, 21) }, height = 13f, skins = pack, trunk = 0.3f, thin = new[] { Thin(1f, 1, 1f, 0.6f, 2, 0.4f) }, ends = new[] { 0.2f, 0.015f } });
        all.Add(new Plant { name = "Dead_Tree_B", folder = "Trees/Dead_Trees", source = C, parts = new[] { Objects(23, 23) }, height = 8.5f, skins = pack, trunk = 0.3f, ends = new[] { 0.015f } });
        all.Add(new Plant { name = "Dead_Log", folder = "Trees/Dead_Trees", source = C, parts = new[] { Objects(19, 19) }, skins = pack, solid = true, ends = new[] { 0.015f } });

        // Mid Poly Dead Pine Tree (sujirour).
        all.Add(new Plant { name = "Dead_Pine", folder = "Trees/Dead_Trees", source = X + "Dead_PineTree/Dead_PineTree.fbx", height = 12f, under = 0.8f, trunk = 0.2f, thin = new[] { Thin(1f, 1, 1f, 0.95f, 2, 0.45f), Thin(1f, 1, 1f, 0.85f, 2, 0.2f), Thin(1f, 1, 1f, 0.75f, 2, 0.12f) }, light = 1, ends = far, skins = new Dictionary<string, Skin> { { "Bark_Mat", new Skin("Dead_Pine_bark") } } });

        // Fir Douglas Pine (Varleyhal).
        all.Add(new Plant { name = "Fir_Douglas", folder = "Trees/Fir_Douglas", source = X + "fir-douglas-pine/source/fir-douglas3.fbx", height = 18f, round = 0.4f, trunk = 0.4f, thin = new[] { Thin(0.4f, 1, 1f, 0.8f, 2, 0.4f), Thin(0.15f, 2, 1.4f, 0.5f, 2, 0.3f) }, ends = far, skins = new Dictionary<string, Skin> { { "Bark", new Skin("Fir_Douglas_bark") }, { "branches", new Skin("Fir_Douglas_needles") } } });
    }

    // Folder of the plant in the project.
    private static string Home(string folder)
    {
        return folder.StartsWith("Trees/") ? Trees + folder.Substring(5) : Kit + "/" + folder;
    }

    // Where its meshes lie.
    private static string Meshes(string folder)
    {
        return (folder.StartsWith("Trees/") ? Home(folder) : Kit) + "/Meshes";
    }

    private static IEnumerable<string> TreeFolders()
    {
        return AssetDatabase.GetSubFolders(Trees).Where(f => AssetDatabase.IsValidFolder(f + "/Meshes"));
    }

    // ---------------------------------------------------------------
    // Textures and materials.
    // ---------------------------------------------------------------
    private static void Textures(string[] only)
    {
        string all = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "tex");
        Textures(only, all + "/plants", Kit);
        if (Directory.Exists(all + "/trees"))
            foreach (string tree in Directory.GetDirectories(all + "/trees").OrderBy(d => d))
                Textures(only, tree, Trees + "/" + Path.GetFileName(tree));
        AssetDatabase.SaveAssets();
        pictures.Clear();
    }

    private static void Textures(string[] only, string from, string home)
    {
        string to = home + "/Textures";
        string[] files = Directory.GetFiles(from, "*.png").Where(f => only == null || only.Contains(Path.GetFileNameWithoutExtension(f))).OrderBy(f => f).ToArray();
        if (files.Length == 0)
            return;
        Folder(to);
        Folder(home + "/Materials");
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
            t.wrapMode = bark || name == "Beech_leaf" || name == "Beech_twig" ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            t.SaveAndReimport();
        }
        foreach (string file in files.Where(f => !f.EndsWith("_normal.png")))
        {
            string name = Path.GetFileNameWithoutExtension(file), path = home + "/Materials/" + name + ".mat";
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
            if (name == "Bush_Broad")
            {
                // No relief picture: the sky lay on its big leaves as a milky film.
                m.SetFloat("_EnvironmentReflections", 0f);
                m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                m.SetFloat("_SpecularHighlights", 0f);
                m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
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
    }

    private static Material Mat(string name)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(Kit + "/Materials/" + name + ".mat");
        foreach (string f in AssetDatabase.GetSubFolders(Trees))
            if (m == null)
                m = AssetDatabase.LoadAssetAtPath<Material>(f + "/Materials/" + name + ".mat");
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
            if (f.sharedMesh == null || names != null && !names.Any(n => n[0] == '@' ? Under(f.transform, n.Substring(1)) : n == f.name))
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

    private static bool Under(Transform t, string name)
    {
        for (; t != null; t = t.parent)
            if (t.name == name)
                return true;
        return false;
    }

    // What is really seen: cards have empty margins, so the box of the mesh lies.
    private struct Seen
    {
        public Bounds box;                          // of the visible leaves and twigs
        public float dense;                         // under this height - 88% of the leaves
        public float across;                        // width that holds 90% of the leaves
        public Vector2 sides;                       // the same along x and along z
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
                picture.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(Mat(s.materials[k]).GetTexture("_BaseMap"))));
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
            seen.sides = new Vector2(wx, wz);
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
        // The crown, without the trunk under it.
        Shape crown = new Shape { v = s.v, parts = s.parts.Where((p, k) => Leafy(s.materials[k])).ToList() };
        if (crown.Triangles == 0)
            return;
        Bounds b = crown.Box();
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
        float per = s.Box().size.y > 5f ? 1f : 4f;
        Func<Vector3, Vector3Int> cell = p => Vector3Int.FloorToInt(p * per);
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

    // Trunk and branches far away: the thick ones stay where they are, small twigs go.
    // (MeshThinner takes short twigs for leaves: it threw trunks away and made the rest grow.)
    private static List<int> Wood(Vector3[] v, List<int> part, MeshThinner.Level level)
    {
        if (level.TwigShare <= 0f || part.Count == 0)
            return new List<int>();
        Dictionary<Vector3, int> place = new Dictionary<Vector3, int>();
        List<int> parent = new List<int>();
        Func<int, int> top = i => { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; };
        int[] at = new int[part.Count];
        for (int i = 0; i < part.Count; i++)
        {
            if (!place.TryGetValue(v[part[i]], out at[i]))
            {
                place[v[part[i]]] = at[i] = parent.Count;
                parent.Add(at[i]);
            }
            if (i % 3 > 0)
                parent[top(at[i])] = top(at[i - 1]);
        }
        Dictionary<int, List<int>> pieces = new Dictionary<int, List<int>>();
        for (int i = 0; i < part.Count; i++)
        {
            int r = top(at[i]);
            if (!pieces.TryGetValue(r, out List<int> list))
                pieces[r] = list = new List<int>();
            list.Add(part[i]);
        }
        Func<List<int>, float> area = p => { float sum = 0f; for (int i = 0; i < p.Count; i += 3) sum += Vector3.Cross(v[p[i + 1]] - v[p[i]], v[p[i + 2]] - v[p[i]]).magnitude; return sum; };
        float tall = part.Max(i => v[i].y), all = pieces.Values.Sum(area), got = 0f;
        List<int> kept = new List<int>();
        foreach (List<int> piece in pieces.Values.OrderByDescending(area))
        {
            if (got < all * level.TwigShare || piece.Min(i => v[i].y) < tall * 0.1f)
                kept.AddRange(piece);
            got += area(piece);
        }
        MeshThinner.Level only = new MeshThinner.Level { LeafRatio = level.TwigRatio, LeafMin = 6, TwigRatio = level.TwigRatio, TwigMin = 12, KeepEveryLeaf = 1, LeafGrow = 1f, TwigShare = 1f };
        return level.TwigRatio >= 1f ? kept : MeshThinner.Thin(v, kept.ToArray(), only, new Dictionary<int, Vector3>());
    }

    private static Shape Lighter(Shape s, MeshThinner.Level level)
    {
        Shape l = new Shape { v = new List<Vector3>(s.v), n = new List<Vector3>(s.n), t = new List<Vector4>(s.t), uv = new List<Vector2>(s.uv), materials = new List<string>(s.materials) };
        Dictionary<int, Vector3> moved = new Dictionary<int, Vector3>();
        Vector3[] all = s.v.ToArray();
        for (int k = 0; k < s.parts.Count; k++)
            // No twigs far away: a few long ones left alone stick out of the leaves.
            l.parts.Add(Leafy(s.materials[k]) ? MeshThinner.Thin(all, s.parts[k].ToArray(), level, moved) : Wood(all, s.parts[k], level));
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
        foreach (string home in new[] { Kit }.Concat(TreeFolders()))
        {
            string[] places = home == Kit ? Folders.Select(f => Kit + "/" + f).Where(AssetDatabase.IsValidFolder).ToArray() : new[] { home };
            HashSet<string> used = new HashSet<string>(places.SelectMany(f => Directory.GetFiles(f, "*.prefab"))
                .SelectMany(f => AssetDatabase.LoadAssetAtPath<GameObject>(f.Replace('\\', '/')).GetComponentsInChildren<MeshFilter>(true)).Where(m => m.sharedMesh != null).Select(m => m.sharedMesh.name));
            foreach (string file in Directory.GetFiles(home + "/Meshes", "*.asset"))
                if (!used.Contains(Path.GetFileNameWithoutExtension(file)))
                    AssetDatabase.DeleteAsset(file.Replace('\\', '/'));
        }
        if (AssetDatabase.IsValidFolder(Kit + "/4_Trees") && Directory.GetFiles(Kit + "/4_Trees", "*.prefab").Length == 0)
            AssetDatabase.DeleteAsset(Kit + "/4_Trees");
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
        Folder(Trees + "/Source");
        foreach (string f in AssetDatabase.GetSubFolders(Trees).Where(f => Path.GetFileName(f).StartsWith("Trees_")))
            say("moved " + Path.GetFileName(f) + " " + AssetDatabase.MoveAsset(f, Trees + "/Source/" + Path.GetFileName(f)));

        // "A material is using the texture as a normal map": pictures of relief that were imported as ordinary ones.
        int marked = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Kit + "/Source", Trees + "/Source" }))
            foreach (Material m in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(guid)).OfType<Material>())
            {
                Texture bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                TextureImporter t = bump != null ? AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(bump)) as TextureImporter : null;
                if (t == null || t.textureType == TextureImporterType.NormalMap)
                    continue;
                t.textureType = TextureImporterType.NormalMap;
                t.maxTextureSize = 1024;
                t.SaveAndReimport();
                marked++;
                say("normal map: " + bump.name);
            }
        say("normal maps marked: " + marked);
    }

    // ---------------------------------------------------------------
    // Presets. The size is set in metres: how high the plant stands
    // above the ground, the scale of every shape is counted from it.
    // ---------------------------------------------------------------
    private static string[] wanted;

    private static bool Skip(string path)
    {
        return wanted != null ? !wanted.Any(w => Path.GetFileName(path).StartsWith(w)) : File.Exists(path + ".asset");
    }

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
        Preset(B + "21_broad_tall", new[] { "Bush_Broad" }, 2.4f, 2.75f, 4.2f, 4f, 0.2f, trail);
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
        Preset(F + "2_hedge_tall", new[] { "Hedge_Wild" }, 2.2f, 2.6f, 3.4f, 5f, 0.05f, trail);
        Preset(F + "3_leaf_small_tall", new[] { "Leaf_Tree_Small" }, 2.3f, 2.75f, 3f, 5f, 0.05f, trail);
        Preset(F + "4_photo", new[] { "Bush_Photo_1", "Bush_Photo_2", "Bush_Photo_3", "Bush_Photo_4" }, 1.4f, 2.4f, 2f, 6f, 0.15f, trail);
        Preset(F + "5_spruce_sprout", new[] { "Spruce_Sprout_1", "Spruce_Sprout_2" }, 0.7f, 1.5f, 1f, 6f, 0.03f, trail);
        // Trees.
        string[] four = { "1", "2", "3", "4" };
        Preset(T + "1_leaf_green", four.Select(i => "Leaf_Tree_C" + i).ToArray(), 7f, 11f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "2_leaf_olive", four.Select(i => "Leaf_Tree_A" + i).ToArray(), 6.5f, 10f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "3_leaf_silver", four.Select(i => "Leaf_Tree_B" + i).ToArray(), 6.5f, 10f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "4_locust", new[] { "Locust_1", "Locust_2", "Locust_3" }, 6f, 9.5f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "5_spruce", new[] { "Spruce_A" }, 6f, 12f, 3.5f, 4f, 0.1f, trail, 0f);
        Preset(T + "6_spruce_dense", new[] { "Spruce_B" }, 5f, 11f, 3.5f, 4f, 0.1f, trail, 0f);
        Preset(T + "7_beech", new[] { "Beech_1", "Beech_2", "Beech_3" }, 9f, 14f, 5f, 2.5f, 0.15f, trail, 0f);
        Preset(T + "8_beech_slim", new[] { "Beech_Slim" }, 7f, 12f, 4f, 3f, 0.1f, trail, 0f);
        Preset(T + "9_oak", new[] { "Oak_Large", "Oak_Medium" }, 8f, 13f, 5.5f, 2f, 0.1f, trail, 0f);
        Preset(T + "10_oak_young", new[] { "Oak_Small" }, 3.5f, 6.5f, 3f, 3f, 0.08f, trail, 0f);
        Preset(T + "11_scots_pine", new[] { "1", "2", "3", "4", "5", "6", "7", "9" }.Select(i => "Scots_Pine_" + i).ToArray(), 10f, 16f, 3.8f, 4f, 0.1f, trail, 0f);
        Preset(T + "12_fir", new[] { "Fir_A" }, 7f, 14f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "13_fir_forest", new[] { "Fir_Forest" }, 10f, 16f, 4.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "14_fir_noble", new[] { "Fir_Noble" }, 4.5f, 8.5f, 3.5f, 3f, 0.1f, trail, 0f);
        Preset(T + "15_fir_young", new[] { "Fir_Sapling" }, 1.6f, 3.6f, 1.8f, 5f, 0.05f, trail, 0f);
        Preset(T + "16_forest_pine", new[] { "Forest_Pine" }, 11f, 17f, 5f, 2.5f, 0.1f, trail, 0f);
        Preset(T + "17_fir_douglas", new[] { "Fir_Douglas" }, 13f, 20f, 5f, 2.5f, 0.15f, trail, 0f);
        Preset(T + "18_dead_trees", new[] { "Dead_Tree_A", "Dead_Tree_B", "Dead_Pine", "Dead_Scots_Pine" }, 6f, 12f, 5f, 1.2f, 0.15f, trail, 0f);
        // Into the terrain as grass.
        Herb(G + "13Dandelion", "Dandelion_2", 0.68f, 1.36f, 0.6f, 0.7f, trail);         // 15-30 cm
        Herb(G + "14Plantain", "Plantain_1", 0.8f, 1.4f, 0.6f, 0.6f, trail);
        Herb(G + "15Grass_Lactuca", "Lactuca_1", 0.7f, 1.1f, 0.3f, 0.7f, trail);
        Herb(G + "16Grass_Fern_Big", "Fern_Big_1", 0.7f, 1.2f, 0.4f, 0.7f, trail);
        Herb(G + "17Grass_Tall", "Grass_Tall", 0.6f, 1f, 0.6f, 0.6f, trail);
        Herb(G + "18Grass_Red", "Grass_Red", 0.6f, 0.9f, 0.4f, 0.7f, trail);
        // To fill the ground between the plots: grows under the bushes too, only stones, trunks and the path stop it.
        Fill(G + "20Grass_A_Fill", G + "1Grass_A", 0.6f, 0.4f);
        Fill(G + "21Grass_D_Fill", G + "3Grass_D", 0.4f, 0.5f);
        Herb(G + "22Grass_Short", "Grass_Short", 0.8f, 1.3f, 1.4f, 0.35f, trail, true);
        Herb(G + "23Plant_Clover", "Plant_Clover", 0.7f, 1.2f, 1.2f, 0.6f, trail, true);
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
        if (Skip(path))
            return;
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

    // The same grass as in another preset, but bushes do not stop it.
    private static void Fill(string path, string like, float density, float patches)
    {
        if (Skip(path))
            return;
        if (AssetDatabase.LoadAssetAtPath<ScatterDetailPreset>(path + ".asset") == null)
            AssetDatabase.CopyAsset(like + ".asset", path + ".asset");
        ScatterDetailPreset p = AssetDatabase.LoadAssetAtPath<ScatterDetailPreset>(path + ".asset");
        p.density = density;
        p.patchiness = patches;
        p.obstacleLayers = ~(1 << LayerMask.NameToLayer("Foliage"));
        p.edgeFade = 0f;                            // two fading edges side by side make a bare line
        EditorUtility.SetDirty(p);
        say("grass " + path.Replace("Assets/Scripts/Scatter/", "") + " | like " + like.Split('/').Last());
    }

    private static void Herb(string path, string plant, float low, float high, float density, float patches, TerrainLayer trail, bool underBushes = false)
    {
        if (Skip(path))
            return;
        ScatterDetailPreset p = Asset<ScatterDetailPreset>(path + ".asset");
        p.items = new List<ScatterDetailItem> { new ScatterDetailItem { prefab = Prefab(plant), sizeFromPreset = true, scaleRange = new Vector2(low, high) } };
        p.density = density;
        p.patchiness = patches;
        p.avoidPathLayer = true;
        p.pathLayer = trail;
        if (underBushes)
        {
            p.obstacleLayers = ~(1 << LayerMask.NameToLayer("Foliage"));
            p.edgeFade = 0f;
        }
        EditorUtility.SetDirty(p);
        say("grass " + path.Replace("Assets/Scripts/Scatter/", "") + " | " + plant);
    }

    // How much of every cell of the terrain is under grass: Hut/map/grass.txt (cells and kinds) and grass.bin.
    //   plant_grass at=x,z | from=x,z | size=m
    private static void GrassMap(Dictionary<string, string> a)
    {
        float[] from = a["from"].Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
        float size = float.Parse(a["size"], CultureInfo.InvariantCulture);
        Terrain ground = Terrain.activeTerrains.First(t => from[0] >= t.GetPosition().x && from[0] < t.GetPosition().x + t.terrainData.size.x && from[1] >= t.GetPosition().z && from[1] < t.GetPosition().z + t.terrainData.size.z);
        TerrainData d = ground.terrainData;
        float cell = d.size.x / d.detailWidth;
        int x0 = Mathf.FloorToInt((from[0] - ground.GetPosition().x) / cell), z0 = Mathf.FloorToInt((from[1] - ground.GetPosition().z) / cell), n = Mathf.CeilToInt(size / cell);
        string folder = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "map");
        DetailPrototype[] kinds = d.detailPrototypes;
        List<string> lines = new List<string> { string.Format(CultureInfo.InvariantCulture, "cells {0:0.###} {1:0.###} {2:0.#####} {3}", ground.GetPosition().x + x0 * cell, ground.GetPosition().z + z0 * cell, cell, n) };
        List<byte> bytes = new List<byte>();
        for (int k = 0; k < kinds.Length; k++)
        {
            int[,] have = d.GetDetailLayer(x0, z0, n, n, k);
            int total = 0;
            foreach (int v in have)
                total += v;
            if (total == 0)
                continue;
            lines.Add(string.Format(CultureInfo.InvariantCulture, "kind {0} {1} {2:0.##} {3:0.##} {4}", k, kinds[k].prototype != null ? kinds[k].prototype.name.Replace(' ', '_') : "-", kinds[k].minHeight, kinds[k].maxHeight, total));
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    bytes.Add((byte)Mathf.Min(255, have[z, x]));
        }
        File.WriteAllLines(Path.Combine(folder, "grass.txt"), lines);
        File.WriteAllBytes(Path.Combine(folder, "grass.bin"), bytes.ToArray());
        say("grass: " + (lines.Count - 1) + " kinds, " + n + "x" + n + " cells of " + cell.ToString("0.00", CultureInfo.InvariantCulture) + " m");
    }

    private static void ThinGrass(Dictionary<string, string> a)
    {
        float by = float.Parse(a["by"], CultureInfo.InvariantCulture);
        foreach (Terrain ground in Terrain.activeTerrains)
        {
            TerrainData d = ground.terrainData;
            for (int k = 0; k < d.detailPrototypes.Length; k++)
            {
                GameObject kind = d.detailPrototypes[k].prototype;
                if (kind == null || kind.name != a["kind"])
                    continue;
                int[,] have = d.GetDetailLayer(0, 0, d.detailWidth, d.detailHeight, k);
                long before = 0, after = 0;
                System.Random dice = new System.Random(77);
                for (int z = 0; z < d.detailHeight; z++)
                    for (int x = 0; x < d.detailWidth; x++)
                        if (have[z, x] > 0)
                        {
                            before += have[z, x];
                            float want = have[z, x] * by;
                            have[z, x] = (int)want + (dice.NextDouble() < want - (int)want ? 1 : 0);
                            after += have[z, x];
                        }
                if (before == 0)
                    continue;
                Undo.RegisterCompleteObjectUndo(d, "Less grass");
                d.SetDetailLayer(0, 0, k, have);
                EditorUtility.SetDirty(d);
                say("   " + ground.name + " " + kind.name + ": " + before + " -> " + after);
            }
        }
        AssetDatabase.SaveAssets();
    }

    private static void GrassCost(Dictionary<string, string> a)
    {
        foreach (string place in a["at"].Split(';'))
        {
            float[] at = place.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            Terrain ground = Terrain.activeTerrains.First(t => at[0] >= t.GetPosition().x && at[0] < t.GetPosition().x + t.terrainData.size.x && at[1] >= t.GetPosition().z && at[1] < t.GetPosition().z + t.terrainData.size.z);
            TerrainData d = ground.terrainData;
            float reach = a.ContainsKey("r") ? float.Parse(a["r"], CultureInfo.InvariantCulture) : ground.detailObjectDistance;
            int patches = d.detailPatchCount;
            float patch = d.size.x / patches;
            Vector2 here = new Vector2(at[0] - ground.GetPosition().x, at[1] - ground.GetPosition().z);
            List<string> lines = new List<string>();
            List<double> cost = new List<double>();
            double all = 0;
            for (int k = 0; k < d.detailPrototypes.Length; k++)
            {
                DetailPrototype kind = d.detailPrototypes[k];
                MeshFilter f = kind.prototype != null ? kind.prototype.GetComponentInChildren<MeshFilter>() : null;
                if (f == null || f.sharedMesh == null)
                    continue;
                int n = 0;
                for (int x = Mathf.Max(0, (int)((here.x - reach) / patch)); x <= Mathf.Min(patches - 1, (int)((here.x + reach) / patch)); x++)
                    for (int z = Mathf.Max(0, (int)((here.y - reach) / patch)); z <= Mathf.Min(patches - 1, (int)((here.y + reach) / patch)); z++)
                        foreach (DetailInstanceTransform t in d.ComputeDetailInstanceTransforms(x, z, k, ground.detailObjectDensity, out Bounds _))
                            if ((new Vector2(t.posX, t.posZ) - here).sqrMagnitude < reach * reach)
                                n++;
                if (n == 0)
                    continue;
                int one = 0;
                for (int s = 0; s < f.sharedMesh.subMeshCount; s++)
                    one += (int)f.sharedMesh.GetIndexCount(s) / 3;
                double tris = (double)n * one;
                all += tris;
                cost.Add(tris);
                lines.Add("      " + kind.prototype.name + ": " + n + " x " + one + " = " + (tris / 1000).ToString("0", CultureInfo.InvariantCulture) + " k");
            }
            say("   " + place.Trim() + " | " + ground.name + " | grass up to " + reach + " m: " + (all / 1000000).ToString("0.00", CultureInfo.InvariantCulture) + " million triangles all round");
            foreach (string line in lines.Select((t, i) => new { t, c = cost[i] }).OrderByDescending(t => t.c).Take(9).Select(t => t.t))
                say(line);
        }
    }

    // A flower that is too tall everywhere: in the group prefabs, in the open scene and as grass.
    //   plant_low name=Dandelion_02 | low=0.13 | high=0.2 | presets=6Grass_flover
    private static void Low(Dictionary<string, string> a)
    {
        string name = a["name"];
        float low = float.Parse(a["low"], CultureInfo.InvariantCulture), high = float.Parse(a["high"], CultureInfo.InvariantCulture);
        string source = AssetDatabase.FindAssets(name + " t:Prefab").Select(AssetDatabase.GUIDToAssetPath).First(p => Path.GetFileNameWithoutExtension(p) == name && !p.Contains("Scatter_Copies"));
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source);
        float tall = Tall(prefab.transform) / Mathf.Max(0.0001f, prefab.transform.localScale.y);          // metres at the scale 1
        say("low " + source + " | " + tall.ToString("0.00", CultureInfo.InvariantCulture) + " m at the scale 1");
        System.Random dice = new System.Random(name.GetHashCode());
        Func<Transform, bool> shrink = t =>
        {
            float now = Tall(t);
            if (now <= high * 1.03f)
                return false;
            t.localScale *= Mathf.Lerp(low, high, (float)dice.NextDouble()) / now;
            return true;
        };
        Func<GameObject, IEnumerable<Transform>> mine = root => root.GetComponentsInChildren<Transform>(true).Where(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) == source);

        // The groups first: their copies in the scene follow.
        int groups = 0, inGroups = 0, inScene = 0;
        string keep = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "backup", DateTime.Now.ToString("yyyy-MM-dd"), "groups");
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/BaseFolder/Group" }).Select(AssetDatabase.GUIDToAssetPath))
        {
            if (!AssetDatabase.GetDependencies(path, false).Contains(source))
                continue;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            int n = 0;
            foreach (Transform t in mine(root).ToArray())
                if (shrink(t))
                    n++;
            if (n > 0)
            {
                Directory.CreateDirectory(keep);
                string copy = Path.Combine(keep, Path.GetFileName(path));
                if (!File.Exists(copy))
                    File.Copy(path, copy);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                groups++;
                inGroups += n;
            }
            PrefabUtility.UnloadPrefabContents(root);
        }
        for (int i = 0; i < SceneManager.sceneCount; i++)
            foreach (GameObject root in SceneManager.GetSceneAt(i).GetRootGameObjects())
                foreach (Transform t in mine(root).ToArray())
                {
                    Undo.RecordObject(t, "Low flowers");
                    if (!shrink(t))
                        continue;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                    EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
                    inScene++;
                }
        say("   in " + groups + " group prefabs: " + inGroups + " | in the scene besides them: " + inScene);

        // As grass: the presets and what already grows (the copies of Scatter and the brush).
        Vector2 size = new Vector2(low, high) / tall;
        foreach (string preset in a.ContainsKey("presets") ? a["presets"].Split(';') : new string[0])
        {
            ScatterDetailPreset p = AssetDatabase.LoadAssetAtPath<ScatterDetailPreset>("Assets/Scripts/Scatter/Grass_Presset/" + preset.Trim() + ".asset");
            foreach (ScatterDetailItem item in p.items)
                if (item.prefab == prefab)
                {
                    say("   preset " + preset.Trim() + ": " + item.scaleRange.ToString("F2") + " -> " + size.ToString("F2"));
                    item.scaleRange = size;
                }
            EditorUtility.SetDirty(p);
        }
        AssetDatabase.SaveAssets();
        foreach (Terrain ground in Terrain.activeTerrains)
        {
            DetailPrototype[] kinds = ground.terrainData.detailPrototypes;
            bool changed = false;
            foreach (DetailPrototype d in kinds)
                if (d.prototype != null && (d.prototype.name == "SC_" + name || d.prototype == prefab))
                {
                    say("   " + ground.name + " " + d.prototype.name + ": " + d.minHeight + "-" + d.maxHeight + " -> " + size.ToString("F2"));
                    d.minHeight = d.minWidth = size.x;
                    d.maxHeight = d.maxWidth = size.y;
                    changed = true;
                }
            if (changed)
            {
                ground.terrainData.detailPrototypes = kinds;
                EditorUtility.SetDirty(ground.terrainData);
            }
        }
        AssetDatabase.SaveAssets();
    }

    // Not all flowers of one height: a part of the small ones becomes taller.
    private static void Vary(Dictionary<string, string> a)
    {
        Func<string, float> number = k => float.Parse(a[k], CultureInfo.InvariantCulture);
        string name = a["name"], source = AssetDatabase.FindAssets(name + " t:Prefab").Select(AssetDatabase.GUIDToAssetPath).First(p => Path.GetFileNameWithoutExtension(p) == name && !p.Contains("Scatter_Copies"));
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source);
        float tall = Tall(prefab.transform) / Mathf.Max(0.0001f, prefab.transform.localScale.y);
        System.Random dice = new System.Random(name.Length * 7 + 1);
        int n = 0, all = 0;
        for (int i = 0; i < SceneManager.sceneCount; i++)
            foreach (GameObject root in SceneManager.GetSceneAt(i).GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true).Where(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) == source).ToArray())
                {
                    all++;
                    if (Tall(t) > number("below") || dice.NextDouble() > number("part"))
                        continue;
                    Undo.RecordObject(t, "Flowers");
                    t.localScale *= number("by");
                    PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                    EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
                    n++;
                }
        Vector2 size = new Vector2(number("low"), number("high")) / tall;
        foreach (string preset in a["presets"].Split(';'))
        {
            ScatterDetailPreset p = AssetDatabase.LoadAssetAtPath<ScatterDetailPreset>("Assets/Scripts/Scatter/Grass_Presset/" + preset.Trim() + ".asset");
            foreach (ScatterDetailItem item in p.items)
                if (item.prefab == prefab)
                    item.scaleRange = size;
            EditorUtility.SetDirty(p);
        }
        foreach (Terrain ground in Terrain.activeTerrains)
        {
            DetailPrototype[] kinds = ground.terrainData.detailPrototypes;
            bool changed = false;
            foreach (DetailPrototype d in kinds)
                if (d.prototype != null && (d.prototype.name == "SC_" + name || d.prototype == prefab))
                {
                    say("   " + ground.name + " " + d.prototype.name + ": " + d.minHeight + "-" + d.maxHeight + " -> " + size.ToString("F2") + " | spread " + d.noiseSpread);
                    d.minHeight = d.minWidth = size.x;
                    d.maxHeight = d.maxWidth = size.y;
                    changed = true;
                }
            if (changed)
            {
                ground.terrainData.detailPrototypes = kinds;
                EditorUtility.SetDirty(ground.terrainData);
            }
        }
        AssetDatabase.SaveAssets();
        say("vary " + name + " | " + tall.ToString("0.00", CultureInfo.InvariantCulture) + " m at the scale 1 | taller now " + n + " of " + all);
    }

    private static float Tall(Transform t)
    {
        Renderer[] all = t.GetComponentsInChildren<Renderer>(true);
        if (all.Length == 0)
            return 0f;
        // The box of the mesh in the world: the renderer's own box needs a frame.
        float low = float.MaxValue, high = float.MinValue;
        foreach (MeshFilter f in t.GetComponentsInChildren<MeshFilter>(true))
            if (f.sharedMesh != null)
                for (int i = 0; i < 8; i++)
                {
                    Bounds b = f.sharedMesh.bounds;
                    float y = f.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))).y;
                    low = Mathf.Min(low, y);
                    high = Mathf.Max(high, y);
                }
        return high < low ? 0f : high - low;
    }

    private static string Where(string name)
    {
        foreach (string f in Folders.Select(f => Kit + "/" + f).Concat(TreeFolders()))
            if (File.Exists(f + "/" + name + ".prefab"))
                return f + "/" + name + ".prefab";
        return null;
    }

    private static GameObject Download(string source)
    {
        string path = source.StartsWith("Flora/") ? Base + source : Kit + "/" + source;
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null)
            asset = AssetDatabase.LoadAssetAtPath<GameObject>(path.Replace("Source/", ""));
        if (asset == null)
            throw new Exception("no model " + source);
        return asset;
    }

    private static void Build(Plant plant)
    {
        HashSet<string> strange = new HashSet<string>();
        List<Shape> levels = new List<Shape>();
        foreach (string file in new[] { plant.source }.Concat(plant.lower ?? new string[0]))
        {
            GameObject model = Object.Instantiate(Download(file));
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
        }
        if (levels[0].Triangles == 0)
            throw new Exception("nothing found");

        // Every level stands on the ground with its foot in the middle.
        Seen real = Look(levels[0]);
        Vector3 middle = Vector3.zero;
        float size = plant.height > 0f ? (plant.height + plant.under) / real.box.size.y : 1f;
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
                s.v[i] = (s.v[i] - foot) * size - Vector3.up * plant.under;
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

        string home = Home(plant.folder), meshes = Meshes(plant.folder);
        Folder(meshes);
        string old = Where(plant.name) ?? (plant.was != null ? Where(plant.was) : null);
        Folder(home);
        string path = home + "/" + plant.name + ".prefab";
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
                part.AddComponent<MeshFilter>().sharedMesh = Save(levels[i], meshes + "/" + plant.name + "_LOD" + i + ".asset", real.box);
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
                float high = real.dense * 1.04f;
                if (Mathf.Max(real.sides.x, real.sides.y) > Mathf.Min(real.sides.x, real.sides.y) * 1.5f)
                {
                    // A long bush: a round trigger would leave its ends to be seen through.
                    BoxCollider c = root.AddComponent<BoxCollider>();
                    c.isTrigger = true;
                    c.size = new Vector3(real.sides.x, high, real.sides.y);
                    c.center = new Vector3(box.center.x, high * 0.5f, box.center.z);
                }
                else
                {
                    CapsuleCollider c = root.AddComponent<CapsuleCollider>();
                    c.isTrigger = true;
                    c.height = high;
                    c.radius = Mathf.Min(real.across * 0.5f, high * 0.5f);
                    c.center = new Vector3(box.center.x, high * 0.5f, box.center.z);
                }
                BushProfile profile = root.AddComponent<BushProfile>();
                profile.sightBlock = plant.sight;
            }
            if (plant.trunk > 0f)
            {
                CapsuleCollider c = root.AddComponent<CapsuleCollider>();
                c.radius = Thick(levels[0], plant.trunk);
                c.height = Mathf.Min(box.size.y * 0.6f, 4f);
                c.center = new Vector3(0f, c.height * 0.5f, 0f);
            }
            if (plant.solid)
                root.AddComponent<MeshCollider>().sharedMesh = made[made.Count - 1].GetComponent<MeshFilter>().sharedMesh;
            PrefabUtility.SaveAsPrefabAsset(root, path);
            say("plant " + plant.folder + "/" + plant.name + " | " + N(box.size.x) + "x" + N(box.size.y) + "x" + N(box.size.z) + " m, dense to " + N(real.dense) + ", across " + N(real.across) + " | triangles " + string.Join("/", levels.Select(l => l.Triangles)) + " | materials " + levels[0].materials.Count + (strange.Count > 0 ? " | ! " + string.Join(", ", strange) : ""));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // Thickness of the trunk at the height of a man's chest.
    private static float Thick(Shape s, float usual)
    {
        List<float> r = new List<float>();
        for (int k = 0; k < s.parts.Count; k++)
            if (!Leafy(s.materials[k]))
                foreach (int i in s.parts[k])
                    if (s.v[i].y > 0.3f && s.v[i].y < 2f)
                        r.Add(new Vector2(s.v[i].x, s.v[i].z).magnitude);
        if (r.Count < 9)
            return usual;
        r.Sort();
        return Mathf.Clamp(r[r.Count / 3], usual * 0.6f, usual * 2f);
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
