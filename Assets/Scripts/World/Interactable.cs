using System.Collections.Generic;
using UnityEngine;

// ---------------------------------------------------------------
// Anything the player can use with the left mouse button: a door now,
// things to take later (29.12). PlayerInteraction finds these objects,
// lights up the point in the middle of the screen and calls Use().
// The object itself knows nothing about the screen or the keys.
// ---------------------------------------------------------------
public abstract class Interactable : MonoBehaviour
{
    // Everything that can be used now. Short list - no search in the scene.
    public static readonly List<Interactable> All = new List<Interactable>();

    protected virtual void OnEnable()
    {
        All.Add(this);
    }

    protected virtual void OnDisable()
    {
        All.Remove(this);
    }

    // false - the click would do nothing now (a door on its way).
    public virtual bool CanUse
    {
        get { return true; }
    }

    // The place the distance to the player is measured to.
    public virtual Vector3 Middle
    {
        get { return transform.position; }
    }

    public abstract void Use(Transform player);
}
