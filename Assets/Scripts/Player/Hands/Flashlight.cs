using UnityEngine;

// ---------------------------------------------------------------
// The flashlight in the hand (30.12). PlayerHands lifts and hides it.
//   the right mouse button - on / off, only while it is in the hand
//   (it was F: too far from W + Shift when he runs).
//   Put away - it switches off by itself.
// The light starts at the glass and goes where the camera looks.
//
// The bear does not see this light yet. When it does (D-17: from
// 100-150 m), its eyes will read IsLit and nothing here has to change.
// ---------------------------------------------------------------
[DefaultExecutionOrder(50)]        // after PlayerHands: the glass is already in its place
public class Flashlight : HandItem
{
    public KeyCode lightKey = KeyCode.Mouse1;

    [Header("Parts")]
    public Light beam;
    public Renderer bulb;
    public Material bulbOff;
    public Material bulbOn;

    [Header("Brightness")]
    [Tooltip("How bright the place is that he looks at. The moon is about 0.5.")]
    public float brightness = 2.2f;
    [Tooltip("The eyes get used to it: a near wall does not burn out, a far tree is still seen. From - to, m.")]
    public float nearest = 1.8f;
    public float furthest = 14f;
    public float adaptTime = 0.25f;

    [Header("Direction")]
    [Tooltip("At this distance the middle of the beam meets the middle of the screen, m.")]
    public float aimDistance = 12f;
    [Tooltip("The beam comes a little after the look, s. 0 - at once.")]
    public float followTime = 0.05f;

    [Header("Shadows (cost FPS)")]
    public bool castShadows = true;

    [Header("The new beam (1.01): bright middle, faint edge")]
    [Tooltip("Off - the old beam with spots, about 6 ms dearer. May be changed in Play. Its numbers are in Soft Beam; Brightness, Nearest and Furthest here are for the old one.")]
    public bool useSoftBeam = true;
    public SoftBeam softBeam;

    public bool IsLit { get; private set; }

    private Transform eyes;
    private Quaternion aim;
    private float distance;
    private int bushes;

    private void OnEnable()
    {
        SetLight(false);
    }

    public override void LeaveHand()
    {
        base.LeaveHand();
        SetLight(false);
    }

    private void Update()
    {
        if (InHand && Input.GetKeyDown(lightKey))
            SetLight(!IsLit);
    }

    private void LateUpdate()
    {
        if (IsLit)
            Point(Time.deltaTime);
    }

    public void SetLight(bool on)
    {
        IsLit = on;
        bushes = LayerMask.GetMask("Foliage");
        beam.enabled = on;
        beam.shadows = castShadows ? LightShadows.Hard : LightShadows.None;
        if (softBeam != null)
            softBeam.Switch(on && useSoftBeam, castShadows);
        if (bulb != null)
            bulb.sharedMaterial = on ? bulbOn : bulbOff;
        if (on)
            Point(-1f);
    }

    // Turns the beam to the middle of the screen and sets its strength.
    // Light weakens with the square of the distance, so the strength grows
    // with it: the place in the middle stays equally bright. dt < 0 - at once.
    private void Point(float dt)
    {
        if (eyes == null)
            eyes = GetComponentInParent<Camera>().transform;

        Quaternion look = Quaternion.LookRotation(eyes.position + eyes.forward * aimDistance - beam.transform.position, eyes.up);
        aim = dt < 0f || followTime <= 0f ? look : Quaternion.Slerp(aim, look, 1f - Mathf.Exp(-dt / followTime));
        beam.transform.rotation = aim;

        if (softBeam != null)
        {
            if (softBeam.IsOn != useSoftBeam)           // the box was changed in Play
                softBeam.Switch(useSoftBeam, castShadows);
            if (useSoftBeam)
            {
                softBeam.Shine(eyes, dt);
                return;
            }
        }

        float free = FreeWay();
        distance = dt < 0f ? free : Mathf.Lerp(distance, free, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, adaptTime)));
        beam.intensity = brightness * distance * distance;
    }

    // How far the middle of the screen is free. Bushes are triggers, so they are
    // asked separately; a ray does not notice the bush it starts in - the sphere does.
    private float FreeWay()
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
}
