using System.Collections.Generic;
using Project.Core.Interaction;
using UnityEngine;

namespace Project.Player.Interaction
{
public readonly struct InteractionStepResult
{
    public readonly bool HoldStarted;
    public readonly bool HoldProgressChanged;
    public readonly bool HoldCancelled;
    public readonly bool Executed;
    public readonly bool Denied;
    public readonly InteractionOption Option;
    public readonly string DeniedReason;
    public readonly float HoldProgress;

    public InteractionStepResult(
        bool holdStarted = false,
        bool holdProgressChanged = false,
        bool holdCancelled = false,
        bool executed = false,
        bool denied = false,
        InteractionOption option = default,
        string deniedReason = null,
        float holdProgress = 0f)
    {
        HoldStarted = holdStarted;
        HoldProgressChanged = holdProgressChanged;
        HoldCancelled = holdCancelled;
        Executed = executed;
        Denied = denied;
        Option = option;
        DeniedReason = deniedReason;
        HoldProgress = holdProgress;
    }
}

/// <summary>
/// Pure input state machine resolving Press, Hold, and simultaneous Press+Hold interactions on the Interact key.
/// </summary>
public sealed class InteractionInputResolver
{
    /// <summary>
    /// Brief grace window when both Press and Hold share the Interact key so quick taps never flash the hold bar
    /// or trigger HoldStart/HoldCancel before releasing.
    /// </summary>
    public const float DualTapGraceSeconds = 0.14f;

    private bool _isHolding;
    private bool _awaitingDualDecision;
    private float _holdTimer;
    private InteractionOption _activeHoldOption;
    private InteractionOption _pendingPressOption;

    public bool IsHolding => _isHolding;
    public bool IsAwaitingDualDecision => _awaitingDualDecision;
    public InteractionOption ActiveHoldOption => _activeHoldOption;

    public float HoldProgress =>
        _isHolding && _activeHoldOption.HoldDuration > 0f
            ? Mathf.Clamp01(_holdTimer / _activeHoldOption.HoldDuration)
            : 0f;

    public InteractionStepResult Step(
        IReadOnlyList<InteractionOption> options,
        bool pressed,
        bool held,
        float deltaTime)
    {
        if (options == null || options.Count == 0)
            return CancelIfActive();

        FindPrimaryOptions(options, out bool hasPress, out var pressOpt, out bool hasHold, out var holdOpt);

        // If a hold is already in progress, keep advancing or cancel/complete it regardless of tap options.
        if (_isHolding)
            return TickActiveHold(hasHold, holdOpt, held, deltaTime);

        // If waiting on a Press+Hold tap-vs-hold decision from an earlier press:
        if (_awaitingDualDecision)
            return TickDualDecision(hasPress, pressOpt, hasHold, holdOpt, held, deltaTime);

        if (hasPress && hasHold)
            return BeginDual(pressOpt, holdOpt, pressed);

        if (hasHold)
            return StepHoldOnly(holdOpt, pressed, held, deltaTime);

        if (hasPress)
            return StepPressOnly(pressOpt, pressed);

        return default;
    }

    public InteractionStepResult CancelIfActive()
    {
        if (_isHolding)
        {
            var cancelled = _activeHoldOption;
            ResetInternal();
            return new InteractionStepResult(
                holdProgressChanged: true,
                holdCancelled: true,
                option: cancelled,
                holdProgress: 0f);
        }

        ResetInternal();
        return default;
    }

    public void Reset() => ResetInternal();

    private InteractionStepResult StepPressOnly(in InteractionOption pressOpt, bool pressed)
    {
        if (!pressed)
            return default;

        if (pressOpt.IsEnabled)
            return new InteractionStepResult(executed: true, option: pressOpt);

        return new InteractionStepResult(denied: true, option: pressOpt, deniedReason: pressOpt.DisabledReason);
    }

    private InteractionStepResult StepHoldOnly(in InteractionOption holdOpt, bool pressed, bool held, float deltaTime)
    {
        if (pressed && !holdOpt.IsEnabled)
            return new InteractionStepResult(denied: true, option: holdOpt, deniedReason: holdOpt.DisabledReason);

        if (!held || !holdOpt.IsEnabled)
            return default;

        _isHolding = true;
        _activeHoldOption = holdOpt;
        _holdTimer = Mathf.Max(0f, deltaTime);

        if (_holdTimer >= holdOpt.HoldDuration)
        {
            ResetInternal();
            return new InteractionStepResult(
                holdStarted: true,
                holdProgressChanged: true,
                executed: true,
                option: holdOpt,
                holdProgress: 0f);
        }

        return new InteractionStepResult(
            holdStarted: true,
            holdProgressChanged: true,
            option: holdOpt,
            holdProgress: HoldProgress);
    }

