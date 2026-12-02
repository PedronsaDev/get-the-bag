using System.Collections.Generic;
using NUnit.Framework;
using Project.AI.Alarm;
using Project.AI.Threat;
using Project.AI.Waves;
using Project.Core.Raid;
using UnityEditor;
using UnityEngine;

namespace Project.AI.Tests
{
public class AIWaveTests
{
    private GameObject _prefab;

    [SetUp]
    public void SetUp() => _prefab = new GameObject("Wave Test Prefab");

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_prefab);

    private AIWaveConfig.Entry Entry(int cost, int firstWave = 1, int weight = 1) =>
        new() { Prefab = _prefab, Cost = cost, FirstWave = firstWave, Weight = weight };

    private static AIWaveConfig NewConfig() => ScriptableObject.CreateInstance<AIWaveConfig>();

    private AIWaveConfig ConfigWithOneUnit()
    {
        var config = NewConfig();
        var so = new SerializedObject(config);
        var entries = so.FindProperty("_entries");
        entries.arraySize = 1;
        var entry = entries.GetArrayElementAtIndex(0);
        entry.FindPropertyRelative("Prefab").objectReferenceValue = _prefab;
        entry.FindPropertyRelative("Cost").intValue = 1;
        entry.FindPropertyRelative("Weight").intValue = 1;
        entry.FindPropertyRelative("FirstWave").intValue = 1;
        so.ApplyModifiedPropertiesWithoutUndo();
        return config;
    }

    [Test]
    public void Budget_GrowsWithWavesAndExtraPlayers()
    {
        var config = NewConfig();

        Assert.AreEqual(6, RaidThreatState.CalculateBudget(config, 1, 1));
        Assert.AreEqual(10, RaidThreatState.CalculateBudget(config, 3, 1));
        Assert.AreEqual(19, RaidThreatState.CalculateBudget(config, 3, 4));
        Object.DestroyImmediate(config);
    }

    [Test]
    public void MaxAlive_GrowsWithPlayers()
    {
        var config = NewConfig();

        Assert.AreEqual(12, RaidThreatState.CalculateMaxAlive(config, 1));
        Assert.AreEqual(24, RaidThreatState.CalculateMaxAlive(config, 4));
        Object.DestroyImmediate(config);
    }

    [Test]
    public void Plan_NeverSpendsMoreThanTheBudget()
    {
        var entries = new List<AIWaveConfig.Entry> { Entry(1), Entry(3), Entry(5) };
        var picked = new List<int>();

        for (int seed = 0; seed < 50; seed++)
        {
            RaidThreatState.PlanWave(entries, 1, 11, new System.Random(seed), picked);

            int spent = 0;
            foreach (int index in picked)
                spent += entries[index].Cost;
            Assert.LessOrEqual(spent, 11, $"seed {seed}");
        }
    }

    [Test]
    public void Plan_SpendsTheWholeBudgetWhenACheapEnemyExists()
    {
        var entries = new List<AIWaveConfig.Entry> { Entry(1), Entry(4) };
        var picked = new List<int>();

        RaidThreatState.PlanWave(entries, 1, 9, new System.Random(1), picked);

        int spent = 0;
        foreach (int index in picked)
            spent += entries[index].Cost;
        Assert.AreEqual(9, spent);
    }

    [Test]
    public void Plan_OnlyUsesEnemiesUnlockedForTheWave()
    {
        var entries = new List<AIWaveConfig.Entry> { Entry(1, firstWave: 1), Entry(1, firstWave: 3) };
        var picked = new List<int>();

        RaidThreatState.PlanWave(entries, 2, 20, new System.Random(7), picked);

        Assert.IsNotEmpty(picked);
        CollectionAssert.DoesNotContain(picked, 1);

        RaidThreatState.PlanWave(entries, 3, 40, new System.Random(7), picked);
        CollectionAssert.Contains(picked, 1);
    }

    [Test]
    public void Plan_IsEmptyWhenNothingIsAffordable()
    {
        var entries = new List<AIWaveConfig.Entry> { Entry(10) };
        var picked = new List<int> { 99 };

        RaidThreatState.PlanWave(entries, 1, 5, new System.Random(0), picked);

        Assert.IsEmpty(picked);
    }

