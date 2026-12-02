using System;
using System.Collections.Generic;
using Project.Combat.Presentation;
using Project.Combat.Weapons;
using Project.Content;
using Project.Core;
using Project.Definitions.Items;
using Project.Definitions.Weapons;
using Project.Logging;
using Project.Player.Animation;
using Project.Player.FPSCamera;
using Project.Player.Health;
using Project.Player.Locomotion;
using UnityEngine;

namespace Project.Player.Combat
{
public class PlayerWeaponPresenter : MonoBehaviour
{
    // Hip FOV the camera returns to when nothing is aimed.
    private const float DefaultFov = 75f;

    [Header("Presentation References")]
    [SerializeField] private CharacterRigBinding _characterRigBinding;
    [SerializeField] private CharacterVisualVisibility _visibility;

    [Header("Events")]
    [SerializeField] private PlayerWeaponEventChannel _weaponEvents;

    [Header("First Person Hands")]
    [Tooltip("Shared first-person arms, used for weapons whose definition has a First Person Animation set.")]
    [SerializeField] private FirstPersonHands _firstPersonHandsPrefab;

    [Header("Third Person Hands")]
    [Tooltip("Slot layout (Pose, Move_A, Move_B) for the held item's Animator, used when a weapon's set has third-person rows.")]
    [SerializeField] private RuntimeAnimatorController _worldItemController;

    private bool _isLocalOwner;
    private bool _viewConfigured;
    private WeaponVisualBinding _firstPersonBinding;
    private WeaponVisualBinding _worldBinding;
    private FirstPersonHandsView _handsView;
    private ThirdPersonHands _thirdPerson;
    private UpperBodyPoseController _legacyBodyPoses;
    private OffHandController _offHand;
    private PlayerHealthSystem _health;

    // The presented weapon's animation set and the action both views are playing from it.
    private ItemAnimationSet _presentedItem;
    private readonly HandsActionClock _actions = new();

    public WeaponInstance FirstPersonVisual
    {
        get
        {
            if (HandsInUse) return _handsView.Weapon;
            return _firstPersonBinding?.Instance;
        }
    }

    public WeaponInstance WorldVisual => _worldBinding?.Instance;

    // Root of the first-person arm bones, for the off-hand IK.
    public Transform FirstPersonArmsRoot
    {
        get
        {
            if (HandsInUse) return _handsView.ArmsRoot;
            var legacyView = FirstPersonVisual;
            return legacyView ? legacyView.transform : null;
        }
    }

    public float AimProgress
    {
        get
        {
            if (HandsInUse) return _handsView.AimProgress;
            return _firstPersonMotion != null ? _firstPersonMotion.AimProgress : 0f;
        }
    }

    private bool HandsInUse => _handsView != null && _handsView.IsEquipped;
    private bool ThirdPersonInUse => _thirdPerson != null && _thirdPerson.IsEquipped;

    private bool _isReloading;
    private WeaponEquipmentState _latestState;
    private WeaponAmmoState _latestAmmo;
    private WeaponResolvedStats _activeStats;
    private bool _hasActiveStats;
    private PlayerWeaponController _weaponController;
    private LocomotionController _locomotion;
    private FPSCameraController _cameraController;
    private FirstPersonWeaponMotion _firstPersonMotion;
    private Vector2 _lookDelta;
    private Vector2 _moveInput;
    private bool _aimHeld;
    private string _presentedId;
    private WeaponSlot _presentedSlot;
    private uint _presentedRevision;
    private bool _isAiming;
    private int _presentedMagazine;

    private void Awake()
    {
        if (!_characterRigBinding) _characterRigBinding = GetComponent<CharacterRigBinding>();
        if (!_visibility) _visibility = GetComponent<CharacterVisualVisibility>();
        _weaponController = GetComponentInParent<PlayerWeaponController>();
    }

    public void ConfigureView(bool isLocalOwner)
    {
        if (_viewConfigured && _isLocalOwner != isLocalOwner) ClearVisuals();
        _isLocalOwner = isLocalOwner;
        if (!_characterRigBinding) _characterRigBinding = GetComponent<CharacterRigBinding>();
        if (!_visibility) _visibility = GetComponent<CharacterVisualVisibility>();
        if (!_visibility) throw new InvalidOperationException("Player presentation requires CharacterVisualVisibility.");
        _visibility.Configure(isLocalOwner, _characterRigBinding);
        if (!_weaponController) _weaponController = GetComponentInParent<PlayerWeaponController>();
        _cameraController = _weaponController ? _weaponController.GetComponentInChildren<FPSCameraController>(true) : null;
        _locomotion = GetComponentInChildren<LocomotionController>(true);
        if (!_locomotion) _locomotion = GetComponentInParent<LocomotionController>();
        _health = GetComponentInParent<PlayerHealthSystem>();
        _offHand = GetComponentInParent<OffHandController>();
        _legacyBodyPoses = _weaponController ? _weaponController.GetComponentInChildren<UpperBodyPoseController>(true) : null;
        if (!isLocalOwner) DestroyHands();
        _viewConfigured = true;
    }

