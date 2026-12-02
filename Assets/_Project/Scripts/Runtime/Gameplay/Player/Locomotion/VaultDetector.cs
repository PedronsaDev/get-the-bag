using UnityEngine;
using UnityPhysics = UnityEngine.Physics;

namespace Project.Player.Locomotion
{
public static class VaultDetector
{
    private const float ProbeStep = 0.1f;
    private const float MinMoveAlignmentDot = 0.5f;
    private const float MinLookAlignmentDot = 0.35f;
    private const float MaxHurdleDropBelowTop = 1.85f;
    private const float ApexClearanceMargin = 0.14f;

    public static bool IsAlignedWithObstacle(Vector3 moveForward, Vector3 lookForward, Vector3 wallInward)
    {
        if (Vector3.Dot(moveForward, wallInward) < MinMoveAlignmentDot)
            return false;

        if (lookForward.sqrMagnitude > 0.01f && Vector3.Dot(lookForward.normalized, wallInward) < MinLookAlignmentDot)
            return false;

        return true;
    }

    public static bool HasCapsuleClearance(Vector3 footPos, Vector3 up, float radius, float height, LayerMask mask)
    {
        float safeRadius = radius * 0.92f;
        Vector3 bottom = footPos + up * (radius + 0.05f);
        Vector3 top = footPos + up * Mathf.Max(radius + 0.06f, height - radius);
        return !UnityPhysics.CheckCapsule(bottom, top, safeRadius, mask, QueryTriggerInteraction.Ignore);
    }

