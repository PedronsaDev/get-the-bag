using NUnit.Framework;
using Project.AI.Alarm;
using Project.AI.Threat;
using Project.AI.Waves;
using Project.Core.Raid;
using UnityEditor;
using UnityEngine;

namespace Project.AI.Tests
{
public class AssaultCoordinatorTests
{
    private GameObject _prefab;
    private AIWaveConfig _config;
    private RaidThreatState _state;

    [SetUp]
    public void SetUp()
    {
        _prefab = new GameObject("Threat Test Prefab");
        _config = ScriptableObject.CreateInstance<AIWaveConfig>();

        // One enemy costing 1 -> queue length equals budget (6 for assault 1, 9 for final push).
        var serialized = new SerializedObject(_config);
        var entries = serialized.FindProperty("_entries");
        entries.arraySize = 1;
        var entry = entries.GetArrayElementAtIndex(0);
        entry.FindPropertyRelative("Prefab").objectReferenceValue = _prefab;
        entry.FindPropertyRelative("Cost").intValue = 1;
        entry.FindPropertyRelative("Weight").intValue = 1;
        entry.FindPropertyRelative("FirstWave").intValue = 1;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        _state = new RaidThreatState(_config, new System.Random(1));
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_config);
        Object.DestroyImmediate(_prefab);
    }

    private void RunToFirstAssault()
    {
        _state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);
        _state.Advance(46f, RaidPhase.Live, 1);
    }

    [Test]
    public void IgnoresTheAlarmWhileTheLevelIsLoading()
    {
        _state.Advance(0f, RaidPhase.Loading, 1);
        Assert.IsFalse(_state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero));
        _state.Advance(100f, RaidPhase.Loading, 1);

        Assert.AreEqual(ThreatPhase.Stealth, _state.Phase);
    }

    [Test]
    public void StaysInStealthWithoutAnAlarm()
    {
        for (int i = 0; i < 5; i++)
            _state.Advance(100f, RaidPhase.Live, 1);

        Assert.AreEqual(ThreatPhase.Stealth, _state.Phase);
        Assert.IsEmpty(_state.SpawnQueue);
    }

    [Test]
    public void AlarmWhileLive_CountsDownThenStartsAssaultOne()
    {
        _state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);
        Assert.AreEqual(ThreatPhase.Alarmed, _state.Phase);

        _state.Advance(46f, RaidPhase.Live, 1);

        Assert.AreEqual(ThreatPhase.Assault, _state.Phase);
        Assert.AreEqual(1, _state.AssaultNumber);
        Assert.AreEqual(6, _state.SpawnQueue.Count);
    }

    [Test]
    public void Break_DropsWhatWasNotSpawnedYet()
    {
        RunToFirstAssault();

        _state.Advance(91f, RaidPhase.Live, 1);

        Assert.AreEqual(ThreatPhase.Break, _state.Phase);
        Assert.IsEmpty(_state.SpawnQueue);
    }

    [Test]
    public void Extraction_StartsTheFinalPushWithABonusBudget()
    {
        RunToFirstAssault();

        _state.Advance(1f, RaidPhase.Extraction, 1);

        Assert.AreEqual(ThreatPhase.FinalPush, _state.Phase);
        Assert.AreEqual(1, _state.AssaultNumber);
        Assert.AreEqual(9, _state.SpawnQueue.Count, "6 points times 1.5.");
    }

    [Test]
    public void FinalPush_NeverGoesToBreak()
    {
        RunToFirstAssault();
        _state.Advance(1f, RaidPhase.Extraction, 1);

        for (int i = 0; i < 20; i++)
        {
            _state.Advance(100f, RaidPhase.Extraction, 1);
            Assert.AreEqual(ThreatPhase.FinalPush, _state.Phase);
        }
    }

    [Test]
    public void Extraction_WithoutAnAlarm_StaysQuiet()
    {
        _state.Advance(10f, RaidPhase.Extraction, 1);

        Assert.AreEqual(ThreatPhase.Stealth, _state.Phase);
        Assert.IsEmpty(_state.SpawnQueue);
    }

    [Test]
    public void AlarmRaisedDuringExtraction_GoesStraightToTheFinalPush()
    {
        _state.Advance(0f, RaidPhase.Extraction, 1);
        _state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);
        _state.Advance(0.1f, RaidPhase.Extraction, 1);

        Assert.AreEqual(ThreatPhase.FinalPush, _state.Phase);
        Assert.AreEqual(1, _state.AssaultNumber);
    }

    [Test]
    public void Ended_ClearsTheQueueAndFreezesTheCounters()
    {
        RunToFirstAssault();
        Assert.IsNotEmpty(_state.SpawnQueue);

        _state.Advance(1f, RaidPhase.Ended, 1);

        Assert.IsTrue(_state.HasEnded);
        Assert.AreEqual(ThreatPhase.Ended, _state.Phase);
        Assert.IsEmpty(_state.SpawnQueue);
        Assert.AreEqual(1, _state.AssaultNumber);

        _state.Advance(500f, RaidPhase.Ended, 1);
        Assert.AreEqual(1, _state.AssaultNumber);
        Assert.IsEmpty(_state.SpawnQueue);
    }

    [Test]
    public void Ended_WithoutAnAlarm_StillReportsEnded()
    {
        _state.Advance(1f, RaidPhase.Ended, 1);

        Assert.AreEqual(ThreatPhase.Ended, _state.Phase);
        Assert.AreEqual(0, _state.AssaultNumber);
    }

    [Test]
    public void NextLevel_StartsFromACleanSlate()
    {
        RunToFirstAssault();
        _state.Advance(1f, RaidPhase.Ended, 1);

        _state.Advance(0.1f, RaidPhase.Loading, 1);

        Assert.IsFalse(_state.HasEnded);
        Assert.AreEqual(ThreatPhase.Stealth, _state.Phase);
        Assert.AreEqual(0, _state.AssaultNumber);
    }

    [Test]
    public void LoadingAgainMidRaid_AbandonsTheSchedule()
    {
        RunToFirstAssault();

        _state.Advance(0.1f, RaidPhase.Loading, 1);

        Assert.AreEqual(ThreatPhase.Stealth, _state.Phase);
        Assert.IsEmpty(_state.SpawnQueue);
    }
}
}
