using System;
using Project.Combat.Core;
using Project.Core;
using Project.Core.Player;
using Project.Core.Raid;
using Project.Logging;
using Project.Loot;
using Project.Player.Interaction;
using Project.Player.Locomotion;
using PurrNet;
using UnityEngine;

namespace Project.Player.Health
{
/// <summary>
/// Single-owner, server-authoritative Payday-style player vitals system (Armor, Health, Downs, Bleed-Out, Friendly Fire).
/// Replicates discrete vitals + timestamps so armor regen and bleed-out timers produce zero per-frame SyncVar traffic.
/// </summary>
[DisallowMultipleComponent]
public class PlayerHealthSystem : NetworkBehaviour, IDamageable, IPlayerStatusProvider
{
    [Header("References")]
    [SerializeField] private LocomotionController _locomotionController;
    [SerializeField] private PlayerDownedInteractable _playerDownedInteractable;
    [SerializeField] private PlayerIdentifier _playerIdentifier;

    [Header("Health & Armor")]
    [SerializeField, Min(1f)] private float _maxHealth = 100f;
    [SerializeField, Min(0f)] private float _maxArmor = 60f;
    [Tooltip("Seconds after taking damage before armor starts regenerating.")]
    [SerializeField, Min(0f)] private float _armorRegenDelay = 3.5f;
    [Tooltip("Armor restored per second once regen begins (ignored when Instant Full Armor Regen is enabled).")]
    [SerializeField, Min(0f)] private float _armorRegenRate = 30f;
    [Tooltip("Payday 2 style: armor snaps back to full as soon as the regen delay finishes.")]
    [SerializeField] private bool _instantFullArmorRegen = false;
    [Tooltip("Non-piercing damage that breaks remaining armor absorbs overflow instead of chipping health.")]
    [SerializeField] private bool _enableArmorGate = true;
    [SerializeField] private bool _invulnerable;

    [Header("Downs & Revive")]
    [SerializeField, Min(0)] private int _maxDowns = 3;
    [SerializeField, Min(1f)] private float _bleedOutDuration = 30f;
    [SerializeField, Range(0.05f, 1f)] private float _reviveHealthFraction = 0.35f;
    [SerializeField] private bool _restoreArmorOnRevive = true;
    [SerializeField, Min(1f)] private float _maxReviveDistance = 4.5f;

    // Discrete replicated vitals (zero per-frame SyncVar writes).
    private readonly SyncVar<float> _syncedHealth = new(100f);
    private readonly SyncVar<float> _syncedArmor = new(60f);
    private readonly SyncVar<double> _armorRegenResumeTime = new(double.PositiveInfinity);
    private readonly SyncVar<int> _downsRemaining = new(3);
    private readonly SyncVar<PlayerLifeState> _lifeState = new(PlayerLifeState.Alive);
    private readonly SyncVar<double> _bleedOutEndTime = new(0d);
    private readonly SyncVar<bool> _isInvulnerable = new(false);

    private PlayerLifeState _lastObservedLifeState = PlayerLifeState.Alive;
    private bool _subscribed;

    public PlayerHealthConfig Config => new(
        _maxHealth,
        _maxArmor,
        _armorRegenDelay,
        _armorRegenRate,
        _instantFullArmorRegen,
        _enableArmorGate,
        _maxDowns,
        _bleedOutDuration,
        _reviveHealthFraction,
        _restoreArmorOnRevive);

    private double CurrentTime =>
        networkManager && !networkManager.isOffline && networkManager.tickModule != null
            ? networkManager.tickModule.syncedPreciseTick * networkManager.tickModule.tickDeltaDouble
            : Time.timeAsDouble;

    private PlayerVitalsState CurrentVitalsState => new()
    {
        Health = _syncedHealth.value,
        AnchorArmor = _syncedArmor.value,
        ArmorRegenResumeTime = _armorRegenResumeTime.value,
        DownsRemaining = _downsRemaining.value,
        LifeState = _lifeState.value,
        BleedOutEndTime = _bleedOutEndTime.value,
        Invulnerable = isSpawned ? _isInvulnerable.value : _invulnerable
    };

    public float MaxHealth => _maxHealth;
    public float MaxArmor => _maxArmor;
    public int MaxDowns => _maxDowns;
    public float BleedOutDuration => _bleedOutDuration;

