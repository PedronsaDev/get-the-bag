using System;
using System.Collections.Generic;
using Project.Core.Input;
using UnityEngine;

namespace Project.Core.Interaction
{
public enum InteractionTrigger : byte
{
    Press = 0,
    Hold = 1
}

public enum InteractionPriority : byte
{
    Low = 0,
    Normal = 10,
    High = 20,
    Critical = 30
}

[Serializable]
public struct InteractionHoldPolicy : IEquatable<InteractionHoldPolicy>
{
    [Tooltip("Keep holding even if the player looks away, as long as they stay within reach and line of sight.")]
    public bool AllowLookAround;

    [Tooltip("Cancel the active hold if the player takes damage.")]
    public bool CancelOnDamage;

    public static InteractionHoldPolicy Default => default;
    public static InteractionHoldPolicy AllowLook => new() { AllowLookAround = true };
    public static InteractionHoldPolicy Fragile => new() { CancelOnDamage = true };
    public static InteractionHoldPolicy AllowLookFragile => new() { AllowLookAround = true, CancelOnDamage = true };

    public bool Equals(InteractionHoldPolicy other) =>
        AllowLookAround == other.AllowLookAround && CancelOnDamage == other.CancelOnDamage;

    public override bool Equals(object obj) => obj is InteractionHoldPolicy other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(AllowLookAround, CancelOnDamage);
}

public readonly struct InteractionContext
{
    public readonly IPlayerInteractor Interactor;
    public readonly GameObject InteractorGameObject;
    public readonly Transform AimTransform;
    public readonly float DistanceToTarget;

    public InteractionContext(
        IPlayerInteractor interactor,
        GameObject interactorGameObject,
        Transform aimTransform,
        float distanceToTarget)
    {
        Interactor = interactor;
        InteractorGameObject = interactorGameObject;
        AimTransform = aimTransform;
        DistanceToTarget = distanceToTarget;
    }
}

public struct InteractionOption
{
    public string Id;
    public InteractionTrigger Trigger;
    public float HoldDuration;
    public string Label;
    public bool IsEnabled;
    public string DisabledReason;
    public bool DropsHandBag;
    public bool HideWhenDisabled;
    public InteractionHoldPolicy HoldPolicy;

    public static InteractionOption Press(
        string id,
        string label,
        bool isEnabled = true,
        string disabledReason = null,
        bool dropsHandBag = true,
        bool hideWhenDisabled = false)
    {
        return new InteractionOption
        {
            Id = id,
            Trigger = InteractionTrigger.Press,
            HoldDuration = 0f,
            Label = label,
            IsEnabled = isEnabled,
            DisabledReason = disabledReason,
            DropsHandBag = dropsHandBag,
            HideWhenDisabled = hideWhenDisabled,
            HoldPolicy = InteractionHoldPolicy.Default
        };
    }

    public static InteractionOption Hold(
        string id,
        string label,
        float holdDuration,
        bool isEnabled = true,
        string disabledReason = null,
        bool dropsHandBag = true,
        bool hideWhenDisabled = false,
        InteractionHoldPolicy holdPolicy = default)
    {
        return new InteractionOption
        {
            Id = id,
            Trigger = InteractionTrigger.Hold,
            HoldDuration = Mathf.Max(0.05f, holdDuration),
            Label = label,
            IsEnabled = isEnabled,
            DisabledReason = disabledReason,
            DropsHandBag = dropsHandBag,
            HideWhenDisabled = hideWhenDisabled,
            HoldPolicy = holdPolicy
        };
    }
}

public readonly struct InteractionOptionSnapshot : IEquatable<InteractionOptionSnapshot>
{
    public readonly string Id;
    public readonly InteractionTrigger Trigger;
    public readonly string Label;
    public readonly float HoldDuration;
    public readonly bool IsEnabled;
    public readonly string DisabledReason;

    public InteractionOptionSnapshot(in InteractionOption option)
    {
        Id = option.Id ?? string.Empty;
        Trigger = option.Trigger;
        Label = InteractableHelpers.StripLegacyKeyPrefix(option.Label);
        HoldDuration = option.HoldDuration;
        IsEnabled = option.IsEnabled;
        DisabledReason = option.DisabledReason ?? string.Empty;
    }

    public InteractionOptionSnapshot(
        string id,
        InteractionTrigger trigger,
        string label,
        float holdDuration,
        bool isEnabled,
        string disabledReason)
    {
        Id = id ?? string.Empty;
        Trigger = trigger;
        Label = InteractableHelpers.StripLegacyKeyPrefix(label);
        HoldDuration = holdDuration;
        IsEnabled = isEnabled;
        DisabledReason = disabledReason ?? string.Empty;
    }

    public string FormatPrompt(string keyDisplayName)
    {
        string key = string.IsNullOrEmpty(keyDisplayName) ? "F" : keyDisplayName;
        string prefix = Trigger == InteractionTrigger.Hold ? $"[Hold {key}]" : $"[{key}]";
        return string.IsNullOrEmpty(Label) ? prefix : $"{prefix} {Label}";
    }

    /// <summary>Clean verb label designed to sit next to a dedicated UI key Sprite icon.</summary>
    public string FormatVerbOnly()
    {
        if (Trigger == InteractionTrigger.Hold)
            return string.IsNullOrEmpty(Label) ? "Hold" : $"Hold {Label}";

        return Label;
    }

    public bool Equals(InteractionOptionSnapshot other) =>
        Trigger == other.Trigger &&
        IsEnabled == other.IsEnabled &&
        Mathf.Approximately(HoldDuration, other.HoldDuration) &&
        string.Equals(Id, other.Id, StringComparison.Ordinal) &&
        string.Equals(Label, other.Label, StringComparison.Ordinal) &&
        string.Equals(DisabledReason, other.DisabledReason, StringComparison.Ordinal);

    public override bool Equals(object obj) => obj is InteractionOptionSnapshot other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Id, Trigger, Label, IsEnabled, DisabledReason);
}

