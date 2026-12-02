using System;
using System.Collections.Generic;
using Project.Core.Input;
using Project.Core.Raid;
using Project.Core.UI;
using Project.Definitions.Loot;
using Project.Loot;
using Project.Loot.World;
using Project.Player.FPSCamera;
using Project.Player.Health;
using Project.Player.Input;
using Project.Player.Locomotion;
using PurrNet;
using UnityEngine;

namespace Project.Player.Loot
{
[DisallowMultipleComponent]
public class PlayerDuffleBagController : NetworkBehaviour, IDuffleBagCarrier
{
    private const float MaxThrowerSpeed = 15f;
    private const float EmptyBagWeightKg = 0.001f;
    private const float MaxThrowOriginDistance = 1.5f;
    private const float FallbackThrowForwardOffset = 0.45f;
    private const float BagSpawnRadius = 0.3f;

    private static readonly RaycastHit[] SpawnObstructionHits = new RaycastHit[8];

    [Header("References")]
    [SerializeField] private LocalPlayerInputProvider _inputProvider;
    [SerializeField] private LocomotionController _locomotionController;
    [SerializeField] private PlayerHealthSystem _health;

    [Header("Capacity & Weight")]
    [SerializeField] private float _maxCapacityKg = 30.0f;

    [Header("Carry Costs")]
    [Tooltip("Speed lost at a full back bag. 0.3 = 30% slower at full capacity, scaling with weight.")]
    [SerializeField, Range(0f, 1f)] private float _backBagSpeedPenaltyAtFull = 0.3f;
    [Tooltip("Back bag fill ratio above which sprinting and vaulting are blocked.")]
    [SerializeField, Range(0f, 1f)] private float _heavyBackBagRatio = 0.66f;
    [Tooltip("Extra speed multiplier while a bag is carried in the hand.")]
    [SerializeField, Range(0.1f, 1f)] private float _handBagSpeedMultiplier = 0.7f;

    [Header("Throwing Tuning")]
    [SerializeField] private float _maxChargeDuration = 1f;
    [Tooltip("Releasing the drop key within this many seconds drops the hand bag at your feet instead of throwing.")]
    [SerializeField] private float _quickDropMaxHoldSeconds = 0.2f;
    [SerializeField] private WorldDuffleBag _duffleBagPrefab;
    [SerializeField] private float _minThrowForce = 4f;
    [SerializeField] private float _maxThrowForce = 10f;
    [SerializeField] private float _throwUpwardSpeed = 2.5f;
    [Tooltip("Where a thrown bag appears. Child of the camera pitch pivot so it follows the aim.")]
    [SerializeField] private Transform _dropSpawnPoint;

    [Header("Visuals (Optional)")]
    [SerializeField] private GameObject _wornBagVisual;
    [Tooltip("Bag shown in the left hand while carrying a hand bag.")]
    [SerializeField] private GameObject _handBagVisual;

    [Header("Networked State")]
    [SerializeField] private SyncVar<bool> _hasBag = new();
    [SerializeField] private SyncVar<float> _currentWeight = new();
    [SerializeField] private SyncVar<int> _currentValue = new();
    [SerializeField] private SyncVar<bool> _hasHandBag = new();
    [SerializeField] private SyncVar<float> _handBagWeight = new();
    [SerializeField] private SyncVar<int> _handBagValue = new();

    private readonly List<DuffleBagItemEntry> _stowedItems = new();
    private readonly List<DuffleBagItemEntry> _handBagItems = new();
    private float _throwChargeTimer;
    private bool _subscribed;
    private DuffleBagModel _wornBagModel;
    private DuffleBagModel _handBagModel;

