using UnityEngine;

// =====================================================================
// LineOfSight - one shared rule "how well does the eye see this point"
// (D-31: the same rules for the bear and the player).
// Used by BearVision (bear -> player) and PlayerSightOfBear
// (player -> bear).
//
// One ray from the eye to the point, hits sorted from near to far:
//   - the viewer's own colliders           -> skipped
//   - the target's colliders               -> reached: visible
//   - a collider on a foliage layer (bush) -> partial cover: every bush
//                                             keeps (1 - foliageBlock)
//                                             of what is left
//   - any other trigger (game zones)       -> skipped
//   - anything else (rock, wall, trunk)    -> hidden, 0
// Nothing in the way -> fully visible, 1.
//
// Example, foliageBlock 0.5: one bush -> 0.5, two bushes -> 0.25,
// a rock -> 0 however many bushes.
//
// "static" = no component: any script calls LineOfSight.PointVisibility(...).
// =====================================================================
public static class LineOfSight
{
    // Dense forest can give many hits on one long ray.
    private const int MaxHits = 32;
    private static readonly RaycastHit[] hits = new RaycastHit[MaxHits];

    // ---------------------------------------------------------------
    // 0..1 - how visible the point is from the eye.
    // target - whose point it is (reaching it = visible);
    // viewer - who is looking (its own colliders are ignored).
    // ---------------------------------------------------------------
    public static float PointVisibility(Vector3 eye, Vector3 point, Transform target, Transform viewer,
                                        LayerMask blockingLayers, LayerMask foliageLayers, float foliageBlock)
    {
        Vector3 direction = point - eye;
        float distance = direction.magnitude;
        if (distance < 0.01f)
            return 1f;

        // Triggers are asked for on purpose: bushes are triggers
        // (they must not stop walking, only hide).
        int mask = blockingLayers.value | foliageLayers.value;
        int count = Physics.RaycastNonAlloc(eye, direction / distance, hits, distance,
                                            mask, QueryTriggerInteraction.Collide);

        SortByDistance(count);

        float visibility = 1f;

        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = hits[i].collider;
            Transform hitTransform = hitCollider.transform;

            if (viewer != null && hitTransform.IsChildOf(viewer))
                continue;

            if (target != null && hitTransform.IsChildOf(target))
                return visibility;

            if (IsInMask(hitCollider.gameObject.layer, foliageLayers))
            {
                visibility *= 1f - FoliageBlockOf(hitCollider, foliageBlock);   // 9.12: BushProfile (dry sparse bushes)
                continue;
            }

            if (hitCollider.isTrigger)
                continue;

            return 0f;
        }

