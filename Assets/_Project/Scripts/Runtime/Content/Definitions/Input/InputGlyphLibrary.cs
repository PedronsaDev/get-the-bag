using System;
using System.Collections.Generic;
using Project.Core.Input;
using UnityEngine;

namespace Project.Definitions.Input
{
[Serializable]
public struct InputGlyphEntry
{
    [Tooltip("Unity Input System control path, e.g. '<Keyboard>/f', '<Mouse>/leftButton', '<Gamepad>/buttonNorth'.")]
    public string ControlPath;
    public InputDeviceFamily DeviceFamily;
    public Sprite Sprite;
    public Sprite OutlineSprite;
}

/// <summary>
/// Central ScriptableObject registry mapping Unity Input System control paths and device families
/// (Keyboard &amp; Mouse, Xbox, PlayStation) to dedicated UI Sprites.
/// </summary>
[CreateAssetMenu(fileName = "InputGlyphLibrary", menuName = "Project/Content/Input Glyph Library")]
public class InputGlyphLibrary : ScriptableObject
{
    [SerializeField] private List<InputGlyphEntry> _entries = new();

    private Dictionary<(InputDeviceFamily, string), InputGlyphEntry> _lookup;

    public IReadOnlyList<InputGlyphEntry> Entries => _entries;

    public void InitializeLookup()
    {
        _lookup ??= new Dictionary<(InputDeviceFamily, string), InputGlyphEntry>(_entries.Count);
        _lookup.Clear();

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            string normalized = NormalizeControlPath(entry.ControlPath);
            if (string.IsNullOrEmpty(normalized))
                continue;

            _lookup[(entry.DeviceFamily, normalized)] = entry;
        }
    }

    public bool TryGetSprite(in InputControlPrompt prompt, out Sprite sprite, bool preferOutline = false) =>
        TryGetSprite(prompt.ControlPath, prompt.DeviceFamily, out sprite, preferOutline);

    public bool TryGetSprite(
        string controlPath,
        InputDeviceFamily deviceFamily,
        out Sprite sprite,
        bool preferOutline = false)
    {
        sprite = null;
        string normalized = NormalizeControlPath(controlPath);
        if (string.IsNullOrEmpty(normalized))
            return false;

        if (_lookup == null || (_lookup.Count == 0 && _entries.Count > 0))
            InitializeLookup();

        if (TryResolveExact(deviceFamily, normalized, preferOutline, out sprite))
            return true;

        // Fall back between PlayStation and Xbox gamepad families if a niche binding only exists in one.
        if (deviceFamily == InputDeviceFamily.PlayStation &&
            TryResolveExact(InputDeviceFamily.Xbox, normalized, preferOutline, out sprite))
            return true;

        if (deviceFamily == InputDeviceFamily.Xbox &&
            TryResolveExact(InputDeviceFamily.PlayStation, normalized, preferOutline, out sprite))
            return true;

        return false;
    }

    private bool TryResolveExact(
        InputDeviceFamily family,
        string normalizedPath,
        bool preferOutline,
        out Sprite sprite)
    {
        if (_lookup != null && _lookup.TryGetValue((family, normalizedPath), out var entry))
        {
            sprite = preferOutline && entry.OutlineSprite ? entry.OutlineSprite : (entry.Sprite ? entry.Sprite : entry.OutlineSprite);
            return sprite != null;
        }

        sprite = null;
        return false;
    }

    public static string NormalizeControlPath(string controlPath)
    {
        if (string.IsNullOrEmpty(controlPath))
            return string.Empty;

        string normalized = controlPath.Trim().ToLowerInvariant();

        // Normalize common Unity Input System aliases so binding variations resolve consistently.
        return normalized switch
        {
            "<keyboard>/ctrl" => "<keyboard>/leftctrl",
            "<keyboard>/shift" => "<keyboard>/leftshift",
            "<keyboard>/alt" => "<keyboard>/leftalt",
            "<keyboard>/return" => "<keyboard>/enter",
            _ => normalized
        };
    }

#if UNITY_EDITOR
    public void SetEntries(List<InputGlyphEntry> entries)
    {
        _entries = entries ?? new List<InputGlyphEntry>();
        InitializeLookup();
    }
#endif
}
}