    public static VaultEvaluation Evaluate(LocomotionController controller)
    {
        var eval = new VaultEvaluation();
        if (controller.IsDowned || !controller.Motor || controller.State.Phase == LocomotionPhase.Noclip)
        {
            eval.FailureReason = "Disabled / Downed / Noclip";
            return eval;
        }

        Vector3 basePos = controller.Motor.TransientPosition;
        Vector3 up = controller.Motor.CharacterUp;

        Vector3 moveInput = Vector3.ProjectOnPlane(controller.MoveInputVector, up);
        Vector3 planarVelocity = Vector3.ProjectOnPlane(controller.Motor.BaseVelocity, up);
        Vector3 forward;

        if (moveInput.sqrMagnitude > 0.09f)
            forward = moveInput.normalized;
        else if (planarVelocity.sqrMagnitude > 1f)
            forward = planarVelocity.normalized;
        else
        {
            eval.FailureReason = "No movement intent";
            return eval;
        }

        Vector3 lookForward = Vector3.ProjectOnPlane(controller.LookInputVector, up);
        float radius = controller.Motor.Capsule ? controller.Motor.Capsule.radius : 0.45f;
        float standHeight = controller.StandingHeight;
        float crouchHeight = controller.CrouchingHeight;
        LayerMask mask = controller.VaultLayerMask;

        float rayDistance = Mathf.Min(controller.VaultCheckDistance, radius + controller.VaultTriggerDistance);
        float lowCheckHeight = Mathf.Clamp(controller.MinVaultHeight * 0.85f, 0.3f, 0.65f);
        float midCheckHeight = Mathf.Clamp(controller.MaxVaultHeight * 0.55f, 0.75f, 1.15f);

        bool hitLow = UnityPhysics.Raycast(basePos + up * lowCheckHeight, forward, out RaycastHit wallHitLow,
            rayDistance, mask, QueryTriggerInteraction.Ignore);
        bool hitMid = UnityPhysics.Raycast(basePos + up * midCheckHeight, forward, out RaycastHit wallHitMid,
            rayDistance, mask, QueryTriggerInteraction.Ignore);

        bool haveWall = hitLow || hitMid;
        RaycastHit wallHit = default;
        if (hitLow && hitMid)
            wallHit = wallHitLow.distance <= wallHitMid.distance ? wallHitLow : wallHitMid;
        else if (hitLow)
            wallHit = wallHitLow;
        else if (hitMid)
            wallHit = wallHitMid;

        RaycastHit ledgeHit = default;
        Vector3 inward = forward;
        float obstacleDepth = 0f;
        float edgeDistance = radius + 0.1f;
        bool gotLedge = false;

        if (haveWall)
        {
            eval.HasWallHit = true;
            eval.WallHit = wallHit;

            eval.IsWallVertical = Mathf.Abs(Vector3.Dot(wallHit.normal, up)) < 0.35f;
            if (!eval.IsWallVertical)
            {
                eval.FailureReason = "Wall is not vertical";
                return eval;
            }

            inward = -Vector3.ProjectOnPlane(wallHit.normal, up).normalized;
            eval.InwardDirection = inward;

            if (!IsAlignedWithObstacle(forward, lookForward, inward))
            {
                eval.FailureReason = "Approach too oblique";
                return eval;
            }

            Vector3 inwardPos = wallHit.point + inward * 0.15f;
            Vector3 ledgeRayOrigin =
                Vector3.ProjectOnPlane(inwardPos - basePos, up) + basePos + up * (controller.MaxVaultHeight + 0.2f);
            float dropDistance = controller.MaxVaultHeight + 0.2f - (controller.MinVaultHeight * 0.5f);

            if (UnityPhysics.Raycast(ledgeRayOrigin, -up, out ledgeHit, dropDistance, mask,
                    QueryTriggerInteraction.Ignore))
            {
                gotLedge = true;
                edgeDistance = Vector3.Dot(Vector3.ProjectOnPlane(wallHit.point - basePos, up), inward);
                obstacleDepth = MeasureSurfaceDepth(ledgeHit.point, up, inward, controller.MaxHurdleDepth + 0.25f, mask);
            }
        }

        // Thin rail or plank that rays missed: drop probes ahead in a column.
        if (!gotLedge)
        {
            if (!TryProbeColumn(controller, basePos, up, forward, radius, out ledgeHit, out edgeDistance, out obstacleDepth))
            {
                eval.FailureReason = haveWall ? "Wall too high (No ledge surface)" : "No wall or ledge in range";
                return eval;
            }

            inward = forward;
            eval.InwardDirection = inward;

            if (!IsAlignedWithObstacle(forward, lookForward, inward))
            {
                eval.FailureReason = "Approach too oblique";
                return eval;
            }
        }

        eval.HasLedgeHit = true;
        eval.LedgeHit = ledgeHit;

        float ledgeHeight = Vector3.Dot(ledgeHit.point - basePos, up);
        eval.LedgeHeight = ledgeHeight;

        if (ledgeHeight < controller.MinVaultHeight)
        {
            eval.FailureReason = $"Ledge too low ({ledgeHeight:F2}m < {controller.MinVaultHeight:F2}m)";
            return eval;
        }

        if (ledgeHeight > controller.MaxVaultHeight)
        {
            eval.FailureReason = $"Ledge too high ({ledgeHeight:F2}m > {controller.MaxVaultHeight:F2}m)";
            return eval;
        }

        eval.IsLedgeSurfaceWalkable = Vector3.Dot(ledgeHit.normal, up) >= 0.7f;
        if (!eval.IsLedgeSurfaceWalkable)
        {
            eval.FailureReason = "Ledge surface too steep";
            return eval;
        }

        // 1. Check whether this obstacle is a narrow low obstacle we can hurdle cleanly over.
        if (ledgeHeight <= controller.HurdleMaxHeight && obstacleDepth <= controller.MaxHurdleDepth &&
            TryEvaluateHurdle(ledgeHit.point, up, inward, radius, standHeight, crouchHeight, obstacleDepth, mask,
                out Vector3 hurdleApex, out Vector3 hurdleLanding))
        {
            eval.Kind = VaultKind.Hurdle;
            eval.ApexPos = hurdleApex;
            eval.TargetFootPos = hurdleLanding;
            eval.IsLandingClear = true;
            eval.CanVault = true;
            return eval;
        }

        // 2. Otherwise evaluate a standard ledge climb onto the top surface.
        float topOffset = obstacleDepth >= radius * 1.15f
            ? radius * 1.15f
            : Mathf.Max(0.15f, obstacleDepth * 0.5f);
        Vector3 climbTarget = ledgeHit.point + inward * topOffset;
        Vector3 climbApex = ledgeHit.point + inward * (radius * 0.35f) + up * ApexClearanceMargin;

        eval.Kind = VaultKind.LedgeClimb;
        eval.ApexPos = climbApex;
        eval.TargetFootPos = climbTarget;

        if (!HasCapsuleClearance(climbApex, up, radius, crouchHeight, mask))
        {
            eval.FailureReason = "Headroom obstructed at ledge";
            return eval;
        }

        eval.IsLandingClear = HasCapsuleClearance(climbTarget, up, radius, standHeight, mask);
        if (!eval.IsLandingClear)
        {
            eval.FailureReason = "Landing space obstructed";
            return eval;
        }

        eval.CanVault = true;
        return eval;
    }