    public bool HasBag => _hasBag.value;
    public bool HasHandBag => _hasHandBag.value;
    public bool HasAnyBag => _hasBag.value || _hasHandBag.value;
    public bool CanTakeBag => !_hasBag.value || !_hasHandBag.value;
    public float CurrentWeight => _currentWeight.value;
    public float MaxCapacityKg => _maxCapacityKg;
    public int CurrentValue => _currentValue.value;
    public int HandBagValue => _handBagValue.value;
    public float HandBagWeight => _handBagWeight.value;
    public int CarriedValue => _currentValue.value + _handBagValue.value;
    public float EncumbranceRatio => _maxCapacityKg > 0.01f ? Mathf.Clamp01(_currentWeight.value / _maxCapacityKg) : 0f;
    public float HandBagEncumbranceRatio => _maxCapacityKg > 0.01f ? Mathf.Clamp01(_handBagWeight.value / _maxCapacityKg) : 0f;
    public float ThrowChargeNormalized => _maxChargeDuration > 0.001f ? Mathf.Clamp01(_throwChargeTimer / _maxChargeDuration) : 0f;
    public bool IsChargingThrow => _throwChargeTimer > 0f;
    public IReadOnlyList<DuffleBagItemEntry> StowedItems => _stowedItems;
    public IReadOnlyList<DuffleBagItemEntry> HandBagItems => _handBagItems;
    public GameObject HandBagVisual => _handBagVisual;
    public GameObject WornBagVisual => _wornBagVisual;
    public bool IsWornBagEmpty => _currentWeight.value <= EmptyBagWeightKg && _currentValue.value <= 0;
    public bool IsHandBagEmpty => _handBagWeight.value <= EmptyBagWeightKg && _handBagValue.value <= 0;
    public Vector3 CatchPoint => BodyCenter;
    public Vector3 FacingDirection => MovingBody.forward;

    public event Action OnBagStateChanged;
    public event Action<float, float> OnWeightChanged;
    public event Action<int> OnValueChanged;

    private void Awake()
    {
        ResolveReferences();
    }

    private void ResolveReferences()
    {
        if (_wornBagVisual) _wornBagModel = _wornBagVisual.GetComponentInChildren<DuffleBagModel>(true);
        if (_handBagVisual) _handBagModel = _handBagVisual.GetComponentInChildren<DuffleBagModel>(true);

        if (!_dropSpawnPoint)
        {
            var cameraController = GetComponentInChildren<FPSCameraController>(true);
            if (cameraController) _dropSpawnPoint = cameraController.PitchPivot;
        }

        if (!_inputProvider) _inputProvider = GetComponent<LocalPlayerInputProvider>();
        if (!_locomotionController) _locomotionController = transform.root.GetComponentInChildren<LocomotionController>(true);
        if (!_health) _health = transform.root.GetComponentInChildren<PlayerHealthSystem>(true);
    }

    protected override void OnSpawned()
    {
        SubscribeEvents();
        _throwChargeTimer = 0f;
        UpdateVisuals();
        ApplyCarryLimits();
    }

    protected override void OnOwnerDisconnected(PlayerID ownerId)
    {
        base.OnOwnerDisconnected(ownerId);

        bool raidInProgress = RaidLifecycle.Phase is RaidPhase.Live or RaidPhase.Extraction;
        if (isServer && raidInProgress)
            DropAllBagsServer();
    }

    protected override void OnDespawned()
    {
        UnsubscribeEvents();
        _throwChargeTimer = 0f;
        base.OnDespawned();
    }

    protected override void OnDestroy()
    {
        UnsubscribeEvents();
        base.OnDestroy();
    }

    private void SubscribeEvents()
    {
        if (_subscribed)
            return;

        _subscribed = true;
        _hasBag.onChanged += HandleSlotChanged;
        _hasHandBag.onChanged += HandleSlotChanged;
        _handBagWeight.onChanged += HandleHandBagWeightChanged;
        _handBagValue.onChanged += HandleHandBagValueChanged;
        _currentWeight.onChanged += HandleWeightChanged;
        _currentValue.onChanged += HandleValueChanged;

        if (_health)
        {
            _health.OnDownedStateChanged += HandleDownedStateChanged;
            _health.OnTrueDeath += HandleTrueDeath;
        }

        if (_locomotionController)
            _locomotionController.OnVaultStarted += HandleVaultStarted;
    }

    private void UnsubscribeEvents()
    {
        if (!_subscribed)
            return;

        _subscribed = false;
        _hasBag.onChanged -= HandleSlotChanged;
        _hasHandBag.onChanged -= HandleSlotChanged;
        _handBagWeight.onChanged -= HandleHandBagWeightChanged;
        _handBagValue.onChanged -= HandleHandBagValueChanged;
        _currentWeight.onChanged -= HandleWeightChanged;
        _currentValue.onChanged -= HandleValueChanged;

        if (_health)
        {
            _health.OnDownedStateChanged -= HandleDownedStateChanged;
            _health.OnTrueDeath -= HandleTrueDeath;
        }

        if (_locomotionController)
            _locomotionController.OnVaultStarted -= HandleVaultStarted;
    }

