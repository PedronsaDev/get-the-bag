using System.Collections.Generic;
using Project.Core.Interaction;
using UnityEngine;
using UnityPhysics = UnityEngine.Physics;

namespace Project.Player.Interaction
{
/// <summary>
/// Non-allocating interactable target finder with Priority + crosshair alignment + distance scoring,
/// self-root exclusion, per-interactable reach overrides, and line-of-sight occlusion checking.
/// </summary>
public sealed class InteractionScanner
{
    private const float MinOverrideScanRange = 6f;
    private const float MinAssistForwardDot = 0.35f;

    private readonly RaycastHit[] _rayHits = new RaycastHit[16];
    private readonly Collider[] _overlapBuffer = new Collider[32];
    private readonly HashSet<IInteractable> _seenCandidates = new();

    public static float ComputeCandidateScore(
        InteractionPriority priority,
        bool isDirectRayHit,
        float angleDegrees,
        float distance,
        float effectiveMaxRange)
    {
        float priorityScore = (int)priority * 25f;
        float directBonus = isDirectRayHit ? 300f : 0f;
        float anglePenalty = Mathf.Max(0f, angleDegrees) * 4f;
        float distanceRatio = Mathf.Clamp01(distance / Mathf.Max(0.1f, effectiveMaxRange));
        float distancePenalty = distanceRatio * 20f;

        return priorityScore + directBonus - anglePenalty - distancePenalty;
    }

    public static bool HasLineOfSight(
        Vector3 origin,
        Transform targetRoot,
        Vector3 targetPoint,
        Transform playerRoot,
        LayerMask occlusionLayers)
    {
        if (occlusionLayers == 0 || !targetRoot)
            return true;

        if (!UnityPhysics.Linecast(origin, targetPoint, out RaycastHit blocker, occlusionLayers,
                QueryTriggerInteraction.Ignore))
            return true;

        Transform blockerRoot = blocker.collider.transform.root;
        return blockerRoot == targetRoot || blockerRoot == playerRoot;
    }

    public bool Scan(
        Vector3 origin,
        Vector3 forward,
        Transform playerRoot,
        float defaultRange,
        float assistRadius,
        LayerMask interactableLayers,
        LayerMask occlusionLayers,
        out IInteractable bestTarget,
        out float bestDistance)
    {
        bestTarget = null;
        bestDistance = 0f;
        float bestScore = float.NegativeInfinity;

        _seenCandidates.Clear();

        float scanRange = Mathf.Max(defaultRange, MinOverrideScanRange);

        // 1. Direct crosshair raycast candidates.
        int rayCount = UnityPhysics.RaycastNonAlloc(
            origin, forward, _rayHits, scanRange, interactableLayers, QueryTriggerInteraction.Collide);

        for (int i = 0; i < rayCount; i++)
        {
            var hit = _rayHits[i];
            if (!TryExtractCandidate(hit.collider, playerRoot, out var candidate, out var candidateRoot))
                continue;

            float effectiveRange = candidate.MaxRange > 0f ? candidate.MaxRange : defaultRange;
            if (hit.distance > effectiveRange)
                continue;

            if (!HasLineOfSight(origin, candidateRoot, hit.point, playerRoot, occlusionLayers))
                continue;

            _seenCandidates.Add(candidate);
            float score = ComputeCandidateScore(candidate.Priority, isDirectRayHit: true, 0f, hit.distance, effectiveRange);
            if (score > bestScore)
            {
                bestScore = score;
                bestTarget = candidate;
                bestDistance = hit.distance;
            }
        }

        // 2. Nearby forward assist overlap candidates (allows priority targets and small items to feel crisp).
        float sphereRadius = Mathf.Max(defaultRange, 0.5f) * 0.55f + assistRadius;
        Vector3 sphereCenter = origin + forward * (Mathf.Max(defaultRange, 0.5f) * 0.5f);
        int overlapCount = UnityPhysics.OverlapSphereNonAlloc(
            sphereCenter, sphereRadius, _overlapBuffer, interactableLayers, QueryTriggerInteraction.Collide);

        for (int i = 0; i < overlapCount; i++)
        {
            var col = _overlapBuffer[i];
            _overlapBuffer[i] = null;

            if (!TryExtractCandidate(col, playerRoot, out var candidate, out var candidateRoot))
                continue;

            if (_seenCandidates.Contains(candidate))
                continue;

            Vector3 point = col.ClosestPoint(origin);
            Vector3 toPoint = point - origin;
            float distance = toPoint.magnitude;

            float effectiveRange = candidate.MaxRange > 0f ? candidate.MaxRange : defaultRange;
            if (distance > effectiveRange)
                continue;

            Vector3 dir = distance > 0.001f ? toPoint / distance : forward;
            float forwardDot = Vector3.Dot(forward, dir);
            if (forwardDot < MinAssistForwardDot)
                continue;

            // Measure perpendicular distance from aim ray so objects far off-axis are ignored.
            float alongRay = Mathf.Max(0f, Vector3.Dot(toPoint, forward));
            Vector3 closestOnRay = origin + forward * alongRay;
            float rayOffset = Vector3.Distance(point, closestOnRay);
            if (rayOffset > assistRadius)
                continue;

            if (!HasLineOfSight(origin, candidateRoot, point, playerRoot, occlusionLayers))
                continue;

            _seenCandidates.Add(candidate);
            float angleDegrees = Vector3.Angle(forward, dir);
            float score = ComputeCandidateScore(candidate.Priority, isDirectRayHit: false, angleDegrees, distance, effectiveRange);
            if (score > bestScore)
            {
                bestScore = score;
                bestTarget = candidate;
                bestDistance = distance;
            }
        }

        return bestTarget != null;
    }

    private static bool TryExtractCandidate(
        Collider col,
        Transform playerRoot,
        out IInteractable candidate,
        out Transform candidateRoot)
    {
        candidate = null;
        candidateRoot = null;

        if (!col || !col.enabled)
            return false;

        Transform root = col.transform.root;
        if (playerRoot && root == playerRoot)
            return false;

        candidate = col.GetComponentInParent<IInteractable>();
        if (candidate == null)
            return false;

        if (candidate is Behaviour behaviour && !behaviour.isActiveAndEnabled)
            return false;

        candidateRoot = root;
        return true;
    }
}
}
