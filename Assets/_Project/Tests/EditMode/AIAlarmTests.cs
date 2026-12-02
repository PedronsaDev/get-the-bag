using NUnit.Framework;
using Project.AI.Alarm;
using Project.AI.Configuration;
using Project.AI.Decision;
using Project.AI.Perception;
using Project.AI.Threat;
using Project.Core.Raid;
using UnityEditor;
using UnityEngine;

namespace Project.AI.Tests
{
public class AIAlarmTests
{
    [Test]
    public void ThreatState_StartsInStealth()
    {
        var state = new RaidThreatState();

        Assert.AreEqual(ThreatPhase.Stealth, state.Phase);
        Assert.IsFalse(state.IsAlarmed);
        Assert.IsNull(state.Reason);
    }

    [Test]
    public void ThreatState_FirstRaiseWinsAndFiresOnce()
    {
        var state = new RaidThreatState();
        int raised = 0;
        state.AlarmRaised += (_, _) => raised++;

        bool first = state.TryRaiseAlarm(AlarmReason.BodyFound, new Vector3(1f, 0f, 2f));
        bool second = state.TryRaiseAlarm(AlarmReason.CivilianCall, new Vector3(9f, 0f, 9f));

        Assert.IsTrue(first);
        Assert.IsFalse(second);
        Assert.AreEqual(1, raised);
        Assert.AreEqual(ThreatPhase.Alarmed, state.Phase);
        Assert.AreEqual(AlarmReason.BodyFound, state.Reason);
        Assert.AreEqual(new Vector3(1f, 0f, 2f), state.AlarmPosition);
    }

    [Test]
    public void ThreatState_ResetAllowsANewAlarm()
    {
        var state = new RaidThreatState();
        state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);

        state.Reset();

        Assert.AreEqual(ThreatPhase.Stealth, state.Phase);
        Assert.IsTrue(state.TryRaiseAlarm(AlarmReason.CivilianEscaped, Vector3.one));
        Assert.AreEqual(AlarmReason.CivilianEscaped, state.Reason);
    }

    [Test]
    public void ThreatState_CivilianKillsAreCountedAndEndStealthOnce()
    {
        var state = new RaidThreatState();

        bool first = state.RecordCivilianKill(Vector3.zero);
        bool second = state.RecordCivilianKill(Vector3.one);

        Assert.IsTrue(first, "The first kill ends stealth.");
        Assert.IsFalse(second, "Later kills only add to the count.");
        Assert.AreEqual(2, state.CivilianKills);
        Assert.AreEqual(AlarmReason.CivilianKilled, state.Reason);

        state.Reset();
        Assert.AreEqual(0, state.CivilianKills);
    }

    [Test]
    public void ThreatState_IgnoresEventsUntilTheRaidIsLive()
    {
        var state = new RaidThreatState();
        state.Advance(0f, RaidPhase.Loading, 1);

        Assert.IsFalse(state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero));
        Assert.IsFalse(state.RecordCivilianKill(Vector3.zero));
        Assert.AreEqual(0, state.CivilianKills);

        state.Advance(0f, RaidPhase.Live, 1);
        Assert.IsTrue(state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero));
    }

    [Test]
    public void ThreatState_AcceptsEventsDuringExtraction()
    {
        var state = new RaidThreatState();
        state.Advance(0f, RaidPhase.Extraction, 1);

        Assert.IsTrue(state.TryRaiseAlarm(AlarmReason.BodyFound, Vector3.zero));
    }

    [Test]
    public void ThreatState_KeepsItsCountersAfterTheRaidEnds()
    {
        var state = new RaidThreatState();
        state.TryRaiseAlarm(AlarmReason.CivilianCall, Vector3.zero);
        state.RecordCivilianKill(Vector3.zero);

        bool cleared = state.Advance(0f, RaidPhase.Ended, 1);

        Assert.IsFalse(cleared);
        Assert.AreEqual(ThreatPhase.Ended, state.Phase);
        Assert.AreEqual(AlarmReason.CivilianCall, state.Reason);
        Assert.AreEqual(1, state.CivilianKills);
    }

    [Test]
    public void ThreatState_CountsNothingAfterTheRaidEnds()
    {
        var state = new RaidThreatState();
        state.Advance(0f, RaidPhase.Ended, 1);

        Assert.IsFalse(state.RecordCivilianKill(Vector3.zero));
        Assert.AreEqual(0, state.CivilianKills);
        Assert.IsFalse(state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero));
    }

    [Test]
    public void ThreatState_ClearsWhenTheNextSceneLoads()
    {
        var state = new RaidThreatState();
        state.TryRaiseAlarm(AlarmReason.CivilianCall, Vector3.zero);
        state.Advance(0f, RaidPhase.Ended, 1);

        state.Advance(0f, RaidPhase.Live, 1);

        Assert.AreEqual(ThreatPhase.Stealth, state.Phase);
        Assert.IsNull(state.Reason);
    }

    [Test]
    public void ThreatState_ClearsWhenANewLevelStartsLoading()
    {
        var state = new RaidThreatState();
        state.TryRaiseAlarm(AlarmReason.GuardAlerted, Vector3.zero);

        Assert.IsTrue(state.Advance(0f, RaidPhase.Loading, 1));
        Assert.AreEqual(ThreatPhase.Stealth, state.Phase);
        Assert.IsFalse(state.Advance(0f, RaidPhase.Loading, 1), "Nothing left to clear.");
    }

    [TestCase(AIRole.Civilian, AlertState.Alerted, AIStateKind.Flee)]
    [TestCase(AIRole.Civilian, AlertState.Searching, AIStateKind.Flee)]
    [TestCase(AIRole.Civilian, AlertState.Suspicious, AIStateKind.Idle)]
    [TestCase(AIRole.Pedestrian, AlertState.Alerted, AIStateKind.Flee)]
    [TestCase(AIRole.Guard, AlertState.Alerted, AIStateKind.Combat)]
    [TestCase(AIRole.Guard, AlertState.Searching, AIStateKind.Investigate)]
    public void Selection_ScaredRolesFlee(AIRole role, AlertState alert, AIStateKind expected)
    {
        Assert.AreEqual(expected, AIStateSelection.Select(role, alert));
    }

    [Test]
    public void OnlyCiviliansCallThePolice()
    {
        Assert.IsTrue(AIRole.Civilian.CallsPolice());
        Assert.IsFalse(AIRole.Pedestrian.CallsPolice());
        Assert.IsFalse(AIRole.Guard.CallsPolice());
    }

    [Test]
    public void CivilianArchetype_IsAValidUnarmedRole()
    {
        var civilian = AssetDatabase.LoadAssetAtPath<AIArchetypeConfig>("Assets/_Project/Data/AI/Archetypes/ARCH_Civilian_A.asset");

        Assert.IsNotNull(civilian);
        Assert.AreEqual(AIRole.Civilian, civilian.Role);
        Assert.IsTrue(civilian.TryValidate(out string error), error);
    }
}
}
