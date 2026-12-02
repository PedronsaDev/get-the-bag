using System;
using System.Collections.Generic;
using Project.Combat.Weapons;
using Project.Content;
using Project.Definitions.Weapons;
using Project.Logging;
using Project.Player.FPSCamera;
using Project.Player.Health;
using Project.Player.Input;
using Project.Player.Locomotion;
using Project.Player.Loot;
using PurrNet;
using UnityEngine;

namespace Project.Player.Combat
{
public class PlayerWeaponController : NetworkBehaviour
{
    private const double AimSendInterval = 0.05;
    private const double TriggerTimeout = 0.5;

    [Header("References")]
    [SerializeField] private PlayerHealthSystem _health;
    [SerializeField] private LocalPlayerInputProvider _inputProvider;
    [SerializeField] private LocomotionController _locomotionController;
    [SerializeField] private PlayerWeaponPresenter _presenter;
    [SerializeField] private FPSCameraController _cameraController;
    [SerializeField] private Transform _aimOrigin;
    [SerializeField] private PlayerDuffleBagController _bagController;

    [Header("Default Weapons (Optional)")]
    [SerializeField] private WeaponDefinition _defaultMainWeapon;
    [SerializeField] private WeaponDefinition _defaultSecondaryWeapon;

    [Header("Default Attachments (Resolved On Spawn)")]
    [SerializeField] private WeaponAttachmentDefinition[] _defaultMainAttachments = Array.Empty<WeaponAttachmentDefinition>();
    [SerializeField] private WeaponAttachmentDefinition[] _defaultSecondaryAttachments = Array.Empty<WeaponAttachmentDefinition>();

    private RuntimeWeapon _mainWeapon;
    private RuntimeWeapon _secondaryWeapon;

    // Loadout identity, slot, reload action, and revision (published ONLY on equip/loadout/reload, never per bullet).
    private readonly SyncVar<WeaponEquipmentState> _confirmedState = new();
    // Lightweight active-slot ammo snapshot (published per bullet without re-serializing weapon/mod arrays).
    private readonly SyncVar<WeaponAmmoState> _activeAmmo = new();
    private readonly WeaponHitscan _hitscan = new();
    private readonly WeaponSpreadSolver _serverSpreadSolver = new();
    private readonly WeaponSpreadSolver _localSpreadSolver = new();

    private Vector3 _serverAim;
    private float _serverAimProgress;
    private double _lastTriggerUpdate;
    private bool _serverTriggerHeld;
    private bool _triggerBlockedUntilRelease;
    private bool _lastSentHeld;
    private uint _lastSentEquipRevision;
    private double _nextInputSend;
    private uint _shotSequence;
    private bool _running;
    // Server only: the slot a holster in progress switches to when it ends.
    private WeaponSlot _pendingSlot;

    private WeaponResolvedStats _clientResolvedStats;
    private bool _hasClientResolvedStats;
    private uint _resolvedStatsRevision;
    private WeaponSlot _resolvedStatsSlot;

    public double NetworkTime => networkManager.tickModule.syncedPreciseTick * networkManager.tickModule.tickDeltaDouble;
    public WeaponEquipmentState ConfirmedState => _confirmedState.value;
    public WeaponAmmoState ActiveAmmo => _activeAmmo.value;
    public WeaponResolvedStats ActiveResolvedStats => isServer && ActiveWeapon != null ? ActiveWeapon.ResolvedStats : _clientResolvedStats;
    public bool HasActiveWeapon => !string.IsNullOrEmpty(ConfirmedState.ActiveWeapon.WeaponId);
    public float CurrentSpreadDegrees { get; private set; }

    public int ActiveMagazineAmmo => _activeAmmo.value.Slot == ConfirmedState.ActiveSlot
        ? _activeAmmo.value.MagazineAmmo
        : ConfirmedState.ActiveWeapon.MagazineAmmo;

