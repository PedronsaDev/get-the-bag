using System;
using System.Collections.Generic;
using UnityEngine;

namespace Project.UI.Combat
{
/// <summary>
/// A complete crosshair design as data: which parts it has, how it looks and how it reacts to spread and aiming.
/// Create assets from Create > UI > Crosshair Style. Editing one in play mode rebuilds the live crosshair.
/// </summary>
[CreateAssetMenu(menuName = "UI/Crosshair Style", fileName = "CROSS_New")]
public sealed class CrosshairStyle : ScriptableObject
{
    [Header("Parts")]
    [SerializeField] private List<CrosshairPart> _parts = new();

    [Header("Look")]
    [SerializeField] private Color _color = Color.white;
    [SerializeField, Range(0f, 1f)] private float _opacity = 1f;
    [SerializeField, Min(0.1f)] private float _scale = 1f;
    [Tooltip("Dark border around every part in canvas pixels. 0 turns it off.")]
    [SerializeField, Min(0f)] private float _outlineThickness;
    [SerializeField] private Color _outlineColor = new(0f, 0f, 0f, 0.8f);

    [Header("Spread")]
    [Tooltip("Scales how far the weapon spread pushes parts out. 1 matches where bullets can land.")]
    [SerializeField, Min(0f)] private float _spreadResponse = 1f;
    [SerializeField, Min(0f)] private float _maxExtraGap = 70f;
    [SerializeField, Min(0.1f)] private float _expandSpeed = 30f;
    [SerializeField, Min(0.1f)] private float _contractSpeed = 12f;

    [Header("Shot Pulse")]
    [Tooltip("Extra outward kick per shot, in canvas pixels.")]
    [SerializeField, Min(0f)] private float _shotPulse;
    [SerializeField, Min(0.1f)] private float _pulseRecovery = 18f;

    [Header("Aiming")]
    [Tooltip("Opacity while aiming down sights. 0 hides the crosshair, 1 keeps it.")]
    [SerializeField, Range(0f, 1f)] private float _adsOpacity;

    public event Action Changed;

    public IReadOnlyList<CrosshairPart> Parts => _parts;
    public Color Color => _color;
    public float Opacity => _opacity;
    public float Scale => _scale;
    public float OutlineThickness => _outlineThickness;
    public Color OutlineColor => _outlineColor;
    public float SpreadResponse => _spreadResponse;
    public float MaxExtraGap => _maxExtraGap;
    public float ExpandSpeed => _expandSpeed;
    public float ContractSpeed => _contractSpeed;
    public float ShotPulse => _shotPulse;
    public float PulseRecovery => _pulseRecovery;
    public float AdsOpacity => _adsOpacity;

    // The classic four-line cross, used when no style is assigned.
    public static CrosshairStyle CreateFallback()
    {
        var style = CreateInstance<CrosshairStyle>();
        style.hideFlags = HideFlags.DontSave;
        style._parts.Add(CrosshairPart.CreateCross(gap: 5f, length: 10f, thickness: 3f));
        return style;
    }

    private void OnValidate()
    {
        Changed?.Invoke();
    }
}
}
