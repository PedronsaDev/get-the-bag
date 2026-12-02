using NUnit.Framework;
using Project.Player.Locomotion;
using UnityEngine;

namespace Project.Player.Tests
{
public class LocomotionSlideAndVaultTests
{
    private static SlideConfig DefaultSlideConfig => new(
        entryBoost: 2f,
        friction: 1.0f,
        minEntrySpeed: 5.1f,
        stopSpeed: 2.0f,
        maxSlideSpeed: 9.0f,
        gravityMultiplier: 2.5f,
        steerRadiansPerSecond: 1.8f,
        jumpCancelBoost: 1.0f);

    [Test]
    public void CanStartSlide_RequiresSprintForwardAndMinSpeedAndCooldown()
    {
        var cfg = DefaultSlideConfig;

        Assert.That(LocomotionSlideSolver.CanStartSlide(false, false, true, false, true, 1f, 6.5f, 10f, 9f, cfg), Is.True);
        // Must hold sprint
        Assert.That(LocomotionSlideSolver.CanStartSlide(false, false, true, false, false, 1f, 6.5f, 10f, 9f, cfg), Is.False);
        // Must press crouch freshly
        Assert.That(LocomotionSlideSolver.CanStartSlide(false, false, true, true, true, 1f, 6.5f, 10f, 9f, cfg), Is.False);
        // Must exceed minimum speed
        Assert.That(LocomotionSlideSolver.CanStartSlide(false, false, true, false, true, 1f, 4.0f, 10f, 9f, cfg), Is.False);
        // Must respect cooldown
        Assert.That(LocomotionSlideSolver.CanStartSlide(false, false, true, false, true, 1f, 6.5f, 10f, 10.5f, cfg), Is.False);
        // Cannot slide while downed
        Assert.That(LocomotionSlideSolver.CanStartSlide(true, false, true, false, true, 1f, 6.5f, 10f, 9f, cfg), Is.False);
    }

    [Test]
    public void SlideVelocity_DownhillAccelerates_FlatAndUphillDecaySmoothly()
    {
        var cfg = DefaultSlideConfig;
        Vector3 gravity = new(0f, -29f, 0f);
        float dt = 1f / 60f;

        // Flat ground decays smoothly from 9 m/s below stopSpeed
        Vector3 flatVel = Vector3.forward * 9f;
        for (int i = 0; i < 60; i++)
            flatVel = LocomotionSlideSolver.StepVelocity(flatVel, Vector3.zero, Vector3.up, Vector3.up, gravity, dt, cfg);
        Assert.That(flatVel.magnitude, Is.LessThan(5f).And.GreaterThan(2f));

        // 25-degree downhill ramp accelerates instead of stopping
        Vector3 downhillNormal = Quaternion.Euler(25f, 0f, 0f) * Vector3.up;
        Vector3 downhillDir = Vector3.ProjectOnPlane(Vector3.forward, downhillNormal).normalized;
        Vector3 downVel = downhillDir * 7f;
        for (int i = 0; i < 60; i++)
            downVel = LocomotionSlideSolver.StepVelocity(downVel, Vector3.zero, downhillNormal, Vector3.up, gravity, dt, cfg);
        Assert.That(downVel.magnitude, Is.GreaterThan(9.5f).And.LessThanOrEqualTo(cfg.MaxDownhillSpeed + 0.01f));

        // 25-degree uphill ramp loses speed much faster than flat ground
        Vector3 uphillNormal = Quaternion.Euler(-25f, 0f, 0f) * Vector3.up;
        Vector3 uphillDir = Vector3.ProjectOnPlane(Vector3.forward, uphillNormal).normalized;
        Vector3 upVel = uphillDir * 9f;
        for (int i = 0; i < 20; i++)
            upVel = LocomotionSlideSolver.StepVelocity(upVel, Vector3.zero, uphillNormal, Vector3.up, gravity, dt, cfg);
        Assert.That(upVel.magnitude, Is.LessThan(4f));
    }