    public float CurrentHealth => _syncedHealth.value;
    public float CurrentArmor => PlayerVitalsModel.EvaluateArmorAtTime(CurrentVitalsState, CurrentTime, Config);
    public int DownsRemaining => _downsRemaining.value;
    public PlayerLifeState LifeState => _lifeState.value;
    public float BleedOutRemaining => PlayerVitalsModel.EvaluateBleedOutRemaining(CurrentVitalsState, CurrentTime);
    public bool Invulnerable => isSpawned ? _isInvulnerable.value : _invulnerable;

    public bool IsAlive => _lifeState.value == PlayerLifeState.Alive;
    public bool IsDowned => _lifeState.value == PlayerLifeState.Downed;
    public bool IsDead => _lifeState.value == PlayerLifeState.Dead;
    public bool IsStanding => IsAlive;

    public Vector3 BodyPosition =>
        _locomotionController ? _locomotionController.transform.position : transform.position;

    // HUD & gameplay events
    public event Action<PlayerVitalsSnapshot> OnVitalsChanged;
    public event Action<DamageResult> OnDamaged;
    public event Action OnArmorBroken;
    public event Action<PlayerLifeState, PlayerLifeState> OnLifeStateChanged;
    public event Action<bool> OnDownedStateChanged;
    public event Action OnTrueDeath;

    public PlayerVitalsSnapshot GetSnapshot() =>
        PlayerVitalsModel.CaptureSnapshot(CurrentVitalsState, CurrentTime, Config);

    private void Awake()
    {
        if (!_locomotionController)
            _locomotionController = GetComponent<LocomotionController>() ?? GetComponentInChildren<LocomotionController>(true);

        if (!_playerDownedInteractable)
            _playerDownedInteractable = GetComponentInChildren<PlayerDownedInteractable>(true);

        if (!_playerIdentifier)
            _playerIdentifier = GetComponent<PlayerIdentifier>() ?? GetComponentInChildren<PlayerIdentifier>(true);

        if (_playerIdentifier)
            _playerIdentifier.StatusProvider = this;
    }

    protected override void OnSpawned()
    {
        base.OnSpawned();
        SubscribeSyncVars();

        if (isServer)
        {
            var initial = PlayerVitalsState.CreateFull(Config, _invulnerable);
            WriteVitalsServer(initial);
        }

        _lastObservedLifeState = _lifeState.value;
        ApplyLifeStatePresentation(_lifeState.value);
        RaiseVitalsChanged();
    }

    protected override void OnDespawned()
    {
        UnsubscribeSyncVars();
        base.OnDespawned();
    }

    protected override void OnDestroy()
    {
        UnsubscribeSyncVars();

        if (_playerIdentifier && ReferenceEquals(_playerIdentifier.StatusProvider, this))
            _playerIdentifier.StatusProvider = null;

        base.OnDestroy();
    }

    private void SubscribeSyncVars()
    {
        if (_subscribed) return;
        _subscribed = true;

        _syncedHealth.onChanged += HandleFloatChanged;
        _syncedArmor.onChanged += HandleFloatChanged;
        _armorRegenResumeTime.onChanged += HandleDoubleChanged;
        _downsRemaining.onChanged += HandleIntChanged;
        _lifeState.onChanged += HandleLifeStateChanged;
        _bleedOutEndTime.onChanged += HandleDoubleChanged;
        _isInvulnerable.onChanged += HandleBoolChanged;
    }

    private void UnsubscribeSyncVars()
    {
        if (!_subscribed) return;
        _subscribed = false;

        _syncedHealth.onChanged -= HandleFloatChanged;
        _syncedArmor.onChanged -= HandleFloatChanged;
        _armorRegenResumeTime.onChanged -= HandleDoubleChanged;
        _downsRemaining.onChanged -= HandleIntChanged;
        _lifeState.onChanged -= HandleLifeStateChanged;
        _bleedOutEndTime.onChanged -= HandleDoubleChanged;
        _isInvulnerable.onChanged -= HandleBoolChanged;
    }

    private void Update()
    {
        if (!isServer)
            return;

        if (_lifeState.value != PlayerLifeState.Downed)
            return;

        var state = CurrentVitalsState;
        if (PlayerVitalsModel.CheckBleedOutExpired(ref state, CurrentTime))
        {
            WriteVitalsServer(state);
            RpcNotifyTrueDeath();
        }
    }

