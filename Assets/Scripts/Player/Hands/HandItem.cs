using UnityEngine;

// ---------------------------------------------------------------
// Anything the player can hold in his hand: a flashlight now, the oil
// lamp and other things later (30.12). The object stands under the
// camera; PlayerHands lifts it from under the screen and puts it away.
// The item itself knows only its place in the view and its own work.
// ---------------------------------------------------------------
public abstract class HandItem : MonoBehaviour
{
    [Header("Place in the view (from the camera: x right, y up, z forward, m)")]
    public Vector3 heldPosition = new Vector3(0.25f, -0.17f, 0.40f);
    public Vector3 heldRotation = new Vector3(-6f, -7f, 0f);

    [Header("Under the screen: how far down and how it leans")]
    public Vector3 hiddenShift = new Vector3(0.03f, -0.30f, -0.10f);
    public Vector3 hiddenLean = new Vector3(38f, 0f, -8f);
    public float raiseTime = 0.45f;
    public float lowerTime = 0.35f;

    // true - it is all the way up and may be used.
    public bool InHand { get; private set; }

    // PlayerHands calls these two: it is up / it starts going down.
    public virtual void EnterHand()
    {
        InHand = true;
    }

    public virtual void LeaveHand()
    {
        InHand = false;
    }
}