    private InteractionStepResult BeginDual(in InteractionOption pressOpt, in InteractionOption holdOpt, bool pressed)
    {
        if (!pressed)
            return default;

        if (!pressOpt.IsEnabled && !holdOpt.IsEnabled)
        {
            string reason = !string.IsNullOrEmpty(pressOpt.DisabledReason)
                ? pressOpt.DisabledReason
                : holdOpt.DisabledReason;
            return new InteractionStepResult(denied: true, option: pressOpt, deniedReason: reason);
        }

        // If Hold is currently unavailable, execute Press immediately with zero release latency.
        if (!holdOpt.IsEnabled && pressOpt.IsEnabled)
            return new InteractionStepResult(executed: true, option: pressOpt);

        _awaitingDualDecision = true;
        _holdTimer = 0f;
        _pendingPressOption = pressOpt;
        _activeHoldOption = holdOpt;
        return default;
    }

    private InteractionStepResult TickDualDecision(
        bool hasPress,
        in InteractionOption pressOpt,
        bool hasHold,
        in InteractionOption holdOpt,
        bool held,
        float deltaTime)
    {
        if (!held)
        {
            var chosenPress = hasPress ? pressOpt : _pendingPressOption;
            ResetInternal();

            if (chosenPress.IsEnabled)
                return new InteractionStepResult(executed: true, option: chosenPress);

            return new InteractionStepResult(denied: true, option: chosenPress, deniedReason: chosenPress.DisabledReason);
        }

        if (!hasHold || !holdOpt.IsEnabled)
        {
            ResetInternal();
            return default;
        }

        _activeHoldOption = holdOpt;
        _holdTimer += Mathf.Max(0f, deltaTime);

        if (_holdTimer < DualTapGraceSeconds)
            return default;

        // Transition cleanly into committed Hold state (counting full elapsed press time).
        _awaitingDualDecision = false;
        _isHolding = true;

        if (_holdTimer >= holdOpt.HoldDuration)
        {
            ResetInternal();
            return new InteractionStepResult(
                holdStarted: true,
                holdProgressChanged: true,
                executed: true,
                option: holdOpt,
                holdProgress: 0f);
        }

        return new InteractionStepResult(
            holdStarted: true,
            holdProgressChanged: true,
            option: holdOpt,
            holdProgress: HoldProgress);
    }

    private InteractionStepResult TickActiveHold(bool hasHold, in InteractionOption holdOpt, bool held, float deltaTime)
    {
        if (!held || !hasHold || !holdOpt.IsEnabled)
            return CancelIfActive();

        _activeHoldOption = holdOpt;
        _holdTimer += Mathf.Max(0f, deltaTime);

        if (_holdTimer >= holdOpt.HoldDuration)
        {
            var completed = _activeHoldOption;
            ResetInternal();
            return new InteractionStepResult(
                holdProgressChanged: true,
                executed: true,
                option: completed,
                holdProgress: 0f);
        }

        return new InteractionStepResult(
            holdProgressChanged: true,
            option: _activeHoldOption,
            holdProgress: HoldProgress);
    }

    private void ResetInternal()
    {
        _isHolding = false;
        _awaitingDualDecision = false;
        _holdTimer = 0f;
        _activeHoldOption = default;
        _pendingPressOption = default;
    }

    private static void FindPrimaryOptions(
        IReadOnlyList<InteractionOption> options,
        out bool hasPress,
        out InteractionOption pressOpt,
        out bool hasHold,
        out InteractionOption holdOpt)
    {
        hasPress = false;
        hasHold = false;
        pressOpt = default;
        holdOpt = default;

        for (int i = 0; i < options.Count; i++)
        {
            var opt = options[i];
            if (!opt.IsEnabled && opt.HideWhenDisabled)
                continue;

            if (opt.Trigger == InteractionTrigger.Press && !hasPress)
            {
                hasPress = true;
                pressOpt = opt;
            }
            else if (opt.Trigger == InteractionTrigger.Hold && !hasHold)
            {
                hasHold = true;
                holdOpt = opt;
            }
        }
    }
}
}