    public int ActiveReserveAmmo => _activeAmmo.value.Slot == ConfirmedState.ActiveSlot
        ? _activeAmmo.value.ReserveAmmo
        : ConfirmedState.ActiveWeapon.ReserveAmmo;

    public event Action<WeaponShot> OnShotAccepted;
    public event Action<WeaponEquipmentState> OnEquipmentChanged;
    public event Action<WeaponAmmoState> OnAmmoChanged;

    // Strict Hand-Bag Rule: only hipfired pistols may be used while carrying a bag in the off-hand.
    public static bool AllowsWeaponWithHandBag(WeaponCategory category) => category == WeaponCategory.Pistol;

    private void Awake()
    {
        if (!_inputProvider) _inputProvider = GetComponent<LocalPlayerInputProvider>();
        if (!_locomotionController) _locomotionController = GetComponentInChildren<LocomotionController>();
        if (!_presenter) _presenter = GetComponentInChildren<PlayerWeaponPresenter>(true);
        if (!_health) _health = GetComponent<PlayerHealthSystem>() ?? GetComponentInParent<PlayerHealthSystem>();
        if (!_cameraController) _cameraController = GetComponentInChildren<FPSCameraController>(true);
        if (!_bagController) _bagController = GetComponent<PlayerDuffleBagController>();
    }

    protected override void OnSpawned()
    {
        _running = true;
        _lastSentHeld = false;
        _lastSentEquipRevision = 0;
        _nextInputSend = 0;
        _serverAimProgress = 0f;
        _serverSpreadSolver.Reset();
        _localSpreadSolver.Reset();
        CurrentSpreadDegrees = 0f;

        if (isServer)
            InitializeLoadoutServer();

        if (_presenter)
            _presenter.ConfigureView(isOwner);

        _confirmedState.onChanged += HandleEquipmentChanged;
        _activeAmmo.onChanged += HandleAmmoChanged;
        HandleEquipmentChanged(_confirmedState.value);
        HandleAmmoChanged(_activeAmmo.value);
    }

    protected override void OnDespawned()
    {
        _running = false;

        _confirmedState.onChanged -= HandleEquipmentChanged;
        _activeAmmo.onChanged -= HandleAmmoChanged;
        OnEquipmentChanged?.Invoke(default);
        OnAmmoChanged?.Invoke(default);

        StopFiring();
        _mainWeapon = _secondaryWeapon = null;
        _hasClientResolvedStats = false;
        _serverSpreadSolver.Reset();
        _localSpreadSolver.Reset();
        CurrentSpreadDegrees = 0f;

        if (_presenter)
            _presenter.ClearVisuals();
    }

    private void Update()
    {
        if (!_running)
        {
            if (_presenter) _presenter.SetAimHeld(false);
            return;
        }

        if (isServer)
            TickServer(Time.timeAsDouble, Time.deltaTime);

        if (!isOwner || !_inputProvider)
        {
            if (_presenter) _presenter.SetAimHeld(false);
            return;
        }

        TickLocalSpread(Time.deltaTime);
        SendOwnerInput();
    }

    private void TickLocalSpread(float deltaTime)
    {
        if (!HasActiveWeapon || !_hasClientResolvedStats)
        {
            CurrentSpreadDegrees = 0f;
            return;
        }

        WeaponSpreadProfile profile = _clientResolvedStats.Spread;
        _localSpreadSolver.Tick(in profile, deltaTime);

        float aimProgress = _presenter ? _presenter.AimProgress : 0f;
        bool isMoving = _locomotionController && _locomotionController.State.MoveInputMagnitude > 0.05f;
        bool isSprinting = _locomotionController && _locomotionController.State.IsSprinting;
        bool isAirborne = _locomotionController && _locomotionController.State.Phase == LocomotionPhase.Airborne;
        bool isCrouching = _locomotionController && (_locomotionController.State.IsCrouching || _locomotionController.State.IsSliding);

        var ctx = new SpreadContext(aimProgress, isMoving, isSprinting, isAirborne, isCrouching, IsCarryingHandBag);
        CurrentSpreadDegrees = _localSpreadSolver.EvaluateSpread(in profile, in ctx);
    }