    public DamageResult TakeDamage(DamagePayload payload)
    {
        if (!isServer)
            return default;

        var state = CurrentVitalsState;
        PlayerID? victimId = _playerIdentifier ? _playerIdentifier.PlayerID : owner;
        bool wouldTeamWipe = IsTeamWipedIfThisPlayerDowns();

        var result = PlayerVitalsModel.ApplyDamage(
            ref state,
            payload,
            CurrentTime,
            Config,
            victimId,
            MatchRules.FriendlyFireEnabled,
            wouldTeamWipe,
            out bool armorBroken,
            out PlayerLifeState previousLife);

        if (!result.Applied)
            return default;

        WriteVitalsServer(state);
        RpcNotifyDamage(result, armorBroken);

        if (state.LifeState == PlayerLifeState.Dead && previousLife != PlayerLifeState.Dead)
        {
            if (wouldTeamWipe)
                AppLog.Log(LogChannel.Player, "Team wiped; triggering true death.", this);
            RpcNotifyTrueDeath();
        }

        return result;
    }

    public bool Heal(float amount)
    {
        if (!isServer) return false;
        var state = CurrentVitalsState;
        if (!PlayerVitalsModel.ApplyHeal(ref state, amount, Config)) return false;
        WriteVitalsServer(state);
        return true;
    }

    public bool RestoreArmor(float amount)
    {
        if (!isServer) return false;
        var state = CurrentVitalsState;
        if (!PlayerVitalsModel.ApplyRestoreArmor(ref state, amount, CurrentTime, Config)) return false;
        WriteVitalsServer(state);
        return true;
    }

    public bool RestoreDowns(int? count = null)
    {
        if (!isServer) return false;
        int next = count.HasValue ? Mathf.Clamp(count.Value, 0, _maxDowns) : _maxDowns;
        if (next == _downsRemaining.value) return false;
        _downsRemaining.value = next;
        return true;
    }

    public bool SetInvulnerable(bool value)
    {
        if (!isServer) return false;
        _isInvulnerable.value = value;
        return true;
    }

