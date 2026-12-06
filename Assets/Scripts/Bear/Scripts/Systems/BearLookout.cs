using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearLookout - how the bear can see the player again (07 'stalking:
// how the bear searches with its eyes', 6.12, D-97).
//
// The bear lost sight of the player. This answers AT ONCE, with rays,
// which way works - it does not try one way after another (contact
// again in ~3 s). In this order:
//   0) from here - the rays already reach where he probably is (only
//      the head looked away): it just turns there;
//   1) a step aside - points on rings 1.5 / 3 / 6 m: from where it sees
//      the place he probably is and stays the most hidden from him;
//   2) rear up - no step aside, but from the eyes on hind legs the ray
//      goes over the bush. That is the bush height check: a bush taller
//      than the eyes stops the ray, so it does not rear up for nothing;
//   3) head out of the bush - only as the last resort (tall thick
//      bushes): a step forward until the eyes leave the bush, the body
//      stays inside (looks cheap - 07).
// Rays and the NavMesh = the bear knows its own forest (07, D-97).
// It only answers; BearStalkState moves the bear.
// =====================================================================
public class BearLookout : MonoBehaviour
{
    public enum Kind { None, Here, SideStep, RearUp, HeadOut }

    public struct Plan
    {
        public Kind kind;
        public Vector3 point;       // where to stand (here / side step / head out); rear up - where it is
        public float view;          // 0..1 - how well it sees the place he probably is from there
        public float open;          // 0..1 - how open it is to him there
        public float distance;      // m from the bear to the point
    }

    [Header("Step aside")]
    [Tooltip("Rings of points around the bear (m).")]
    public float[] rings = { 1.5f, 3f, 6f };
    [Tooltip("Points on each ring.")]
    public int pointsPerRing = 8;
    [Tooltip("It sees him from a point when his chest is at least this visible (0..1; one bush = 0.5).")]
    [Range(0f, 1f)] public float seeThreshold = 0.5f;
    [Tooltip("A step aside is good only if the bear stays at most this open to him there (0..1).")]
    [Range(0f, 1f)] public float maxOpen = 0.6f;
    [Tooltip("The NavMesh path to the point may be at most this x the straight line (a fence - no).")]
    public float maxPathRatio = 1.6f;

    [Header("Hind legs")]
    [Tooltip("Eyes on hind legs above the ground (m). The log measures the real one: '[Stalk] LOOK: on hind legs - eyes at X m'.")]
    public float hindEyeHeight = 2.4f;

    [Header("Head out of the bush (last resort)")]
    [Tooltip("The furthest step forward (m).")]
    public float headOutMax = 3f;
    [Tooltip("From the bear's root to its eyes along the body (m). 0 - measured from the Eyes object.")]
    public float headReach = 0f;
    [Tooltip("Eyes inside a bush: a sphere of this radius (m) touches a Foliage collider.")]
    public float eyeRadius = 0.15f;

    private BearVision vision;
    private NavMeshPath path;

    public string LastReport { get; private set; } = "";     // what it checked - for the log

    private void Awake()
    {
        vision = GetComponent<BearVision>();
    }

    // ---------------------------------------------------------------
    // The decision. target - his chest where he probably is; playerEye -
    // his eyes there; player - his transform (rays that reach him = seen).
    // ---------------------------------------------------------------
    public Plan Find(Vector3 target, Vector3 playerEye, Transform player, float eyeHeight, float bodyHeight,
                     bool allowRear, bool allowHeadOut, float maxRing)
    {
        Plan none = new Plan { kind = Kind.None };
        if (vision == null)
            vision = GetComponent<BearVision>();
        if (vision == null)
            return none;

        Vector3 here = OnNavMesh(transform.position, 2f);

        // 0) From here: the head only has to turn.
        float viewHere = View(here + Vector3.up * eyeHeight, target, player);
        if (viewHere >= seeThreshold)
        {
            LastReport = "from here the rays reach him (" + Pct(viewHere) + ")";
            return new Plan { kind = Kind.Here, point = here, view = viewHere, open = Open(here, playerEye, player, bodyHeight) };
        }

        // 1) A step aside.
        Plan best = none;
        float bestScore = float.MinValue;
        int seeing = 0, tooOpen = 0;
        for (int r = 0; r < rings.Length; r++)
        {
            float radius = rings[r];
            if (radius > maxRing + 0.01f)
                continue;

            for (int i = 0; i < pointsPerRing; i++)
            {
                float angle = (i + (r % 2) * 0.5f) * 360f / pointsPerRing;
                Vector3 candidate = here + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1f, NavMesh.AllAreas))
                    continue;

                float view = View(hit.position + Vector3.up * eyeHeight, target, player);
                if (view < seeThreshold)
                    continue;
                seeing++;

                float open = Open(hit.position, playerEye, player, bodyHeight);
                if (open > maxOpen)
                {
                    tooOpen++;
                    continue;
                }

                float distance = Flat(hit.position - here).magnitude;
                if (!PathOk(here, hit.position, distance))
                    continue;

                float score = (1f - open) * 2f + view - distance / 6f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new Plan { kind = Kind.SideStep, point = hit.position, view = view, open = open, distance = distance };
                }
            }
        }
        if (best.kind == Kind.SideStep)
        {
            LastReport = "step aside: " + seeing + " points see him, " + tooOpen + " too open";
            return best;
        }

        // 2) Hind legs: the ray from the raised eyes goes over the bush.
        float viewHind = View(here + Vector3.up * hindEyeHeight, target, player);
        if (allowRear && viewHind >= seeThreshold)
        {
            LastReport = "no step aside (" + seeing + " see him, " + tooOpen + " too open); on hind legs " + Pct(viewHind) + ", standing " + Pct(viewHere);
            return new Plan { kind = Kind.RearUp, point = here, view = viewHind, open = Open(here, playerEye, player, bodyHeight) };
        }

        // 3) Head out of the bush - the last resort.
        if (allowHeadOut)
        {
            Vector3 dir = Flat(target - here);
            if (dir.sqrMagnitude > 0.01f)
            {
                dir.Normalize();
                float reach = HeadReach();
                for (float step = 0.5f; step <= headOutMax + 0.01f; step += 0.5f)
                {
                    if (!NavMesh.SamplePosition(here + dir * step, out NavMeshHit hit, 0.6f, NavMesh.AllAreas))
                        break;
                    Vector3 eye = hit.position + dir * reach + Vector3.up * eyeHeight;
                    if (InBush(eye))
                        continue;
                    float view = View(eye, target, player);
                    if (view >= seeThreshold)
                    {
                        LastReport = "no step aside, hind legs " + Pct(viewHind) + " - head out " + step.ToString("F1") + " m";
                        return new Plan { kind = Kind.HeadOut, point = hit.position, view = view,
                                          open = Open(hit.position, playerEye, player, bodyHeight), distance = step };
                    }
                    break;                                  // eyes out of the bush and still nothing - no use going on
                }
            }
        }

        LastReport = "nothing: step aside " + seeing + " see him (" + tooOpen + " too open), hind legs " + Pct(viewHind) +
                     (allowRear ? "" : " (not allowed)") + (allowHeadOut ? ", head out - no" : "");
        return none;
    }

    // The real eyes are inside a bush right now (head out: stop when they leave it).
    public bool EyesInBush()
    {
        return vision != null && InBush(EyePosition());
    }

    // The real eye height above the root (measured on hind legs for the log).
    public float EyeHeightNow()
    {
        return EyePosition().y - transform.position.y;
    }

    // ---------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------
    private float View(Vector3 eye, Vector3 target, Transform player)
    {
        return LineOfSight.PointVisibility(eye, target, player, transform,
                                           vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
    }

    // How open the bear would be to him at the point: body and head (2 rays).
    private float Open(Vector3 point, Vector3 playerEye, Transform player, float bodyHeight)
    {
        Vector3 body = point + Vector3.up * bodyHeight;
        Vector3 head = body + Vector3.up * 0.35f;
        float a = LineOfSight.PointVisibility(playerEye, body, transform, player,
                                              vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
        float b = LineOfSight.PointVisibility(playerEye, head, transform, player,
                                              vision.blockingLayers, vision.foliageLayers, vision.foliageBlock);
        return (a + b) * 0.5f;
    }

    private bool PathOk(Vector3 from, Vector3 to, float straight)
    {
        if (straight < 1f)
            return true;
        if (path == null)
            path = new NavMeshPath();
        if (!NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
            return false;

        Vector3[] corners = path.corners;
        float length = 0f;
        for (int i = 1; i < corners.Length; i++)
            length += Vector3.Distance(corners[i - 1], corners[i]);
        return length <= straight * maxPathRatio + 0.5f;
    }

    private bool InBush(Vector3 eye)
    {
        return Physics.CheckSphere(eye, eyeRadius, vision.foliageLayers, QueryTriggerInteraction.Collide);
    }

    private Vector3 EyePosition()
    {
        return vision != null && vision.eyes != null ? vision.eyes.position : transform.position + Vector3.up * vision.eyeHeight;
    }

    private float HeadReach()
    {
        if (headReach > 0f)
            return headReach;
        if (vision != null && vision.eyes != null)
            return Mathf.Max(0.3f, Vector3.Dot(vision.eyes.position - transform.position, transform.forward));
        return 1f;
    }

    private static Vector3 OnNavMesh(Vector3 point, float radius)
    {
        return NavMesh.SamplePosition(point, out NavMeshHit hit, radius, NavMesh.AllAreas) ? hit.position : point;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    private static string Pct(float value)
    {
        return Mathf.RoundToInt(value * 100f) + "%";
    }
}
