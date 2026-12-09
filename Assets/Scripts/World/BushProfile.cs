using UnityEngine;

// =====================================================================
// BushProfile - what kind of bush this is (09_Bushes.md p. 2, 9.12).
// Put it on a bush prefab (the object with the Foliage trigger or its
// parent). The bush stays on the Foliage layer: it still slows the player
// down and rustles, but hides as much as it says here instead of the
// normal Foliage value (BearVision / PlayerSightOfBear: 0.5).
// Dry sparse bushes (BushDry_A / B - twigs with a little grey leaf):
// 0.2 -> behind one such bush the bear sees a walking player from ~64 m
// instead of 80, behind four - from ~33 m.
// The same rule for the bear's eyes and the player's (LineOfSight).
// =====================================================================
public class BushProfile : MonoBehaviour
{
    [Tooltip("Off - this bush hides like any Foliage bush (x0.5), as before 9.12.")]
    public bool useOwnSightBlock = true;

    [Tooltip("How much of the view this bush takes (0..1): a dense Foliage bush 0.5, a dry sparse bush 0.2 (pencil).")]
    [Range(0f, 1f)] public float sightBlock = 0.2f;
}