    private void Update()
    {
        if (!isOwner || !_inputProvider)
            return;

        ProcessThrowInput(_inputProvider.GetCurrentInput(), Time.deltaTime);
    }

    private void ProcessThrowInput(PlayerInputData input, float deltaTime)
    {
        bool blocked = UIBlockerSystem.IsActionsBlocked || (_health && !_health.IsAlive);

        if (!HasAnyBag || blocked)
        {
            _throwChargeTimer = 0f;
            return;
        }

        if (input.DropBagHeld)
            _throwChargeTimer = Mathf.Min(_throwChargeTimer + deltaTime, _maxChargeDuration);

        if (input.DropBagReleased)
        {
            bool isTap = _throwChargeTimer <= _quickDropMaxHoldSeconds;
            if (isTap)
                DropBag();
            else
                ThrowBag(GetThrowSpeed());

            _throwChargeTimer = 0f;
            return;
        }

        if (!input.DropBagHeld)
            _throwChargeTimer = 0f;
    }

    public static float ComputeThrowSpeed(
        float chargeNormalized,
        float minForce,
        float maxForce,
        float thrownBagEncumbrance)
    {
        float rawSpeed = Mathf.Lerp(minForce, maxForce, Mathf.Clamp01(chargeNormalized));
        return rawSpeed * Mathf.Lerp(1.0f, 0.65f, Mathf.Clamp01(thrownBagEncumbrance));
    }

    private float GetThrowSpeed()
    {
        float thrownEncumbrance = _hasHandBag.value ? HandBagEncumbranceRatio : EncumbranceRatio;
        return ComputeThrowSpeed(ThrowChargeNormalized, _minThrowForce, _maxThrowForce, thrownEncumbrance);
    }

    public void ThrowBag(float throwSpeed)
    {
        if (!HasAnyBag)
            return;

        Vector3 aimDirection = _dropSpawnPoint ? _dropSpawnPoint.forward : MovingBody.forward;
        Vector3 spawnOrigin = _dropSpawnPoint
            ? _dropSpawnPoint.position
            : BodyCenter + aimDirection * FallbackThrowForwardOffset;
        Vector3 playerVelocity = _locomotionController && _locomotionController.Motor
            ? _locomotionController.Motor.Velocity
            : Vector3.zero;

        if (isServer)
            ThrowBagServer(aimDirection, spawnOrigin, throwSpeed, playerVelocity);
        else
            RpcRequestThrowBag(aimDirection, spawnOrigin, throwSpeed, playerVelocity);
    }

    public void DropBag()
    {
        if (!HasAnyBag)
            return;

        _throwChargeTimer = 0f;

        if (isServer)
            DropBagServer();
        else
            RpcRequestDropBag();
    }

    [ServerRpc(requireOwnership: true)]
    private void RpcRequestThrowBag(Vector3 aimForward, Vector3 spawnOrigin, float throwSpeed, Vector3 playerVelocity, RPCInfo info = default)
    {
        ThrowBagServer(aimForward, spawnOrigin, throwSpeed, playerVelocity);
    }

    public void DropHandBag()
    {
        if (!_hasHandBag.value)
            return;

        _throwChargeTimer = 0f;

        if (isServer)
            DropHandBagServer();
        else
            RpcRequestDropHandBag();
    }

    [ServerRpc(requireOwnership: true)]
    private void RpcRequestDropBag(RPCInfo info = default)
    {
        DropBagServer();
    }

    [ServerRpc(requireOwnership: true)]
    private void RpcRequestDropHandBag(RPCInfo info = default)
    {
        DropHandBagServer();
    }

    public void EquipBag(DuffleBagSnapshot snapshot)
    {
        if (!isServer) return;

        _stowedItems.Clear();
        if (snapshot.Items != null)
            _stowedItems.AddRange(snapshot.Items);

        _hasBag.value = true;
        _currentWeight.value = snapshot.TotalWeight;
        _currentValue.value = snapshot.TotalValue;
    }

    public bool TryTakeBag(DuffleBagSnapshot snapshot)
    {
        if (!isServer) return false;

        if (!_hasBag.value)
        {
            EquipBag(snapshot);
            return true;
        }

        if (_hasHandBag.value)
            return false;

        _handBagItems.Clear();
        if (snapshot.Items != null)
            _handBagItems.AddRange(snapshot.Items);

        _hasHandBag.value = true;
        _handBagWeight.value = snapshot.TotalWeight;
        _handBagValue.value = snapshot.TotalValue;
        return true;
    }

