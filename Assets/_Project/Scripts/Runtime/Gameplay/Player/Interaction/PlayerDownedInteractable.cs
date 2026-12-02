using System.Collections.Generic;
using Project.Core.Interaction;
using Project.Player.Health;
using UnityEngine;

namespace Project.Player.Interaction
{
public class PlayerDownedInteractable : NetworkedInteractableBehaviour
{
    public const string ReviveOptionId = "revive";

    [Header("References")]
    [SerializeField] private Collider _interactionCollider;
    [SerializeField] private PlayerHealthSystem _playerHealth;

    [Header("Settings")]
    [SerializeField] private float _holdDuration = 3.5f;
    [SerializeField] private InteractionHoldPolicy _holdPolicy = new() { AllowLookAround = true, CancelOnDamage = false };

    private int _cachedBleedSeconds = -1;
    private string _cachedSubtext = string.Empty;

    public override string TargetName => string.IsNullOrEmpty(_targetName) ? "Downed Teammate" : _targetName;
    public override InteractionPriority Priority => InteractionPriority.Critical;

    public override string Subtext
    {
        get
        {
            if (!_playerHealth || !_playerHealth.IsDowned)
            {
                _cachedBleedSeconds = -1;
                _cachedSubtext = string.Empty;
                return string.Empty;
            }

            int seconds = Mathf.CeilToInt(_playerHealth.BleedOutRemaining);
            if (seconds != _cachedBleedSeconds)
            {
                _cachedBleedSeconds = seconds;
                _cachedSubtext = $"Bleeding Out: {seconds}s";
            }

            return _cachedSubtext;
        }
    }

    protected override void Reset()
    {
        base.Reset();
        _accentColor = new Color(1f, 0.35f, 0.35f, 1f);
        _priority = InteractionPriority.Critical;
    }

    protected override void Awake()
    {
        base.Awake();
        if (_accentColor == Color.white)
            _accentColor = new Color(1f, 0.35f, 0.35f, 1f);

        if (!_playerHealth)
            _playerHealth = GetComponent<PlayerHealthSystem>() ??
                            GetComponentInParent<PlayerHealthSystem>() ??
                            GetComponentInChildren<PlayerHealthSystem>();

        if (!_interactionCollider)
            _interactionCollider = GetComponent<Collider>() ?? GetComponentInChildren<Collider>();

        if (_interactionCollider)
        {
            _interactionCollider.isTrigger = true;

            if (_interactionCollider is SphereCollider sphere)
            {
                sphere.radius = Mathf.Max(sphere.radius, 1.25f);
                sphere.center = new Vector3(0f, 0.6f, 0f);
            }

            InteractableHelpers.AssignInteractableLayer(_interactionCollider.gameObject);
        }
    }

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        bool allowed = CanRevive(context, out string reason);
        options.Add(InteractionOption.Hold(
            ReviveOptionId,
            "Revive",
            _holdDuration,
            isEnabled: allowed,
            disabledReason: reason,
            dropsHandBag: true,
            hideWhenDisabled: false,
            holdPolicy: _holdPolicy));
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (_playerHealth && option.Trigger == InteractionTrigger.Hold)
            _playerHealth.RequestRevive();
    }

    private bool CanRevive(in InteractionContext context, out string disabledReason)
    {
        disabledReason = string.Empty;

        if (!_playerHealth || !_playerHealth.IsDowned)
        {
            disabledReason = "Teammate is not downed";
            return false;
        }

        if (!context.InteractorGameObject)
            return false;

        if (context.InteractorGameObject == gameObject ||
            context.InteractorGameObject.transform.root == transform.root)
            return false;

        var interactorHealth = context.InteractorGameObject.GetComponentInParent<PlayerHealthSystem>() ??
                               context.InteractorGameObject.GetComponentInChildren<PlayerHealthSystem>();
        if (interactorHealth && !interactorHealth.IsAlive)
        {
            disabledReason = "Cannot revive while downed";
            return false;
        }

        return true;
    }

    public void Enable()
    {
        if (_interactionCollider)
            _interactionCollider.enabled = true;
    }

    public void Disable()
    {
        if (_interactionCollider)
            _interactionCollider.enabled = false;
    }
}
}
