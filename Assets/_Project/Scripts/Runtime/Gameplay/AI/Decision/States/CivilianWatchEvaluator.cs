using Project.Core.Player;
using UnityEngine;

namespace Project.AI.Decision.States
{
/// <summary>
/// Pure, testable helper determining whether a cowering civilian is currently intimidated / watched by a player.
/// </summary>
public static class CivilianWatchEvaluator
{
    public const float DefaultIntimidationRadius = 6f;
    public const float DefaultWatchRange = 20f;
    public const float DefaultWatchHalfAngleDegrees = 50f;
    private const float PointBlankRadius = 2.5f;
    private const float EyeHeight = 1.4f;
    private const float ProneCheckHeight = 0.45f;

    public static bool IsWatchedByPlayer(
        Vector3 civilianPosition,
        Vector3 playerPosition,
        Vector3 playerForward,
        LayerMask obstacleMask,
        float intimidationRadius = DefaultIntimidationRadius,
        float watchRange = DefaultWatchRange,
        float watchHalfAngleDegrees = DefaultWatchHalfAngleDegrees)
    {
        Vector3 delta = civilianPosition - playerPosition;
        float distSqr = delta.sqrMagnitude;
        float maxRange = Mathf.Max(intimidationRadius, watchRange);
        if (distSqr > maxRange * maxRange)
            return false;

        // Point-blank presence always intimidates even without angle alignment.
        if (distSqr <= PointBlankRadius * PointBlankRadius)
            return true;

        bool withinIntimidation = distSqr <= intimidationRadius * intimidationRadius;
        if (!withinIntimidation)
        {
            Vector3 planarDir = new Vector3(delta.x, 0f, delta.z);
            Vector3 planarFwd = new Vector3(playerForward.x, 0f, playerForward.z);
            if (planarDir.sqrMagnitude < 1e-6f || planarFwd.sqrMagnitude < 1e-6f)
                return false;

            float dot = Vector3.Dot(planarFwd.normalized, planarDir.normalized);
            float cosThreshold = Mathf.Cos(watchHalfAngleDegrees * Mathf.Deg2Rad);
            if (dot < cosThreshold)
                return false;
        }

        if (obstacleMask.value == 0)
            return true;

        Vector3 from = playerPosition + Vector3.up * EyeHeight;
        Vector3 to = civilianPosition + Vector3.up * ProneCheckHeight;
        return !Physics.Linecast(from, to, obstacleMask, QueryTriggerInteraction.Ignore);
    }

    public static bool IsWatchedByAnyLivingPlayer(
        Vector3 civilianPosition,
        LayerMask obstacleMask,
        float intimidationRadius = DefaultIntimidationRadius,
        float watchRange = DefaultWatchRange,
        float watchHalfAngleDegrees = DefaultWatchHalfAngleDegrees)
    {
        var players = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (!player || player.IsDead || player.IsDowned)
                continue;

            Transform body = player.BodyTransform;
            if (!body) continue;

            if (IsWatchedByPlayer(civilianPosition, body.position, body.forward, obstacleMask,
                    intimidationRadius, watchRange, watchHalfAngleDegrees))
                return true;
        }

        return false;
    }
}
}
