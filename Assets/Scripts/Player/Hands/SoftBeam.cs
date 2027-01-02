using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// ---------------------------------------------------------------
// The shape of the flashlight's light (1.01.2027): a small bright middle,
// then weaker and weaker, and a faint edge of the whole circle.
// Flashlight turns it on and says when to shine; the box "Use Soft Beam"
// there brings the old beam with spots back.
//
// Why not a picture in the beam (light cookie): it is counted for every
// pixel of the screen and cost 6-8 ms. Here are two plain lights instead:
//   wide   - the old light of the flashlight, with shadows;
//   middle - a small one without shadows, made here when it is needed.
// The edge is a black ring right before the glass that only the shadows
// of the wide light see: the shadows are counted anyway.
// Two lights need "Per Object Limit" 2 in the URP asset.
// ---------------------------------------------------------------
public class SoftBeam : MonoBehaviour
{
    public Light wide;
    [Tooltip("Any plain material: the ring itself is never seen.")]
    public Material ringMaterial;

    [Header("The whole circle")]
    [Tooltip("How wide the light goes, degrees. It gets weaker all the way to there.")]
    [Range(20f, 90f)] public float wideAngle = 55f;
    [Tooltip("Where the circle ends, degrees from its middle. A half of Wide Angle - no edge at all, less - the edge is clearer.")]
    [Range(5f, 45f)] public float edgeAngle = 23.5f;
    public float wideBrightness = 1.2f;
    [Tooltip("This part of the circle is equally bright, degrees. 0 - weaker all the way from the middle. Made the light weaker and the circle seems smaller - give more here, it comes back.")]
    [Range(0f, 90f)] public float wideCore = 0f;

    [Header("The bright middle")]
    [Range(5f, 60f)] public float middleAngle = 24f;
    [Tooltip("This part of the middle is equally bright, degrees.")]
    [Range(0f, 60f)] public float middleCore = 11f;
    public float middleBrightness = 2.75f;
    [Tooltip("Right before his feet or at a wall the middle is weaker: this part of its brightness at 3 m, all of it from 10 m.")]
    [Range(0f, 1f)] public float middleNearBy = 0.5f;

    [Header("The eyes get used to it")]
    [Tooltip("The light is made for the distance he looks at. From - to, m.")]
    public float nearest = 1.8f;
    public float furthest = 32f;
    [Tooltip("Things in the light may be so many times nearer than that distance; nearer ones make the light weaker, so they do not burn out.")]
    public float nearerThings = 2.2f;
    public float adaptTime = 0.25f;

    public bool IsOn { get; private set; }
    public Light Middle { get { return middle; } }
    public float WideFor { get { return wideFor; } }            // the distances the two lights are made for now
    public float MiddleFor { get { return middleFor; } }

    private const float RingAway = 0.3f;                        // m before the glass
    private const uint RingLayer = 1u << 7;                     // only the wide light sees the ring: the moon must not draw its shadow

    private Light middle;
    private MeshRenderer ring;
    private float ringMadeFor;
    private float wideFor, middleFor;
    private int bushes;

    // How the wide light was before: the old beam gets it back.
    private Texture oldPicture;
    private float oldAngle, oldInner, oldNear;

    private void OnDisable()
    {
        Switch(false, false);
    }

    private void OnDestroy()
    {
        Clear();
    }

    public void Switch(bool on, bool shadows)
    {
        if (on && !IsOn)
        {
            if (middle == null)
                Build();
            oldPicture = wide.cookie;
            oldAngle = wide.spotAngle;
            oldInner = wide.innerSpotAngle;
            oldNear = wide.shadowNearPlane;
            wide.cookie = null;
            wide.shadowNearPlane = 0.1f;                        // the ring is closer than the old plane
        }
        else if (!on && IsOn && wide != null)
        {
            wide.cookie = oldPicture;
            wide.spotAngle = oldAngle;
            wide.innerSpotAngle = oldInner;
            wide.shadowNearPlane = oldNear;
        }
        IsOn = on;
        if (middle != null)
            middle.enabled = on;
        if (ring != null)
            ring.enabled = on && shadows;
    }