    [Test]
    public void Plan_SameSeedGivesTheSameWave()
    {
        var entries = new List<AIWaveConfig.Entry> { Entry(1), Entry(2), Entry(3) };
        var first = new List<int>();
        var second = new List<int>();

        RaidThreatState.PlanWave(entries, 1, 15, new System.Random(42), first);
        RaidThreatState.PlanWave(entries, 1, 15, new System.Random(42), second);

        CollectionAssert.AreEqual(first, second);
    }

    [Test]
    public void Plan_WeightsChangeHowOftenAnEnemyIsPicked()
    {
        var entries = new List<AIWaveConfig.Entry> { Entry(1, weight: 9), Entry(1, weight: 1) };
        var picked = new List<int>();
        var random = new System.Random(3);
        int common = 0;
        int rare = 0;

        for (int i = 0; i < 100; i++)
        {
            RaidThreatState.PlanWave(entries, 1, 10, random, picked);
            foreach (int index in picked)
            {
                if (index == 0) common++;
                else rare++;
            }
        }

        Assert.Greater(common, rare * 4);
    }

    [Test]
    public void Config_NeedsEntriesWithPrefabs()
    {
        var config = NewConfig();
        Assert.IsFalse(config.TryValidate(out string error));
        StringAssert.Contains("entry", error);
        Object.DestroyImmediate(config);
    }

    [Test]
    public void FinalPushBudget_IsTheNormalBudgetTimesTheMultiplier()
    {
        var config = NewConfig();

        Assert.AreEqual(12, RaidThreatState.CalculateFinalPushBudget(config, 2, 1));
        Assert.AreEqual(15, RaidThreatState.CalculateFinalPushBudget(config, 3, 1));
        Object.DestroyImmediate(config);
    }

    [Test]
    public void Config_RejectsAFinalPushSmallerThanANormalAssault()
    {
        var config = ConfigWithOneUnit();
        var serialized = new SerializedObject(config);
        serialized.FindProperty("_finalPushBudgetMultiplier").floatValue = 0.5f;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        Assert.IsFalse(config.TryValidate(out string error));
        StringAssert.Contains("multiplier", error);
        Object.DestroyImmediate(config);
    }

    [Test]
    public void AuthoredDefaultWaveConfig_IsValid()
    {
        var config = AssetDatabase.LoadAssetAtPath<AIWaveConfig>("Assets/_Project/Data/AI/Waves/WAVES_Default.asset");
        Assert.IsNotNull(config);
        Assert.IsTrue(config.TryValidate(out string error), error);
    }

    [Test]
    public void Schedule_RunsCountdownThenAssaultThenBreakThenAssault()
    {
        var config = ConfigWithOneUnit();
        var state = new RaidThreatState(config, new System.Random(1));

        state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);
        Assert.AreEqual(ThreatPhase.Alarmed, state.Phase);

        state.Advance(44f, RaidPhase.Live, 1);
        Assert.AreEqual(ThreatPhase.Alarmed, state.Phase);

        state.Advance(1.5f, RaidPhase.Live, 1);
        Assert.AreEqual(ThreatPhase.Assault, state.Phase);
        Assert.AreEqual(1, state.AssaultNumber);

        state.Advance(89f, RaidPhase.Live, 1);
        Assert.AreEqual(ThreatPhase.Assault, state.Phase);

        state.Advance(2f, RaidPhase.Live, 1);
        Assert.AreEqual(ThreatPhase.Break, state.Phase);
        Assert.AreEqual(1, state.AssaultNumber);

        state.Advance(29f, RaidPhase.Live, 1);
        Assert.AreEqual(ThreatPhase.Break, state.Phase);

        state.Advance(2f, RaidPhase.Live, 1);
        Assert.AreEqual(ThreatPhase.Assault, state.Phase);
        Assert.AreEqual(2, state.AssaultNumber);

        Object.DestroyImmediate(config);
    }

    [Test]
    public void Schedule_ReportsSecondsLeftAndResetsCleanly()
    {
        var config = ConfigWithOneUnit();
        var state = new RaidThreatState(config, new System.Random(1));

        state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);
        state.Advance(5f, RaidPhase.Live, 1);
        Assert.AreEqual(40f, state.SecondsInPhase, 0.001f);

        state.Advance(40.5f, RaidPhase.Live, 1);
        Assert.AreEqual(90f, state.SecondsInPhase, 0.001f);

        state.Reset();
        Assert.AreEqual(ThreatPhase.Stealth, state.Phase);
        Assert.AreEqual(0, state.AssaultNumber);
        Assert.AreEqual(0f, state.SecondsInPhase);

        Object.DestroyImmediate(config);
    }
}
}
