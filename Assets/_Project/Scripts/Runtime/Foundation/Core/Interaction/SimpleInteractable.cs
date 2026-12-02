using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Project.Core.Interaction
{
[Serializable]
public class SimpleInteractionAction
{
    public string Id = "use";
    public string Label = "Interact";
    public InteractionTrigger Trigger = InteractionTrigger.Press;
    [Min(0f)] public float HoldDuration = 1.0f;
    public bool DropsHandBag = true;
    public bool HideWhenDisabled;
    public InteractionHoldPolicy HoldPolicy;
    [Min(0f)] public float CooldownSeconds;
    public AudioClip ExecuteClip;

    [Header("Events")]
    public UnityEvent OnExecuted;
    public UnityEvent OnHoldStarted;
    public UnityEvent OnHoldCancelled;

    [NonSerialized] internal float NextReadyTime;

    public bool IsOnCooldown => CooldownSeconds > 0f && Time.time < NextReadyTime;
}

/// <summary>
/// Zero-code designer interactable. Drop on any prop with a Collider and configure Press/Hold actions,
/// cooldowns, hold policies, sound effects, and UnityEvents directly in the Inspector.
/// </summary>
public class SimpleInteractable : InteractableBehaviour
{
    [Header("State")]
    [SerializeField] private bool _interactionEnabled = true;
    [SerializeField] private string _disabledReason = "Unavailable";
    [SerializeField] private AudioSource _audioSource;

    [Header("Actions")]
    [SerializeField] private List<SimpleInteractionAction> _actions = new()
    {
        new SimpleInteractionAction { Id = "use", Label = "Use", Trigger = InteractionTrigger.Press }
    };

    [Header("Hover Events")]
    [SerializeField] private UnityEvent _onHoverEntered;
    [SerializeField] private UnityEvent _onHoverExited;

    public bool InteractionEnabled
    {
        get => _interactionEnabled;
        set => _interactionEnabled = value;
    }

    public IReadOnlyList<SimpleInteractionAction> Actions => _actions;

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        for (int i = 0; i < _actions.Count; i++)
        {
            var action = _actions[i];
            if (action == null) continue;

            bool ready = _interactionEnabled && !action.IsOnCooldown;
            string reason = !_interactionEnabled
                ? _disabledReason
                : (action.IsOnCooldown ? "Cooldown" : string.Empty);

            string id = string.IsNullOrEmpty(action.Id) ? $"action_{i}" : action.Id;
            if (action.Trigger == InteractionTrigger.Hold)
            {
                options.Add(InteractionOption.Hold(
                    id,
                    action.Label,
                    action.HoldDuration,
                    ready,
                    reason,
                    action.DropsHandBag,
                    action.HideWhenDisabled,
                    action.HoldPolicy));
            }
            else
            {
                options.Add(InteractionOption.Press(
                    id,
                    action.Label,
                    ready,
                    reason,
                    action.DropsHandBag,
                    action.HideWhenDisabled));
            }
        }
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        var action = FindAction(option.Id);
        if (action == null || !_interactionEnabled || action.IsOnCooldown)
            return;

        if (action.CooldownSeconds > 0f)
            action.NextReadyTime = Time.time + action.CooldownSeconds;

        if (action.ExecuteClip && _audioSource)
            _audioSource.PlayOneShot(action.ExecuteClip);

        action.OnExecuted?.Invoke();
    }

    public override void OnHoldStart(in InteractionContext context, in InteractionOption option)
    {
        FindAction(option.Id)?.OnHoldStarted?.Invoke();
    }

    public override void OnHoldCancel(in InteractionContext context, in InteractionOption option)
    {
        FindAction(option.Id)?.OnHoldCancelled?.Invoke();
    }

    public override void OnHoverEnter(in InteractionContext context)
    {
        base.OnHoverEnter(context);
        _onHoverEntered?.Invoke();
    }

    public override void OnHoverExit(in InteractionContext context)
    {
        base.OnHoverExit(context);
        _onHoverExited?.Invoke();
    }

    private SimpleInteractionAction FindAction(string id)
    {
        for (int i = 0; i < _actions.Count; i++)
        {
            var action = _actions[i];
            if (action == null) continue;
            string actionId = string.IsNullOrEmpty(action.Id) ? $"action_{i}" : action.Id;
            if (string.Equals(actionId, id, StringComparison.Ordinal))
                return action;
        }
        return null;
    }
}
}
