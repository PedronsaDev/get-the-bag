using UnityEngine;

namespace Project.Player.Locomotion
{
public readonly struct SlideConfig
{
    public readonly float EntryBoost;
    public readonly float Friction;
    public readonly float MinEntrySpeed;
    public readonly float StopSpeed;
    public readonly float MaxSlideSpeed;
    public readonly float MaxDownhillSpeed;
    public readonly float GravityMultiplier;
    public readonly float SteerRadiansPerSecond;
    public readonly float JumpCancelBoost;

    public float EffectiveStopSpeed => Mathf.Min(StopSpeed, MinEntrySpeed);

    public SlideConfig(
        float entryBoost,
        float friction,
        float minEntrySpeed,
        float stopSpeed,
        float maxSlideSpeed,
        float gravityMultiplier,
        float steerRadiansPerSecond = 1.8f,
        float jumpCancelBoost = 1.0f)
    {
        EntryBoost = Mathf.Max(0f, entryBoost);
        Friction = Mathf.Max(0.05f, friction);
        MinEntrySpeed = Mathf.Max(0.1f, minEntrySpeed);
        StopSpeed = Mathf.Max(0.1f, stopSpeed);
        MaxSlideSpeed = Mathf.Max(MinEntrySpeed, maxSlideSpeed);
        MaxDownhillSpeed = MaxSlideSpeed * 1.45f;
        GravityMultiplier = Mathf.Max(0f, gravityMultiplier);
        SteerRadiansPerSecond = Mathf.Max(0f, steerRadiansPerSecond);
        JumpCancelBoost = Mathf.Max(0f, jumpCancelBoost);
    }
}

public static class LocomotionSlideSolver
{
    private const float DownhillThreshold = 0.05f;
    private const float UphillThreshold = -0.05f;

    public static bool CanStartSlide(
        bool isDowned,
        bool isSliding,
        bool crouchHeld,
        bool wasCrouchingLastFrame,
        bool sprintAllowedAndHeld,
        float forwardInput,
        float currentPlanarSpeed,
        float currentTime,
        float nextSlideAllowedTime,
        in SlideConfig config)
    {
        if (isDowned || isSliding)
            return false;

        if (!crouchHeld || wasCrouchingLastFrame)
            return false;

        if (currentTime < nextSlideAllowedTime)
            return false;

        if (!sprintAllowedAndHeld || forwardInput <= 0.1f)
            return false;

        return currentPlanarSpeed >= config.MinEntrySpeed;
    }

    public static Vector3 ComputeEntryVelocity(Vector3 currentVelocity, Vector3 groundNormal, in SlideConfig config)
    {
        Vector3 tangentVelocity = Vector3.ProjectOnPlane(currentVelocity, groundNormal);
        float speed = tangentVelocity.magnitude;
        if (speed < 0.001f)
            return Vector3.zero;

        // Boost entry speed without stacking beyond MaxSlideSpeed, while preserving faster downhill speed.
        float cap = Mathf.Max(speed, config.MaxSlideSpeed);
        float boostedSpeed = Mathf.Min(speed + config.EntryBoost, cap);
        return (tangentVelocity / speed) * boostedSpeed;
    }

    public static Vector3 StepVelocity(
        Vector3 currentVelocity,
        Vector3 moveInput,
        Vector3 groundNormal,
        Vector3 characterUp,
        Vector3 gravity,
        float deltaTime,
        in SlideConfig config)
    {
        if (deltaTime <= 0f)
            return currentVelocity;

        Vector3 velocity = Vector3.ProjectOnPlane(currentVelocity, groundNormal);
        float speed = velocity.magnitude;

        // Subtle steering along the surface so slides can gently carve around corners.
        if (speed > 0.01f && moveInput.sqrMagnitude > 0.01f && config.SteerRadiansPerSecond > 0f)
        {
            Vector3 desiredDir = Vector3.ProjectOnPlane(moveInput, groundNormal).normalized;
            if (desiredDir.sqrMagnitude > 0.01f)
            {
                Vector3 currentDir = velocity / speed;
                Vector3 steeredDir = Vector3.RotateTowards(currentDir, desiredDir,
                    config.SteerRadiansPerSecond * deltaTime, 0f);
                velocity = steeredDir * speed;
            }
        }

        // Slope-aware friction: downhill slopes preserve/build momentum; uphill slopes bleed speed quickly.
        float effectiveFriction = config.Friction;
        if (speed > 0.01f)
        {
            Vector3 moveDir = velocity / speed;
            float downhillDot = Vector3.Dot(moveDir, -characterUp);

            if (downhillDot > DownhillThreshold)
            {
                float steepness = Mathf.Clamp01(downhillDot * 2f);
                effectiveFriction *= Mathf.Lerp(1f, 0.25f, steepness);
            }
            else if (downhillDot < UphillThreshold)
            {
                effectiveFriction *= 1f + Mathf.Abs(downhillDot) * 2.0f;
            }
        }

        velocity *= Mathf.Exp(-effectiveFriction * deltaTime);

        Vector3 slopeGravity = Vector3.ProjectOnPlane(gravity, groundNormal);
        velocity += slopeGravity * (config.GravityMultiplier * deltaTime);

        float finalSpeed = velocity.magnitude;
        if (finalSpeed > config.MaxDownhillSpeed)
            velocity *= config.MaxDownhillSpeed / finalSpeed;

        return velocity;
    }

    public static bool ShouldContinueSlide(bool crouchHeld, float currentSpeed, in SlideConfig config)
    {
        return crouchHeld && currentSpeed >= config.EffectiveStopSpeed;
    }

    public static Vector3 ComputeJumpCancelVelocity(
        Vector3 currentVelocity,
        Vector3 characterUp,
        float jumpSpeed,
        in SlideConfig config)
    {
        Vector3 planar = Vector3.ProjectOnPlane(currentVelocity, characterUp);
        float planarSpeed = planar.magnitude;

        if (planarSpeed > 0.01f && config.JumpCancelBoost > 0f)
        {
            float cap = Mathf.Max(planarSpeed, config.MaxSlideSpeed);
            float boosted = Mathf.Min(planarSpeed + config.JumpCancelBoost, cap);
            planar = (planar / planarSpeed) * boosted;
        }

        return planar + characterUp * jumpSpeed;
    }
}
}
