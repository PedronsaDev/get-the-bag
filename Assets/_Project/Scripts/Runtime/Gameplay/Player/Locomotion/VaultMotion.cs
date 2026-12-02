using UnityEngine;

namespace Project.Player.Locomotion
{
public static class VaultMotion
{
    public static float ComputeDuration(
        VaultKind kind,
        float ledgeHeight,
        float minHeight,
        float maxHeight,
        float minDuration,
        float maxDuration)
    {
        float clampedMin = Mathf.Max(0.15f, minDuration);
        float clampedMax = Mathf.Max(clampedMin, maxDuration);
        float heightT = Mathf.InverseLerp(minHeight, maxHeight, ledgeHeight);

        if (kind == VaultKind.Hurdle)
            return Mathf.Lerp(clampedMin, Mathf.Lerp(clampedMin, clampedMax, 0.5f), heightT);

        return Mathf.Lerp(clampedMin, clampedMax, heightT);
    }

    /// <summary>
    /// Evaluates a smooth quadratic Bezier arc that starts at <paramref name="start"/>, passes directly through
    /// <paramref name="apex"/> at mid-progress (clearing the obstacle lip), and finishes at <paramref name="target"/>.
    /// </summary>
    public static Vector3 EvaluateArcPosition(
        Vector3 start,
        Vector3 apex,
        Vector3 target,
        VaultKind kind,
        float progress)
    {
        float t = Mathf.Clamp01(progress);

        // Blend linear with smoothstep so momentum flows through the arc without stalling at entry/exit.
        float smooth = t * t * (3f - 2f * t);
        float s = kind == VaultKind.Hurdle
            ? Mathf.Lerp(t, smooth, 0.35f)
            : Mathf.Lerp(t, smooth, 0.65f);

        // Control point chosen so B(0.5) == apex exactly.
        Vector3 control = 2f * apex - 0.5f * (start + target);
        float inv = 1f - s;
        return (inv * inv) * start + (2f * inv * s) * control + (s * s) * target;
    }

    public static Vector3 ComputeExitVelocity(
        Vector3 moveInput,
        Vector3 vaultInward,
        float entrySpeed,
        float maxGroundSpeed,
        VaultKind kind)
    {
        if (moveInput.sqrMagnitude > 0.01f)
        {
            float speed = Mathf.Clamp(entrySpeed, maxGroundSpeed * 0.65f, maxGroundSpeed);
            return moveInput.normalized * (speed * Mathf.Min(1f, moveInput.magnitude));
        }

        if (kind == VaultKind.Hurdle && vaultInward.sqrMagnitude > 0.01f)
        {
            float carrySpeed = Mathf.Clamp(entrySpeed * 0.75f, maxGroundSpeed * 0.45f, maxGroundSpeed);
            return vaultInward.normalized * carrySpeed;
        }

        return Vector3.zero;
    }
}
}