    public bool TrySwapBackBag(DuffleBagSnapshot incoming, Vector3 dropPosition, Quaternion dropRotation)
    {
        if (!isServer || !_hasBag.value || !_duffleBagPrefab) return false;

        var previous = new DuffleBagSnapshot(_stowedItems, _currentWeight.value, _currentValue.value);
        EquipBag(incoming);
        SpawnWorldBag(previous, dropPosition, dropRotation);
        return true;
    }

    public bool TryStowItem(LootDefinition item)
    {
        if (!isServer) return false;
        if (!_hasBag.value || !item) return false;

        if (_currentWeight.value + item.WeightKg > _maxCapacityKg)
            return false;

        DuffleBagItems.Merge(_stowedItems, new DuffleBagItemEntry(item.Id, 1));
        _currentWeight.value += item.WeightKg;
        _currentValue.value += item.BaseValue;
        return true;
    }

    public void CopyCarriedItems(List<DuffleBagItemEntry> into)
    {
        DuffleBagItems.MergeAll(into, _stowedItems);
        DuffleBagItems.MergeAll(into, _handBagItems);
    }

    public void ClearBagContents()
    {
        if (!isServer) return;

        _stowedItems.Clear();
        _currentWeight.value = 0f;
        _currentValue.value = 0;
        TakeHandBag();
    }

    private DuffleBagSnapshot TakeHandBag()
    {
        var snapshot = new DuffleBagSnapshot(_handBagItems, _handBagWeight.value, _handBagValue.value);
        _handBagItems.Clear();
        _hasHandBag.value = false;
        _handBagWeight.value = 0f;
        _handBagValue.value = 0;
        return snapshot;
    }

    private DuffleBagSnapshot TakeBackBag()
    {
        var snapshot = new DuffleBagSnapshot(_stowedItems, _currentWeight.value, _currentValue.value);
        _stowedItems.Clear();
        _hasBag.value = false;
        _currentWeight.value = 0f;
        _currentValue.value = 0;
        return snapshot;
    }

    private void ThrowBagServer(Vector3 aimForward, Vector3 spawnOrigin, float throwSpeed, Vector3 playerVelocity)
    {
        if (!isServer || !HasAnyBag || !_duffleBagPrefab) return;

        aimForward = IsFinite(aimForward) && aimForward.sqrMagnitude > 0.01f ? aimForward.normalized : MovingBody.forward;
        throwSpeed = float.IsFinite(throwSpeed) ? Mathf.Clamp(throwSpeed, 0f, _maxThrowForce) : _minThrowForce;
        playerVelocity = IsFinite(playerVelocity) ? Vector3.ClampMagnitude(playerVelocity, MaxThrowerSpeed) : Vector3.zero;

        var snapshot = _hasHandBag.value ? TakeHandBag() : TakeBackBag();
        Vector3 spawnPosition = ClampToFirstObstruction(ValidateThrowOrigin(spawnOrigin, aimForward));

        var bag = SpawnWorldBag(snapshot, spawnPosition, Quaternion.LookRotation(aimForward));
        bag.Throw(aimForward * throwSpeed + playerVelocity + Vector3.up * _throwUpwardSpeed, owner);
    }

    private Vector3 ValidateThrowOrigin(Vector3 requestedOrigin, Vector3 aimForward)
    {
        Vector3 eyeOrigin = PlayerStanceOrigin.GetEyePosition(MovingBody, CurrentStance);
        bool isPlausible = IsFinite(requestedOrigin) &&
                           (requestedOrigin - eyeOrigin).sqrMagnitude <= MaxThrowOriginDistance * MaxThrowOriginDistance;
        return isPlausible ? requestedOrigin : eyeOrigin + aimForward * FallbackThrowForwardOffset;
    }

