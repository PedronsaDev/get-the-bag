using System;

namespace Project.Core.Input
{
public enum InputDeviceFamily : byte
{
    KeyboardMouse = 0,
    Xbox = 1,
    PlayStation = 2
}

/// <summary>
/// Live snapshot of an input action's active binding: control path (for Sprite glyph lookup),
/// device family (Keyboard/Mouse, Xbox, PlayStation), and human-readable fallback display label.
/// </summary>
public readonly struct InputControlPrompt : IEquatable<InputControlPrompt>
{
    public static readonly InputControlPrompt DefaultInteract = new("F", "<Keyboard>/f", InputDeviceFamily.KeyboardMouse);

    public readonly string DisplayName;
    public readonly string ControlPath;
    public readonly InputDeviceFamily DeviceFamily;

    public InputControlPrompt(string displayName, string controlPath, InputDeviceFamily deviceFamily)
    {
        DisplayName = string.IsNullOrEmpty(displayName) ? "F" : displayName;
        ControlPath = controlPath ?? string.Empty;
        DeviceFamily = deviceFamily;
    }

    public bool Equals(InputControlPrompt other) =>
        DeviceFamily == other.DeviceFamily &&
        string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal) &&
        string.Equals(ControlPath, other.ControlPath, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object obj) => obj is InputControlPrompt other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(DisplayName, ControlPath?.ToLowerInvariant(), DeviceFamily);
}
}