    private void SendOwnerInput()
    {
        var input = _inputProvider.GetCurrentInput();
        if (_presenter) _presenter.SetLookDelta(CanAct ? input.LookVector : Vector2.zero);
        if (_presenter) _presenter.SetMoveInput(CanAct ? input.MoveVector : Vector2.zero);

        bool movingFast = _locomotionController &&
                          (_locomotionController.State.IsSprinting || _locomotionController.State.IsSliding);

        // Aiming down sights while holding a hand bag forces an auto-drop and immediately allows ADS.
        bool wantsAim = input.AimHeld && CanAct && !movingFast;
        if (wantsAim && IsCarryingHandBag)
            _bagController.DropHandBag();

        if (_presenter) _presenter.SetAimHeld(wantsAim);

        if (input.WeaponSlotPressed == 1)
            RequestEquip(WeaponSlot.Main);
        else if (input.WeaponSlotPressed == 2)
            RequestEquip(WeaponSlot.Secondary);

        if (input.ReloadPressed && CanAct)
        {
            if (IsCarryingHandBag)
                _bagController.DropHandBag();
            RequestReload();
        }

        bool held = input.PrimaryFireHeld;
        var state = ConfirmedState;
        float aimProgress = _presenter ? _presenter.AimProgress : (wantsAim ? 1f : 0f);

        if (held != _lastSentHeld || input.PrimaryFirePressed ||
            state.EquipRevision != _lastSentEquipRevision || (held && Time.timeAsDouble >= _nextInputSend))
        {
            var direction = _cameraController ? _cameraController.CameraRotation * Vector3.forward : transform.forward;
            SetFireInput(held || input.PrimaryFirePressed, direction, aimProgress);
            if (input.PrimaryFirePressed && !held) SetFireInput(false, direction, aimProgress);
        }
    }

    private void OnDisable()
    {
        if (_presenter) _presenter.SetAimHeld(false);
    }

    private bool CanAct => !_health || _health.IsAlive;
    private bool IsCarryingHandBag => _bagController && _bagController.HasHandBag;

    private RuntimeWeapon ActiveWeapon => ConfirmedState.ActiveSlot switch
    {
        WeaponSlot.Main => _mainWeapon,
        WeaponSlot.Secondary => _secondaryWeapon,
        _ => null
    };

    private void DropHandBagForNonPistolWeaponServer(RuntimeWeapon weapon)
    {
        if (!isServer || !IsCarryingHandBag || weapon == null)
            return;

        if (!AllowsWeaponWithHandBag(weapon.Definition.Category))
            _bagController.DropHandBagServer();
    }

    private void InitializeLoadoutServer()
    {
        if (!GameContent.IsLoaded || !GameContent.WeaponRegistry)
        {
            AppLog.LogError(LogChannel.Combat, "Cannot initialize player loadout: weapon content is not ready.", this);
            return;
        }

        _mainWeapon = CreateDefaultWeapon(_defaultMainWeapon, _defaultMainAttachments);
        _secondaryWeapon = CreateDefaultWeapon(_defaultSecondaryWeapon, _defaultSecondaryAttachments);
        _serverTriggerHeld = false;
        _triggerBlockedUntilRelease = false;
        _shotSequence = 0;
        _pendingSlot = WeaponSlot.None;
        _serverSpreadSolver.Reset();

        WeaponSlot activeSlot = _mainWeapon != null
            ? WeaponSlot.Main
            : _secondaryWeapon != null
                ? WeaponSlot.Secondary
                : WeaponSlot.None;

        var initialState = new WeaponEquipmentState
        {
            Main = _mainWeapon?.CaptureState() ?? default,
            Secondary = _secondaryWeapon?.CaptureState() ?? default,
            ActiveSlot = activeSlot,
            Action = WeaponActionState.Idle,
            EquipRevision = 1
        };

        _confirmedState.value = initialState;
        PublishActiveAmmoServer(activeSlot);
    }