    public void SetActiveStats(in WeaponResolvedStats stats)
    {
        _activeStats = stats;
        _hasActiveStats = true;
        ApplyMuzzleFlashSuppression();
    }

    public void ApplyAmmo(WeaponAmmoState ammo)
    {
        _latestAmmo = ammo;
        SynchronizeAmmo();
    }

    private bool PresentedMatches(WeaponEquipmentState state) =>
        _presentedId == state.ActiveWeapon.WeaponId && _presentedSlot == state.ActiveSlot &&
        _presentedRevision == state.EquipRevision;

    private void UpdatePresentationState(WeaponEquipmentState state)
    {
        if (_latestState.ActiveWeapon.WeaponId != state.ActiveWeapon.WeaponId ||
            _latestState.ActiveSlot != state.ActiveSlot || _latestState.EquipRevision != state.EquipRevision)
            SetReloading(false);

        _latestState = state;

        SynchronizeAmmo();
        SetReloading(state.Action == WeaponActionState.Reloading);
    }

    public void ApplyState(WeaponEquipmentState state)
    {
        if (!this) return;

        if (PresentedMatches(state))
        {
            UpdatePresentationState(state);
            return;
        }

        UpdatePresentationState(state);

        try
        {
            PresentSync(state);
        }
        catch (Exception exception)
        {
            ReleaseActiveVisuals();
            AppLog.LogException(LogChannel.Combat, exception, this);
        }
    }

    private void PresentSync(WeaponEquipmentState state)
    {
        var id = state.ActiveWeapon.WeaponId;
        if (string.IsNullOrWhiteSpace(id))
        {
            ReleaseActiveVisuals();
            return;
        }

        if (!_viewConfigured || !_characterRigBinding || !_characterRigBinding.IsBindingUsable)
            throw new InvalidOperationException("Configure a usable character rig before presenting weapons.");
        if (!GameContent.IsLoaded || !GameContent.WeaponRegistry)
            throw new InvalidOperationException("Weapon content is not ready.");
        if (!GameContent.WeaponRegistry.TryGetById(id, out var definition))
            throw new KeyNotFoundException($"Weapon ID '{id}' not found in WeaponRegistry.");

        var worldSocket = _characterRigBinding.WorldWeaponSocket;
        var firstPersonSocket = _characterRigBinding.FirstPersonSocket;
        if (!worldSocket || (_isLocalOwner && !firstPersonSocket))
            throw new InvalidOperationException($"Weapon '{id}' has no configured presentation socket.");

        var worldPrefab = definition.WorldPrefab;
        if (!worldPrefab)
            throw new InvalidOperationException($"Weapon '{id}' has no assigned world prefab.");
        var firstPersonPrefab = definition.FirstPersonPrefab ? definition.FirstPersonPrefab : worldPrefab;
        var handsItem = _isLocalOwner ? HandsItemFor(definition) : null;

        WeaponVisualBinding pendingWorld = null;
        WeaponVisualBinding pendingFirstPerson = null;
        try
        {
            pendingWorld = WeaponVisualBinding.Create(worldPrefab, definition, worldSocket, activateOnLoad: false);
            if (_isLocalOwner && !handsItem)
                pendingFirstPerson = WeaponVisualBinding.Create(firstPersonPrefab, definition, firstPersonSocket, activateOnLoad: false);

            ReleaseActiveVisuals();
            _presentedItem = definition.FirstPersonAnimation;
            if (handsItem) EquipHands(handsItem, definition, firstPersonSocket);
            AdoptVisuals(state, pendingWorld, pendingFirstPerson);
            pendingWorld = null;
            pendingFirstPerson = null;
            PresentThirdPerson();
        }
        finally
        {
            try { pendingFirstPerson?.Dispose(); }
            finally { pendingWorld?.Dispose(); }
        }
    }

