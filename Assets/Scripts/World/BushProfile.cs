using UnityEngine;

// =====================================================================
// BushProfile - what kind of bush this is (09_Bushes.md p. 2, 9.12).
// Put it on a bush prefab (the object with the Foliage trigger or its
// parent). The bush stays on the Foliage layer: it still slows the player
// down and rustles, but hides as much as it says here instead of the
// normal Foliage value (BearVision / PlayerSightOfBear: 0.5).
// The same rule for the bear's eyes and the player's (LineOfSight).
//
// 10.12 (D-110): the number comes from the bush's look - Tools -> Bear ->
// Measure Bushes photographs every bush model from 8 sides and counts how
// much of its collider window (0.2-1.8 m high) leaves and twigs cover.
// A number set by hand (setByHand) is never overwritten by the tool.
// =====================================================================
public class BushProfile : MonoBehaviour
{
    [Tooltip("Off - this bush hides like any Foliage bush (x0.5), as before 9.12.")]
    public bool useOwnSightBlock = true;

    [Tooltip("How much of the view this bush takes (0..1). 10.12: written by Measure Bushes from the bush's look (0.1-0.95); 0.5 = an unmeasured Foliage bush.")]
    [Range(0f, 1f)] public float sightBlock = 0.2f;

    [Tooltip("10.12: the number above was set by hand - Measure Bushes does not overwrite it (it still writes what it measured below).")]
    public bool setByHand = false;

    [Header("Measured (Tools -> Bear -> Measure Bushes, 10.12)")]
    [Tooltip("How much of the collider window (0.2-1.8 m) the bush covers by its look, average of 8 sides. -1 = not measured.")]
    public float measuredCover = -1f;
    [Tooltip("Share of the collider window with no bush at all - the collider sticks out of the bush. -1 = not measured.")]
    public float emptyCollider = -1f;
}