    private RuntimeWeapon CreateDefaultWeapon(WeaponDefinition definition, WeaponAttachmentDefinition[] attachments)
    {
        if (!definition)
            return null;

        if (!GameContent.WeaponRegistry.TryGetById(definition.Id, out var weapon))
        {
            AppLog.LogError(LogChannel.Combat, $"Weapon '{definition.Id}' is absent from the registry.", this);
            return null;
        }

        try
        {
            var validIds = new List<string>();
            if (attachments != null)
            {
                for (int i = 0; i < attachments.Length; i++)
                {
                    if (attachments[i] && !string.IsNullOrWhiteSpace(attachments[i].Id))
                        validIds.Add(attachments[i].Id);
                }
            }
            return new RuntimeWeapon(weapon, validIds);
        }
        catch (Exception exception)
        {
            AppLog.LogException(LogChannel.Combat, exception, this);
            return null;
        }
    }

    public void RequestEquip(WeaponSlot slot)
    {
        if (_running && isOwner)
            RpcRequestEquip(slot);
    }

    [ServerRpc(requireOwnership: true)]
    private void RpcRequestEquip(WeaponSlot slot)
    {
        if (!_running || !CanAct || WeaponIn(slot) == null)
            return;

        var state = ConfirmedState;
        switch (WeaponSwap.OnRequest(state.Action, state.ActiveSlot, _pendingSlot, slot))
        {
            case WeaponSwap.Decision.StartHolster:
                // Switching to a 2-handed / non-pistol weapon while carrying a hand bag auto-drops the hand bag.
                DropHandBagForNonPistolWeaponServer(WeaponIn(slot));
                StopFiring();
                _pendingSlot = slot;
                StartHolsterServer();
                break;
            case WeaponSwap.Decision.RetargetHolster:
                DropHandBagForNonPistolWeaponServer(WeaponIn(slot));
                _pendingSlot = slot;
                break;
            case WeaponSwap.Decision.RaiseActive:
                _pendingSlot = WeaponSlot.None;
                StartEquipServer();
                break;
        }
    }

    private RuntimeWeapon WeaponIn(WeaponSlot slot) => slot switch
    {
        WeaponSlot.Main => _mainWeapon,
        WeaponSlot.Secondary => _secondaryWeapon,
        _ => null
    };

    private void StartHolsterServer()
    {
        var duration = ActiveWeapon != null ? ActiveWeapon.Definition.HolsterDuration : 0f;
        if (duration <= 0f)
        {
            SwitchToPendingSlotServer();
            return;
        }

        StartTimedActionServer(WeaponActionState.Holstering, duration);
    }

    // The holster ended: the pending weapon becomes active and starts coming up.
    private void SwitchToPendingSlotServer()
    {
        var slot = _pendingSlot;
        _pendingSlot = WeaponSlot.None;
        var weapon = WeaponIn(slot);
        if (weapon == null)
        {
            SetActionServer(WeaponActionState.Idle);
            return;
        }

        StopFiring();
        _serverSpreadSolver.Reset();
        weapon.FireStrategy.Reset(_triggerBlockedUntilRelease);

        var state = ConfirmedState;
        state.ActiveSlot = slot;
        state.Action = WeaponActionState.Idle;
        state.EquipRevision++;
        PublishEquipment(state);
        StartEquipServer();
    }

    private void StartEquipServer()
    {
        var duration = ActiveWeapon != null ? ActiveWeapon.Definition.EquipDuration : 0f;
        if (duration <= 0f)
        {
            SetActionServer(WeaponActionState.Idle);
            return;
        }

        StartTimedActionServer(WeaponActionState.Equipping, duration);
    }

