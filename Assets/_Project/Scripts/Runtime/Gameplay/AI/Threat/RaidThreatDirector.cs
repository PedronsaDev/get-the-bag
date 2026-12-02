using System.Collections.Generic;
using Project.AI.Alarm;
using Project.AI.Decision;
using Project.AI.Perception;
using Project.AI.Waves;
using Project.Combat.Health;
using Project.Core.Player;
using Project.Core.Raid;
using Project.Logging;
using PurrNet;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Project.AI.Threat
{
/// <summary>
/// Single server-authoritative director for raid alarms, police assault waves, optional burst pacing,
/// and synced <see cref="IThreatStatus"/> publication. Dormant in non-raid scenes (Bootstrap, Intro, Hub).
/// </summary>
[DisallowMultipleComponent]
public sealed class RaidThreatDirector : NetworkBehaviour, IThreatStatus
{
    private const float LevelWideAlarmRadius = 10000f;

    public static RaidThreatDirector Instance { get; private set; }

    public static bool IsStealth => !Instance || Instance.Phase == ThreatPhase.Stealth;

    [Header("Wave Configuration")]
    [SerializeField] private AIWaveConfig _waveConfig;

    [Header("Alarm Rules")]
    [SerializeField, Tooltip("A guard that finds a body raises the alarm. Turn off to let guards only investigate it.")]
    private bool _bodyFoundRaisesAlarm = true;

    [Header("Combat Pacing (Optional Cap — Fails Open When Absent)")]
    [SerializeField, Min(1)] private int _baseSimultaneousShooters = 3;
    [SerializeField, Min(0)] private int _shootersPerExtraPlayer = 1;
    [SerializeField, Min(0.5f)] private float _attackSlotLeaseSeconds = 4.5f;

    private readonly SyncVar<byte> _syncedPhase = new((byte)ThreatPhase.Stealth);
    private readonly SyncVar<int> _syncedSeconds = new(0);
    private readonly SyncVar<int> _syncedAssault = new(0);
    private readonly SyncVar<int> _syncedEnemiesAlive = new(0);
    private readonly SyncVar<int> _syncedCivilianKills = new(0);
    private readonly SyncVar<byte> _syncedReason = new(ThreatStatus.NoAlarmReason);

    private readonly List<HealthComponent> _spawned = new(32);
    private readonly List<Vector3> _playerPositions = new(4);
    private readonly Dictionary<EntityId, float> _activeAttackSlots = new(16);
    private readonly List<EntityId> _expiredSlotBuffer = new(16);
    private readonly System.Random _random = new();

    private RaidThreatState _state;
    private float _staggerTimer;
    private bool _configChecked;
    private bool _configValid;

    public ThreatPhase Phase => (ThreatPhase)_syncedPhase.value;
    public float SecondsInPhase => _syncedSeconds.value;
    public int AssaultNumber => _syncedAssault.value;
    public int EnemiesAlive => _syncedEnemiesAlive.value;
    public int CivilianKills => _syncedCivilianKills.value;
    public byte AlarmReason => _syncedReason.value;
    public bool BodyFoundRaisesAlarm => _bodyFoundRaisesAlarm;

    public static bool IsNonRaidScene
    {
        get
        {
            string sceneName = SceneManager.GetActiveScene().name;
            return sceneName is "Scene_Bootstrap" or "Scene_Intro" or "Scene_Hub";
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    private void Awake()
    {
        if (Instance && Instance != this)
        {
            AppLog.LogWarning(LogChannel.AI, "More than one RaidThreatDirector found. Destroying duplicate.", this);
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    protected override void OnSpawned()
    {
        ThreatStatus.Current = this;
        if (isServer)
            ResetThreat();
    }

    protected override void OnDespawned()
    {
        ClearCurrentStatus();
        _activeAttackSlots.Clear();
    }

    protected override void OnDestroy()
    {
        if (_state != null)
            _state.AlarmRaised -= HandleAlarmRaised;
        ClearCurrentStatus();
        if (Instance == this)
            Instance = null;
        base.OnDestroy();
    }

    private void Update()
    {
        if (!isServer)
            return;

        if (IsNonRaidScene)
        {
            if (_state != null && (_state.Phase != ThreatPhase.Stealth || _state.IsAlarmed || _state.CivilianKills > 0 || _spawned.Count > 0))
                ResetThreat();
            return;
        }

        EnsureState();
        int players = Mathf.Max(1, PlayerIdentifier.ActivePlayers.Count);
        _state.Advance(Time.deltaTime, RaidLifecycle.Phase, players);

        if (!_state.HasEnded && ConfigIsValid())
            UpdateSpawning(Time.deltaTime, RaidThreatState.CalculateMaxAlive(_waveConfig, players));

        PublishStatus();
    }

    public bool RaiseAlarm(AlarmReason reason, Vector3 position)
    {
        if (!isServer || IsNonRaidScene)
            return false;

        EnsureState();
        int players = Mathf.Max(1, PlayerIdentifier.ActivePlayers.Count);
        _state.Advance(0f, RaidLifecycle.Phase, players);
        bool raised = _state.TryRaiseAlarm(reason, position);
        if (raised)
            PublishStatus();
        return raised;
    }

    public void ReportCivilianKilled(Vector3 position)
    {
        if (!isServer || IsNonRaidScene)
            return;

        EnsureState();
        int players = Mathf.Max(1, PlayerIdentifier.ActivePlayers.Count);
        _state.Advance(0f, RaidLifecycle.Phase, players);
        _state.RecordCivilianKill(position);
        PublishStatus();
    }

    public void ResetThreat()
    {
        if (!isServer)
            return;

        EnsureState();
        _state.Reset();
        _spawned.Clear();
        _activeAttackSlots.Clear();
        _staggerTimer = 0f;
        PublishStatus();
    }

    /// <summary>Optional ranged-burst rate cap. Always fails open if no RaidThreatDirector is present.</summary>
    public static bool TryAcquireAttackSlot(EntityId agentId)
    {
        var director = Instance;
        if (!director || !director.isServer)
            return true;

        return director.AcquireAttackSlotInternal(agentId);
    }

    /// <summary>Renews an active burst slot. Always fails open if no RaidThreatDirector is present.</summary>
    public static bool TryRenewAttackSlot(EntityId agentId)
    {
        var director = Instance;
        if (!director || !director.isServer)
            return true;

        return director.RenewAttackSlotInternal(agentId);
    }

    public static void ReleaseAttackSlot(EntityId agentId)
    {
        var director = Instance;
        if (director && director.isServer)
            director._activeAttackSlots.Remove(agentId);
    }

    private bool AcquireAttackSlotInternal(EntityId agentId)
    {
        PruneExpiredSlots();
        if (_activeAttackSlots.ContainsKey(agentId))
        {
            _activeAttackSlots[agentId] = Time.time + _attackSlotLeaseSeconds;
            return true;
        }

        int players = Mathf.Max(1, PlayerIdentifier.ActivePlayers.Count);
        int maxSlots = _baseSimultaneousShooters + Mathf.Max(0, players - 1) * _shootersPerExtraPlayer;
        if (_activeAttackSlots.Count < maxSlots)
        {
            _activeAttackSlots[agentId] = Time.time + _attackSlotLeaseSeconds;
            return true;
        }

        return false;
    }

    private bool RenewAttackSlotInternal(EntityId agentId)
    {
        if (!_activeAttackSlots.TryGetValue(agentId, out float expiresAt))
            return false;

        if (Time.time >= expiresAt)
        {
            _activeAttackSlots.Remove(agentId);
            return false;
        }

        _activeAttackSlots[agentId] = Time.time + _attackSlotLeaseSeconds;
        return true;
    }

    private void PruneExpiredSlots()
    {
        float now = Time.time;
        _expiredSlotBuffer.Clear();
        foreach (var kvp in _activeAttackSlots)
        {
            if (now >= kvp.Value)
                _expiredSlotBuffer.Add(kvp.Key);
        }

        for (int i = 0; i < _expiredSlotBuffer.Count; i++)
            _activeAttackSlots.Remove(_expiredSlotBuffer[i]);
    }

    private void EnsureState()
    {
        if (_state != null)
            return;

        _state = new RaidThreatState(ConfigIsValid() ? _waveConfig : null, _random);
        _state.AlarmRaised += HandleAlarmRaised;
    }

    private void HandleAlarmRaised(AlarmReason reason, Vector3 position)
    {
        AppLog.Log(LogChannel.AI, "Alarm raised: {0} at {1}", reason, position, this);
        AIPerceptionBus.Emit(new StimulusPayload(StimulusType.Tactical, position, null, LevelWideAlarmRadius));
    }

    private void UpdateSpawning(float deltaTime, int maxAlive)
    {
        var queue = _state.SpawnQueue;
        if (queue.Count == 0)
            return;

        _staggerTimer -= deltaTime;
        if (_staggerTimer > 0f || CountSpawnedAlive() >= maxAlive)
            return;

        _staggerTimer = _waveConfig.SpawnStagger;
        if (!TrySpawn(queue.Peek()))
            return;
        queue.Dequeue();
    }

    private bool TrySpawn(GameObject prefab)
    {
        if (!prefab)
            return false;

        CollectPlayerPositions();
        if (!AIWaveSpawnPoint.TryPick(_playerPositions, _waveConfig.MinSpawnDistance, out var point))
        {
            AppLog.LogWarning(LogChannel.AI, "No wave spawn point is far enough from the players. Add more AIWaveSpawnPoints.", this);
            return false;
        }

        var instance = Instantiate(prefab, point.Position, point.transform.rotation);
        if (NetworkManager.main)
            NetworkManager.main.Spawn(instance);

        var health = instance.GetComponentInChildren<HealthComponent>(true);
        if (health)
            _spawned.Add(health);
        return true;
    }

    private void CollectPlayerPositions()
    {
        _playerPositions.Clear();
        foreach (var player in PlayerIdentifier.ActivePlayers)
        {
            if (player && !player.IsDead)
                _playerPositions.Add(player.BodyTransform.position);
        }
    }

    private int CountSpawnedAlive()
    {
        int alive = 0;
        for (int i = _spawned.Count - 1; i >= 0; i--)
        {
            if (!_spawned[i])
                _spawned.RemoveAt(i);
            else if (!_spawned[i].IsDead)
                alive++;
        }
        return alive;
    }

    private static int CountLivingFighters()
    {
        int alive = 0;
        var brains = AIBrain.All;
        for (int i = 0; i < brains.Count; i++)
        {
            if (brains[i] && brains[i].IsLivingFighter)
                alive++;
        }
        return alive;
    }

    private void PublishStatus()
    {
        _syncedPhase.value = (byte)_state.Phase;
        _syncedSeconds.value = _state.HasEnded ? 0 : Mathf.CeilToInt(_state.SecondsInPhase);
        _syncedAssault.value = _state.AssaultNumber;
        _syncedEnemiesAlive.value = CountLivingFighters();
        _syncedCivilianKills.value = _state.CivilianKills;
        _syncedReason.value = _state.ReasonByte;
    }

    private void ClearCurrentStatus()
    {
        if (ReferenceEquals(ThreatStatus.Current, this))
            ThreatStatus.Current = null;
    }

    private bool ConfigIsValid()
    {
        if (_configChecked)
            return _configValid;

        _configChecked = true;
        if (!_waveConfig)
        {
            AppLog.LogWarning(LogChannel.AI, "RaidThreatDirector has no wave config assigned; police waves will not spawn.", this);
            return false;
        }

        _configValid = _waveConfig.TryValidate(out string error);
        if (!_configValid)
            AppLog.LogError(LogChannel.AI, error, this);
        return _configValid;
    }
}
}
