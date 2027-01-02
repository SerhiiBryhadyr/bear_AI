using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// =====================================================================
// PropKit (30.12) - downloaded models become light prefabs of the game.
// Editor only. Commands come through HutInteriorBuilder.
//
// WHY. Every download has its own scale, pivot, shader and no LODs. Here a model goes out as
// numbers (prop_dump), a script outside Unity makes the real size, LODs and pictures, and
// prop_make puts it together: textures, URP Lit materials, meshes, LODGroup, colliders, prefab.
//
//   prop_dump  asset=<path in BaseFolder> name=      -> Hut/props/<name>.dump (reads only)
//   prop_make  file=<name>.prop                      -> a prefab, see Make() for the lines of the file
//   prop_put   prefab= under= name= at=x,z [y=] turn= [scale=] [sink=] [lean=x,z] [solid=1]   puts it on the ground, one Undo step
//   prop_away  name=/Root/Child                      takes an object of the scene away (Undo)
//   prop_off   name=/Root/Child at=x,z [r=3] [on=1]         switches an object off (it stays in the scene); at - which one, if the names repeat (Undo)
//   prop_nobox asset=<Assets/...prefab>               takes the common solid box off the root of a group prefab, if its parts have colliders of their own
//   prop_pink  [in=<Assets/...folder>] [mesh=<name> fix=<Assets/...mat>]   lists pink parts (no material or a shader that URP does not draw) of the prefabs of a folder and of the open scene; fix - gives that mesh this material in the prefabs
//   prop_clear match=<start of a name> under=<start of a path> in=x,z;x,z;x,z... file=<list>   deletes such objects inside a polygon and writes them down (Undo)
//   prop_clear back=<list>                           puts them back where they stood
//   prop_tint  asset=<Assets/...prefab> to=<Assets/...prefab> tint=r,g,b    a copy of a prefab with materials of its own, darker or warmer; the old one stays as it is
//   prop_remesh prefab=<Assets/...prefab> part=<child> mesh=<bin> cap=<bin> mat=<Assets/...mat>   the same part with a mended mesh; cap - the closed ends with a material of their own
//   prop_move  from= to=                             moves an asset or a folder, its links stay
//   prop_info  name=/Root/Child                      where it stands, what is in it (reads only)
//   prop_prefab name=/Root/Child to=<Assets/...prefab>   saves a group of the scene as one prefab, its pivot on the ground
//   prop_lay   name=/Root match=<part of a name> file=   the meshes of the children as they stand in the scene (reads only)
//   prop_fold  name=/Root match=<part of a name> into=<folder object> [off=1]   puts the children together, switched off (Undo)
//   prop_trash asset=<Assets/...>                    to the Trash of the Mac, only if no scene and no prefab needs it
//   prop_trees at=x,z r= [away=<list file>]          Paint Trees around a point; away - takes them out and writes them down
//   prop_trees back=<list file>                      puts them back
//   prop_reach from=x,z corner=x,z size= [r=0.4] [tall=1.9] [step=0.25]   where a person can walk to from a point -> Hut/map/reach.bin
//   prop_far   asset=<Assets/...prefab> [to=<Assets/...prefab>] gone=0.0015 [shadow=0]   how small a thing gets on the screen before it is gone; to - in a copy, the old prefab stays
//   prop_swap  under=/Root/Child from=<name> to=<Assets/...prefab>   other prefab in the same places, same turn and size (Undo)
//   prop_fetch in=<Assets/...folder> name=       what lies in the folder of a download; its pictures and license.txt go to Hut/props/<name> (reads only)
//   prop_gpu   at=x,z r=8                            materials around a point: shader, GPU instancing, how many objects wear them, will the SRP Batcher take them (reads only)
//   prop_gpu   mats=<Assets/...mat>;... instancing=0|1     GPU instancing of these materials on or off
//   prop_lit   mats=<Assets/...mat>;... [look=1]     a plant with the SpeedTree shader gets URP Lit in the same material file (the old file goes to Hut/backup/mats); look=1 - only its numbers
//   prop_lit   mats=<Assets/...mat>;... back=1       the old file comes back
//   prop_cube  to=<Assets/...asset> at=x,y,z [size=128] [hide=/Path;/Path]   a cube picture of the place for water (the light of the open scene)
//   prop_photo name= at=x,y,z look=x,y,z [fov=] [w=] [h=]
// =====================================================================
public static class PropKit
{
    private static Action<string> say;
    private static string Exchange => Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut");
    private static string Props => Path.Combine(Exchange, "props");

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "prop_dump": Dump(a); return true;
            case "prop_make": Make(a); return true;
            case "prop_put": Put(a); return true;
            case "prop_away": Away(a); return true;
            case "prop_off": Off(a); return true;
            case "prop_nobox": NoBox(a); return true;
            case "prop_pink": Pink(a); return true;
            case "prop_clear": Clear(a); return true;
            case "prop_tint": Tint(a); return true;
            case "prop_remesh": Remesh(a); return true;
            case "prop_move": Move(a); return true;
            case "prop_info": Info(a); return true;
            case "prop_photo": Photo(a); return true;
            case "prop_prefab": Save(a); return true;
            case "prop_lay": Lay(a); return true;
            case "prop_fold": Fold(a); return true;
            case "prop_trash": Trash(a); return true;
            case "prop_trees": Trees(a); return true;
            case "prop_reach": Reach(a); return true;
            case "prop_far": Far(a); return true;
            case "prop_swap": Swap(a); return true;
            case "prop_fetch": Fetch(a); return true;
            case "prop_gpu": Gpu(a); return true;
            case "prop_lit": ToLit(a); return true;
            case "prop_solid": Solid(a); return true;
            case "prop_size": Size(a); return true;
            case "prop_cube": Cube(a); return true;
            case "scene_save": SaveScene(); return true;
        }
        return false;
    }

    private static float[] Numbers(string text)
    {
        return text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
    }

    private static string N(float v)
    {
        return v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------
    // The model as numbers: "p part|submesh|material", then its points and triangles.
    // ---------------------------------------------------------------
    private static void Dump(Dictionary<string, string> a)
    {
        GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/BaseFolder/" + a["asset"]);
        if (go == null)
            throw new Exception("no model " + a["asset"]);
        Directory.CreateDirectory(Props);
        using (StreamWriter o = new StreamWriter(Path.Combine(Props, a["name"] + ".dump")))
            foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh m = f.sharedMesh;
                Renderer r = f.GetComponent<Renderer>();
                if (m == null || r == null)
                    continue;
                Matrix4x4 to = f.transform.localToWorldMatrix;
                Vector3[] v = m.vertices, n = m.normals;
                Vector2[] uv = m.uv;
                Matrix4x4 turn = to.inverse.transpose;
                bool mirrored = to.determinant < 0f;
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    Material mat = s < r.sharedMaterials.Length ? r.sharedMaterials[s] : null;
                    o.WriteLine("p " + f.name + "|" + s + "|" + (mat != null ? mat.name : "-"));
                    int[] tri = m.GetTriangles(s);
                    Dictionary<int, int> mine = new Dictionary<int, int>();
                    foreach (int i in tri)
                        if (!mine.ContainsKey(i))
                        {
                            mine[i] = mine.Count;
                            Vector3 p = to.MultiplyPoint3x4(v[i]), q = n.Length > 0 ? turn.MultiplyVector(n[i]).normalized : Vector3.up;
                            Vector2 t = uv.Length > 0 ? uv[i] : Vector2.zero;
                            o.WriteLine("v " + string.Join(" ", new[] { p.x, p.y, p.z, q.x, q.y, q.z, t.x, t.y }.Select(e => e.ToString("0.######", CultureInfo.InvariantCulture))));
                        }
                    for (int i = 0; i < tri.Length; i += 3)
                        o.WriteLine("t " + mine[tri[i]] + " " + mine[tri[i + (mirrored ? 2 : 1)]] + " " + mine[tri[i + (mirrored ? 1 : 2)]]);
                    say("part " + f.name + " " + s + ": points " + mine.Count + ", triangles " + tri.Length / 3 + ", material " + (mat != null ? mat.name : "-"));
                }
            }
    }

    // ---------------------------------------------------------------
    // Lines of a .prop file (arguments are key=value, pictures and meshes lie in Hut/props):
    //   folder <Assets/...>
    //   tex  <file> size= kind=colour|normal|mask [flip=1] [cut=1]     flip - a DirectX normal map
    //   mat  <name> base= [normal=] [mask=] [bump=] [tint=r,g,b[,a]] [smooth=] [metal=] [clip=] [two=1] [glass=1] [matte=1]
    //   use  <name> path=<Assets/...mat>       a material that is there already
    //   shade <name> shader=<Shader/Name> _Prop=<number | r,g,b | tex file>...      a material with another shader (the name of the shader without spaces: _ for a space)
    //   lod  <screen height>        the meshes after it belong to this level
    //   mesh <file> mat=
    //   box  x,y,z,sx,sy,sz [turn=y]      solid=<mesh file>     capsule x,y,z,radius,height
    //   gone <screen height>        when the last level is not drawn any more
    //   fade <0..1>                 levels change smoothly: which part of a level the change takes
    //   slot <name> x,y,z,width,height [turn=y]      an empty child: the place for a map or a text
    // ---------------------------------------------------------------
    private static void Make(Dictionary<string, string> a)
    {
        string folder = null, name = Path.GetFileNameWithoutExtension(a["file"]);
        Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();
        Dictionary<string, Material> materials = new Dictionary<string, Material>();
        List<float> heights = new List<float>();
        List<List<Renderer>> levels = new List<List<Renderer>>();
        List<string> report = new List<string>();
        float gone = 0.012f;
        float fade = 0f;
        GameObject root = new GameObject(name);
        try
        {
            foreach (string line in File.ReadAllLines(Path.Combine(Props, a["file"])))
            {
                string[] w = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 0 || w[0].StartsWith("#"))
                    continue;
                Dictionary<string, string> k = w.Skip(1).Where(x => x.Contains("=")).ToDictionary(x => x.Substring(0, x.IndexOf('=')), x => x.Substring(x.IndexOf('=') + 1));
                switch (w[0])
                {
                    case "folder":
                        folder = line.Substring(7).Trim();
                        foreach (string f in new[] { folder, folder + "/Textures", folder + "/Materials", folder + "/Meshes" })
                            Folder(f);
                        break;
                    case "tex": pictures[w[1]] = Picture(folder, w[1], k); break;
                    case "slot":
                    {
                        // slot <name> x,y,z,width,height turn=     an empty child: later a map or a text of this size goes there
                        float[] e = Numbers(w[2]);
                        Transform slot = new GameObject(w[1]).transform;
                        slot.SetParent(root.transform, false);
                        slot.localPosition = new Vector3(e[0], e[1], e[2]);
                        slot.localRotation = Quaternion.Euler(0f, k.ContainsKey("turn") ? Numbers(k["turn"])[0] : 0f, 0f);
                        slot.localScale = new Vector3(e[3], e[4], 1f);
                        break;
                    }
                    case "mat": materials[w[1]] = Paint(folder, w[1], k, pictures); break;
                    case "shade": materials[w[1]] = Shade(folder, w[1], k, pictures); break;
                    case "use": materials[w[1]] = AssetDatabase.LoadAssetAtPath<Material>(k["path"]); break;
                    case "lod": heights.Add(Numbers(w[1])[0]); levels.Add(new List<Renderer>()); break;
                    case "gone": gone = Numbers(w[1])[0]; break;
                    case "fade": fade = Numbers(w[1])[0]; break;
                    case "mesh":
                    {
                        GameObject part = new GameObject("LOD" + (levels.Count - 1) + "_" + k["mat"]);
                        part.transform.SetParent(root.transform, false);
                        Mesh m = Shape(folder, w[1]);
                        part.AddComponent<MeshFilter>().sharedMesh = m;
                        MeshRenderer r = part.AddComponent<MeshRenderer>();
                        r.sharedMaterial = materials[k["mat"]];
                        levels[levels.Count - 1].Add(r);
                        report.Add("LOD" + (levels.Count - 1) + " " + m.triangles.Length / 3);
                        break;
                    }
                    case "solid": root.AddComponent<MeshCollider>().sharedMesh = Shape(folder, w[1]); break;
                    case "box":
                    {
                        float[] e = Numbers(w[1]);
                        GameObject at = root;
                        if (k.ContainsKey("turn"))
                        {
                            at = new GameObject("Collider");
                            at.transform.SetParent(root.transform, false);
                            at.transform.localPosition = new Vector3(e[0], e[1], e[2]);
                            at.transform.localRotation = Quaternion.Euler(0f, Numbers(k["turn"])[0], 0f);
                            e[0] = e[1] = e[2] = 0f;
                        }
                        BoxCollider b = at.AddComponent<BoxCollider>();
                        b.center = new Vector3(e[0], e[1], e[2]);
                        b.size = new Vector3(e[3], e[4], e[5]);
                        break;
                    }
                }
            }
            LODGroup group = root.AddComponent<LODGroup>();
            LOD[] lods = new LOD[levels.Count];
            for (int i = 0; i < lods.Length; i++)
                lods[i] = new LOD(i + 1 < lods.Length ? heights[i + 1] : gone, levels[i].ToArray()) { fadeTransitionWidth = fade };
            if (fade > 0f)
                group.fadeMode = LODFadeMode.CrossFade;         // one level melts into the next one
            group.SetLODs(lods);
            group.RecalculateBounds();
            string path = folder + "/" + name + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Bounds size = levels[0][0].bounds;
            foreach (Renderer r in levels[0])
                size.Encapsulate(r.bounds);
            say("prefab " + path + ": " + size.size.ToString("F2") + " m, " + string.Join(", ", report) + ", colliders " + root.GetComponentsInChildren<Collider>().Length);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
    }

    private static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;
        string up = Path.GetDirectoryName(path).Replace('\\', '/');
        Folder(up);
        AssetDatabase.CreateFolder(up, Path.GetFileName(path));
    }

    private static Texture2D Picture(string folder, string file, Dictionary<string, string> k)
    {
        string path = folder + "/Textures/" + file;
        File.Copy(Path.Combine(Props, file), path, true);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        TextureImporter i = (TextureImporter)AssetImporter.GetAtPath(path);
        string kind = k["kind"];
        i.textureType = kind == "normal" ? TextureImporterType.NormalMap : TextureImporterType.Default;
        i.sRGBTexture = kind == "colour";
        i.flipGreenChannel = k.ContainsKey("flip");
        i.maxTextureSize = int.Parse(k["size"]);
        i.alphaIsTransparency = k.ContainsKey("cut");
        i.mipMapsPreserveCoverage = k.ContainsKey("cut");
        i.anisoLevel = 4;
        i.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Material Paint(string folder, string name, Dictionary<string, string> k, Dictionary<string, Texture2D> pictures)
    {
        string path = folder + "/Materials/" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool made = m == null;
        if (made)
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        if (k.ContainsKey("base"))
            m.SetTexture("_BaseMap", pictures[k["base"]]);
        float[] c = k.ContainsKey("tint") ? Numbers(k["tint"]) : new[] { 1f, 1f, 1f };
        m.SetColor("_BaseColor", new Color(c[0], c[1], c[2], c.Length > 3 ? c[3] : 1f));
        if (k.ContainsKey("normal"))
        {
            m.SetTexture("_BumpMap", pictures[k["normal"]]);
            m.SetFloat("_BumpScale", k.ContainsKey("bump") ? Numbers(k["bump"])[0] : 1f);
            m.EnableKeyword("_NORMALMAP");
        }
        if (k.ContainsKey("mask"))
        {
            m.SetTexture("_MetallicGlossMap", pictures[k["mask"]]);     // R metal, G shade in the corners, A smoothness
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetTexture("_OcclusionMap", pictures[k["mask"]]);
            m.EnableKeyword("_OCCLUSIONMAP");
        }
        m.SetFloat("_Smoothness", k.ContainsKey("smooth") ? Numbers(k["smooth"])[0] : k.ContainsKey("mask") ? 1f : 0.2f);
        m.SetFloat("_Metallic", k.ContainsKey("metal") ? Numbers(k["metal"])[0] : 0f);
        if (k.ContainsKey("clip"))
        {
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", Numbers(k["clip"])[0]);
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }
        if (k.ContainsKey("two"))
        {
            m.SetFloat("_Cull", 0f);
            m.doubleSidedGI = true;
        }
        else
            m.SetFloat("_Cull", 2f);        // made again without two=1: one side only
        if (k.ContainsKey("glass"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        if (k.ContainsKey("matte"))             // no glint at all: letters that a flashlight must not wash out
        {
            m.SetFloat("_SpecularHighlights", 0f);
            m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }
        m.enableInstancing = true;
        if (made)
            AssetDatabase.CreateAsset(m, path);
        else
            EditorUtility.SetDirty(m);
        return m;
    }

    // What stands around a point, as the open scene is lit now: a small pool has no mirror of its own, its water takes this picture.
    private static void Cube(Dictionary<string, string> a)
    {
        float[] at = Numbers(a["at"]);
        int size = a.ContainsKey("size") ? int.Parse(a["size"]) : 128;
        GameObject go = new GameObject("Cube") { hideFlags = HideFlags.HideAndDontSave };
        List<Renderer> off = new List<Renderer>();
        try
        {
            if (a.ContainsKey("hide"))
                foreach (string path in a["hide"].Split(';'))
                    off.AddRange(Find(path).GetComponentsInChildren<Renderer>().Where(r => r.enabled));
            foreach (Renderer r in off)
                r.enabled = false;
            Camera eye = go.AddComponent<Camera>();
            go.transform.position = new Vector3(at[0], at[1], at[2]);
            eye.nearClipPlane = 0.2f;
            eye.farClipPlane = 230f;
            eye.allowHDR = true;
            Cubemap cube = new Cubemap(size, TextureFormat.RGBAHalf, true);
            bool done = eye.RenderToCubemap(cube);
            cube.SmoothEdges();
            cube.Apply(true);
            Color mean = Color.black, most = Color.black;
            foreach (CubemapFace f in new[] { CubemapFace.PositiveX, CubemapFace.PositiveY, CubemapFace.PositiveZ, CubemapFace.NegativeX, CubemapFace.NegativeZ })
                foreach (Color c in cube.GetPixels(f))
                {
                    mean += c / (5f * size * size);
                    most = new Color(Mathf.Max(most.r, c.r), Mathf.Max(most.g, c.g), Mathf.Max(most.b, c.b));
                }
            Cubemap old = AssetDatabase.LoadAssetAtPath<Cubemap>(a["to"]);
            if (old == null)
                AssetDatabase.CreateAsset(cube, a["to"]);
            else
            {
                EditorUtility.CopySerialized(cube, old);
                AssetDatabase.SaveAssets();
            }
            say("cube " + a["to"] + " " + size + " px, drawn " + done + ", mean " + mean.ToString("F4") + ", brightest " + most.ToString("F3"));
        }
        finally
        {
            foreach (Renderer r in off)
                r.enabled = true;
            Object.DestroyImmediate(go);
        }
    }

    private static Material Shade(string folder, string name, Dictionary<string, string> k, Dictionary<string, Texture2D> pictures)
    {
        string path = folder + "/Materials/" + name + ".mat";
        Shader shader = Shader.Find(k["shader"].Replace('_', ' '));
        if (shader == null)
            throw new Exception("no shader " + k["shader"]);
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool made = m == null;
        if (made)
            m = new Material(shader);
        m.shader = shader;
        foreach (KeyValuePair<string, string> p in k.Where(x => x.Key.StartsWith("_")))
        {
            if (!m.HasProperty(p.Key))
                throw new Exception(k["shader"] + " has no " + p.Key);
            if (pictures.ContainsKey(p.Value))
                m.SetTexture(p.Key, pictures[p.Value]);
            else if (p.Value.StartsWith("Assets/"))
                m.SetTexture(p.Key, AssetDatabase.LoadAssetAtPath<Texture>(p.Value));
            else if (p.Value.Contains(","))
            {
                float[] c = Numbers(p.Value);
                m.SetColor(p.Key, new Color(c[0], c[1], c[2], c.Length > 3 ? c[3] : 1f));
            }
            else
                m.SetFloat(p.Key, Numbers(p.Value)[0]);
        }
        if (made)
            AssetDatabase.CreateAsset(m, path);
        else
            EditorUtility.SetDirty(m);
        return m;
    }

    // File: int points, int triangles, then points (x y z, normal, uv) and triangles.
    private static Mesh Shape(string folder, string file)
    {
        string path = folder + "/Meshes/" + Path.GetFileNameWithoutExtension(file) + ".asset";
        Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool made = m == null;
        if (made)
            m = new Mesh();
        m.Clear();
        m.name = Path.GetFileNameWithoutExtension(file);
        using (BinaryReader b = new BinaryReader(File.OpenRead(Path.Combine(Props, file))))
        {
            int points = b.ReadInt32(), triangles = b.ReadInt32();
            Vector3[] v = new Vector3[points], n = new Vector3[points];
            Vector2[] uv = new Vector2[points];
            for (int i = 0; i < points; i++)
            {
                v[i] = new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
                n[i] = new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
                uv[i] = new Vector2(b.ReadSingle(), b.ReadSingle());
            }
            int[] t = new int[triangles * 3];
            for (int i = 0; i < t.Length; i++)
                t[i] = b.ReadInt32();
            if (points > 65000)
                m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices = v;
            m.normals = n;
            m.uv = uv;
            m.triangles = t;
        }
        m.RecalculateTangents();
        m.RecalculateBounds();
        if (made)
            AssetDatabase.CreateAsset(m, path);
        else
            EditorUtility.SetDirty(m);
        return m;
    }

    // ---------------------------------------------------------------
    // The scene
    // ---------------------------------------------------------------
    private static float Ground(float x, float z)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            if (x >= p.x && z >= p.z && x < p.x + s.x && z < p.z + s.z)
                return t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
        }
        throw new Exception("no terrain at " + N(x) + ", " + N(z));
    }

    private static void Put(Dictionary<string, string> a)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/BaseFolder/" + a["prefab"]);
        if (prefab == null)
            throw new Exception("no prefab " + a["prefab"]);
        Transform parent = null;
        foreach (string part in a["under"].Trim('/').Split('/'))
        {
            Transform next = parent == null ? GameObject.Find("/" + part)?.transform : parent.Find(part);
            if (next == null)
            {
                GameObject made = new GameObject(part);
                Undo.RegisterCreatedObjectUndo(made, "Prop");
                if (parent != null)
                    made.transform.SetParent(parent, false);
                next = made.transform;
            }
            parent = next;
        }
        Transform old = parent.Find(a["name"]);
        if (old != null)
            Undo.DestroyObjectImmediate(old.gameObject);
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
        Undo.RegisterCreatedObjectUndo(go, "Prop");
        go.transform.SetParent(parent, true);
        go.name = a["name"];
        float[] at = Numbers(a["at"]), lean = a.ContainsKey("lean") ? Numbers(a["lean"]) : new[] { 0f, 0f };
        float y = a.ContainsKey("y") ? Numbers(a["y"])[0] : Ground(at[0], at[1]) - (a.ContainsKey("sink") ? Numbers(a["sink"])[0] : 0f);
        float turn = a.ContainsKey("turn") ? Numbers(a["turn"])[0] : 0f;
        go.transform.SetPositionAndRotation(new Vector3(at[0], y, at[1]), Quaternion.Euler(lean[0], 0f, lean[1]) * Quaternion.Euler(0f, turn, 0f));
        go.transform.localScale = prefab.transform.localScale * (a.ContainsKey("scale") ? Numbers(a["scale"])[0] : 1f);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        if (a.ContainsKey("solid"))
            foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>())
                if (f.GetComponent<Collider>() == null)
                    f.gameObject.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
        say("put " + go.name + " at " + go.transform.position.ToString("F2"));
    }

    private static GameObject Find(string path)
    {
        GameObject go = GameObject.Find(path.StartsWith("/") ? path : "/" + path);
        if (go == null)
            throw new Exception("no object " + path);
        return go;
    }

    private static void Away(Dictionary<string, string> a)
    {
        GameObject go = Find(a["name"]);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        Undo.DestroyObjectImmediate(go);
        say("taken away: " + a["name"]);
    }

    private static string PathInScene(Transform t)
    {
        return t.parent == null ? t.name : PathInScene(t.parent) + "/" + t.name;
    }

    private static string Row(Vector3 v)
    {
        return string.Join(",", new[] { v.x, v.y, v.z }.Select(n => n.ToString("R", CultureInfo.InvariantCulture)));
    }

    private static Vector3 Row(string s)
    {
        float[] v = s.Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        return new Vector3(v[0], v[1], v[2]);
    }

    private static bool Within(Vector3 p, Vector2[] edge)
    {
        bool inside = false;
        for (int i = 0, j = edge.Length - 1; i < edge.Length; j = i++)
            if (edge[i].y > p.z != edge[j].y > p.z && p.x < (edge[j].x - edge[i].x) * (p.z - edge[i].y) / (edge[j].y - edge[i].y) + edge[i].x)
                inside = !inside;
        return inside;
    }

    private static void Clear(Dictionary<string, string> a)
    {
        if (a.TryGetValue("back", out string list))
        {
            int put = 0;
            foreach (string[] c in File.ReadAllLines(Path.Combine(Exchange, list)).Select(l => l.Split('|')).Where(c => c.Length == 6))
            {
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(c[1]);
                GameObject parent = c[2] == "" ? null : GameObject.Find(c[2]);
                if (asset == null || parent == null && c[2] != "")
                    continue;
                GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent == null ? null : parent.transform);
                go.name = c[0];
                go.transform.SetPositionAndRotation(Row(c[3]), Quaternion.Euler(Row(c[4])));
                go.transform.localScale = Row(c[5]);
                Undo.RegisterCreatedObjectUndo(go, "Put back");
                put++;
            }
            say("put back " + put);
            return;
        }
        Vector2[] edge = a["in"].Split(';').Select(t => t.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).Select(v => new Vector2(v[0], v[1])).ToArray();
        string file = Path.Combine(Exchange, a["file"]);
        if (File.Exists(file))
            throw new Exception("the list is already there: " + a["file"]);
        GameObject[] all = Object.FindObjectsOfType<Transform>(true).Select(t => t.gameObject)
            .Where(g => g.name.StartsWith(a["match"]) && Within(g.transform.position, edge) && PathInScene(g.transform).StartsWith(a["under"])).ToArray();
        GameObject[] own = all.Where(g => PrefabUtility.IsAnyPrefabInstanceRoot(g)).ToArray();          // a part of a group prefab goes out of this copy only, the prefab keeps it
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllLines(file, own.Select(g => string.Join("|", g.name, PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(g), g.transform.parent == null ? "" : PathInScene(g.transform.parent), Row(g.transform.position), Row(g.transform.eulerAngles), Row(g.transform.localScale))));
        foreach (GameObject g in own)
            Undo.DestroyObjectImmediate(g);
        say("deleted " + own.Length + " of " + all.Length + ", the list: " + a["file"]);
    }

    // The prefab keeps its parts and links: only the mesh of one part and the list of its materials change.
    private static void Remesh(Dictionary<string, string> a)
    {
        string folder = Path.GetDirectoryName(a["prefab"]).Replace('\\', '/');
        Mesh body = Shape(folder, a["mesh"]), cap = Shape(folder, a["cap"]);
        string path = folder + "/Meshes/" + Path.GetFileNameWithoutExtension(a["mesh"]) + "_whole.asset";
        Mesh whole = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool made = whole == null;
        if (made)
            whole = new Mesh();
        whole.Clear();
        whole.CombineMeshes(new[] { new CombineInstance { mesh = body, transform = Matrix4x4.identity }, new CombineInstance { mesh = cap, transform = Matrix4x4.identity } }, false);
        whole.RecalculateBounds();
        if (made)
            AssetDatabase.CreateAsset(whole, path);
        else
            EditorUtility.SetDirty(whole);
        AssetDatabase.DeleteAsset(folder + "/Meshes/" + Path.GetFileNameWithoutExtension(a["mesh"]) + ".asset");
        AssetDatabase.DeleteAsset(folder + "/Meshes/" + Path.GetFileNameWithoutExtension(a["cap"]) + ".asset");
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(a["mat"]);
        GameObject root = PrefabUtility.LoadPrefabContents(a["prefab"]);
        try
        {
            MeshFilter part = root.GetComponentsInChildren<MeshFilter>(true).First(f => f.name == a["part"]);
            Renderer r = part.GetComponent<Renderer>();
            part.sharedMesh = whole;
            r.sharedMaterials = new[] { r.sharedMaterials[0], mat };
            PrefabUtility.SaveAsPrefabAsset(root, a["prefab"], out bool ok);
            say("mended " + a["prefab"] + " " + a["part"] + ": " + ok + ", triangles " + whole.triangles.Length / 3 + ", size " + whole.bounds.size.ToString("F2"));
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.SaveAssets();
    }

    private static void Tint(Dictionary<string, string> a)
    {
        Vector3 v = Row(a["tint"]);
        Color tint = new Color(v.x, v.y, v.z, 1f);
        if (!AssetDatabase.CopyAsset(a["asset"], a["to"]))
            throw new Exception("could not copy to " + a["to"]);
        GameObject root = PrefabUtility.LoadPrefabContents(a["to"]);
        try
        {
            Dictionary<Material, Material> made = new Dictionary<Material, Material>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                r.sharedMaterials = r.sharedMaterials.Select(m =>
                {
                    if (m == null)
                        return m;
                    if (!made.TryGetValue(m, out Material copy))
                    {
                        copy = new Material(m);
                        foreach (string p in new[] { "_BaseColor", "_Color" })
                            if (copy.HasProperty(p))
                                copy.SetColor(p, copy.GetColor(p) * tint);
                        string path = AssetDatabase.GenerateUniqueAssetPath(Path.GetDirectoryName(a["to"]) + "/" + Path.GetFileNameWithoutExtension(a["to"]) + ".mat");
                        AssetDatabase.CreateAsset(copy, path);
                        made[m] = copy;
                        say("   " + m.name + " (" + m.shader.name + ") -> " + path);
                    }
                    return copy;
                }).ToArray();
            PrefabUtility.SaveAsPrefabAsset(root, a["to"]);
            say("tinted copy: " + a["to"]);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ---------------------------------------------------------------
    // Small things of a path. A pebble of 5 cm left the screen at 4 m already (1% of its height).
    // ---------------------------------------------------------------
    private static void Far(Dictionary<string, string> a)
    {
        string path = a["asset"];
        if (a.TryGetValue("to", out string to))
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(to) == null && !AssetDatabase.CopyAsset(path, to))
                throw new Exception("could not copy to " + to);
            path = to;
        }
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            LODGroup group = root.GetComponentInChildren<LODGroup>(true);
            if (group == null)
                throw new Exception("no LODGroup in " + path);
            LOD[] lods = group.GetLODs();
            Renderer[] all = root.GetComponentsInChildren<Renderer>(true);
            string was = string.Join("/", lods.Select(l => (l.screenRelativeTransitionHeight * 100f).ToString("0.###", CultureInfo.InvariantCulture))) + "%, shadows " + string.Join("/", all.Select(r => r.shadowCastingMode.ToString()).Distinct());
            lods[lods.Length - 1].screenRelativeTransitionHeight = Numbers(a["gone"])[0];
            group.SetLODs(lods);
            if (a.TryGetValue("shadow", out string shadow))
                foreach (Renderer r in all)
                    r.shadowCastingMode = shadow == "0" ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            PrefabUtility.SaveAsPrefabAsset(root, path);
            say(path + ": was " + was + " -> gone at " + a["gone"] + ", shadows " + string.Join("/", all.Select(r => r.shadowCastingMode.ToString()).Distinct()) + ", LODGroup size " + N(group.size));
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void Swap(Dictionary<string, string> a)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(a["to"]);
        if (asset == null)
            throw new Exception("no prefab " + a["to"]);
        Transform parent = Find(a["under"]).transform;
        Transform[] old = parent.Cast<Transform>().Where(t => t.name == a["from"]).ToArray();
        foreach (Transform t in old)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            Undo.RegisterCreatedObjectUndo(go, "Swap");
            go.transform.SetPositionAndRotation(t.position, t.rotation);
            go.transform.localScale = t.localScale;
            go.transform.SetSiblingIndex(t.GetSiblingIndex());
            PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
            Undo.DestroyObjectImmediate(t.gameObject);
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(parent.gameObject.scene);
        say("swapped " + old.Length + " " + a["from"] + " -> " + asset.name + " under " + a["under"]);
    }

    private static void Fetch(Dictionary<string, string> a)
    {
        string to = Path.Combine(Props, a["name"]);
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(a["in"], "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".meta")).OrderBy(f => f))
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            bool take = new[] { ".png", ".jpg", ".jpeg", ".tga", ".txt", ".gltf" }.Contains(ext);
            if (take)
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            say("   " + f.Substring(a["in"].Length + 1) + " | " + new FileInfo(f).Length / 1024 + " KB" + (take ? " | copied" : ""));
        }
    }

    private static bool IsPink(Material m)
    {
        return m == null || m.shader == null || m.shader.name.StartsWith("Hidden/InternalError") || m.shader.name.StartsWith("Standard") || m.shader.name.StartsWith("Autodesk") || m.shader.name.StartsWith("Legacy Shaders");
    }

    private static string Below(Transform t, Transform root)
    {
        return t == root || t.parent == null ? t.name : Below(t.parent, root) + "/" + t.name;
    }

    private static string PinkLine(Renderer r, Transform root)
    {
        MeshFilter f = r.GetComponent<MeshFilter>();
        return Below(r.transform, root) + " | mesh " + (f == null || f.sharedMesh == null ? "none" : f.sharedMesh.name) + " | " + string.Join(", ", r.sharedMaterials.Select(m => m == null ? "no material" : m.name + " (" + (m.shader == null ? "no shader" : m.shader.name) + ")"));
    }

    private static void Pink(Dictionary<string, string> a)
    {
        string folder = a.TryGetValue("in", out string where) ? where : "Assets/BaseFolder/Group";
        Material good = a.TryGetValue("fix", out string mat) ? AssetDatabase.LoadAssetAtPath<Material>(mat) : null;
        if (a.ContainsKey("fix") && (good == null || IsPink(good) || !a.ContainsKey("mesh")))
            throw new Exception("fix= needs a good material and mesh=");
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath))
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Renderer[] bad = asset.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && r.sharedMaterials.Any(IsPink)).ToArray();
            if (bad.Length == 0)
                continue;
            say(path + ": " + bad.Length + " pink: " + string.Join(" ;; ", bad.Take(6).Select(r => PinkLine(r, asset.transform))));
            if (good == null)
                continue;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                int done = 0;
                foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && f.sharedMesh.name.StartsWith(a["mesh"])))
                {
                    Renderer r = f.GetComponent<Renderer>();
                    if (r == null || !r.sharedMaterials.Any(IsPink))
                        continue;
                    r.sharedMaterials = r.sharedMaterials.Select(m => IsPink(m) ? good : m).ToArray();
                    done++;
                }
                if (done > 0)
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                say("   fixed " + done);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        Renderer[] scene = Object.FindObjectsOfType<Renderer>().Where(r => r is MeshRenderer && r.enabled && r.sharedMaterials.Any(IsPink)).ToArray();
        say("pink in the open scene: " + scene.Length);
        foreach (IGrouping<string, Renderer> g in scene.GroupBy(r => PinkLine(r, r.transform)).OrderByDescending(g => g.Count()).Take(30))
            say("   " + g.Count() + " x " + g.Key + " | first at " + g.First().bounds.center.ToString("F1") + " in " + g.First().transform.root.name);
    }

    private static void NoBox(Dictionary<string, string> a)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(a["asset"]);
        try
        {
            BoxCollider[] boxes = root.GetComponents<BoxCollider>().Where(b => !b.isTrigger).ToArray();
            Collider[] own = root.GetComponentsInChildren<Collider>(true).Where(c => c.gameObject != root && !c.isTrigger && c.enabled).ToArray();
            if (boxes.Length == 0 || own.Length == 0)
                throw new Exception("boxes on the root " + boxes.Length + ", solid colliders of the parts " + own.Length + ": left as it is");
            foreach (BoxCollider b in boxes)
                UnityEngine.Object.DestroyImmediate(b);
            PrefabUtility.SaveAsPrefabAsset(root, a["asset"], out bool ok);
            say("box taken off " + a["asset"] + ": " + ok + ", the parts keep " + own.Length + " colliders: " + string.Join(", ", own.Select(c => c.name + " " + c.GetType().Name)));
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        string file = Path.GetFileNameWithoutExtension(a["asset"]);
        GameObject[] here = UnityEngine.Object.FindObjectsOfType<Transform>(true).Select(t => t.gameObject).Where(g => PrefabUtility.IsAnyPrefabInstanceRoot(g) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(g) == a["asset"]).ToArray();
        say(file + " in the scene: " + here.Length + ", with a solid box still on it: " + here.Count(g => g.GetComponents<BoxCollider>().Any(b => !b.isTrigger)));
    }

    private static void Off(Dictionary<string, string> a)
    {
        float[] at = a["at"].Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Vector2 here = new Vector2(at[0], at[1]);
        Transform best = UnityEngine.Object.FindObjectsOfType<Transform>(true)
            .Where(t => ("/" + AnimationUtility.CalculateTransformPath(t, null)).EndsWith(a["name"]))
            .OrderBy(t => (new Vector2(t.position.x, t.position.z) - here).sqrMagnitude).FirstOrDefault();
        if (best == null || (new Vector2(best.position.x, best.position.z) - here).magnitude > (a.ContainsKey("r") ? Numbers(a["r"])[0] : 3f))
            throw new Exception("no object " + a["name"] + " at " + a["at"]);
        Undo.RecordObject(best.gameObject, "Off");
        best.gameObject.SetActive(a.ContainsKey("on"));
        PrefabUtility.RecordPrefabInstancePropertyModifications(best.gameObject);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(best.gameObject.scene);
        say((a.ContainsKey("on") ? "on: " : "off: ") + a["name"] + " at " + best.position.ToString("F1"));
    }

    private static void Save(Dictionary<string, string> a)
    {
        GameObject go = Find(a["name"]);
        Folder(Path.GetDirectoryName(a["to"]).Replace('\\', '/'));
        GameObject root = new GameObject(Path.GetFileNameWithoutExtension(a["to"]));
        try
        {
            Vector3 zero = go.transform.GetChild(0).position;
            foreach (Transform t in go.transform)
            {
                GameObject part = (GameObject)PrefabUtility.InstantiatePrefab(PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject));
                part.name = t.name;
                part.transform.SetParent(root.transform, false);
                part.transform.localPosition = t.position - zero;
                part.transform.localRotation = t.rotation;
                part.transform.localScale = t.lossyScale;
            }
            PrefabUtility.SaveAsPrefabAsset(root, a["to"]);
            say("prefab " + a["to"] + ", parts " + root.transform.childCount);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void Move(Dictionary<string, string> a)
    {
        Folder(Path.GetDirectoryName(a["to"]).Replace('\\', '/'));
        string wrong = AssetDatabase.MoveAsset(a["from"], a["to"]);
        say(wrong == "" ? "moved to " + a["to"] : "NOT moved: " + wrong);
    }

    // prop_solid name=/Path;/Path [box=1]   a thing of the scene gets colliders by its own shape (box=1 - one box round it); what has them already stays as it is
    private static void Solid(Dictionary<string, string> a)
    {
        foreach (string name in a["name"].Split(';').Select(t => t.Trim()))
        {
            GameObject go = Find(name);
            int made = 0, triangles = 0;
            foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>())
            {
                Renderer look = f.GetComponent<Renderer>();
                if (f.sharedMesh == null || look == null || !look.enabled || f.GetComponent<Collider>() != null)
                    continue;
                if (a.ContainsKey("box"))
                    Undo.AddComponent<BoxCollider>(f.gameObject);
                else
                    Undo.AddComponent<MeshCollider>(f.gameObject).sharedMesh = f.sharedMesh;
                made++;
                triangles += f.sharedMesh.triangles.Length / 3;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
            say(go.name + ": colliders added " + made + ", triangles " + triangles);
        }
    }

    // prop_size name=/Path by=0.76   makes a thing of the scene smaller or bigger, its lowest point stays at the same height (back: the same with 1/by)
    private static void Size(Dictionary<string, string> a)
    {
        GameObject go = Find(a["name"]);
        float by = Numbers(a["by"])[0];
        Bounds Box()
        {
            Renderer[] r = go.GetComponentsInChildren<Renderer>();
            Bounds b = r[0].bounds;
            foreach (Renderer x in r)
                b.Encapsulate(x.bounds);
            return b;
        }
        Bounds was = Box();
        Undo.RecordObject(go.transform, "Size");
        go.transform.localScale *= by;
        Bounds now = Box();
        go.transform.position += new Vector3(was.center.x - now.center.x, was.min.y - now.min.y, was.center.z - now.center.z);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        say(go.name + ": " + was.size.ToString("F2") + " -> " + Box().size.ToString("F2") + " m, scale " + go.transform.localScale.ToString("F4"));
    }

    // scene_save   saves the open scenes that have a file and says what came out
    private static void SaveScene()
    {
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (scene.path == "")
                continue;
            bool was = scene.isDirty, done = !was || UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
            FileInfo file = new FileInfo(scene.path);
            say("scene " + scene.name + ": unsaved changes before " + was + ", saved " + done + ", file " + file.LastWriteTime.ToString("HH:mm:ss") + ", " + file.Length / 1048576 + " MB");
        }
        AssetDatabase.SaveAssets();
    }

    private static void Info(Dictionary<string, string> a)
    {
        GameObject go = Find(a["name"]);
        foreach (Transform t in new[] { go.transform }.Concat(go.transform.Cast<Transform>()))
        {
            Renderer[] r = t.GetComponentsInChildren<Renderer>();
            Bounds b = r.Length > 0 ? r[0].bounds : new Bounds(t.position, Vector3.zero);
            foreach (Renderer x in r)
                b.Encapsulate(x.bounds);
            say((t == go.transform ? "" : "   ") + t.name + " | at " + t.position.ToString("F2") + " turn " + t.eulerAngles.ToString("F0") + " scale " + t.lossyScale.ToString("F2") + " | box " + b.min.ToString("F1") + " .. " + b.max.ToString("F1")
                + " | " + AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject)));
        }
    }

    private static IEnumerable<Transform> Children(Dictionary<string, string> a)
    {
        return Find(a["name"]).transform.Cast<Transform>().Where(t => t.name.Contains(a["match"])).ToArray();
    }

    private static void Lay(Dictionary<string, string> a)
    {
        int parts = 0;
        using (StreamWriter o = new StreamWriter(Path.Combine(Props, a["file"])))
            foreach (Transform t in Children(a))
            {
                LODGroup g = t.GetComponentInChildren<LODGroup>();
                MeshFilter[] all = g != null ? g.GetLODs()[0].renderers.Where(x => x != null).Select(x => x.GetComponent<MeshFilter>()).ToArray() : t.GetComponentsInChildren<MeshFilter>();
                o.WriteLine("p " + t.name);
                foreach (MeshFilter f in all.Where(x => x != null && x.sharedMesh != null))
                    foreach (Vector3 v in f.sharedMesh.vertices)
                    {
                        Vector3 w = f.transform.TransformPoint(v);
                        o.WriteLine("v " + string.Join(" ", new[] { w.x, w.y, w.z }.Select(e => e.ToString("0.###", CultureInfo.InvariantCulture))));
                    }
                parts++;
            }
        say("laid down " + parts);
    }

    private static void Fold(Dictionary<string, string> a)
    {
        Transform root = Find(a["name"]).transform, into = root.Find(a["into"]);
        Transform[] all = Children(a).Where(t => t.name != a["into"]).ToArray();
        if (into == null)
        {
            into = new GameObject(a["into"]).transform;
            Undo.RegisterCreatedObjectUndo(into.gameObject, "Prop");
            into.SetParent(root, false);
        }
        foreach (Transform t in all)
            Undo.SetTransformParent(t, into, "Prop");
        Undo.RecordObject(into.gameObject, "Prop");
        into.gameObject.SetActive(!a.ContainsKey("off"));
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
        say("put together " + all.Length + " in " + a["into"] + (a.ContainsKey("off") ? ", switched off" : ""));
    }

    private static void Trash(Dictionary<string, string> a)
    {
        string path = a["asset"];
        if (!path.StartsWith("Assets/BaseFolder/") || !AssetDatabase.IsValidFolder(path) && AssetDatabase.LoadMainAssetAtPath(path) == null)
            throw new Exception("no asset " + path);
        HashSet<string> mine = new HashSet<string>(AssetDatabase.IsValidFolder(path) ? AssetDatabase.FindAssets("", new[] { path }).Select(AssetDatabase.GUIDToAssetPath) : new[] { path });
        List<string> need = new List<string>();
        foreach (string f in AssetDatabase.FindAssets("t:Scene t:Prefab t:Material", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct())
            if (!mine.Contains(f) && AssetDatabase.GetDependencies(f, false).Any(mine.Contains))
                need.Add(f);
        foreach (Renderer r in Object.FindObjectsOfType<Renderer>(true))
            if (r.TryGetComponent(out MeshFilter m) && m.sharedMesh != null && mine.Contains(AssetDatabase.GetAssetPath(m.sharedMesh)) || r.sharedMaterials.Any(x => x != null && mine.Contains(AssetDatabase.GetAssetPath(x))))
                need.Add("open scene: " + r.name);
        foreach (string n in need)
            say("still needed by " + n);
        if (need.Count > 0 && !a.ContainsKey("anyway"))
            return;
        say(AssetDatabase.MoveAssetToTrash(path) ? "in the Trash: " + path + ", files " + mine.Count : "NOT moved: " + path);
    }

    private static void Trees(Dictionary<string, string> a)
    {
        string list = Path.Combine(Exchange, "backup", a.ContainsKey("back") ? a["back"] : a.ContainsKey("away") ? a["away"] : "none");
        if (a.ContainsKey("back"))
        {
            foreach (IGrouping<string, string[]> g in File.ReadAllLines(list).Select(x => x.Split(' ')).GroupBy(x => x[0]))
            {
                Terrain t = Terrain.activeTerrains.First(x => x.name.Replace(' ', '_') == g.Key);
                Undo.RegisterCompleteObjectUndo(t.terrainData, "Prop");
                List<TreeInstance> trees = t.terrainData.treeInstances.ToList();
                foreach (string[] w in g)
                {
                    float[] e = w.Skip(2).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                    trees.Add(new TreeInstance { prototypeIndex = int.Parse(w[1]), position = new Vector3(e[0], e[1], e[2]), widthScale = e[3], heightScale = e[4], rotation = e[5], color = Color.white, lightmapColor = Color.white });
                }
                t.terrainData.SetTreeInstances(trees.ToArray(), true);
                say("back on " + t.name + ": " + g.Count());
            }
            return;
        }
        float[] at = Numbers(a["at"]);
        float r2 = Numbers(a["r"])[0] * Numbers(a["r"])[0];
        foreach (Terrain t in Terrain.activeTerrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            List<TreeInstance> stay = new List<TreeInstance>();
            List<string> gone = new List<string>();
            foreach (TreeInstance i in t.terrainData.treeInstances)
            {
                float x = p.x + i.position.x * s.x, z = p.z + i.position.z * s.z;
                if ((x - at[0]) * (x - at[0]) + (z - at[1]) * (z - at[1]) > r2)
                {
                    stay.Add(i);
                    continue;
                }
                say(t.name + " | " + t.terrainData.treePrototypes[i.prototypeIndex].prefab.name + " | " + N(x) + ", " + N(z) + " | size " + N(i.heightScale));
                gone.Add(t.name.Replace(' ', '_') + " " + i.prototypeIndex + " " + string.Join(" ", new[] { i.position.x, i.position.y, i.position.z, i.widthScale, i.heightScale, i.rotation }.Select(e => e.ToString("R", CultureInfo.InvariantCulture))));
            }
            if (gone.Count == 0 || !a.ContainsKey("away"))
                continue;
            File.AppendAllLines(list, gone);
            Undo.RegisterCompleteObjectUndo(t.terrainData, "Prop");
            t.terrainData.SetTreeInstances(stay.ToArray(), true);
            say("taken out of " + t.name + ": " + gone.Count);
        }
    }

    // A person is a capsule: it may step 0.35 m up and climb a slope of 45 degrees.
    private static void Reach(Dictionary<string, string> a)
    {
        float[] from = Numbers(a["from"]), corner = Numbers(a["corner"]);
        float size = Numbers(a["size"])[0], r = a.ContainsKey("r") ? Numbers(a["r"])[0] : 0.4f, tall = a.ContainsKey("tall") ? Numbers(a["tall"])[0] : 1.9f, step = a.ContainsKey("step") ? Numbers(a["step"])[0] : 0.25f;
        int n = Mathf.RoundToInt(size / step);
        byte[] map = new byte[n * n];
        float[] high = new float[n * n];
        Physics.SyncTransforms();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = corner[0] + i * step, z = corner[1] + j * step, y = high[j * n + i] = Ground(x, z);
                bool hit = Physics.OverlapCapsule(new Vector3(x, y + 0.35f + r, z), new Vector3(x, y + tall - r, z), r, ~0, QueryTriggerInteraction.Ignore).Any(c => !(c is TerrainCollider));
                map[j * n + i] = (byte)(hit ? 1 : 0);
            }
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        Vector2Int s = new Vector2Int(Mathf.RoundToInt((from[0] - corner[0]) / step), Mathf.RoundToInt((from[1] - corner[1]) / step));
        if (map[s.y * n + s.x] == 1)
            say("! the start place itself is not free");
        map[s.y * n + s.x] = 2;
        queue.Enqueue(s);
        while (queue.Count > 0)
        {
            Vector2Int c = queue.Dequeue();
            foreach (Vector2Int d in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right })
            {
                Vector2Int q = c + d;
                if (q.x < 0 || q.y < 0 || q.x >= n || q.y >= n || map[q.y * n + q.x] != 0 || Mathf.Abs(high[q.y * n + q.x] - high[c.y * n + c.x]) > step)
                    continue;
                map[q.y * n + q.x] = 2;
                queue.Enqueue(q);
            }
        }
        File.WriteAllBytes(Path.Combine(Exchange, "map", "reach.bin"), map);
        say("grid " + n + ", reached " + map.Count(x => x == 2) * step * step + " m2, closed " + map.Count(x => x == 1) * step * step + " m2");
    }

    // ---------------------------------------------------------------
    // GPU instancing draws many same objects in one go, and the flashlight is given to the whole bundle
    // at once: a flower in the beam may stay dark (1.01). The SRP Batcher gives the light to each object.
    // ---------------------------------------------------------------
    private static void Gpu(Dictionary<string, string> a)
    {
        if (a.TryGetValue("mats", out string list))
        {
            bool on = a["instancing"] == "1";
            foreach (string path in list.Split(';').Select(p => p.Trim()))
            {
                Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                    throw new Exception("no material " + path);
                say(path + ": instancing " + m.enableInstancing + " -> " + on);
                m.enableInstancing = on;
                EditorUtility.SetDirty(m);
            }
            AssetDatabase.SaveAssets();
            return;
        }
        float[] at = Numbers(a["at"]);
        float r = Numbers(a["r"])[0];
        System.Reflection.MethodInfo code = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityCode", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        IEnumerable<Renderer> near = Object.FindObjectsOfType<Renderer>().Where(q => new Vector2(q.bounds.center.x - at[0], q.bounds.center.z - at[1]).magnitude < r);
        foreach (IGrouping<Material, Renderer> g in near.SelectMany(q => q.sharedMaterials.Where(m => m != null).Distinct().Select(m => new { m, q })).GroupBy(p => p.m, p => p.q).OrderBy(g => g.Key.shader.name))
            say((g.Key.enableInstancing ? "INSTANCING " : "-          ") + g.Count() + " x " + g.Key.name + " | " + g.Key.shader.name + " | SRP Batcher code " + (code != null ? code.Invoke(null, new object[] { g.Key.shader, 0 }) : "?") + " (0 - takes it) | " + g.First().name + " | " + AssetDatabase.GetAssetPath(g.Key));
        foreach (Light l in Object.FindObjectsOfType<Light>().Where(l => l.type != LightType.Directional && Vector2.Distance(new Vector2(l.transform.position.x, l.transform.position.z), new Vector2(at[0], at[1])) < l.range + r))
            say("light " + l.name + ", range " + l.range);
    }

    // ---------------------------------------------------------------
    // The SpeedTree shader is not for ordinary models: the SRP Batcher does not take it, so either each
    // flower is drawn alone (slow) or in bundles with a wrong light (see Gpu). URP Lit has neither trouble.
    // ---------------------------------------------------------------
    private static void ToLit(Dictionary<string, string> a)
    {
        string keep = Path.Combine(Exchange, "backup", "mats");
        Directory.CreateDirectory(keep);
        foreach (string path in a["mats"].Split(';').Select(p => p.Trim()))
        {
            string copy = Path.Combine(keep, AssetDatabase.AssetPathToGUID(path) + "_" + Path.GetFileName(path));
            if (a.ContainsKey("back"))
            {
                File.Copy(copy, path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                say(path + ": the old one is back");
                continue;
            }
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
                throw new Exception("no material " + path);
            if (a.ContainsKey("look"))
            {
                say(path + " | " + m.shader.name + " | " + string.Join(" ", m.shaderKeywords));
                for (int i = 0; i < m.shader.GetPropertyCount(); i++)
                {
                    string name = m.shader.GetPropertyName(i);
                    switch (m.shader.GetPropertyType(i))
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Color: say("   " + name + " " + m.GetColor(name)); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Texture: say("   " + name + " " + (m.GetTexture(name) != null ? AssetDatabase.GetAssetPath(m.GetTexture(name)) : "-")); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Vector: break;
                        default: say("   " + name + " " + m.GetFloat(name).ToString("0.###", CultureInfo.InvariantCulture)); break;
                    }
                }
                continue;
            }
            if (!m.shader.name.Contains("SpeedTree"))
                throw new Exception(path + " has the shader " + m.shader.name);
            if (!File.Exists(copy))
                File.Copy(path, copy);
            m.parent = null;                                        // a variant would take its colour from the parent: white daisies became blue
            // The look stays: one or two sides, relief and shine as the old shader had them.
            Texture colour = m.GetTexture("_MainTex"), bumps = m.GetFloat("_NormalMapKwToggle") > 0.5f ? m.GetTexture("_BumpMap") : null;
            Color tint = m.GetColor("_Color");
            float side = m.GetFloat("_TwoSided"), shine = m.GetFloat("_Glossiness");
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.shaderKeywords = new string[0];
            m.SetTexture("_BaseMap", colour);
            m.SetColor("_BaseColor", new Color(tint.r, tint.g, tint.b, 1f));
            m.SetTexture("_BumpMap", bumps);
            if (bumps != null)
                m.EnableKeyword("_NORMALMAP");
            m.SetFloat("_Smoothness", shine);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Cull", side);
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.333f);                          // the same edge of a leaf as in the SpeedTree shader
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            say(path + ": URP Lit, tint " + tint + ", old file in Hut/backup/mats");
        }
        AssetDatabase.SaveAssets();
    }

    private static void Photo(Dictionary<string, string> a)
    {
        GameObject go = new GameObject("PropCamera") { hideFlags = HideFlags.HideAndDontSave };
        int w = a.ContainsKey("w") ? int.Parse(a["w"]) : 1280, h = a.ContainsKey("h") ? int.Parse(a["h"]) : 800;
        RenderTexture t = new RenderTexture(w, h, 24) { antiAliasing = 4 };
        try
        {
            float[] p = Numbers(a["at"]), q = Numbers(a["look"]);
            Camera c = go.AddComponent<Camera>();
            c.transform.position = new Vector3(p[0], p[1], p[2]);
            c.transform.LookAt(new Vector3(q[0], q[1], q[2]));
            c.fieldOfView = a.ContainsKey("fov") ? Numbers(a["fov"])[0] : 60f;
            c.nearClipPlane = 0.1f;
            c.farClipPlane = 600f;
            c.targetTexture = t;
            c.Render();
            RenderTexture.active = t;
            Texture2D o = new Texture2D(w, h, TextureFormat.RGB24, false);
            o.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            File.WriteAllBytes(Path.Combine(Exchange, "shots", a["name"] + ".jpg"), o.EncodeToJPG(88));
            Object.DestroyImmediate(o);
            say("photo " + a["name"]);
        }
        finally
        {
            RenderTexture.active = null;
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(t);
        }
    }
}
