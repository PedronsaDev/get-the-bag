using System.Collections.Generic;
using Plugins.Outline;
using Project.Core.Player;
using PurrNet;
using UnityEngine;

namespace Project.Core.Interaction
{
public abstract class NetworkedInteractableBehaviour : NetworkBehaviour, IInteractable
{
    [Header("Interaction")]
    [SerializeField] protected string _targetName;
    [SerializeField] protected string _subtext;
    [SerializeField] protected Color _accentColor = Color.white;
    [SerializeField] protected InteractionPriority _priority = InteractionPriority.Normal;
    [Tooltip("Optional reach override in meters. Leave at 0 to use the player's default range.")]
    [SerializeField, Min(0f)] protected float _maxRange;
    [SerializeField] protected Transform _focusPoint;

    [Header("Highlight")]
    [SerializeField] protected MeshOutline _outline;
    [SerializeField] protected bool _autoHighlightOutline = true;

    public virtual string TargetName => _targetName;
    public virtual string Subtext => _subtext;
    public virtual Color AccentColor => _accentColor;
    public virtual InteractionPriority Priority => _priority;
    public virtual float MaxRange => _maxRange;
    public virtual Transform FocusTransform => _focusPoint ? _focusPoint : transform;

    protected bool IsServerAuthority =>
        isServer || (NetworkManager.main && NetworkManager.main.isServer) ||
        (!NetworkManager.main || NetworkManager.main.isOffline);

    protected virtual void Reset()
    {
        InteractableHelpers.AssignInteractableLayer(gameObject);
        if (!_outline)
            _outline = GetComponent<MeshOutline>();
    }

    protected virtual void Awake()
    {
        InteractableHelpers.AssignInteractableLayer(gameObject);
        if (!_outline)
            _outline = GetComponent<MeshOutline>();
    }

    /// <summary>
    /// Validates a ServerRpc caller: resolves PlayerIdentifier, enforces living/standing status,
    /// and checks squared distance against <paramref name="maxDistance"/>.
    /// </summary>
    protected bool TryValidateServerSender(
        RPCInfo info,
        out PlayerIdentifier sender,
        float maxDistance = 5f,
        bool requireStanding = true)
    {
        if (!PlayerIdentifier.TryGetPlayer(info.sender, out sender) || !sender)
            return false;

        if (sender.IsDead || (requireStanding && sender.IsDowned))
            return false;

        float allowedRange = _maxRange > 0f ? Mathf.Max(_maxRange + 1.5f, maxDistance) : maxDistance;
        Vector3 delta = sender.BodyTransform.position - FocusTransform.position;
        return delta.sqrMagnitude <= allowedRange * allowedRange;
    }

    public abstract void PopulateOptions(in InteractionContext context, List<InteractionOption> options);

    public abstract void OnInteract(in InteractionContext context, in InteractionOption option);

    public virtual void OnHoldStart(in InteractionContext context, in InteractionOption option) { }

    public virtual void OnHoldCancel(in InteractionContext context, in InteractionOption option) { }

    public virtual void OnHoverEnter(in InteractionContext context)
    {
        if (_autoHighlightOutline && _outline)
            _outline.SetHighlighted(true);
    }

    public virtual void OnHoverExit(in InteractionContext context)
    {
        if (_autoHighlightOutline && _outline)
            _outline.SetHighlighted(false);
    }
}
}