    // Every frame, after the wide light is turned where he looks. dt < 0 - at once.
    public void Shine(Transform eyes, float dt)
    {
        wide.spotAngle = wideAngle;
        wide.innerSpotAngle = Mathf.Min(wideCore, wideAngle);
        middle.spotAngle = middleAngle;
        middle.innerSpotAngle = Mathf.Min(middleCore, middleAngle);
        if (ringMadeFor != edgeAngle)
            ShapeRing();
        Transform glass = wide.transform;
        ring.transform.SetPositionAndRotation(glass.position, glass.rotation);

        float free = FreeWay(eyes);
        float part = dt < 0f ? 1f : 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, adaptTime));
        wideFor = Mathf.Lerp(wideFor, MadeFor(glass, free, wideAngle), part);
        middleFor = Mathf.Lerp(middleFor, MadeFor(glass, free, middleAngle), part);
        // Light weakens with the square of the distance, so its strength grows with it.
        wide.intensity = wideBrightness * wideFor * wideFor;
        middle.intensity = middleBrightness * Mathf.Lerp(middleNearBy, 1f, Mathf.InverseLerp(3f, 10f, middleFor)) * middleFor * middleFor;
    }

    // The same question as Flashlight.FreeWay, only further: how far the middle of the screen is free.
    private float FreeWay(Transform eyes)
    {
        if (Physics.CheckSphere(eyes.position, 0.3f, bushes, QueryTriggerInteraction.Collide))
            return nearest;
        float free = furthest;
        if (Physics.Raycast(eyes.position, eyes.forward, out RaycastHit solid, free, ~0, QueryTriggerInteraction.Ignore))
            free = solid.distance;
        if (Physics.Raycast(eyes.position, eyes.forward, out RaycastHit bush, free, bushes, QueryTriggerInteraction.Collide))
            free = bush.distance;
        return Mathf.Max(nearest, free);
    }

    // Two circles of six rays inside the light: something much nearer than the middle would burn out.
    // At the edge the light is weaker, so things may be a little nearer there.
    private float MadeFor(Transform glass, float free, float angle)
    {
        float far = free / nearerThings, made = free;
        for (int i = 0; i < 12; i++)
        {
            float off = i < 6 ? 0.35f : 0.7f;
            Vector3 way = glass.rotation * Quaternion.AngleAxis(i * 60f, Vector3.forward) * Quaternion.AngleAxis(angle * 0.5f * off, Vector3.right) * Vector3.forward;
            if (Physics.Raycast(glass.position, way, out RaycastHit hit, far, ~0, QueryTriggerInteraction.Ignore) && hit.distance > 0.6f)
                made = Mathf.Min(made, hit.distance * nearerThings / (1f - 0.25f * off));
        }
        return made;
    }

    // ---------------------------------------------------------------
    private void Build()
    {
        bushes = LayerMask.GetMask("Foliage");

        middle = Instantiate(wide.gameObject, wide.transform).GetComponent<Light>();
        middle.name = "Beam_Middle";
        middle.transform.localPosition = Vector3.zero;
        middle.transform.localRotation = Quaternion.identity;
        middle.cookie = null;
        middle.shadows = LightShadows.None;

        // Not a child: the flashlight is stretched, the ring under it would be skewed.
        GameObject go = new GameObject("Beam_Ring");
        go.AddComponent<MeshFilter>().sharedMesh = new Mesh { name = "Beam_Ring" };
        ring = go.AddComponent<MeshRenderer>();
        ring.sharedMaterial = ringMaterial;
        ring.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        ring.receiveShadows = false;
        ring.renderingLayerMask = RingLayer;
        ShapeRing();

        UniversalAdditionalLightData data = wide.GetUniversalAdditionalLightData();
        data.customShadowLayers = true;
        data.shadowRenderingLayers = data.renderingLayers | RingLayer;

        if (!Application.isPlaying)                             // a photo from the editor: nothing of it may get into the scene
            go.hideFlags = middle.gameObject.hideFlags = HideFlags.HideAndDontSave;
    }

    private void ShapeRing()
    {
        const int n = 72;
        float hole = RingAway * Mathf.Tan(edgeAngle * Mathf.Deg2Rad);
        float outside = RingAway * Mathf.Tan(Mathf.Max(edgeAngle + 4f, wideAngle * 0.5f + 4f) * Mathf.Deg2Rad);
        Vector3[] points = new Vector3[n * 2];
        int[] sides = new int[n * 12];
        for (int i = 0; i < n; i++)
        {
            float a = i * 2f * Mathf.PI / n;
            Vector3 way = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            points[i * 2] = way * hole + Vector3.forward * RingAway;
            points[i * 2 + 1] = way * outside + Vector3.forward * RingAway;
            int b = i * 2, c = (i + 1) % n * 2, k = i * 12;
            sides[k] = b; sides[k + 1] = b + 1; sides[k + 2] = c; sides[k + 3] = b + 1; sides[k + 4] = c + 1; sides[k + 5] = c;       // both sides
            sides[k + 6] = b; sides[k + 7] = c; sides[k + 8] = b + 1; sides[k + 9] = b + 1; sides[k + 10] = c; sides[k + 11] = c + 1;
        }
        Mesh mesh = ring.GetComponent<MeshFilter>().sharedMesh;
        mesh.Clear();
        mesh.vertices = points;
        mesh.triangles = sides;
        mesh.RecalculateBounds();
        ringMadeFor = edgeAngle;
    }

    // Takes away what Build made.
    public void Clear()
    {
        if (ring != null)
        {
            Remove(ring.GetComponent<MeshFilter>().sharedMesh);
            Remove(ring.gameObject);
        }
        if (middle != null)
            Remove(middle.gameObject);
    }

    private static void Remove(Object thing)
    {
        if (Application.isPlaying)
            Destroy(thing);
        else
            DestroyImmediate(thing);
    }
}