    [Test]
    public void SlideJumpCancel_AppliesJumpVerticalAndCapsPlanarBoost()
    {
        var cfg = DefaultSlideConfig;
        Vector3 vel = Vector3.forward * 7f;

        Vector3 jumped = LocomotionSlideSolver.ComputeJumpCancelVelocity(vel, Vector3.up, 11f, cfg);
        Assert.That(jumped.y, Is.EqualTo(11f).Within(0.001f));
        Assert.That(new Vector3(jumped.x, 0f, jumped.z).magnitude, Is.EqualTo(8f).Within(0.001f));

        // Already at maxSlideSpeed does not stack past cap
        Vector3 maxVel = Vector3.forward * 9f;
        Vector3 capped = LocomotionSlideSolver.ComputeJumpCancelVelocity(maxVel, Vector3.up, 11f, cfg);
        Assert.That(new Vector3(capped.x, 0f, capped.z).magnitude, Is.EqualTo(9f).Within(0.001f));
    }

    [Test]
    public void VaultDetector_IsAlignedWithObstacle_RejectsSidewaysApproaches()
    {
        Vector3 wallInward = Vector3.forward;

        Assert.That(VaultDetector.IsAlignedWithObstacle(Vector3.forward, Vector3.forward, wallInward), Is.True);
        // Strafing parallel to a wall must not trigger an accidental vault
        Assert.That(VaultDetector.IsAlignedWithObstacle(Vector3.right, Vector3.forward, wallInward), Is.False);
        // Looking completely away from the wall rejects vault
        Assert.That(VaultDetector.IsAlignedWithObstacle(Vector3.forward, Vector3.back, wallInward), Is.False);
    }

    [Test]
    public void VaultMotion_BezierArc_PassesThroughStartApexAndTargetExactly()
    {
        Vector3 start = new(0f, 0f, 0f);
        Vector3 apex = new(0f, 1.3f, 0.7f);
        Vector3 target = new(0f, 0f, 1.8f);

        Vector3 p0 = VaultMotion.EvaluateArcPosition(start, apex, target, VaultKind.Hurdle, 0f);
        Vector3 pMid = VaultMotion.EvaluateArcPosition(start, apex, target, VaultKind.Hurdle, 0.5f);
        Vector3 p1 = VaultMotion.EvaluateArcPosition(start, apex, target, VaultKind.Hurdle, 1f);

        Assert.That(Vector3.Distance(p0, start), Is.LessThan(0.0001f));
        Assert.That(Vector3.Distance(pMid, apex), Is.LessThan(0.0001f));
        Assert.That(Vector3.Distance(p1, target), Is.LessThan(0.0001f));
    }

    [Test]
    public void VaultMotion_HurdleIsFasterThanTallLedgeClimbAndRetainsMomentum()
    {
        float hurdleDur = VaultMotion.ComputeDuration(VaultKind.Hurdle, 1.0f, 0.5f, 2.0f, 0.3f, 0.7f);
        float climbDur = VaultMotion.ComputeDuration(VaultKind.LedgeClimb, 1.9f, 0.5f, 2.0f, 0.3f, 0.7f);
        Assert.That(hurdleDur, Is.LessThan(climbDur));

        Vector3 exit = VaultMotion.ComputeExitVelocity(Vector3.forward, Vector3.forward, 8f, 9f, VaultKind.Hurdle);
        Assert.That(exit.magnitude, Is.EqualTo(8f).Within(0.001f));

        // Hurdle retains forward carry even if player briefly releases W
        Vector3 hurdleCarry = VaultMotion.ComputeExitVelocity(Vector3.zero, Vector3.forward, 8f, 9f, VaultKind.Hurdle);
        Assert.That(hurdleCarry.magnitude, Is.GreaterThan(3f));
    }
}
}