    private Vector3 ClampToFirstObstruction(Vector3 spawnOrigin)
    {
        Vector3 start = BodyCenter;
        Vector3 toOrigin = spawnOrigin - start;
        float distance = toOrigin.magnitude;
        if (distance < 0.001f) return spawnOrigin;

        Vector3 direction = toOrigin / distance;
        int hitCount = Physics.SphereCastNonAlloc(start, BagSpawnRadius, direction, SpawnObstructionHits, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float nearestHit = distance;
        for (int i = 0; i < hitCount; i++)
        {
            var hit = SpawnObstructionHits[i];
            if (hit.collider.transform.root == transform.root) continue;
            if (hit.distance < nearestHit) nearestHit = hit.distance;
        }

        return start + direction * nearestHit;
    }

    public void DropHandBagServer()
    {
        if (!isServer || !_hasHandBag.value || !_duffleBagPrefab) return;
        DropAtFeet(TakeHandBag(), 0.6f);
    }

    private void DropBagServer()
    {
        if (!isServer || !_duffleBagPrefab) return;

        if (_hasHandBag.value)
            DropAtFeet(TakeHandBag(), 0.6f);
        else if (_hasBag.value)
            DropAtFeet(TakeBackBag(), 0.6f);
    }

    private void DropAllBagsServer()
    {
        if (!isServer || !_duffleBagPrefab) return;

        if (_hasHandBag.value && _handBagItems.Count > 0) DropAtFeet(TakeHandBag(), 0.6f);
        if (_hasBag.value && _stowedItems.Count > 0) DropAtFeet(TakeBackBag(), -0.4f);
    }

    private void DropAtFeet(DuffleBagSnapshot snapshot, float forwardOffset)
    {
        Transform body = MovingBody;
        Vector3 position = body.position + body.forward * forwardOffset + Vector3.up * 0.5f;
        var bag = SpawnWorldBag(snapshot, position, body.rotation);
        bag.Throw(Vector3.zero, owner);
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private PlayerStance CurrentStance => _health && _health.IsDowned
        ? PlayerStance.Downed
        : (_locomotionController ? _locomotionController.CurrentStance : PlayerStance.Standing);

    private Vector3 BodyCenter => PlayerStanceOrigin.GetChestPosition(MovingBody, CurrentStance);

    private Transform MovingBody => _locomotionController ? _locomotionController.transform : transform;

    private WorldDuffleBag SpawnWorldBag(DuffleBagSnapshot snapshot, Vector3 position, Quaternion rotation)
    {
        var bag = Instantiate(_duffleBagPrefab, position, rotation);
        if (NetworkManager.main && isSpawned)
            NetworkManager.main.Spawn(bag.gameObject);

        bag.Initialize(snapshot);
        return bag;
    }

    private void HandleVaultStarted()
    {
        if (isOwner && _hasHandBag.value)
            DropHandBag();
    }

    private void HandleDownedStateChanged(bool isDowned)
    {
        if (isDowned && isServer) DropAllBagsServer();
    }

    private void HandleTrueDeath()
    {
        if (isServer) DropAllBagsServer();
    }

    private void HandleSlotChanged(bool _)
    {
        UpdateVisuals();
        ApplyCarryLimits();
        OnBagStateChanged?.Invoke();
    }

    private void HandleHandBagWeightChanged(float _)
    {
        UpdateBagModels();
        OnBagStateChanged?.Invoke();
    }

    private void HandleHandBagValueChanged(int _)
    {
        UpdateBagModels();
        OnBagStateChanged?.Invoke();
    }

    private void HandleWeightChanged(float weight)
    {
        UpdateBagModels();
        ApplyCarryLimits();
        OnWeightChanged?.Invoke(weight, _maxCapacityKg);
    }

    private void HandleValueChanged(int value)
    {
        UpdateBagModels();
        OnValueChanged?.Invoke(value);
    }

    private void ApplyCarryLimits()
    {
        if (!_locomotionController) return;

        bool heavyBack = _hasBag.value && EncumbranceRatio > _heavyBackBagRatio;
        bool handFull = _hasHandBag.value;

        float speed = 1f - _backBagSpeedPenaltyAtFull * EncumbranceRatio;
        if (handFull) speed *= _handBagSpeedMultiplier;

        bool canSprint = !heavyBack && !handFull;
        bool canVault = !heavyBack;
        _locomotionController.SetCarryLimits(speed, canSprint, canVault);
    }

    private void UpdateVisuals()
    {
        if (_wornBagVisual) _wornBagVisual.SetActive(_hasBag.value);
        if (_handBagVisual) _handBagVisual.SetActive(_hasHandBag.value);
        UpdateBagModels();
    }

    private void UpdateBagModels()
    {
        if (_wornBagModel) _wornBagModel.SetEmpty(IsWornBagEmpty);
        if (_handBagModel) _handBagModel.SetEmpty(IsHandBagEmpty);
    }
}
}