    // The new first-person path is opt-in per weapon until every weapon has an ItemAnimationSet.
    private ItemAnimationSet HandsItemFor(WeaponDefinition definition)
    {
        var item = definition.FirstPersonAnimation;
        if (!item || !_firstPersonHandsPrefab) return null;
        if (!item.FirstPersonModel || !item.FirstPersonModel.TryGetComponent<WeaponInstance>(out _))
            throw new InvalidOperationException($"Weapon '{definition.Id}' first-person animation set needs an item model with WeaponInstance on its root.");
        return item;
    }

    private void EquipHands(ItemAnimationSet item, WeaponDefinition definition, Transform socket)
    {
        _handsView ??= new FirstPersonHandsView(_firstPersonHandsPrefab, socket);
        _handsView.Equip(item, definition);
        _visibility.ApplyFirstPersonView(_handsView.Root);
    }

    private void DestroyHands()
    {
        _handsView?.Destroy();
        _handsView = null;
    }

    // Like first person, the new third-person path is opt-in: weapons whose set has no third-person rows keep
    // the old body controller.
    private void PresentThirdPerson()
    {
        var useHands = _presentedItem && _presentedItem.HasThirdPerson && _worldItemController && EnsureThirdPerson();
        if (_legacyBodyPoses) _legacyBodyPoses.enabled = !useHands;
        if (useHands) _thirdPerson.Equip(_presentedItem, WorldVisual);
    }

    // Created on first use, after the body's own components have set up its Animator.
    private bool EnsureThirdPerson()
    {
        _thirdPerson ??= new ThirdPersonHands(_characterRigBinding.BodyAnimator, _characterRigBinding.UpperBodyRig,
            _characterRigBinding.SupportHandRig, _worldItemController);
        return _thirdPerson.IsValid;
    }

    private void AdoptVisuals(WeaponEquipmentState state, WeaponVisualBinding world, WeaponVisualBinding firstPerson)
    {
        _visibility.ApplyWeaponViews(world.Instance, firstPerson?.Instance);
        var motion = firstPerson == null ? null : new FirstPersonWeaponMotion(firstPerson.Instance);

        _worldBinding = world;
        _firstPersonBinding = firstPerson;
        _firstPersonMotion = motion;
        _presentedId = state.ActiveWeapon.WeaponId;
        _presentedSlot = state.ActiveSlot;
        _presentedRevision = state.EquipRevision;

        _characterRigBinding.SetSupportHandGrip(world.Instance.LeftHandGrip);

        ApplyMuzzleFlashSuppression();
        SynchronizeAmmo();
        SynchronizeReload();
        WorldVisual.gameObject.SetActive(true);
        if (FirstPersonVisual) FirstPersonVisual.gameObject.SetActive(true);
    }

    private void ApplyMuzzleFlashSuppression()
    {
        if (!_hasActiveStats) return;
        bool showFlash = !_activeStats.SuppressMuzzleFlash;
        SetMuzzleFlashEnabled(WorldVisual, showFlash);
        SetMuzzleFlashEnabled(FirstPersonVisual, showFlash);
    }

    private static void SetMuzzleFlashEnabled(WeaponInstance instance, bool enabled)
    {
        if (!instance) return;
        var flashes = instance.GetComponentsInChildren<WeaponMuzzleFlash>(true);
        for (int i = 0; i < flashes.Length; i++)
            flashes[i].SetPresentationEnabled(enabled);
    }

    public void ClearVisuals()
    {
        _aimHeld = false;
        SetAiming(false);
        SetReloading(false);
        _latestState = default;
        _latestAmmo = default;
        _hasActiveStats = false;
        ReleaseActiveVisuals();
    }

    private void ReleaseActiveVisuals()
    {
        _firstPersonMotion?.ResetPose();
        _firstPersonMotion = null;
        _handsView?.Unequip();
        _thirdPerson?.Unequip();
        _actions.Stop();
        _presentedItem = null;
        _lookDelta = _moveInput = Vector2.zero;
        if (_isLocalOwner && _cameraController)
            _cameraController.SetAimPresentation(0f, DefaultFov);

        var firstPerson = _firstPersonBinding;
        var world = _worldBinding;

        _firstPersonBinding = null;
        _worldBinding = null;
        _presentedId = null;
        _presentedSlot = WeaponSlot.None;
        _presentedRevision = 0;

        if (_characterRigBinding)
            _characterRigBinding.SetSupportHandGrip(null);

        try { firstPerson?.Dispose(); }
        finally { world?.Dispose(); }
    }

