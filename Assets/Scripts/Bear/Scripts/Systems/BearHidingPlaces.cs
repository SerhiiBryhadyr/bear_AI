using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// BearHidingPlaces - where could a man be hiding around here?
// (07 p. 12, first version; 22.12, D-122; idea 8.12 "key hiding places").
//
// Only an answer, no movement: BearFaceOffState.HidingCheck asks it after
// the place where the bear saw him last turned out to be empty.
//   1. takes the real things around: bushes (Foliage), rocks, props -
//      big enough to hide a man, not huge (buildings, fences);
//   2. the circle is shifted to where he was going (D-39: the heading);
//   3. rates them: nearer, bigger, in his direction - first;
//   4. returns the best ones, in the order the bear walks them.
// Honest: it does not know where the player is. Painted terrain trees are
// part of the terrain collider - they are not in the list.
// "static" = no component: any script just calls BearHidingPlaces.Find(...).
// =====================================================================
public static class BearHidingPlaces
{
    public struct Place
    {
        public string name;
        public Vector3 centre;
        public float radius;        // half its width (m)
        public Vector3 behind;      // the side the bear could not see, on the NavMesh
        public float score;         // lower = checked earlier
    }

    private const float MinHeight = 0.9f;       // lower - a man does not hide behind it
    private const float MinRadius = 0.4f;
    private const float MaxRadius = 6f;         // wider - a building or a fence, not a hiding place
    private const float MinBushBlock = 0.4f;    // sparse dry bushes hide nobody
    private const float MergeWithin = 2f;       // things this close = one hiding place

    // place   - where it saw him last; heading - his movement then (zero = he stood);
    // from    - where the bear looked from: "behind" is the side away from it.
    public static void Find(Vector3 place, Vector3 heading, Vector3 from, float radius, float shift, int max,
                            BearVision vision, Transform bear, Transform player, List<Place> result)
    {
        result.Clear();

        heading.y = 0f;
        bool moved = heading.magnitude > 0.5f;
        Vector3 centre = moved ? place + heading.normalized * shift : place;

        int mask = vision.blockingLayers.value | vision.foliageLayers.value;
        Collider[] around = Physics.OverlapSphere(centre, radius, mask, QueryTriggerInteraction.Collide);

        foreach (Collider thing in around)
        {
            if (!HidesAMan(thing, vision, bear, player))
                continue;

            Bounds bounds = thing.bounds;
            Place p = new Place
            {
                name = thing.name,
                centre = bounds.center,
                radius = Mathf.Max(bounds.extents.x, bounds.extents.z)
            };

            Vector3 away = Flat(p.centre - from);
            away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
            Vector3 behind = p.centre + away * (p.radius + 0.8f);
            behind.y = place.y;
            if (!NavMesh.SamplePosition(behind, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                continue;                                   // the bear cannot get there
            p.behind = hit.position;

            Vector3 to = Flat(p.centre - place);
            float side = moved && to.magnitude > 1f ? Vector3.Dot(heading.normalized, to.normalized) : 0f;
            p.score = to.magnitude / Mathf.Max(1f, radius) - 0.6f * side - 0.2f * Mathf.Min(1f, p.radius / 2f);
            AddMerged(result, p);
        }

        result.Sort((a, b) => a.score.CompareTo(b.score));
        if (result.Count > max)
            result.RemoveRange(max, result.Count - max);
        OrderByWay(result, place);
    }

    private static bool HidesAMan(Collider thing, BearVision vision, Transform bear, Transform player)
    {
        if (thing is TerrainCollider || thing is CharacterController)
            return false;
        if (thing.transform.IsChildOf(bear) || (player != null && thing.transform.IsChildOf(player)))
            return false;

        bool bush = (vision.foliageLayers.value & (1 << thing.gameObject.layer)) != 0;
        if (thing.isTrigger && !bush)
            return false;                                   // a game zone

        Vector3 size = thing.bounds.size;
        float half = Mathf.Max(size.x, size.z) * 0.5f;
        if (size.y < MinHeight || half < MinRadius || half > MaxRadius)
            return false;

        if (bush)
        {
            BushProfile profile = thing.GetComponentInParent<BushProfile>();
            if (profile != null && profile.useOwnSightBlock && profile.sightBlock < MinBushBlock)
                return false;
        }
        return true;
    }

    // Bushes grow in groups: one group is one place (the better one stays).
    private static void AddMerged(List<Place> list, Place p)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (Flat(list[i].centre - p.centre).magnitude > MergeWithin)
                continue;
            if (p.score < list[i].score)
                list[i] = p;
            return;
        }
        list.Add(p);
    }

    // The nearest first, then the nearest to that one: no running to and fro.
    private static void OrderByWay(List<Place> list, Vector3 start)
    {
        Vector3 at = start;
        for (int i = 0; i < list.Count - 1; i++)
        {
            int best = i;
            for (int j = i + 1; j < list.Count; j++)
                if (Flat(list[j].behind - at).sqrMagnitude < Flat(list[best].behind - at).sqrMagnitude)
                    best = j;
            Place chosen = list[best];
            list[best] = list[i];
            list[i] = chosen;
            at = chosen.behind;
        }
    }

    private static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }
}
