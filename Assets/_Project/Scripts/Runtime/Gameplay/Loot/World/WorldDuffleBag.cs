using System.Collections.Generic;
using Project.Content;
using Project.Core.Interaction;
using Project.Core.Player;
using Project.Definitions.Loot;
using PurrNet;
using UnityEngine;

namespace Project.Loot.World
{
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public class WorldDuffleBag : NetworkedInteractableBehaviour
{
    public const string PickupOptionId = "pickup";
    public const string SwapOptionId = "swap";
    private const float MaxServerPickupDistance = 5.0f;

    [Header("References")] 
    [SerializeField] private Rigidbody _rigidbody;
    [SerializeField] private Collider _collider;
    [SerializeField] private DuffleBagModel _model;

    [Header("Replicated Prompt Data")] 
    [SerializeField] private SyncVar<float> _netWeight = new(0f);
    [SerializeField] private SyncVar<int> _netValue = new(0);
    [SerializeField] private SyncVar<int> _netItemCount = new(0);
    [SerializeField] private SyncVar<int> _netDamagedCount = new(0);

    [Header("Catching")]
    [SerializeField] private float _catchRadius = 2.5f;
    [Tooltip("How far from the catcher's facing, in degrees, the bag can be and still be caught.")]
    [SerializeField] private float _catchHalfAngle = 35f;
    [SerializeField] private float _minFlightSpeed = 2f;

    [Header("Swapping")]
    [Tooltip("Seconds the interact key is held to swap this bag with the one on your back.")]
    [SerializeField, Min(0.1f)] private float _swapHoldSeconds = 0.5f;

    [Header("Fragile Loot")]
    [Tooltip("Impacts slower than this cost nothing.")]
    [SerializeField] private float _safeImpactSpeed = 6f;
    [Tooltip("Damage per m/s above the safe speed. 0.04 = 4%.")]
    [SerializeField] private float _damagePerExtraSpeed = 0.04f;
    [Tooltip("Fragile items never drop below this share of their value.")]
    [SerializeField, Range(0f, 1f)] private float _maxDamage = 0.75f;
    
    [Header("Visual Settings")]
    [SerializeField, ColorUsage(true, false)]
    private Color _outlineColor = new Color(1f, 0.85f, 0.2f);
    [SerializeField, ColorUsage(true, false)] 
    private Color _hoverOutlineColor = new Color(1f, 1f, 1f);
    [SerializeField, ColorUsage(true, false)]
    private Color _damagedOutlineColor = new Color(1f, 0.1f, 0.1f);
    [Tooltip("Seconds the outline takes to fade from the damage color back to normal.")]
    [SerializeField] private float _damagedFlashDuration = 0.8f;

    private DuffleBagSnapshot _snapshot;
    private bool _isClaimed;
    private bool _inFlight;
    private PlayerID? _thrownBy;

    public float Weight => _netWeight.value;
    public int Value => _netValue.value;
    public int ItemCount => _netItemCount.value;

    public override string TargetName => "Duffle Bag";
    public override string Subtext => _netDamagedCount.value > 0
        ? $"{_netItemCount.value} items (${_netValue.value})  {_netDamagedCount.value} damaged"
        : $"{_netItemCount.value} items (${_netValue.value})";
    public override Color AccentColor => new(1f, 0.85f, 0.2f);
    public override InteractionPriority Priority => InteractionPriority.High;

    protected override void Awake()
    {
        base.Awake();
        _autoHighlightOutline = false;
        if (!_rigidbody) _rigidbody = GetComponent<Rigidbody>();
        if (!_collider) _collider = GetComponentInChildren<Collider>();
        if (!_model) _model = GetComponentInChildren<DuffleBagModel>(true);
    }

    protected override void OnSpawned()
    {
        _netItemCount.onChanged += HandleItemCountChanged;
        UpdateModel();
    }

    protected override void OnDespawned()
    {
        _netItemCount.onChanged -= HandleItemCountChanged;
        base.OnDespawned();
    }

    private void HandleItemCountChanged(int _) => UpdateModel();

    private void UpdateModel()
    {
        if (_model)
            _model.SetEmpty(_netItemCount.value <= 0);
    }

    public void Initialize(DuffleBagSnapshot snapshot)
    {
        _snapshot = snapshot;
        _netWeight.value = snapshot.TotalWeight;
        _netValue.value = snapshot.TotalValue;
        _netItemCount.value = CountItems(damagedOnly: false);
        _netDamagedCount.value = CountItems(damagedOnly: true);
        _isClaimed = false;
        UpdateModel();
        if (_outline) _outline.OutlineColor = _outlineColor;
    }
    
    public void Throw(Vector3 velocity, PlayerID? thrownBy = null)
    {
        if (!_rigidbody) 
            return;

        _rigidbody.linearVelocity = velocity;
        _rigidbody.angularVelocity = Random.insideUnitSphere * 3f;
        _thrownBy = thrownBy;
        _inFlight = velocity.sqrMagnitude >= _minFlightSpeed * _minFlightSpeed;
    }

    private bool HasAuthority => isServer || !isSpawned;

    private void FixedUpdate()
    {
        if (!_inFlight || _isClaimed || !HasAuthority) return;

        if (_rigidbody.linearVelocity.sqrMagnitude < _minFlightSpeed * _minFlightSpeed)
        {
            _inFlight = false;
            return;
        }

        TryBeCaught();
    }

    private void TryBeCaught()
    {
        Vector3 position = _rigidbody.position;
        var players = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (!player || player.IsDead || player.IsDowned) continue;
            if (_thrownBy.HasValue && player.PlayerID == _thrownBy) continue;
            if (!player.TryGetComponent(out IDuffleBagCarrier carrier) || !carrier.CanTakeBag) continue;
            if (!IsInCatchReach(carrier, position)) continue;

            TryGiveTo(carrier);
            return;
        }
    }