    public void PlayFire(string weaponId)
    {
        if (_presentedId != weaponId || _presentedId != _latestState.ActiveWeapon.WeaponId) return;
        if (WorldVisual) WorldVisual.PlayFire();
        if (FirstPersonVisual) FirstPersonVisual.PlayFire();
        _actions.StartFire(_presentedItem, Time.unscaledTimeAsDouble);
        if (_isLocalOwner && _cameraController)
        {
            if (_hasActiveStats)
                _cameraController.OnWeaponFired(_activeStats.Recoil);
            else
                _cameraController.OnWeaponFired();
        }
    }

    // The streak starts at the visible muzzle (first person view for the owner, world model for everyone else)
    // and ends where the server says the shot ended.
    public void PlayTracer(WeaponShot shot)
    {
        if (!IsPresentingShot(shot)) return;

        BulletTracers.Spawn(GetShotMuzzle(shot), shot.EndPoint);
    }

    // Delayed by the tracer's flight time so the sparks and hole appear when the streak arrives.
    public void PlayImpact(WeaponShot shot)
    {
        if (!shot.Hit || !IsPresentingShot(shot)) return;

        float flightSeconds = Vector3.Distance(GetShotMuzzle(shot), shot.EndPoint) / BulletTracers.Speed;
        BulletImpacts.Spawn(shot.EndPoint, shot.HitNormal, flightSeconds);
    }

    private bool IsPresentingShot(WeaponShot shot) =>
        _presentedId == shot.WeaponId && _presentedId == _latestState.ActiveWeapon.WeaponId;

    private Vector3 GetShotMuzzle(WeaponShot shot)
    {
        var visual = _isLocalOwner && FirstPersonVisual ? FirstPersonVisual : WorldVisual;
        return visual && visual.FirePoint ? visual.FirePoint.position : shot.Origin;
    }

    public void SetReloading(bool reloading)
    {
        _isReloading = reloading;
        SynchronizeReload();
    }

    private void SynchronizeAmmo()
    {
        if (_presentedId != _latestState.ActiveWeapon.WeaponId ||
            _presentedSlot != _latestState.ActiveSlot ||
            _presentedRevision != _latestState.EquipRevision)
            return;

        int mag = _latestAmmo.Slot == _latestState.ActiveSlot
            ? _latestAmmo.MagazineAmmo
            : _latestState.ActiveWeapon.MagazineAmmo;
        _presentedMagazine = mag;

        if (WorldVisual)
            WorldVisual.SetLoadedAmmo(mag);

        if (FirstPersonVisual)
            FirstPersonVisual.SetLoadedAmmo(mag);
    }

    private void SynchronizeReload()
    {
        var reloading = _isReloading;
        var duration = _latestState.ActionDuration;
        var localStartedAt = 0d;
        if (reloading)
        {
            if (!_weaponController || _presentedId != _latestState.ActiveWeapon.WeaponId ||
                _presentedSlot != _latestState.ActiveSlot || _presentedRevision != _latestState.EquipRevision)
                return;
            if (!float.IsFinite(duration) || duration <= 0f || !double.IsFinite(_latestState.ActionStartedAt))
            {
                AppLog.LogWarning(LogChannel.Combat, "Reload presentation requires valid confirmed action timing.", this);
                return;
            }

            var elapsed = Math.Max(0d, _weaponController.NetworkTime - _latestState.ActionStartedAt);
            reloading = elapsed < duration;
            localStartedAt = Time.unscaledTimeAsDouble - elapsed;
        }

        if (WorldVisual)
            WorldVisual.SetReloading(reloading, duration, localStartedAt, _latestState.ActionSequence, _latestState.ReloadType);
        if (FirstPersonVisual)
            FirstPersonVisual.SetReloading(reloading, duration, localStartedAt, _latestState.ActionSequence, _latestState.ReloadType);
        SynchronizeHandsAction();
    }

    // Reload, holster and equip come from the replicated state; the clock starts them as far in as the server is.
    private void SynchronizeHandsAction()
    {
        if (!_presentedItem) return;

        var name = HandsActionClock.NameFor(_latestState.Action, _latestState.ReloadType);
        if (name == null || !PresentedMatches(_latestState) || !TryGetLocalActionStart(out var localStartedAt))
        {
            _actions.StopServerAction();
            return;
        }

        _actions.StartServerAction(name, _latestState.ActionSequence, localStartedAt, _latestState.ActionDuration);
    }

