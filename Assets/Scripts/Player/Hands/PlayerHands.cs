using UnityEngine;

// ---------------------------------------------------------------
// The hands of the player: one thing at a time (30.12). On the Player.
//   key 1 - takes the thing of slot 1 (it comes up from under the screen),
//   key 1 again - puts it away (it dives back).
//
// For the inventory later: it fills 'slots' or calls Take(item) and
// PutAway() itself, and reads Current. Nothing else has to change.
// If something is already in the hand, Take() first puts it away.
// ---------------------------------------------------------------
public class PlayerHands : MonoBehaviour
{
    [Tooltip("Off - the hands are always empty, as before 30.12.")]
    public bool useHands = true;

    [Header("What he carries")]
    [Tooltip("Slot 1, 2, 3... - keys 1, 2, 3...")]
    public HandItem[] slots = new HandItem[0];
    public KeyCode firstSlotKey = KeyCode.Alpha1;

    [Header("The hand is alive")]
    [Tooltip("The thing stays a little behind when the player turns, degrees.")]
    public float swayAngle = 3f;
    [Tooltip("It goes up and down while he walks, m.")]
    public float bobHeight = 0.007f;
    [Tooltip("One step, m.")]
    public float stepLength = 1.7f;

    // What is in the hand now (also on its way up or down), null - nothing.
    public HandItem Current { get; private set; }

    private Transform eyes;
    private Vector3 lastPlace;
    private HandItem next;          // waits until the hand is free
    private bool goingDown;
    private float raised;           // 0 - under the screen, 1 - in the hand
    private float walked;
    private float strength;         // of the steps: 0 - stands, 1 - walks
    private float lastYaw;
    private float lastPitch;
    private Vector2 sway;

    private void Awake()
    {
        eyes = GetComponentInChildren<Camera>().transform;
        lastPlace = transform.position;
        foreach (HandItem item in slots)
        {
            if (item == null)
                continue;
            item.transform.SetParent(eyes, false);
            item.gameObject.SetActive(false);       // hidden things cost nothing
        }
    }

    // ---------------------------------------------------------------
    // Keys. The inventory will do the same with Take() and PutAway().
    // ---------------------------------------------------------------
    private void Update()
    {
        if (useHands)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null || !Input.GetKeyDown(firstSlotKey + i))
                    continue;
                if (Current == slots[i] && !goingDown)
                    PutAway();
                else
                    Take(slots[i]);
            }
        }
        else if (Current != null)
            PutAway();

        Move();
    }

    public void Take(HandItem item)
    {
        if (item == null || (item == Current && !goingDown))
            return;

        if (item == Current)        // he changed his mind while it was going down
        {
            next = null;
            goingDown = false;
        }
        else if (Current == null)
            Begin(item);
        else                        // first the old thing goes away
        {
            PutAway();
            next = item;
        }
    }

    public void PutAway()
    {
        next = null;
        if (Current == null || goingDown)
            return;
        goingDown = true;
        Current.LeaveHand();
    }

    // ---------------------------------------------------------------
    // The way up and down.
    // ---------------------------------------------------------------
    private void Begin(HandItem item)
    {
        Current = item;
        raised = 0f;
        goingDown = false;
        item.gameObject.SetActive(true);
    }

    private void Move()
    {
        if (Current == null)
            return;

        float time = goingDown ? Current.lowerTime : Current.raiseTime;
        raised = Mathf.MoveTowards(raised, goingDown ? 0f : 1f, Time.deltaTime / Mathf.Max(0.01f, time));

        if (!goingDown && raised >= 1f && !Current.InHand)
            Current.EnterHand();

        if (goingDown && raised <= 0f)
        {
            Current.gameObject.SetActive(false);
            Current = null;
            goingDown = false;
            if (next != null)
            {
                HandItem item = next;
                next = null;
                Begin(item);
            }
        }
    }

    // After the camera has turned (PlayerController.Update).
    private void LateUpdate()
    {
        if (Current == null)
            return;

        float up = raised * raised * (3f - 2f * raised);        // soft start and soft end
        Vector3 place = Current.heldPosition + Current.hiddenShift * (1f - up);
        Quaternion turn = Quaternion.Euler(Current.heldRotation) * Quaternion.Euler(Current.hiddenLean * (1f - up));

        Current.transform.localPosition = place + Steps();
        Current.transform.localRotation = Sway() * turn;
    }

    // Up and down with the steps, a bit to the side with every second one.
    private Vector3 Steps()
    {
        // CharacterController.velocity knows only the last Move() of the frame (the fall), so the way is measured here.
        Vector3 way = transform.position - lastPlace;
        lastPlace = transform.position;
        way.y = 0f;
        float step = Mathf.Min(way.magnitude, 0.5f);
        walked += step;
        float speed = step / Mathf.Max(0.001f, Time.deltaTime);
        strength = Mathf.MoveTowards(strength, Mathf.Clamp01(speed / 3f), Time.deltaTime * 4f);
        float phase = walked / Mathf.Max(0.1f, stepLength) * Mathf.PI;
        return new Vector3(Mathf.Cos(phase) * 0.6f, -Mathf.Abs(Mathf.Sin(phase)), 0f) * bobHeight * strength;
    }

    // The thing stays behind the look and catches up.
    private Quaternion Sway()
    {
        float yaw = eyes.eulerAngles.y, pitch = eyes.eulerAngles.x, dt = Mathf.Max(0.001f, Time.deltaTime);
        Vector2 speed = new Vector2(Mathf.DeltaAngle(lastYaw, yaw), Mathf.DeltaAngle(lastPitch, pitch)) / dt;
        lastYaw = yaw;
        lastPitch = pitch;
        Vector2 aim = Vector2.ClampMagnitude(-speed / 200f, 1f) * swayAngle;        // 200 degrees a second - the full angle
        sway = Vector2.Lerp(sway, aim, 1f - Mathf.Exp(-dt * 9f));
        return Quaternion.Euler(sway.y, sway.x, 0f);
    }
}
