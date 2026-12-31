using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

// =====================================================================
// BearStage (30.12) - is the bear seen from here? For the places where a meeting is staged.
// Editor only, changes nothing in the scene. Commands come through HutInteriorBuilder.
//
//   bear_see    from=x,z[,eyes];x,z...  to=x,z,yaw;x,z,yaw...   the share of the bear (0-100 %) that is not hidden by ground,
//                                                        trees, bushes, stones and grass, from the eyes of the player (1.83 m)
//   bear_photo  name= at=x,h,z to=x,z,yaw [fov=60] [w= h=]   what the player sees, light of the open scene; the camera looks at the bear
//               [yaw= pitch=]  - or where it is told
// =====================================================================
public static class BearStage
{
    private const int Layer = 30;
    private static Action<string> say;

    public static bool Run(string command, Dictionary<string, string> a, Action<string> report)
    {
        say = report;
        switch (command)
        {
            case "bear_see": See(a); return true;
            case "bear_photo": Photo(a); return true;
        }
        return false;
    }

    // A copy of the skin of the bear of the scene in the middle of a step, without scripts and colliders.
    private static GameObject Copy(Material paint)
    {
        Animator bear = Object.FindObjectsOfType<Animator>(true).First(x => x.runtimeAnimatorController != null && x.name.StartsWith("Bear"));
        Transform root = bear.transform;
        AnimationClip walk = bear.runtimeAnimatorController.animationClips.Where(c => c != null).OrderBy(c => c.name.ToLower().Contains("walk") ? 0 : 1).ThenBy(c => c.name.Length).First();
        GameObject copy = new GameObject("_BearCopy") { hideFlags = HideFlags.HideAndDontSave };
        AnimationMode.StartAnimationMode();
        try
        {
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(root.gameObject, walk, walk.length * 0.3f);
            AnimationMode.EndSampling();
            float ground = float.MaxValue;
            foreach (SkinnedMeshRenderer k in bear.GetComponentsInChildren<SkinnedMeshRenderer>().Where(k => k.sharedMesh != null))
            {
                Mesh mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                k.BakeMesh(mesh, true);
                Matrix4x4 to = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse * k.transform.localToWorldMatrix;
                mesh.vertices = mesh.vertices.Select(v => to.MultiplyPoint3x4(v)).ToArray();
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                ground = Mathf.Min(ground, mesh.bounds.min.y);
                GameObject part = new GameObject(k.name) { hideFlags = HideFlags.HideAndDontSave, layer = Layer };
                part.transform.SetParent(copy.transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterials = paint != null ? k.sharedMaterials.Select(m => paint).ToArray() : k.sharedMaterials;
            }
            foreach (Transform part in copy.transform)
                part.localPosition = Vector3.down * ground;                 // the paws are on the ground
        }
        finally
        {
            AnimationMode.StopAnimationMode();
        }
        return copy;
    }

    private static void Stand(GameObject copy, float[] to)
    {
        Vector3 p = new Vector3(to[0], 0f, to[1]);
        ScatterTerrain.SampleGround(p, out p.y, out Vector3 up);
        copy.transform.SetPositionAndRotation(p, Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, to.Length > 2 ? to[2] : 0f, 0f));
    }

    private static Vector3 Eyes(float x, float z, float tall = 1.83f)
    {
        Vector3 p = new Vector3(x, 0f, z);
        ScatterTerrain.SampleGround(p, out p.y, out _);
        return p + Vector3.up * tall;
    }