    // When the server's action started, on this machine's unscaled clock.
    private bool TryGetLocalActionStart(out double localStartedAt)
    {
        localStartedAt = 0d;
        var duration = _latestState.ActionDuration;
        if (!_weaponController || !float.IsFinite(duration) || duration <= 0f || !double.IsFinite(_latestState.ActionStartedAt))
            return false;

        var elapsed = Math.Max(0d, _weaponController.NetworkTime - _latestState.ActionStartedAt);
        localStartedAt = Time.unscaledTimeAsDouble - elapsed;
        return true;
    }

    private void Update()
    {
        var pose = _presentedItem ? BuildHandsPose() : default;
        if (ThirdPersonInUse) _thirdPerson.Apply(pose, IsDowned, LeftHandAvailability, Time.unscaledDeltaTime);

        if (!_isLocalOwner) return;
        if (HandsInUse) TickFirstPersonHands(pose);
        else TickLegacyFirstPerson();
    }

    // Built once per frame on every peer; the first-person and third-person views read the same pose.
    private HandsPose BuildHandsPose()
    {
        var aiming = _isLocalOwner && HandsInUse && _handsView.CanAim && _aimHeld && IsIdle &&
                     _presentedId == _latestState.ActiveWeapon.WeaponId;
        return _actions.BuildPose(_presentedItem, Time.unscaledTimeAsDouble, _presentedMagazine == 0, aiming, AdsSpeedScale);
    }

    // No reload, holster or equip running: the only time aiming is allowed.
    private bool IsIdle => _latestState.Action == WeaponActionState.Idle;
    private bool IsDowned => _health && _health.IsDowned;
    private float LeftHandAvailability => _offHand ? _offHand.SupportHandAvailability : 1f;

    private void TickLegacyFirstPerson()
    {
        if (_firstPersonMotion == null || !_firstPersonMotion.CanAim)
        {
            SetAiming(false);
            if (_cameraController) _cameraController.SetAimPresentation(0f, DefaultFov);
            return;
        }
        var currentWeapon = FirstPersonVisual && _presentedId == _latestState.ActiveWeapon.WeaponId;
        var aiming = _aimHeld && IsIdle && currentWeapon;
        SetAiming(aiming);
        _firstPersonMotion.TickAim(aiming, Time.deltaTime * AdsSpeedScale);
        if (_cameraController) _cameraController.SetAimPresentation(_firstPersonMotion.AimProgress, _firstPersonMotion.AimFov);
    }

    private void TickFirstPersonHands(in HandsPose pose)
    {
        SetAiming(pose.Aiming);
        _handsView.Tick(pose, Time.unscaledDeltaTime);

        if (!_cameraController) return;
        var aimFov = _handsView.AimFov > 0f ? _handsView.AimFov : DefaultFov;
        _cameraController.SetAimPresentation(_handsView.AimProgress, aimFov);
    }

    private float AdsSpeedScale => _hasActiveStats && _activeStats.AdsSpeedMultiplier > 0.05f
        ? _activeStats.AdsSpeedMultiplier
        : 1f;

    // Fires only when the aim state flips, so listeners get one call per transition.
    private void SetAiming(bool aiming)
    {
        if (aiming == _isAiming) return;
        _isAiming = aiming;
        if (!_weaponEvents) return;

        if (aiming) _weaponEvents.RaiseADSStarted();
        else _weaponEvents.RaiseADSEnded();
    }

    public void SetAimHeld(bool held) => _aimHeld = held;
    public void SetLookDelta(Vector2 delta) => _lookDelta = delta;
    public void SetMoveInput(Vector2 input) => _moveInput = input;

    private void LateUpdate()
    {
        if (_isLocalOwner)
        {
            var moveInput = IsGroundedForSway ? _moveInput : Vector2.zero;
            if (HandsInUse) _handsView.TickProcedural(_lookDelta, moveInput, Time.deltaTime);
            else _firstPersonMotion?.TickMotion(_lookDelta, moveInput, _isReloading, Time.deltaTime);
        }
        _lookDelta = _moveInput = Vector2.zero;
    }

    private bool IsGroundedForSway => _locomotion && _locomotion.State.Phase == LocomotionPhase.Grounded &&
                                      _locomotion.State is { IsSliding: false, IsDowned: false };

    private void OnEnable()
    {
        if (_viewConfigured) ApplyState(_latestState);
    }

    private void OnDisable()
    {
        _aimHeld = false;
        SetAiming(false);
        _lookDelta = _moveInput = Vector2.zero;
        _firstPersonMotion?.ResetPose();
        if (_isLocalOwner && _cameraController) _cameraController.SetAimPresentation(0f, DefaultFov);
    }

    private void OnDestroy() => ClearVisuals();
}
}