    private static bool TryEvaluateHurdle(
        Vector3 ledgePoint,
        Vector3 up,
        Vector3 inward,
        float radius,
        float standHeight,
        float crouchHeight,
        float obstacleDepth,
        LayerMask mask,
        out Vector3 apexPos,
        out Vector3 landingPos)
    {
        apexPos = ledgePoint + inward * (obstacleDepth * 0.5f) + up * ApexClearanceMargin;
        landingPos = default;

        // Player must have crouched clearance directly over the obstacle top.
        if (!HasCapsuleClearance(apexPos, up, radius, crouchHeight, mask))
            return false;

        // Probe downward just past the obstacle's far edge to find solid ground.
        Vector3 farProbeOrigin = ledgePoint + inward * (obstacleDepth + radius * 1.35f) + up * 0.35f;
        float probeDistance = 0.35f + MaxHurdleDropBelowTop;
        if (!UnityPhysics.Raycast(farProbeOrigin, -up, out RaycastHit farHit, probeDistance, mask,
                QueryTriggerInteraction.Ignore))
            return false;

        if (Vector3.Dot(farHit.normal, up) < 0.7f)
            return false;

        // Only classify as a hurdle if the far side is actually lower than the obstacle top.
        if (Vector3.Dot(ledgePoint - farHit.point, up) < 0.2f)
            return false;

        landingPos = farHit.point;
        return HasCapsuleClearance(landingPos, up, radius, standHeight, mask);
    }

    private static float MeasureSurfaceDepth(Vector3 edgeTopPoint, Vector3 up, Vector3 inward, float maxProbeDepth, LayerMask mask)
    {
        float depth = 0f;
        for (float s = ProbeStep; s <= maxProbeDepth + 0.001f; s += ProbeStep)
        {
            Vector3 probeOrigin = edgeTopPoint + inward * s + up * 0.25f;
            if (UnityPhysics.Raycast(probeOrigin, -up, out RaycastHit hit, 0.45f, mask,
                    QueryTriggerInteraction.Ignore) &&
                Mathf.Abs(Vector3.Dot(hit.point - edgeTopPoint, up)) < 0.08f)
            {
                depth = s;
            }
            else
            {
                break;
            }
        }

        return depth;
    }

    private static bool TryProbeColumn(
        LocomotionController controller,
        Vector3 basePos,
        Vector3 up,
        Vector3 forward,
        float radius,
        out RaycastHit ledgeHit,
        out float edgeDistance,
        out float obstacleDepth)
    {
        ledgeHit = default;
        edgeDistance = 0f;
        obstacleDepth = 0f;

        float top = controller.MaxVaultHeight + 0.2f;
        float drop = top - controller.MinVaultHeight * 0.5f;
        float reach = Mathf.Min(controller.VaultCheckDistance, radius + controller.VaultTriggerDistance);
        LayerMask mask = controller.VaultLayerMask;

        for (float d = radius + 0.05f; d <= reach + 0.001f; d += ProbeStep)
        {
            Vector3 origin = basePos + forward * d + up * top;
            if (!UnityPhysics.Raycast(origin, -up, out RaycastHit hit, drop, mask, QueryTriggerInteraction.Ignore))
                continue;

            float h = Vector3.Dot(hit.point - basePos, up);
            if (h < controller.MinVaultHeight || h > controller.MaxVaultHeight) continue;
            if (Vector3.Dot(hit.normal, up) < 0.7f) continue;

            // Reject if a taller blocker sits between the player and the surface.
            Vector3 pathOrigin = basePos + up * (h + 0.25f);
            if (UnityPhysics.Raycast(pathOrigin, forward, d, mask, QueryTriggerInteraction.Ignore))
                continue;

            ledgeHit = hit;
            edgeDistance = d;
            obstacleDepth = MeasureSurfaceDepth(hit.point, up, forward, controller.MaxHurdleDepth + 0.25f, mask);
            return true;
        }

        return false;
    }
}
}