    private static void See(Dictionary<string, string> a)
    {
        Material paint = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.HideAndDontSave };
        paint.SetColor("_BaseColor", new Color(1f, 0f, 1f));
        GameObject copy = Copy(paint), eye = new GameObject("_SeeCamera") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = new RenderTexture(320, 240, 24);
        Texture2D picture = new Texture2D(320, 240, TextureFormat.RGB24, false);
        bool fog = RenderSettings.fog;
        try
        {
            RenderSettings.fog = false;
            Camera c = eye.AddComponent<Camera>();
            c.targetTexture = target;
            c.nearClipPlane = 0.1f;
            c.farClipPlane = 300f;
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = Color.black;
            float[][] from = a["from"].Split(';').Select(Numbers).ToArray(), to = a["to"].Split(';').Select(Numbers).ToArray();
            say("bear at: " + string.Join("  ", to.Select(t => t[0].ToString("F0") + "," + t[1].ToString("F0"))));
            foreach (float[] f in from)
            {
                string line = f[0].ToString("F0") + "," + f[1].ToString("F0") + (f.Length > 2 && f[2] < 1.5f ? " sits" : "") + " |";
                foreach (float[] t in to)
                {
                    Stand(copy, t);
                    c.transform.position = Eyes(f[0], f[1], f.Length > 2 ? f[2] : 1.83f);
                    Vector3 middle = copy.transform.position + Vector3.up * 1.2f;
                    c.transform.LookAt(middle);
                    c.fieldOfView = Mathf.Clamp(2f * Mathf.Atan(2.4f / Vector3.Distance(middle, c.transform.position)) * Mathf.Rad2Deg, 1f, 90f);
                    c.cullingMask = 1 << Layer;
                    int all = Pink(c, picture);
                    c.cullingMask = ~0;
                    int seen = Pink(c, picture);
                    line += " " + (all == 0 ? "?" : (100 * seen / all).ToString()).PadLeft(3);
                }
                say(line);
            }
        }
        finally
        {
            RenderSettings.fog = fog;
            RenderTexture.active = null;
            Away(copy);
            Object.DestroyImmediate(eye);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(picture);
            Object.DestroyImmediate(paint);
        }
    }

    private static int Pink(Camera c, Texture2D picture)
    {
        c.Render();
        RenderTexture.active = c.targetTexture;
        picture.ReadPixels(new Rect(0, 0, picture.width, picture.height), 0, 0);
        return picture.GetPixels32().Count(p => p.r > 200 && p.b > 200 && p.g < 90);
    }

    private static void Photo(Dictionary<string, string> a)
    {
        GameObject copy = Copy(null), eye = new GameObject("_BearCamera") { hideFlags = HideFlags.HideAndDontSave };
        int w = a.ContainsKey("w") ? int.Parse(a["w"]) : 1280, h = a.ContainsKey("h") ? int.Parse(a["h"]) : 800;
        RenderTexture target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
        try
        {
            Stand(copy, Numbers(a["to"]));
            Camera his = Object.FindObjectOfType<PlayerController>().GetComponentInChildren<Camera>(), c = eye.AddComponent<Camera>();
            c.CopyFrom(his);
            c.cullingMask = ~0;
            c.targetTexture = target;
            c.fieldOfView = a.ContainsKey("fov") ? Numbers(a["fov"])[0] : 60f;
            UniversalAdditionalCameraData mine = c.GetUniversalAdditionalCameraData(), from = his.GetUniversalAdditionalCameraData();
            mine.renderPostProcessing = from.renderPostProcessing;
            mine.volumeLayerMask = from.volumeLayerMask;
            float[] at = Numbers(a["at"]);
            c.transform.position = Eyes(at[0], at[2], at[1]);
            if (a.ContainsKey("yaw"))
                c.transform.rotation = Quaternion.Euler(a.ContainsKey("pitch") ? Numbers(a["pitch"])[0] : 0f, Numbers(a["yaw"])[0], 0f);
            else
                c.transform.LookAt(copy.transform.position + Vector3.up * 1.2f);
            c.Render();
            RenderTexture.active = target;
            Texture2D o = new Texture2D(w, h, TextureFormat.RGB24, false);
            o.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "Hut", "shots", a["name"] + ".jpg"), o.EncodeToJPG(90));
            Object.DestroyImmediate(o);
            say("photo " + a["name"] + ", bear " + Vector3.Distance(c.transform.position, copy.transform.position).ToString("F0") + " m away");
        }
        finally
        {
            RenderTexture.active = null;
            Away(copy);
            Object.DestroyImmediate(eye);
            Object.DestroyImmediate(target);
        }
    }

    private static void Away(GameObject copy)
    {
        foreach (MeshFilter f in copy.GetComponentsInChildren<MeshFilter>())
            Object.DestroyImmediate(f.sharedMesh);
        Object.DestroyImmediate(copy);
    }

    private static float[] Numbers(string text)
    {
        return text.Split(',').Select(t => float.Parse(t.Trim(), CultureInfo.InvariantCulture)).ToArray();
    }
}