public readonly struct InteractionPromptSnapshot
{
    public static readonly InteractionPromptSnapshot Empty = new(
        false,
        string.Empty,
        string.Empty,
        Color.white,
        InputControlPrompt.DefaultInteract,
        Array.Empty<InteractionOptionSnapshot>(),
        string.Empty,
        0f);

    public readonly bool HasTarget;
    public readonly string TargetName;
    public readonly string Subtext;
    public readonly Color AccentColor;
    public readonly InputControlPrompt InputPrompt;
    public readonly string KeyDisplayName;
    public readonly IReadOnlyList<InteractionOptionSnapshot> Options;
    public readonly string ActiveHoldOptionId;
    public readonly float HoldProgress;

    public InteractionPromptSnapshot(
        bool hasTarget,
        string targetName,
        string subtext,
        Color accentColor,
        string keyDisplayName,
        IReadOnlyList<InteractionOptionSnapshot> options,
        string activeHoldOptionId,
        float holdProgress)
        : this(
            hasTarget,
            targetName,
            subtext,
            accentColor,
            new InputControlPrompt(keyDisplayName, $"<Keyboard>/{(string.IsNullOrEmpty(keyDisplayName) ? "f" : keyDisplayName.ToLowerInvariant())}", InputDeviceFamily.KeyboardMouse),
            options,
            activeHoldOptionId,
            holdProgress)
    {
    }

    public InteractionPromptSnapshot(
        bool hasTarget,
        string targetName,
        string subtext,
        Color accentColor,
        InputControlPrompt inputPrompt,
        IReadOnlyList<InteractionOptionSnapshot> options,
        string activeHoldOptionId,
        float holdProgress)
    {
        HasTarget = hasTarget;
        TargetName = targetName ?? string.Empty;
        Subtext = subtext ?? string.Empty;
        AccentColor = accentColor;
        InputPrompt = inputPrompt;
        KeyDisplayName = inputPrompt.DisplayName;
        Options = options ?? Array.Empty<InteractionOptionSnapshot>();
        ActiveHoldOptionId = activeHoldOptionId ?? string.Empty;
        HoldProgress = Mathf.Clamp01(holdProgress);
    }

    public bool ContentEquals(in InteractionPromptSnapshot other)
    {
        if (HasTarget != other.HasTarget) return false;
        if (!HasTarget) return true;

        if (!string.Equals(TargetName, other.TargetName, StringComparison.Ordinal)) return false;
        if (!string.Equals(Subtext, other.Subtext, StringComparison.Ordinal)) return false;
        if (AccentColor != other.AccentColor) return false;
        if (!InputPrompt.Equals(other.InputPrompt)) return false;
        if (!string.Equals(ActiveHoldOptionId, other.ActiveHoldOptionId, StringComparison.Ordinal)) return false;

        int count = Options?.Count ?? 0;
        int otherCount = other.Options?.Count ?? 0;
        if (count != otherCount) return false;

        for (int i = 0; i < count; i++)
        {
            if (!Options[i].Equals(other.Options[i]))
                return false;
        }

        return true;
    }
}

public static class InteractableHelpers
{
    public const string InteractableLayerName = "Interactable";

    public static void AssignInteractableLayer(GameObject target)
    {
        if (!target) return;
        int layer = LayerMask.NameToLayer(InteractableLayerName);
        if (layer >= 0)
            target.layer = layer;
    }

    /// <summary>
    /// Strips legacy hardcoded "[F] " / "[Hold F] " prefixes from existing serialized scene strings so
    /// dynamic key formatting never produces duplicate brackets like "[F] [F] Turn On".
    /// </summary>
    public static string StripLegacyKeyPrefix(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string trimmed = text.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] == '[')
        {
            int close = trimmed.IndexOf(']');
            if (close > 0 && close <= 10)
            {
                string inner = trimmed.Substring(1, close - 1).Trim();
                if (inner.Length == 1 || inner.StartsWith("Hold ", StringComparison.OrdinalIgnoreCase))
                    return trimmed.Substring(close + 1).TrimStart();
            }
        }

        return text;
    }
}
}
