using UnityEngine;

// =====================================================================
// BearTurnLean - a heavy body leans into a turn (28.12, D-149).
//
// Test 28.12: at full speed the bear went round a turn upright, as if it
// had no weight. This tilts the skeleton to the inside of the turn - the
// more, the faster it goes and the sharper it turns. Only the look; the
// way it runs is up to the state (BearHuntState: speed, grip).
//
// Off until a state sets Active (only the hunt does). Lives next to
// BearGroundAlign and turns the same bone after it: slope first, then the
// lean. Before the Animator runs (Update) the lean is taken off again, so
// it never adds up and BearGroundAlign sees exactly what it wrote.
// =====================================================================
[DefaultExecutionOrder(400)]                                // after BearGroundAlign, before BearHeadLook (500)
public class BearTurnLean : MonoBehaviour
{
    [Tooltip("The lean (deg) in a turn as sharp as 1 g.")]
    public float leanPerG = 9f;
    [Tooltip("Never more than this (deg): the outer paws leave the ground.")]
    public float maxLean = 9f;
    [Tooltip("How fast the body goes into the lean (s).")]
    public float smoothTime = 0.2f;

    public bool Active { get; set; }

    private Transform bone;
    private BearMovement movement;
    private Vector3 lastPosition;
    private Vector3 lastCourse;
    private float lean;
    private float leanVelocity;
    private bool applied;
    private Vector3 cleanPosition;                          // the bone without the lean
    private Quaternion cleanRotation;

    private void Start()
    {
        movement = GetComponent<BearMovement>();
        BearGroundAlign align = GetComponent<BearGroundAlign>();
        bone = align != null ? align.skeletonRoot : null;
        lastPosition = transform.position;
        if (bone == null || movement == null)
        {
            Debug.LogWarning("[Lean] BearGroundAlign with its Skeleton Root is needed - no lean in turns.");
            enabled = false;
        }
    }

    private void Update()
    {
        TakeOff();
    }

    private void OnDisable()
    {
        TakeOff();
        lean = 0f;
        leanVelocity = 0f;
    }

    private void TakeOff()
    {
        if (applied && bone != null)
        {
            bone.localPosition = cleanPosition;
            bone.localRotation = cleanRotation;
        }
        applied = false;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        Vector3 course = transform.position - lastPosition;
        course.y = 0f;
        lastPosition = transform.position;
        if (dt < 0.0001f)
            return;

        // How sharp the turn is: sideways acceleration = speed x turn rate.
        float target = 0f;
        float speed = movement.CurrentSpeed;
        if (Active && speed > 4f && course.sqrMagnitude > 0.0001f)
        {
            if (lastCourse.sqrMagnitude > 0.0001f)
            {
                float rate = Vector3.SignedAngle(lastCourse, course, Vector3.up) * Mathf.Deg2Rad / dt;
                target = Mathf.Clamp(speed * rate / 9.8f * leanPerG, -maxLean, maxLean);
            }
            lastCourse = course;
        }
        else
            lastCourse = Vector3.zero;

        lean = Mathf.SmoothDamp(lean, target, ref leanVelocity, smoothTime);
        if (Mathf.Abs(lean) < 0.1f)
            return;

        cleanPosition = bone.localPosition;
        cleanRotation = bone.localRotation;
        applied = true;
        // Around the line on the ground under it. A turn to the right (+) - the right side goes down.
        bone.RotateAround(transform.position, transform.forward, -lean);
    }
}