        // The target has no collider on this ray (or no collider at all):
        // the ray reached the point itself.
        return visibility;
    }

    // ---------------------------------------------------------------
    // Debug only (21.12, PlayerSightOfBear "Log Look Debug"): describes
    // what the ray from the eye to the point meets, by the same rules as
    // PointVisibility. Changes nothing - only words for the log.
    // ---------------------------------------------------------------
    public static string DescribeRay(Vector3 eye, Vector3 point, Transform target, Transform viewer,
                                     LayerMask blockingLayers, LayerMask foliageLayers)
    {
        Vector3 direction = point - eye;
        float distance = direction.magnitude;
        if (distance < 0.01f)
            return "point at the eye";

        int mask = blockingLayers.value | foliageLayers.value;
        int count = Physics.RaycastNonAlloc(eye, direction / distance, hits, distance,
                                            mask, QueryTriggerInteraction.Collide);
        SortByDistance(count);

        string bushes = "";

        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = hits[i].collider;
            Transform hitTransform = hitCollider.transform;

            if (viewer != null && hitTransform.IsChildOf(viewer))
                continue;                                               // own collider - skipped

            if (target != null && hitTransform.IsChildOf(target))
                return bushes + $"reached the bear ('{hitCollider.name}') at {hits[i].distance:F1} m";

            if (IsInMask(hitCollider.gameObject.layer, foliageLayers))
            {
                bushes += $"bush '{hitCollider.name}' at {hits[i].distance:F1} m; ";
                continue;
            }

            if (hitCollider.isTrigger)
                continue;                                               // game zone - skipped

            return bushes + $"BLOCKED by {WhatIs(hitCollider, hits[i].point)} '{hitCollider.name}' " +
                   $"(layer {LayerMask.LayerToName(hitCollider.gameObject.layer)}) at {hits[i].distance:F1} of {distance:F1} m";
        }

        return bushes + (count == 0 ? "clear, nothing on the ray" : "clear, reached the point");
    }

    // What kind of blocker it is - to tell the suspects apart (21.12).
    private static string WhatIs(Collider blocker, Vector3 hitPoint)
    {
        if (blocker is TerrainCollider)
        {
            // A tree / bush painted with Paint Trees is part of the TerrainCollider:
            // the hit is above the ground there. On the ground itself - a hill between.
            Terrain terrain = blocker.GetComponent<Terrain>();
            if (terrain == null)
                return "terrain";

            float ground = terrain.SampleHeight(hitPoint) + terrain.transform.position.y;
            return hitPoint.y > ground + 0.3f ? "TERRAIN TREE (Paint Trees" + TreeInfo(terrain, hitPoint) + ")" : "GROUND (hill)";
        }

        if (blocker.GetComponentInParent<BearAI>() != null)
            return "the BEAR'S OWN collider (not under BearBodyPoints)";

        return "solid";
    }

    // ---------------------------------------------------------------
    // Raycast hits come unsorted. Few hits -> simple insertion sort.
    // ---------------------------------------------------------------
    private static void SortByDistance(int count)
    {
        for (int i = 1; i < count; i++)
        {
            RaycastHit current = hits[i];
            int j = i - 1;

            while (j >= 0 && hits[j].distance > current.distance)
            {
                hits[j + 1] = hits[j];
                j--;
            }

            hits[j + 1] = current;
        }
    }

    // 09_Bushes p. 2 (9.12): a bush with BushProfile says how much it hides
    // itself (dry sparse bushes 0.2); any other Foliage bush - the normal value.
    private static float FoliageBlockOf(Collider bush, float normal)
    {
        BushProfile profile = bush.GetComponentInParent<BushProfile>();
        return profile != null && profile.useOwnSightBlock ? profile.sightBlock : normal;
    }

    // Debug (21.12): which painted tree the ray hit - its prototype, how far
    // the hit is from its trunk centre, its collider. Tree positions are
    // read once and kept (they do not change in Play).
    private static TerrainData cachedTrees;
    private static Vector3[] treePositions;
    private static TreeInstance[] treeInstances;

    private static string TreeInfo(Terrain terrain, Vector3 hitPoint)
    {
        TerrainData data = terrain.terrainData;
        if (data != cachedTrees)
        {
            cachedTrees = data;
            treeInstances = data.treeInstances;
            treePositions = new Vector3[treeInstances.Length];
            for (int i = 0; i < treeInstances.Length; i++)
                treePositions[i] = terrain.transform.position + Vector3.Scale(treeInstances[i].position, data.size);
        }

        int best = -1;
        float bestSq = float.MaxValue;
        for (int i = 0; i < treePositions.Length; i++)
        {
            float dx = treePositions[i].x - hitPoint.x;
            float dz = treePositions[i].z - hitPoint.z;
            float sq = dx * dx + dz * dz;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = i;
            }
        }
        if (best < 0)
            return "";

        TreeInstance tree = treeInstances[best];
        TreePrototype[] prototypes = data.treePrototypes;
        GameObject prefab = tree.prototypeIndex < prototypes.Length ? prototypes[tree.prototypeIndex].prefab : null;
        if (prefab == null)
            return ": prototype ?";

        string collider = "";
        CapsuleCollider capsule = prefab.GetComponentInChildren<CapsuleCollider>();
        if (capsule != null)
            collider = ", capsule r " + (capsule.radius * tree.widthScale * prefab.transform.localScale.x).ToString("F2") + " m";
        else
        {
            Collider any = prefab.GetComponentInChildren<Collider>();
            if (any != null)
                collider = ", collider " + any.GetType().Name;
        }

        return ": '" + prefab.name + "', hit " + Mathf.Sqrt(bestSq).ToString("F2") + " m from its trunk centre" + collider;
    }

    private static bool IsInMask(int layer, LayerMask mask)
    {
        return (mask.value & (1 << layer)) != 0;
    }
}
