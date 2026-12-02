using NUnit.Framework;
using Project.Player.Animation;
using UnityEngine;

namespace Project.Player.Tests
{
public class BagSwayTests
{
    private const float Step = 1f / 60f;
    private const float Hang = 0.3f;

    private GameObject _body;

    [SetUp]
    public void SetUp() => _body = new GameObject("Body");

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_body);

    [Test]
    public void StartingToWalkForward_SwingsTheBagBackwards()
    {
        var sway = new BagSway();
        var settings = new BagSwaySettings();

        Simulate(sway, settings, 0f, Vector3.zero, 2);
        Simulate(sway, settings, 0f, Vector3.forward * 4f, 6);

        Assert.Less(HangOffset(sway).z, -0.01f);
    }

    [Test]
    public void StrafingRight_SwingsTheBagLeft()
    {
        var sway = new BagSway();
        var settings = new BagSwaySettings();

        Simulate(sway, settings, 0f, Vector3.zero, 2);
        Simulate(sway, settings, 0f, Vector3.right * 4f, 6);

        Assert.Less(HangOffset(sway).x, -0.01f);
    }

    [Test]
    public void StandingStill_SettlesBackToHangingStraight()
    {
        var sway = new BagSway();
        var settings = new BagSwaySettings();

        Simulate(sway, settings, 0f, Vector3.zero, 2);
        Simulate(sway, settings, 0f, Vector3.forward * 4f, 10);
        Simulate(sway, settings, 0f, Vector3.zero, 600);

        Assert.Less(HangOffset(sway).magnitude, 0.005f);
    }

    [Test]
    public void HeavyBag_SwingsLessThanALightOne()
    {
        var light = new BagSway();
        var heavy = new BagSway();
        var settings = new BagSwaySettings();

        float lightPeak = PeakSwing(light, settings, 0f);
        float heavyPeak = PeakSwing(heavy, settings, 1f);

        Assert.Less(heavyPeak, lightPeak);
    }

    [Test]
    public void Landing_KicksTheBagDown()
    {
        var sway = new BagSway();
        var settings = new BagSwaySettings();

        Simulate(sway, settings, 0f, Vector3.zero, 2);
        Simulate(sway, settings, 0f, Vector3.down * 6f, 4);
        Simulate(sway, settings, 0f, Vector3.zero, 2);

        Assert.Less(sway.Bounce.y, 0f);
    }

    [Test]
    public void Teleport_DoesNotProduceAHugeSwing()
    {
        var sway = new BagSway();
        var settings = new BagSwaySettings();

        Simulate(sway, settings, 0f, Vector3.zero, 2);
        _body.transform.position += Vector3.forward * 50f;
        sway.Tick(_body.transform, 0f, Hang, settings, Step);

        Assert.Less(HangOffset(sway).magnitude, 0.001f);
    }

    [Test]
    public void SevereFrameHitches_StayFiniteAndBounded()
    {
        var sway = new BagSway();
        var settings = BagSwaySettings.BackBag();

        Simulate(sway, settings, 0f, Vector3.zero, 2);
        Simulate(sway, settings, 0f, Vector3.forward * 5f, 4);

        foreach (float hitchDt in new[] { 0.15f, 0.25f, 0.5f, 1.0f })
        {
            _body.transform.position += Vector3.forward * (5f * hitchDt);
            sway.Tick(_body.transform, 0f, Hang, settings, hitchDt);

            Assert.IsTrue(float.IsFinite(sway.Swing.x) && float.IsFinite(sway.Swing.y) &&
                          float.IsFinite(sway.Swing.z) && float.IsFinite(sway.Swing.w));
            Assert.IsTrue(float.IsFinite(sway.Bounce.y));
            Assert.IsTrue(float.IsFinite(sway.HandOffset.x) && float.IsFinite(sway.HandOffset.y) &&
                          float.IsFinite(sway.HandOffset.z));
            Assert.Less(Mathf.Abs(sway.Bounce.y), 1f);
        }
    }

    private void Simulate(BagSway sway, BagSwaySettings settings, float weight, Vector3 velocity, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _body.transform.position += velocity * Step;
            sway.Tick(_body.transform, weight, Hang, settings, Step);
        }
    }

    private float PeakSwing(BagSway sway, BagSwaySettings settings, float weight)
    {
        _body.transform.position = Vector3.zero;
        Simulate(sway, settings, weight, Vector3.zero, 2);

        float peak = 0f;
        for (int i = 0; i < 60; i++)
        {
            Simulate(sway, settings, weight, Vector3.forward * 4f, 1);
            peak = Mathf.Max(peak, HangOffset(sway).magnitude);
        }

        return peak;
    }

    private static Vector3 HangOffset(BagSway sway) => sway.Swing * Vector3.down * Hang - Vector3.down * Hang;
}
}
