#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Project.AI.Alarm;
using Project.AI.Blackboard;
using Project.AI.Configuration;
using Project.AI.Decision.States;
using Project.AI.Locomotion;
using Project.AI.Perception;
using Project.Combat.Weapons;
using Project.Core.Player;
using UnityEditor;
using UnityEngine;

namespace Project.AI.Tests
{
public sealed class SilencerAndEscapingCivilianTests
{
    private readonly List<Object> _created = new();
    private AIPerceptionBus _bus;

    [SetUp]
    public void SetUp()
    {
        _bus = AIPerceptionBus.Instance;
        if (!_bus)
        {
            var busObj = new GameObject("Test Stealth Perception Bus");
            _created.Add(busObj);
            _bus = busObj.AddComponent<AIPerceptionBus>();
        }
        _bus.enabled = true;
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _created.Count - 1; i >= 0; i--)
        {
            if (_created[i])
                Object.DestroyImmediate(_created[i]);
        }
        _created.Clear();
    }

    [Test]
    public void SilencedShot_MakesNearbyGuardSuspicious_WhileMidRangeGuardStaysUnaware_AndLoudShotAlerts()
    {
        var copArch = AssetDatabase.LoadAssetAtPath<AIArchetypeConfig>("Assets/_Project/Data/AI/Archetypes/ARCH_Cop_A.asset");

        var nearGuard = CreateGuardObject("NearGuard", new Vector3(6f, 0f, 0f), copArch, out var nearBb, out var nearSensor, out var nearMem);
        var midGuard = CreateGuardObject("MidGuard", new Vector3(18f, 0f, 0f), copArch, out var midBb, out var midSensor, out var midMem);

        // Suppressed shot (8m radius): heard at 6m -> Suspicious (investigate), unheard at 18m -> Unaware!
        GunfireNoise.Raise(Vector3.zero, radius: 8f, isSuppressed: true, shooter: null);

        Assert.AreEqual(AlertState.Suspicious, nearBb.CurrentAlertState);
        Assert.AreEqual(AlertState.Unaware, midBb.CurrentAlertState);

        // Unsuppressed loud shot (35m radius): heard at 18m -> immediately Alerted!
        GunfireNoise.Raise(Vector3.zero, radius: 35f, isSuppressed: false, shooter: null);

        Assert.AreEqual(AlertState.Alerted, nearBb.CurrentAlertState);
        Assert.AreEqual(AlertState.Alerted, midBb.CurrentAlertState);

        nearSensor.DeactivateServer();
        midSensor.DeactivateServer();
        nearMem.DeactivateServer();
        midMem.DeactivateServer();
    }

    [Test]
    public void UnwatchedCoweringCivilian_GetsUpAndBoltsToEscapePoint()
    {
        var civArch = AssetDatabase.LoadAssetAtPath<AIArchetypeConfig>("Assets/_Project/Data/AI/Archetypes/ARCH_Civilian_A.asset");
        var civObj = new GameObject("Escaping Civilian");
        _created.Add(civObj);
        civObj.transform.position = Vector3.zero;
        var bb = civObj.AddComponent<AIBlackboard>();
        typeof(AIBlackboard).GetField("_archetypeConfig", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bb, civArch);
        Assert.IsTrue(bb.TryInitializeArchetype());

        // Start with no phones and no escape points -> civilian drops prone / cowering immediately.
        var flee = new AIFleeState(minUnwatchedGrace: 2f, maxUnwatchedGrace: 2f);
        flee.OnEnter(bb);

        Assert.IsTrue(bb.WantsToLieDown, "Cornered civilian starts cowering prone.");
        Assert.IsFalse(flee.IsBusy);

        // Add a map exit marker after cowering starts.
        var exitObj = new GameObject("Map Exit");
        _created.Add(exitObj);
        exitObj.transform.position = new Vector3(25f, 0f, 0f);
        var exitPoint = exitObj.AddComponent<AIEscapePoint>();

        // Before the 2s unwatched grace elapses, civilian stays down.
        flee.OnUpdate(bb, 1.0f);
        Assert.IsTrue(bb.WantsToLieDown);

        // Once unwatched past grace (2s total), civilian stands up and sprints to the AIEscapePoint!
        flee.OnUpdate(bb, 1.2f);
        Assert.IsFalse(bb.WantsToLieDown, "Unwatched civilian must stand back up and bolt.");
        Assert.IsTrue(flee.IsBusy);
        Assert.AreEqual(exitPoint.Position, bb.MoveDestination);

        // Reaching the exit completes map escape!
        bb.ReportMoveResult(bb.MoveRequestVersion, MovementStatus.Arrived);
        flee.OnUpdate(bb, 0.1f);
        Assert.IsTrue(flee.HasEscaped);

        flee.OnExit(bb);
    }

    private GameObject CreateGuardObject(string name, Vector3 pos, AIArchetypeConfig arch,
        out AIBlackboard bb, out AIVisionSensor sensor, out AITargetMemory memory)
    {
        var go = new GameObject(name);
        _created.Add(go);
        go.transform.position = pos;
        bb = go.AddComponent<AIBlackboard>();
        memory = go.AddComponent<AITargetMemory>();
        sensor = go.AddComponent<AIVisionSensor>();

        typeof(AIBlackboard).GetField("_archetypeConfig", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bb, arch);
        Assert.IsTrue(bb.TryInitializeArchetype());

        memory.ActivateServer();
        sensor.ActivateServer();
        return go;
    }
}
}
#endif