    public void RequestRevive()
    {
        if (!isSpawned) return;

        if (isServer)
            ExecuteReviveServer(GetLocalPlayerId() ?? PurrNet.PlayerID.Server);
        else
            RpcRequestRevive();
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestRevive(RPCInfo info = default)
    {
        ExecuteReviveServer(info.sender);
    }

    private void ExecuteReviveServer(PlayerID reviverId)
    {
        if (!isServer || _lifeState.value != PlayerLifeState.Downed)
            return;

        if (!TryGetLivingReviver(reviverId, out var reviverPlayer))
            return;

        if (reviverPlayer.TryGetComponent(out IDuffleBagCarrier carrier) && carrier.HasHandBag)
            carrier.DropHandBagServer();

        ReviveServer();
    }

    public bool ReviveServer(float? healthFraction = null, bool resetDowns = false)
    {
        if (!isServer) return false;

        var state = CurrentVitalsState;
        if (resetDowns)
            state.DownsRemaining = _maxDowns;

        if (!PlayerVitalsModel.ApplyRevive(ref state, CurrentTime, Config, healthFraction))
            return false;

        WriteVitalsServer(state);
        return true;
    }

    public void DownServer()
    {
        if (!isServer || _lifeState.value != PlayerLifeState.Alive) return;

        var state = CurrentVitalsState;
        state.Health = 0f;
        state.AnchorArmor = 0f;
        state.ArmorRegenResumeTime = double.PositiveInfinity;

        if (state.DownsRemaining > 0 && !IsTeamWipedIfThisPlayerDowns())
        {
            state.DownsRemaining--;
            state.LifeState = PlayerLifeState.Downed;
            state.BleedOutEndTime = CurrentTime + _bleedOutDuration;
            WriteVitalsServer(state);
        }
        else
        {
            state.LifeState = PlayerLifeState.Dead;
            state.BleedOutEndTime = 0d;
            WriteVitalsServer(state);
            RpcNotifyTrueDeath();
        }
    }

    public void SetBleedOutRemainingServer(float seconds)
    {
        if (!isServer || _lifeState.value != PlayerLifeState.Downed || !float.IsFinite(seconds))
            return;

        _bleedOutEndTime.value = CurrentTime + Mathf.Max(0f, seconds);
    }

    public void KillServer()
    {
        if (!isServer || _lifeState.value == PlayerLifeState.Dead) return;

        var state = CurrentVitalsState;
        state.Health = 0f;
        state.AnchorArmor = 0f;
        state.ArmorRegenResumeTime = double.PositiveInfinity;
        state.LifeState = PlayerLifeState.Dead;
        state.BleedOutEndTime = 0d;
        WriteVitalsServer(state);
        RpcNotifyTrueDeath();
    }

    private void WriteVitalsServer(in PlayerVitalsState state)
    {
        _syncedHealth.value = state.Health;
        _syncedArmor.value = state.AnchorArmor;
        _armorRegenResumeTime.value = state.ArmorRegenResumeTime;
        _downsRemaining.value = state.DownsRemaining;
        _lifeState.value = state.LifeState;
        _bleedOutEndTime.value = state.BleedOutEndTime;
        _isInvulnerable.value = state.Invulnerable;
    }

    private bool IsTeamWipedIfThisPlayerDowns()
    {
        var activePlayers = PlayerIdentifier.ActivePlayers;
        if (activePlayers == null || activePlayers.Count <= 1)
            return false;

        for (int i = 0; i < activePlayers.Count; i++)
        {
            var p = activePlayers[i];
            if (!p || ReferenceEquals(p.StatusProvider, this))
                continue;

            if (p.IsStanding)
                return false;
        }

        return true;
    }

    private bool TryGetLivingReviver(PlayerID playerId, out PlayerIdentifier player)
    {
        if (!PlayerIdentifier.TryGetPlayer(playerId, out player) || !player)
            return false;

        if (ReferenceEquals(player.StatusProvider, this) || !player.IsStanding)
            return false;

        return (player.BodyTransform.position - BodyPosition).sqrMagnitude <= _maxReviveDistance * _maxReviveDistance;
    }

    private static PlayerID? GetLocalPlayerId()
    {
        if (LocalPlayerContext.Player)
        {
            var id = LocalPlayerContext.Player.GetComponentInChildren<PlayerIdentifier>();
            if (id && id.PlayerID.HasValue) return id.PlayerID.Value;
        }

        if (NetworkManager.main && !NetworkManager.main.isOffline)
            return NetworkManager.main.localPlayer;

        return PurrNet.PlayerID.Server;
    }

    [ObserversRpc(runLocally: true)]
    private void RpcNotifyDamage(DamageResult result, bool armorBroken)
    {
        OnDamaged?.Invoke(result);
        DamageFeedbackBus.Raise(in result);
        if (armorBroken)
            OnArmorBroken?.Invoke();
    }

    [ObserversRpc(runLocally: true)]
    private void RpcNotifyTrueDeath()
    {
        _playerDownedInteractable?.Disable();
        OnTrueDeath?.Invoke();
    }

    private void HandleLifeStateChanged(PlayerLifeState nextState)
    {
        var previous = _lastObservedLifeState;
        _lastObservedLifeState = nextState;

        ApplyLifeStatePresentation(nextState);

        if (previous != nextState)
        {
            OnLifeStateChanged?.Invoke(previous, nextState);

            bool wasDowned = previous == PlayerLifeState.Downed;
            bool isDowned = nextState == PlayerLifeState.Downed;
            if (wasDowned != isDowned)
                OnDownedStateChanged?.Invoke(isDowned);
        }

        RaiseVitalsChanged();
    }

    private void ApplyLifeStatePresentation(PlayerLifeState state)
    {
        bool isDowned = state == PlayerLifeState.Downed;

        if (isOwner && _locomotionController)
            _locomotionController.SetDowned(isDowned);

        if (_playerDownedInteractable)
        {
            if (!isOwner && isDowned)
                _playerDownedInteractable.Enable();
            else
                _playerDownedInteractable.Disable();
        }
    }

    private void HandleFloatChanged(float _) => RaiseVitalsChanged();
    private void HandleDoubleChanged(double _) => RaiseVitalsChanged();
    private void HandleIntChanged(int _) => RaiseVitalsChanged();
    private void HandleBoolChanged(bool _) => RaiseVitalsChanged();

    private void RaiseVitalsChanged() => OnVitalsChanged?.Invoke(GetSnapshot());

#if UNITY_EDITOR
    private void OnValidate()
    {
        _maxHealth = float.IsFinite(_maxHealth) ? Mathf.Max(1f, _maxHealth) : 100f;
        _maxArmor = float.IsFinite(_maxArmor) ? Mathf.Max(0f, _maxArmor) : 60f;
        _armorRegenDelay = float.IsFinite(_armorRegenDelay) ? Mathf.Max(0f, _armorRegenDelay) : 3.5f;
        _armorRegenRate = float.IsFinite(_armorRegenRate) ? Mathf.Max(0f, _armorRegenRate) : 30f;
        _maxDowns = Mathf.Max(0, _maxDowns);
        _bleedOutDuration = float.IsFinite(_bleedOutDuration) ? Mathf.Max(1f, _bleedOutDuration) : 30f;
        _reviveHealthFraction = Mathf.Clamp(_reviveHealthFraction, 0.05f, 1f);
        _maxReviveDistance = float.IsFinite(_maxReviveDistance) ? Mathf.Max(1f, _maxReviveDistance) : 4.5f;
    }
#endif
}
}
