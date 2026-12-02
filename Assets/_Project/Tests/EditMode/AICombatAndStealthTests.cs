using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Project.AI.Blackboard;
using Project.AI.Configuration;
using Project.AI.Decision.States;
using Project.AI.Perception;
using UnityEditor;
using UnityEngine;

namespace Project.AI.Tests
{
public sealed class AICombatAndStealthTests
{
    private readonly List<Object> _created = new();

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

    private (AIBlackboard blackboard, AITargetMemory memory) CreateGuard(string archetypePath = "Assets/_Project/Data/AI/Archetypes/ARCH_Cop_A.asset")
    {
        var go = new GameObject("Test Guard");
        _created.Add(go);
        var bb = go.AddComponent<AIBlackboard>();
        var mem = go.AddComponent<AITargetMemory>();

        var arch = AssetDatabase.LoadAssetAtPath<AIArchetypeConfig>(archetypePath);
        typeof(AIBlackboard).GetField("_archetypeConfig", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bb, arch);
        Assert.IsTrue(bb.TryInitializeArchetype());
        mem.ActivateServer();
        return (bb, mem);
    }

    [Test]
    public void SuppressedNoise_MakesGuardSuspiciousToInvestigate_NeverInstantAlerted()
    {
        var (bb, mem) = CreateGuard();

        // Suppressed shot at exact world origin (0,0,0) also verifies HasTargetPosition works without Vector3.zero sentinel.
        mem.ReportNoise(Vector3.zero, intensity: 8f, isSuppressed: true);

        Assert.AreEqual(AlertState.Suspicious, bb.CurrentAlertState);
        Assert.IsTrue(bb.HasTargetPosition);
        Assert.AreEqual(Vector3.zero, bb.TargetPosition);
        Assert.Less(bb.SuspicionLevel, 1.0f);

        // Even a second suppressed shot nearby stays below instant global alert threshold (still Suspicious/Investigate).
        mem.ReportNoise(new Vector3(1f, 0f, 1f), intensity: 8f, isSuppressed: true);
        Assert.AreEqual(AlertState.Suspicious, bb.CurrentAlertState);
    }

    [Test]
    public void LoudNoise_ImmediatelyAlertsGuard()
    {
        var (bb, mem) = CreateGuard();

        mem.ReportNoise(new Vector3(5f, 0f, 0f), intensity: 35f, isSuppressed: false);

        Assert.AreEqual(AlertState.Alerted, bb.CurrentAlertState);
        Assert.IsTrue(bb.HasTargetPosition);
        Assert.AreEqual(1.0f, bb.SuspicionLevel, 0.001f);
    }

    [Test]
    public void DeactivatedTargetMemory_IgnoresFurtherNoiseAndDamage()
    {
        var (bb, mem) = CreateGuard();
        mem.DeactivateServer();

        mem.ReportNoise(new Vector3(2f, 0f, 0f), intensity: 35f, isSuppressed: false);
        Assert.AreEqual(AlertState.Unaware, bb.CurrentAlertState);
        Assert.IsFalse(bb.HasTargetPosition);
    }

    [Test]
    public void ReportLostSight_UpdatesBlackboardLosBeforeRaisingStateEvent()
    {
        var (bb, mem) = CreateGuard();
        var player = new GameObject("TargetPlayer");
        _created.Add(player);

        mem.ReportVisualContact(player, new Vector3(3f, 0f, 0f), 3f, 40f, false, 1f);
        Assert.AreEqual(AlertState.Alerted, bb.CurrentAlertState);
        Assert.IsTrue(bb.HasLineOfSight);

        bool losSeenInHandler = true;
        bb.OnAlertStateChanged += state =>
        {
            if (state == AlertState.Searching)
                losSeenInHandler = bb.HasLineOfSight;
        };

        mem.ReportLostSight();

        Assert.AreEqual(AlertState.Searching, bb.CurrentAlertState);
        Assert.IsFalse(losSeenInHandler, "Blackboard HasLineOfSight must already be false when Searching fires.");
    }

    [Test]
    public void CivilianWatchEvaluator_RespectsIntimidationRadius_ViewCone_AndWallOcclusion()
    {
        Vector3 civPos = new Vector3(1000f, 0f, 1000f);

        // Within 6m intimidation radius: watched even if player faces away (no wall).
        Assert.IsTrue(CivilianWatchEvaluator.IsWatchedByPlayer(civPos, civPos + new Vector3(0f, 0f, -4f), Vector3.back, 0));

        // 12m away, player looking straight at civilian: watched.
        Assert.IsTrue(CivilianWatchEvaluator.IsWatchedByPlayer(civPos, civPos + new Vector3(0f, 0f, -12f), Vector3.forward, 0));

        // 12m away, player looking away: NOT watched!
        Assert.IsFalse(CivilianWatchEvaluator.IsWatchedByPlayer(civPos, civPos + new Vector3(0f, 0f, -12f), Vector3.back, 0));

        // 12m away, player looking at civilian THROUGH a solid wall: NOT watched!
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _created.Add(wall);
        wall.transform.position = civPos + new Vector3(0f, 1.5f, -6f);
        wall.transform.localScale = new Vector3(6f, 4f, 0.5f);
        Physics.SyncTransforms();

        Assert.IsFalse(CivilianWatchEvaluator.IsWatchedByPlayer(civPos, civPos + new Vector3(0f, 0f, -12f), Vector3.forward, ~0));
    }

    [Test]
    public void CombatState_FailsOpenWithoutDirector_AndRepositionsWhenLosBlocked()
    {
        var (bb, _) = CreateGuard();
        var target = new GameObject("Target");
        _created.Add(target);
        target.transform.position = new Vector3(10f, 0f, 0f);

        bb.SetTargetBelief(target, target.transform.position, hasLOS: true, distance: 10f, suspicionLevel: 1f, seenTimestamp: 0f);

        var combat = new AICombatState();
        combat.OnEnter(bb);
        combat.OnUpdate(bb, 0.1f);

        Assert.IsTrue(bb.WantsToShoot, "Without RaidThreatDirector, AI must fail open and shoot.");

        // Lose LOS for > 2.5s -> should stop shooting and move toward target/flank instead of stalling.
        bb.SetTargetBelief(target, target.transform.position, hasLOS: false, distance: 10f, suspicionLevel: 1f, seenTimestamp: 0f);
        combat.OnUpdate(bb, 2.6f);

        Assert.IsFalse(bb.WantsToShoot);
        Assert.IsTrue(bb.HasMoveDestination, "AI must advance/flank when LOS is blocked.");

        combat.OnExit(bb);
    }

    [Test]
    public void CopArchetypes_HaveValidNamesAndFasterCombatRunSpeedThanInvestigate()
    {
        var copA = AssetDatabase.LoadAssetAtPath<AIArchetypeConfig>("Assets/_Project/Data/AI/Archetypes/ARCH_Cop_A.asset");
        var copB = AssetDatabase.LoadAssetAtPath<AIArchetypeConfig>("Assets/_Project/Data/AI/Archetypes/ARCH_Cop_B.asset");

        Assert.IsNotNull(copA);
        Assert.IsNotNull(copB);
        Assert.AreEqual("Cop A", copA.ArchetypeName);
        Assert.AreEqual("Cop B", copB.ArchetypeName);
        Assert.Greater(copA.MovementConfig.CombatRunSpeed, copA.MovementConfig.InvestigateSpeed);
        Assert.Greater(copB.MovementConfig.CombatRunSpeed, copB.MovementConfig.InvestigateSpeed);
    }
}
}