    private void StartTimedActionServer(WeaponActionState action, float duration)
    {
        var state = ConfirmedState;
        state.ActionSequence++;
        state.Action = action;
        state.ActionStartedAt = NetworkTime;
        state.ActionDuration = duration;
        PublishEquipment(state);
    }

    public void SetFireInput(bool held, Vector3 aimDirection, float aimProgress = 0f)
    {
        if (!_running || !isOwner)
            return;

        var state = ConfirmedState;
        float clampedAim = float.IsFinite(aimProgress) ? Mathf.Clamp01(aimProgress) : 0f;
        RpcSetFireInput(held, aimDirection, clampedAim, state.ActiveSlot, state.EquipRevision);
        _lastSentHeld = held;
        _lastSentEquipRevision = state.EquipRevision;
        _nextInputSend = Time.timeAsDouble + AimSendInterval;
    }

    public void RequestFire(Vector3 aimDirection)
    {
        SetFireInput(true, aimDirection);
        SetFireInput(false, aimDirection);
    }

    [ServerRpc(requireOwnership: true)]
    private void RpcSetFireInput(bool held, Vector3 direction, float aimProgress, WeaponSlot slot, uint equipRevision)
    {
        if (!_running || slot != ConfirmedState.ActiveSlot || equipRevision != ConfirmedState.EquipRevision)
            return;

        var weapon = ActiveWeapon;
        if (weapon == null)
            return;

        if (!held)
        {
            _serverTriggerHeld = false;
            _triggerBlockedUntilRelease = false;
            weapon.FireStrategy.SetTrigger(false);
            return;
        }

        if (!ValidAim(direction))
            return;

        if (!CanAct || ConfirmedState.Action != WeaponActionState.Idle)
        {
            _triggerBlockedUntilRelease = true;
            weapon.FireStrategy.Reset(requireRelease: true);
            return;
        }

        if (_triggerBlockedUntilRelease)
            return;

        // Firing a non-pistol weapon while holding a hand bag auto-drops the bag and executes the shot.
        DropHandBagForNonPistolWeaponServer(weapon);

        _serverAim = direction.normalized;
        _serverAimProgress = float.IsFinite(aimProgress) ? Mathf.Clamp01(aimProgress) : 0f;
        _lastTriggerUpdate = Time.timeAsDouble;
        _serverTriggerHeld = true;

        weapon.FireStrategy.SetTrigger(true);
        TryFireServer(Time.timeAsDouble);
    }

    private static bool ValidAim(Vector3 direction) => float.IsFinite(direction.x) &&
                                                       float.IsFinite(direction.y) && float.IsFinite(direction.z) &&
                                                       direction.sqrMagnitude is >= 0.01f and <= 4f;

    private void TickServer(double now, float deltaTime)
    {
        var active = ActiveWeapon;
        if (active != null)
        {
            WeaponSpreadProfile profile = active.ResolvedStats.Spread;
            _serverSpreadSolver.Tick(in profile, deltaTime);
        }

        if (!CanAct)
        {
            StopFiring();
            // Going down cancels any timed action; a swap that was holstering keeps the current weapon.
            _pendingSlot = WeaponSlot.None;
            if (ConfirmedState.Action != WeaponActionState.Idle)
                SetActionServer(WeaponActionState.Idle);
            return;
        }

        if (ConfirmedState.Action != WeaponActionState.Idle)
        {
            var state = ConfirmedState;
            if (NetworkTime < state.ActionStartedAt + state.ActionDuration) return;
            CompleteTimedActionServer(state.Action);
            if (ConfirmedState.Action != WeaponActionState.Idle) return;
        }

        if (_serverTriggerHeld && now - _lastTriggerUpdate > TriggerTimeout) StopFiring();
        TryFireServer(now);
    }

