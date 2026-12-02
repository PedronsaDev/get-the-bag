using System;
using System.Collections.Generic;
using Project.AI.Alarm;
using Project.AI.Waves;
using Project.Core.Raid;
using Project.Logging;
using UnityEngine;

namespace Project.AI.Threat
{
/// <summary>
/// Pure, testable raid threat state machine collapsing alarm state, assault wave scheduling,
/// final-push escalation, and budget-based wave planning into one cohesive model.
/// </summary>
public sealed class RaidThreatState
{
    private readonly AIWaveConfig _config;
    private readonly System.Random _random;
    private readonly List<int> _planScratch = new(16);

    private RaidPhase _raidPhase = RaidPhase.Live;

    public ThreatPhase Phase { get; private set; } = ThreatPhase.Stealth;
    public AlarmReason? Reason { get; private set; }
    public Vector3 AlarmPosition { get; private set; }
    public int CivilianKills { get; private set; }
    public int AssaultNumber { get; private set; }
    public float SecondsInPhase { get; private set; }
    public bool HasEnded => Phase == ThreatPhase.Ended;
    public bool IsAlarmed => Reason.HasValue;
    public byte ReasonByte => Reason.HasValue ? (byte)Reason.Value : ThreatStatus.NoAlarmReason;
    public Queue<GameObject> SpawnQueue { get; } = new(16);

    public event Action<AlarmReason, Vector3> AlarmRaised;

    private bool AcceptsEvents => _raidPhase is RaidPhase.Live or RaidPhase.Extraction;
    private bool HasProgress => Phase != ThreatPhase.Stealth || Reason.HasValue || CivilianKills != 0 || AssaultNumber != 0;

    public RaidThreatState(AIWaveConfig config = null, System.Random random = null)
    {
        _config = config;
        _random = random ?? new System.Random();
    }

    public bool TryRaiseAlarm(AlarmReason reason, Vector3 position)
    {
        if (!AcceptsEvents || Reason.HasValue)
            return false;

        Reason = reason;
        AlarmPosition = position;

        if (Phase == ThreatPhase.Stealth)
        {
            Phase = ThreatPhase.Alarmed;
            SecondsInPhase = _config ? _config.FirstWaveDelay : 0f;
            if (_config)
                AppLog.Log(LogChannel.AI, "Assault starts in {0} seconds.", _config.FirstWaveDelay);
        }

        AlarmRaised?.Invoke(reason, position);
        return true;
    }

    public bool RecordCivilianKill(Vector3 position)
    {
        if (!AcceptsEvents)
            return false;

        CivilianKills++;
        return TryRaiseAlarm(AlarmReason.CivilianKilled, position);
    }

    /// <summary>
    /// Advances alarm & wave timing according to the raid phase.
    /// Returns true if a clean reset occurred (e.g. entering a new level or leaving Ended).
    /// </summary>
    public bool Advance(float deltaTime, RaidPhase raidPhase, int playerCount)
    {
        RaidPhase previous = _raidPhase;
        _raidPhase = raidPhase;

        bool newRaid = raidPhase == RaidPhase.Loading || (previous == RaidPhase.Ended && raidPhase != RaidPhase.Ended);
        if (newRaid)
        {
            bool cleared = HasProgress;
            if (cleared) Reset();
            if (raidPhase == RaidPhase.Loading)
                return cleared;
        }

        if (raidPhase == RaidPhase.Ended)
        {
            if (Phase != ThreatPhase.Ended)
            {
                Phase = ThreatPhase.Ended;
                SecondsInPhase = 0f;
                SpawnQueue.Clear();
            }
            return false;
        }

        if (Phase == ThreatPhase.Stealth || !Reason.HasValue)
            return false;

        int safePlayers = Math.Max(1, playerCount);

        if (raidPhase == RaidPhase.Extraction && Phase != ThreatPhase.FinalPush)
        {
            BeginFinalPush(safePlayers);
            return false;
        }

        if (Phase == ThreatPhase.FinalPush || !_config)
            return false;

        if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
            return false;

        SecondsInPhase -= deltaTime;
        if (SecondsInPhase > 0f)
            return false;

        if (Phase == ThreatPhase.Assault)
            StartBreak();
        else
            StartAssault(safePlayers);

        return false;
    }

