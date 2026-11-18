using Plugins.Outline;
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
public class WorldDuffleBag : NetworkBehaviour, IInteractable
{
    [Header("References")] 
    [SerializeField] private Rigidbody _rigidbody;
    [SerializeField] private Collider _collider;
    [SerializeField] private MeshOutline _outline;

    [Header("Replicated Prompt Data")] 
    [SerializeField] private SyncVar<float> _netWeight = new(0f);
    [SerializeField] private SyncVar<int> _netValue = new(0);
    [SerializeField] private SyncVar<int> _netItemCount = new(0);
    [SerializeField] private SyncVar<int> _netDamagedCount = new(0);

    [Header("Catching")]
    [SerializeField] private float _catchRadius = 2.5f;
    [Tooltip("How far from the catcher's facing, in degrees, the bag can be and still be caught.")]
    [SerializeField] private float _catchHalfAngle = 35f;
    [SerializeField] private float _throwerCatchDelay = 0.5f;
    [SerializeField] private float _minFlightSpeed = 2f;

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

    private DuffleBagSnapshot _snapshot;
    private bool _isClaimed;
    private bool _inFlight;
    private PlayerID? _thrownBy;
    private float _thrownAt;

    public float Weight => _netWeight.value;
    public int Value => _netValue.value;
    public int ItemCount => _netItemCount.value;

    public string InteractionPrompt =>
        $"[F] to pick up Duffle Bag (${_netValue.value} - {_netWeight.value:F1}kg)";

    public string HoldPrompt => null;
    public string TargetName => "Duffle Bag";
    public string Subtext => _netDamagedCount.value > 0
        ? $"{_netItemCount.value} items (${_netValue.value})  {_netDamagedCount.value} damaged"
        : $"{_netItemCount.value} items (${_netValue.value})";
    public Color AccentColor => new Color(1f, 0.85f, 0.2f);
    public InteractionMode Mode => InteractionMode.Instant;
    public float HoldDuration => 0f;

    private void Awake()
    {
        if (!_rigidbody) _rigidbody = GetComponent<Rigidbody>();
        if (!_collider) _collider = GetComponentInChildren<Collider>();
        if (!_outline) _outline = GetComponent<MeshOutline>();
    }
    
    public void Initialize(DuffleBagSnapshot snapshot)
    {
        _snapshot = snapshot;
        _netWeight.value = snapshot.TotalWeight;
        _netValue.value = snapshot.TotalValue;
        _netItemCount.value = CountItems(damagedOnly: false);
        _netDamagedCount.value = CountItems(damagedOnly: true);
        _isClaimed = false;
        if (_outline) _outline.OutlineColor = _outlineColor;
    }
    
    public void Throw(Vector3 velocity, PlayerID? thrownBy = null)
    {
        if (!_rigidbody) return;

        _rigidbody.linearVelocity = velocity;
        _rigidbody.angularVelocity = Random.insideUnitSphere * 3f;
        _thrownBy = thrownBy;
        _thrownAt = Time.time;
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
            if (_thrownBy.HasValue && player.PlayerID == _thrownBy && Time.time - _thrownAt < _throwerCatchDelay) continue;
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

    public bool CanInteract(IPlayerInteractor interactor, bool isHold = false)
    {
        if (_isClaimed || interactor == null) return false;

        if (interactor.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
        {
            return carrier.CanTakeBag;
        }

        return false;
    }

    public string GetDisabledReason(IPlayerInteractor interactor, bool isHold = false)
    {
        if (interactor != null && interactor.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
        {
            if (!carrier.CanTakeBag)
                return "Hands full";
        }

        return null;
    }

    public void OnInteract(IPlayerInteractor interactor, bool isHold)
    {
        if (_isClaimed || interactor == null) return;

        if (!HasAuthority)
            RpcRequestPickup();
        else if (interactor.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
            TryGiveTo(carrier);
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestPickup(RPCInfo info = default)
    {
        if (_isClaimed) return;

        PlayerIdentifier senderPlayer = null;
        for (int i = 0; i < PlayerIdentifier.ActivePlayers.Count; i++)
        {
            var player = PlayerIdentifier.ActivePlayers[i];
            if (player && player.PlayerID == info.sender)
            {
                senderPlayer = player;
                break;
            }
        }

        if (senderPlayer && senderPlayer.TryGetComponent(out IDuffleBagCarrier carrier))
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

    public void OnHoverEnter(IPlayerInteractor interactor)
    {
        if (_outline) 
            _outline.OutlineColor = _hoverOutlineColor; 
    }

    public void OnHoverExit(IPlayerInteractor interactor)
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