    private void CompleteTimedActionServer(WeaponActionState action)
    {
        switch (action)
        {
            case WeaponActionState.Reloading:
                ActiveWeapon?.CompleteReloadFromReserve();
                _serverSpreadSolver.Reset();
                SetActionServer(WeaponActionState.Idle);
                break;
            case WeaponActionState.Holstering:
                SwitchToPendingSlotServer();
                break;
            default:
                SetActionServer(WeaponActionState.Idle);
                break;
        }
    }

    private void StopFiring()
    {
        _triggerBlockedUntilRelease |= _serverTriggerHeld;
        _serverTriggerHeld = false;
        ActiveWeapon?.FireStrategy.Reset(_triggerBlockedUntilRelease);
    }

    private Vector3 GetServerAimOrigin()
    {
        // Local host owns FPSCameraController so _aimOrigin follows smoothed eye height (including vault dip).
        if (isOwner && _aimOrigin)
            return _aimOrigin.position;

        Transform body = _locomotionController ? _locomotionController.transform : transform;
        PlayerStance stance = _health && _health.IsDowned
            ? PlayerStance.Downed
            : (_locomotionController ? _locomotionController.CurrentStance : PlayerStance.Standing);

        return PlayerStanceOrigin.GetEyePosition(body, stance);
    }

    private SpreadContext BuildServerSpreadContext()
    {
        PlayerStance stance = _locomotionController ? _locomotionController.CurrentStance : PlayerStance.Standing;
        bool isCrouching = stance is PlayerStance.Crouching or PlayerStance.Sliding;
        bool isMoving = false;
        bool isSprinting = false;
        bool isAirborne = false;

        if (isOwner && _locomotionController)
        {
            isMoving = _locomotionController.State.MoveInputMagnitude > 0.05f;
            isSprinting = _locomotionController.State.IsSprinting;
            isAirborne = _locomotionController.State.Phase == LocomotionPhase.Airborne;
        }

        return new SpreadContext(_serverAimProgress, isMoving, isSprinting, isAirborne, isCrouching, IsCarryingHandBag);
    }

    private void TryFireServer(double now)
    {
        var weapon = ActiveWeapon;
        if (weapon == null || !CanAct || ConfirmedState.Action != WeaponActionState.Idle ||
            !ValidAim(_serverAim) || !weapon.TryFire(now))
            return;

        DropHandBagForNonPistolWeaponServer(weapon);

        WeaponResolvedStats stats = weapon.ResolvedStats;
        WeaponSpreadProfile spreadProfile = stats.Spread;
        SpreadContext spreadContext = BuildServerSpreadContext();
        float spreadDegrees = _serverSpreadSolver.EvaluateSpread(in spreadProfile, in spreadContext);
        Vector3 shotDirection = HitscanUtility.ApplyConeSpread(_serverAim, spreadDegrees);
        _serverSpreadSolver.AddShotBloom(in spreadProfile, _serverAimProgress);

        var shot = _hitscan.Execute(weapon.Definition, stats, transform, owner, GetServerAimOrigin(), shotDirection);
        shot.Slot = ConfirmedState.ActiveSlot;
        shot.Sequence = ++_shotSequence;

        // Only sync lightweight ammo struct per bullet (never clone AttachmentIds or republish full loadout).
        PublishActiveAmmoServer(ConfirmedState.ActiveSlot);
        GunfireNoise.Raise(shot.Origin, stats.NoiseRadius, stats.IsSuppressed, gameObject);
        RpcShotAccepted(shot);
    }

    [ObserversRpc(runLocally: true)]
    private void RpcShotAccepted(WeaponShot shot)
    {
        if (!isClient) return;

        if (isOwner && _hasClientResolvedStats)
        {
            WeaponSpreadProfile profile = _clientResolvedStats.Spread;
            float aimProgress = _presenter ? _presenter.AimProgress : 0f;
            _localSpreadSolver.AddShotBloom(in profile, aimProgress);
        }

        if (_presenter)
        {
            _presenter.PlayFire(shot.WeaponId);
            _presenter.PlayTracer(shot);
            _presenter.PlayImpact(shot);
        }
        OnShotAccepted?.Invoke(shot);
    }

