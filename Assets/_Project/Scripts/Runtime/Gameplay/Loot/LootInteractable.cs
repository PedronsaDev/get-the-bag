using System.Collections.Generic;
using Project.Core.Interaction;
using Project.Definitions.Loot;
using PurrNet;
using UnityEngine;

namespace Project.Loot
{
[DisallowMultipleComponent]
public class LootInteractable : NetworkedInteractableBehaviour
{
    public const string StowOptionId = "stow";
    private const float MaxServerInteractDistance = 5.0f;

    [Header("References")]
    [SerializeField] private Transform _meshRoot;

    private readonly SyncVar<LootDefinition> _definition = new();
    private bool _isClaimed;

    public LootDefinition Definition => _definition.value;

    public override string TargetName => _definition.value ? _definition.value.Name : "Valuable";

    public override string Subtext =>
        _definition.value ? $"${_definition.value.BaseValue} ({_definition.value.WeightKg:F1} kg)" : string.Empty;

    public override Color AccentColor => new(0.35f, 0.85f, 1f);
    public override InteractionPriority Priority => InteractionPriority.Normal;

    public void Initialize(LootDefinition definition)
    {
        _definition.value = definition;
        _isClaimed = false;
    }

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        var def = _definition.value;
        string label = def
            ? $"Take {def.Name} (${def.BaseValue} - {def.WeightKg:F1}kg)"
            : "Take Item";

        bool allowed = CanStow(context, out string reason);
        options.Add(InteractionOption.Press(StowOptionId, label, allowed, reason));
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (_isClaimed || !context.InteractorGameObject || !_definition.value) return;

        if (NetworkManager.main && NetworkManager.main.isClient && !isServer)
        {
            RpcRequestStow();
            return;
        }

        if (context.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
            TryStowForCarrier(carrier);
    }

    private bool CanStow(in InteractionContext context, out string disabledReason)
    {
        disabledReason = null;

        if (_isClaimed || !context.InteractorGameObject || !_definition.value)
        {
            disabledReason = "Cannot stow item";
            return false;
        }

        if (!context.InteractorGameObject.TryGetComponent(out IDuffleBagCarrier carrier))
        {
            disabledReason = "Cannot stow item";
            return false;
        }

        if (!carrier.HasBag)
        {
            disabledReason = "No Duffle Bag equipped";
            return false;
        }

        if (carrier.CurrentWeight + _definition.value.WeightKg > carrier.MaxCapacityKg)
        {
            disabledReason = $"Bag Full ({carrier.CurrentWeight:F1}/{carrier.MaxCapacityKg:F1}kg)";
            return false;
        }

        return true;
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestStow(RPCInfo info = default)
    {
        if (_isClaimed || !_definition.value) return;
        if (!TryValidateServerSender(info, out var senderPlayer, MaxServerInteractDistance))
            return;

        if (senderPlayer.TryGetComponent(out IDuffleBagCarrier carrier))
            TryStowForCarrier(carrier);
    }

    private void TryStowForCarrier(IDuffleBagCarrier carrier)
    {
        if (_isClaimed || carrier == null) return;

        if (carrier.HasHandBag)
            carrier.DropHandBagServer();

        if (!carrier.TryStowItem(_definition.value))
            return;

        _isClaimed = true;
        SafeDespawn();
    }

    private void SafeDespawn()
    {
        if (isSpawned && NetworkManager.main)
            Despawn();
        else
            Destroy(gameObject);
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (!_meshRoot) return;
        Gizmos.color = Color.darkRed;
        Gizmos.DrawWireSphere(_meshRoot.position, 0.05f);
    }
#endif
}
}