    private bool IsInCatchReach(IDuffleBagCarrier carrier, Vector3 bagPosition)
    {
        Vector3 toBag = bagPosition - carrier.CatchPoint;
        if (toBag.sqrMagnitude > _catchRadius * _catchRadius) return false;

        Vector3 flatToBag = Vector3.ProjectOnPlane(toBag, Vector3.up);
        Vector3 flatFacing = Vector3.ProjectOnPlane(carrier.FacingDirection, Vector3.up);
        return flatToBag.sqrMagnitude < 0.01f || Vector3.Angle(flatFacing, flatToBag) <= _catchHalfAngle;
    }

    private void OnCollisionEnter(Collision collision)
    {
        _inFlight = false;
        if (!HasAuthority || _isClaimed) return;

        float speed = collision.relativeVelocity.magnitude;
        if (speed > _safeImpactSpeed)
            DamageFragileItems((speed - _safeImpactSpeed) * _damagePerExtraSpeed);
    }

    private void DamageFragileItems(float damage)
    {
        var items = _snapshot.Items;
        var registry = GameContent.LootRegistry;
        if (items == null || !registry) return;

        bool changed = false;
        int value = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var entry = items[i];
            registry.TryGetById(entry.ItemId, out var definition);
            if (definition && definition.Fragile && entry.Damage < _maxDamage)
            {
                entry.Damage = Mathf.Min(_maxDamage, entry.Damage + damage);
                items[i] = entry;
                changed = true;
            }

            value += DuffleBagItems.ValueOf(entry, definition);
        }

        if (!changed) return;

        _snapshot.TotalValue = value;
        _netValue.value = value;
        _netDamagedCount.value = CountItems(damagedOnly: true);
        NotifyDamaged();
    }

    private void NotifyDamaged()
    {
        if (isSpawned)
            RpcFlashDamaged();
        else
            FlashDamagedOutline();
    }

    [ObserversRpc(runLocally: true)]
    private void RpcFlashDamaged() => FlashDamagedOutline();

    private void FlashDamagedOutline()
    {
        if (_outline)
            _outline.Flash(_damagedOutlineColor, _damagedFlashDuration);
    }

    private int CountItems(bool damagedOnly)
    {
        var items = _snapshot.Items;
        if (items == null) return 0;

        int count = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (!damagedOnly || items[i].Damage > 0.005f) count += items[i].Quantity;
        }

        return count;
    }

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        bool canPickUp = false;
        bool canSwap = false;
        string disabledReason = null;

        if (!_isClaimed && context.InteractorGameObject &&
            context.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
        {
            canPickUp = carrier.CanTakeBag;
            canSwap = carrier.HasBag;
            if (!canPickUp)
                disabledReason = "Hands full";
        }

        string label = $"Pick Up Duffle Bag (${_netValue.value} - {_netWeight.value:F1}kg)";
        options.Add(InteractionOption.Press(
            PickupOptionId,
            label,
            isEnabled: canPickUp,
            disabledReason: disabledReason,
            dropsHandBag: false));

        options.Add(InteractionOption.Hold(
            SwapOptionId,
            "Swap With Back Bag",
            _swapHoldSeconds,
            isEnabled: canSwap,
            dropsHandBag: false,
            hideWhenDisabled: true));
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (_isClaimed || !context.InteractorGameObject) return;

        bool isSwap = option.Id == SwapOptionId;
        if (!HasAuthority)
        {
            if (isSwap) RpcRequestSwap();
            else RpcRequestPickup();
        }
        else if (context.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
        {
            if (isSwap) TrySwapWith(carrier);
            else TryGiveTo(carrier);
        }
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestSwap(RPCInfo info = default)
    {
        if (_isClaimed) return;
        if (!TryValidateServerSender(info, out var senderPlayer, MaxServerPickupDistance))
            return;

        if (senderPlayer.TryGetComponent(out IDuffleBagCarrier carrier))
            TrySwapWith(carrier);
    }

    private void TrySwapWith(IDuffleBagCarrier carrier)
    {
        if (_isClaimed || !carrier.TrySwapBackBag(_snapshot, transform.position, transform.rotation)) return;

        _isClaimed = true;
        SafeDespawn();
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestPickup(RPCInfo info = default)
    {
        if (_isClaimed) return;
        if (!TryValidateServerSender(info, out var senderPlayer, MaxServerPickupDistance))
            return;

        if (senderPlayer.TryGetComponent(out IDuffleBagCarrier carrier))
            TryGiveTo(carrier);
    }

    private void TryGiveTo(IDuffleBagCarrier carrier)
    {
        if (_isClaimed || !carrier.TryTakeBag(_snapshot)) return;

        _isClaimed = true;
        SafeDespawn();
    }

    public bool IsResting(float maxSpeed) =>
        !_rigidbody || _rigidbody.IsSleeping() || _rigidbody.linearVelocity.sqrMagnitude <= maxSpeed * maxSpeed;

    public bool TryTakeForSecuring(out DuffleBagSnapshot snapshot)
    {
        snapshot = _snapshot;
        if (!HasAuthority || _isClaimed) return false;

        _isClaimed = true;
        SafeDespawn();
        return true;
    }

    public override void OnHoverEnter(in InteractionContext context)
    {
        if (_outline)
            _outline.OutlineColor = _hoverOutlineColor;
    }

    public override void OnHoverExit(in InteractionContext context)
    {
        if (_outline)
            _outline.OutlineColor = _outlineColor;
    }

    private void SafeDespawn()
    {
        if (isSpawned && NetworkManager.main)
        {
            Despawn();
        }
        else
        {
            Destroy(gameObject);
        }
    }
}
}