    public void Reset()
    {
        Phase = ThreatPhase.Stealth;
        Reason = null;
        AlarmPosition = default;
        CivilianKills = 0;
        AssaultNumber = 0;
        SecondsInPhase = 0f;
        SpawnQueue.Clear();
    }

    private void StartAssault(int players)
    {
        AssaultNumber++;
        Phase = ThreatPhase.Assault;
        SecondsInPhase = _config ? _config.AssaultSeconds : 0f;
        QueueWave(CalculateBudget(_config, AssaultNumber, players));
    }

    private void StartBreak()
    {
        Phase = ThreatPhase.Break;
        SecondsInPhase = _config ? _config.BreakSeconds : 0f;
        SpawnQueue.Clear();
        if (_config)
            AppLog.Log(LogChannel.AI, "Break for {0} seconds.", _config.BreakSeconds);
    }

    private void BeginFinalPush(int players)
    {
        if (Phase != ThreatPhase.Assault)
            AssaultNumber++;

        Phase = ThreatPhase.FinalPush;
        SecondsInPhase = 0f;
        QueueWave(CalculateFinalPushBudget(_config, AssaultNumber, players));
    }

    private void QueueWave(int budget)
    {
        SpawnQueue.Clear();
        if (!_config || _config.Entries == null || _config.Entries.Count == 0)
            return;

        PlanWave(_config.Entries, AssaultNumber, budget, _random, _planScratch);
        for (int i = 0; i < _planScratch.Count; i++)
            SpawnQueue.Enqueue(_config.Entries[_planScratch[i]].Prefab);

        AppLog.Log(LogChannel.AI, "Assault {0}: {1} enemies from a budget of {2}.", AssaultNumber, _planScratch.Count, budget);
    }

    public static int CalculateBudget(AIWaveConfig config, int waveNumber, int playerCount)
    {
        if (!config) return 0;
        int extraPlayers = playerCount > 1 ? playerCount - 1 : 0;
        int earlierWaves = waveNumber > 1 ? waveNumber - 1 : 0;
        return config.BaseBudget + config.BudgetGrowthPerWave * earlierWaves + config.BudgetPerExtraPlayer * extraPlayers;
    }

    public static int CalculateFinalPushBudget(AIWaveConfig config, int assaultNumber, int playerCount)
    {
        if (!config) return 0;
        return Mathf.RoundToInt(CalculateBudget(config, assaultNumber, playerCount) * config.FinalPushBudgetMultiplier);
    }

    public static int CalculateMaxAlive(AIWaveConfig config, int playerCount)
    {
        if (!config) return 0;
        int extraPlayers = playerCount > 1 ? playerCount - 1 : 0;
        return config.MaxAlive + config.MaxAlivePerExtraPlayer * extraPlayers;
    }

    public static void PlanWave(
        IReadOnlyList<AIWaveConfig.Entry> entries,
        int waveNumber,
        int budget,
        System.Random random,
        List<int> picked)
    {
        picked.Clear();
        if (entries == null || entries.Count == 0 || budget <= 0)
            return;

        int remaining = budget;
        while (true)
        {
            int totalWeight = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (Fits(entries[i], waveNumber, remaining))
                    totalWeight += entries[i].Weight;
            }
            if (totalWeight == 0)
                return;

            int roll = random.Next(totalWeight);
            for (int i = 0; i < entries.Count; i++)
            {
                if (!Fits(entries[i], waveNumber, remaining))
                    continue;
                if (roll < entries[i].Weight)
                {
                    picked.Add(i);
                    remaining -= entries[i].Cost;
                    break;
                }
                roll -= entries[i].Weight;
            }
        }
    }

    private static bool Fits(AIWaveConfig.Entry entry, int waveNumber, int remaining)
        => entry != null && entry.Prefab != null && entry.FirstWave <= waveNumber && entry.Cost <= remaining;
}
}