    public void RequestReload()
    {
        if (_running && isOwner)
            RpcRequestReload(ConfirmedState.ActiveSlot, ConfirmedState.EquipRevision);
    }

    [ServerRpc(requireOwnership: true)]
    private void RpcRequestReload(WeaponSlot slot, uint equipRevision)
    {
        if (!_running || !CanAct || slot != ConfirmedState.ActiveSlot ||
            equipRevision != ConfirmedState.EquipRevision || ConfirmedState.Action != WeaponActionState.Idle)
            return;

        var weapon = ActiveWeapon;
        if (weapon is not { CanReload: true })
            return;

        // Reloading any weapon requires both hands: auto-drop the off-hand bag on the server.
        if (IsCarryingHandBag)
            _bagController.DropHandBagServer();

        StopFiring();
        var ticks = networkManager.tickModule;
        var networkNow = ticks.syncedPreciseTick * ticks.tickDeltaDouble;

        var state = ConfirmedState;
        state.ActionSequence++;
        state.Action = WeaponActionState.Reloading;
        state.ReloadType = weapon.CurrentAmmo == 0 ? ReloadVariant.Empty : ReloadVariant.Normal;
        state.ActionStartedAt = networkNow;
        state.ActionDuration = state.ReloadType == ReloadVariant.Normal
            ? weapon.ResolvedStats.ReloadDuration
            : weapon.ResolvedStats.ReloadDurationEmpty;

        PublishEquipment(state);
    }

    private void SetActionServer(WeaponActionState action)
    {
        var state = ConfirmedState;
        state.Action = action;
        PublishEquipment(state);
    }

    private void PublishEquipment(WeaponEquipmentState state)
    {
        state.Main = _mainWeapon?.CaptureState() ?? default;
        state.Secondary = _secondaryWeapon?.CaptureState() ?? default;
        _confirmedState.value = state;
        PublishActiveAmmoServer(state.ActiveSlot);
    }

    private void PublishActiveAmmoServer(WeaponSlot slot)
    {
        RuntimeWeapon weapon = slot switch
        {
            WeaponSlot.Main => _mainWeapon,
            WeaponSlot.Secondary => _secondaryWeapon,
            _ => null
        };

        _activeAmmo.value = weapon != null ? weapon.CaptureAmmoState(slot) : default;
    }

    private void RefreshClientResolvedStats(WeaponEquipmentState state)
    {
        if (_hasClientResolvedStats && _resolvedStatsRevision == state.EquipRevision && _resolvedStatsSlot == state.ActiveSlot)
            return;

        _resolvedStatsRevision = state.EquipRevision;
        _resolvedStatsSlot = state.ActiveSlot;
        _localSpreadSolver.Reset();

        string id = state.ActiveWeapon.WeaponId;
        if (string.IsNullOrWhiteSpace(id) || !GameContent.IsLoaded || !GameContent.WeaponRegistry ||
            !GameContent.WeaponRegistry.TryGetById(id, out var definition))
        {
            _clientResolvedStats = default;
            _hasClientResolvedStats = false;
            return;
        }

        _clientResolvedStats = WeaponStatResolver.Resolve(definition, state.ActiveWeapon.AttachmentIds);
        _hasClientResolvedStats = true;
    }

    private void HandleEquipmentChanged(WeaponEquipmentState state)
    {
        RefreshClientResolvedStats(state);
        if (isClient && _presenter)
        {
            if (_hasClientResolvedStats)
                _presenter.SetActiveStats(_clientResolvedStats);
            _presenter.ApplyState(state);
        }
        OnEquipmentChanged?.Invoke(state);
    }

    private void HandleAmmoChanged(WeaponAmmoState ammo)
    {
        if (isClient && _presenter)
            _presenter.ApplyAmmo(ammo);
        OnAmmoChanged?.Invoke(ammo);
    }
}
}
