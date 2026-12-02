using NUnit.Framework;
using Project.Core.Math;
using UnityEngine;

namespace Project.Player.Tests
{
public class DampedSpringTests
{
    [TestCase(0.5f)]
    [TestCase(1.0f)]
    [TestCase(1.6f)]
    public void Step_AllDampingRegimes_ConvergeToTarget(float dampingRatio)
    {
        Vector3 value = Vector3.zero;
        Vector3 velocity = Vector3.zero;
        Vector3 target = new(1f, -2f, 3f);

        for (int i = 0; i < 240; i++)
            DampedSpring.Step(ref value, ref velocity, target, 4f, dampingRatio, 1f / 60f);

        Assert.Less(Vector3.Distance(value, target), 0.01f);
        Assert.Less(velocity.magnitude, 0.05f);
    }

    [TestCase(10f)]
    [TestCase(30f)]
    [TestCase(60f)]
    [TestCase(144f)]
    public void StepStiffness_MatchesExactSolutionAcrossFrameRates(float fps)
    {
        var settings = new SpringSettings(320f, 26f);
        Vector3 value = Vector3.zero;
        Vector3 velocity = new(-34f, 5f, 7f);
        float dt = 1f / fps;
        int steps = Mathf.RoundToInt(fps * 2f);

        for (int i = 0; i < steps; i++)
        {
            DampedSpring.StepStiffness(ref value, ref velocity, Vector3.zero, settings, dt);
            Assert.IsTrue(float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z));
            Assert.Less(value.magnitude, 10f);
        }

        Assert.Less(value.magnitude, 0.01f);
    }

    [Test]
    public void StepStiffness_ExtremeHitch_RemainsFiniteAndSettles()
    {
        float value = 0.5f;
        float velocity = -10f;

        DampedSpring.StepStiffness(ref value, ref velocity, 0f, 140f, 12f, 0.5f);
        Assert.IsTrue(float.IsFinite(value) && float.IsFinite(velocity));
        Assert.Less(Mathf.Abs(value), 1f);

        DampedSpring.StepStiffness(ref value, ref velocity, 0f, 140f, 12f, 5f);
        Assert.Less(Mathf.Abs(value), 0.001f);
    }

    [Test]
    public void Step_NonPositiveOrNaNDeltaTime_LeavesStateUnchanged()
    {
        Vector3 value = new(1f, 2f, 3f);
        Vector3 velocity = new(4f, 5f, 6f);

        DampedSpring.Step(ref value, ref velocity, Vector3.zero, 5f, 1f, 0f);
        DampedSpring.Step(ref value, ref velocity, Vector3.zero, 5f, 1f, -0.1f);
        DampedSpring.Step(ref value, ref velocity, Vector3.zero, 5f, 1f, float.NaN);

        Assert.AreEqual(new Vector3(1f, 2f, 3f), value);
        Assert.AreEqual(new Vector3(4f, 5f, 6f), velocity);
    }
}
}
