using System;
using Project.Definitions;
using UnityEngine;

namespace Project.Definitions.Weapons
{
public enum WeaponAttachmentSlot
{
    Magazine = 0,
    Muzzle = 1,
    Optic = 2,
    Underbarrel = 3,
    Stock = 4
}

[Serializable]
public struct WeaponStatModifier
{
    [SerializeField] private float _add;
    [SerializeField] private float _percent;

    public float Add => _add;
    public float Percent => _percent;
    public bool HasModifier => Mathf.Abs(_add) > 0.0001f || Mathf.Abs(_percent) > 0.0001f;

    public WeaponStatModifier(float add, float percent = 0)
    {
        _add = add;
        _percent = percent;
    }

    public string ToSummary(string statName, bool isInteger = true, bool lowerIsBetter = false)
    {
        if (!HasModifier) return null;
        var parts = new System.Text.StringBuilder();
        if (Mathf.Abs(_add) > 0.0001f)
        {
            var sign = _add > 0 ? "+" : "";
            parts.Append(isInteger ? $"{sign}{Mathf.RoundToInt(_add)}" : $"{sign}{_add:F2}");
        }
        if (Mathf.Abs(_percent) > 0.0001f)
        {
            var sign = _percent > 0 ? "+" : "";
            if (parts.Length > 0) parts.Append(" / ");
            parts.Append($"{sign}{Mathf.RoundToInt(_percent * 100f)}%");
        }
        return $"{statName}: {parts}";
    }
}

[CreateAssetMenu(fileName = "MOD_SLOT_NAME", menuName = "Weapons/Attachment Definition")]
public sealed class WeaponAttachmentDefinition : ScriptableObject, IRegistryItem
{
    [Header("Identity")]
    [SerializeField] private string _id;
    [SerializeField] private string _displayName;
    [SerializeField] private WeaponAttachmentSlot _slot;
    [SerializeField] private WeaponCategoryMask _compatibleCategories = WeaponCategoryMask.All;

    [Header("Core Stat Modifiers")]
    [SerializeField] private WeaponStatModifier _damage;
    [SerializeField] private WeaponStatModifier _magazineSize;
    [SerializeField] private WeaponStatModifier _reloadDuration;
    [SerializeField] private WeaponStatModifier _fireRate;
    [SerializeField] private WeaponStatModifier _range;

    [Header("Handling & Stealth Modifiers")]
    [Tooltip("Multiplier applied to weapon spread (e.g. 0.85 = 15% tighter spread).")]
    [Min(0.1f)] [SerializeField] private float _spreadMultiplier = 1f;
    [Tooltip("Multiplier applied to weapon camera recoil kick (e.g. 0.8 = 20% less kick).")]
    [Min(0.1f)] [SerializeField] private float _recoilMultiplier = 1f;
    [Tooltip("Multiplier applied to ADS transition speed (e.g. 1.2 = 20% faster ADS).")]
    [Min(0.1f)] [SerializeField] private float _adsSpeedMultiplier = 1f;
    [Tooltip("Multiplier applied to gunfire hearing radius (e.g. 0.23 drops 35m to ~8m).")]
    [Min(0.05f)] [SerializeField] private float _noiseRadiusMultiplier = 1f;
    [Tooltip("Marks shots as suppressed for stealth AI perception rules.")]
    [SerializeField] private bool _isSuppressed;

    [Header("Presentation Hooks (Optional)")]
    [SerializeField] private GameObject _attachmentPrefab;
    [SerializeField] private string _socketName;
    [SerializeField] private AudioClip _overrideFireAudio;
    [SerializeField] private bool _suppressMuzzleFlash;

    public string Id => _id;
    public string DisplayName => string.IsNullOrWhiteSpace(_displayName) ? name : _displayName;
    public WeaponAttachmentSlot Slot => _slot;
    public WeaponCategoryMask CompatibleCategories => _compatibleCategories;

    public WeaponStatModifier Damage => _damage;
    public WeaponStatModifier MagazineSize => _magazineSize;
    public WeaponStatModifier ReloadDuration => _reloadDuration;
    public WeaponStatModifier FireRate => _fireRate;
    public WeaponStatModifier Range => _range;

    public float SpreadMultiplier => SafeMultiplier(_spreadMultiplier, 0.1f);
    public float RecoilMultiplier => SafeMultiplier(_recoilMultiplier, 0.1f);
    public float AdsSpeedMultiplier => SafeMultiplier(_adsSpeedMultiplier, 0.1f);
    public float NoiseRadiusMultiplier => SafeMultiplier(_noiseRadiusMultiplier, 0.05f);
    public bool IsSuppressed => _isSuppressed;

    public GameObject AttachmentPrefab => _attachmentPrefab;
    public string SocketName => _socketName;
    public AudioClip OverrideFireAudio => _overrideFireAudio;
    public bool SuppressMuzzleFlash => _suppressMuzzleFlash;

    public bool IsCompatibleWith(WeaponCategory category)
    {
        return category.IsInMask(_compatibleCategories);
    }

    private static float SafeMultiplier(float value, float minimum)
        => float.IsFinite(value) && value > 0.0001f ? Mathf.Max(minimum, value) : 1f;

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (string.IsNullOrWhiteSpace(_id)) _id = name.ToLowerInvariant().Replace(" ", "_");
        _spreadMultiplier = SafeMultiplier(_spreadMultiplier, 0.1f);
        _recoilMultiplier = SafeMultiplier(_recoilMultiplier, 0.1f);
        _adsSpeedMultiplier = SafeMultiplier(_adsSpeedMultiplier, 0.1f);
        _noiseRadiusMultiplier = SafeMultiplier(_noiseRadiusMultiplier, 0.05f);
    }
#endif
}
}
