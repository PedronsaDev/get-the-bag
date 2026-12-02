using System;
using System.Collections.Generic;
using NaughtyAttributes;
using Project.Definitions;
using Project.Definitions.Items;
using UnityEngine;
using UnityEngine.Serialization;

namespace Project.Definitions.Weapons
{
[CreateAssetMenu(fileName = "WEAP_TYPE_NAME", menuName = "Weapons/Weapon Definition", order = 1)]
public class WeaponDefinition : ScriptableObject, IRegistryItem
{
    public const float DefaultNoiseRadius = 35f;

    [Header("Identity")]
    [SerializeField] private string _id;
    [SerializeField] private string _name;

    [Header("Weapon Data")]
    [SerializeField] private WeaponCategory _category = WeaponCategory.Pistol;

    [SerializeField] private int _baseMagazineSize = 15;
    [Min(0)] [SerializeField] private int _startingReserveAmmo = 90;
    [SerializeField] private float _baseReloadDuration = 1.5f;
    [Tooltip("Empty reload duration in seconds. Zero uses the normal base duration before attachment modifiers.")]
    [Min(0)] [SerializeField] private float _baseReloadEmptyDuration;
    [Tooltip("Seconds to put this weapon away when swapping to another one.")]
    [Min(0)] [SerializeField] private float _holsterDuration = 0.25f;
    [Tooltip("Seconds to bring this weapon up after swapping to it. Firing, reloading and aiming wait for it.")]
    [Min(0)] [SerializeField] private float _equipDuration = 0.35f;
    [SerializeField] private int _baseDamage = 25;
    [SerializeField] private WeaponFireMode _fireMode = WeaponFireMode.SemiAutomatic;
    [FormerlySerializedAs("_fireRate")]
    [Min(1)] [SerializeField] private int _baseFireRate = 450;
    [FormerlySerializedAs("_range")]
    [Min(0.01f)] [SerializeField] private float _baseRange = 100f;

    [ShowIf("_fireMode", WeaponFireMode.Burst)]
    [Min(1)] [SerializeField] private int _burstSize = 3;
    [ShowIf("_fireMode", WeaponFireMode.Burst)]
    [Min(0)] [SerializeField] private float _burstCooldown = 0.25f;

    [SerializeField] private LayerMask _hitMask = ~0;

    [Header("Acoustics")]
    [Tooltip("Base gunfire hearing radius in meters before muzzle mods.")]
    [Min(1f)] [SerializeField] private float _baseNoiseRadius = DefaultNoiseRadius;

    [Header("Gunplay Profiles")]
    [SerializeField] private WeaponSpreadProfile _spread = WeaponSpreadProfile.Default;
    [SerializeField] private WeaponRecoilProfile _recoil = WeaponRecoilProfile.Default;

    [Header("Attachment Compatibility Settings")]
    [SerializeField] private bool _autoMatchByCategory = true;
    [SerializeField] private WeaponAttachmentDefinition[] _additionalAttachments = Array.Empty<WeaponAttachmentDefinition>();
    [SerializeField] private WeaponAttachmentDefinition[] _excludedAttachments = Array.Empty<WeaponAttachmentDefinition>();

    [Header("Compatible Attachments (Cached / Serialized)")]
    [SerializeField] private WeaponAttachmentDefinition[] _compatibleAttachments = Array.Empty<WeaponAttachmentDefinition>();

    [Header("Visual References")]
    [SerializeField] private WeaponPresentationDefinition _presentationDefinition;
    [SerializeField] private GameObject _worldPrefab;
    [SerializeField] private GameObject _firstPersonPrefab;
    [Tooltip("New first-person path: shared arms plus this set's item model and clips. When set, First Person Prefab is ignored.")]
    [SerializeField] private ItemAnimationSet _firstPersonAnimation;

    public string Id => _id;
    public string Name => string.IsNullOrEmpty(_name) ? name : _name;

    public WeaponCategory Category => _category;
    public int BaseDamage => _baseDamage;
    public int BaseMagazineSize => _baseMagazineSize;
    public float BaseReloadDuration => _baseReloadDuration;
    public float BaseReloadEmptyDuration => _baseReloadEmptyDuration == 0 ? _baseReloadDuration : _baseReloadEmptyDuration;
    public float HolsterDuration => float.IsFinite(_holsterDuration) ? Mathf.Max(0f, _holsterDuration) : 0f;
    public float EquipDuration => float.IsFinite(_equipDuration) ? Mathf.Max(0f, _equipDuration) : 0f;
    public int BaseFireRate => _baseFireRate;
    public int StartingReserveAmmo => Mathf.Max(0, _startingReserveAmmo);
    public float BaseRange => _baseRange;
    public LayerMask HitMask => _hitMask;
    public WeaponFireMode FireMode => _fireMode;
    public int BurstSize => Mathf.Max(1, _burstSize);
    public float BurstCooldown => Mathf.Max(0, _burstCooldown);

    public float BaseNoiseRadius => float.IsFinite(_baseNoiseRadius) && _baseNoiseRadius > 0.01f
        ? _baseNoiseRadius
        : DefaultNoiseRadius;
    public WeaponSpreadProfile SpreadProfile => _spread.Sanitize();
    public WeaponRecoilProfile RecoilProfile => _recoil.Sanitize();

    public bool AutoMatchByCategory => _autoMatchByCategory;
    public IReadOnlyList<WeaponAttachmentDefinition> AdditionalAttachments => _additionalAttachments ?? Array.Empty<WeaponAttachmentDefinition>();
    public IReadOnlyList<WeaponAttachmentDefinition> ExcludedAttachments => _excludedAttachments ?? Array.Empty<WeaponAttachmentDefinition>();
    public IReadOnlyList<WeaponAttachmentDefinition> CompatibleAttachments => _compatibleAttachments ?? Array.Empty<WeaponAttachmentDefinition>();

    public WeaponPresentationDefinition PresentationDefinition => _presentationDefinition;
    public GameObject WorldPrefab => _worldPrefab;
    public GameObject FirstPersonPrefab => _firstPersonPrefab;
    public ItemAnimationSet FirstPersonAnimation => _firstPersonAnimation;

    public bool IsAttachmentCompatible(WeaponAttachmentDefinition attachment)
    {
        if (!attachment) return false;
        if (_excludedAttachments != null)
        {
            foreach (var t in _excludedAttachments)
            {
                if (t && string.Equals(t.Id, attachment.Id, StringComparison.OrdinalIgnoreCase)) return false;
            }
        }

        if (_autoMatchByCategory && attachment.IsCompatibleWith(_category))
            return true;

        if (_additionalAttachments != null)
        {
            foreach (var t in _additionalAttachments)
            {
                if (t && string.Equals(t.Id, attachment.Id, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }

        return false;
    }

#if UNITY_EDITOR
    public void SyncCompatibleAttachments(IEnumerable<WeaponAttachmentDefinition> allProjectAttachments)
    {
        var resolved = new List<WeaponAttachmentDefinition>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var excludedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_excludedAttachments != null)
        {
            foreach (var exc in _excludedAttachments)
            {
                if (exc && !string.IsNullOrEmpty(exc.Id)) excludedIds.Add(exc.Id);
            }
        }

        if (_autoMatchByCategory && allProjectAttachments != null)
        {
            foreach (var att in allProjectAttachments)
            {
                if (!att || string.IsNullOrEmpty(att.Id) || excludedIds.Contains(att.Id)) continue;
                if (att.IsCompatibleWith(_category) && seenIds.Add(att.Id))
                {
                    resolved.Add(att);
                }
            }
        }

        if (_additionalAttachments != null)
        {
            foreach (var add in _additionalAttachments)
            {
                if (!add || string.IsNullOrEmpty(add.Id) || excludedIds.Contains(add.Id)) continue;
                if (seenIds.Add(add.Id))
                {
                    resolved.Add(add);
                }
            }
        }

        resolved.Sort((a, b) =>
        {
            var slotCmp = a.Slot.CompareTo(b.Slot);
            return slotCmp != 0 ? slotCmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        _compatibleAttachments = resolved.ToArray();
        UnityEditor.EditorUtility.SetDirty(this);
    }

    private void OnValidate()
    {
        if (string.IsNullOrEmpty(_id))
        {
            _id = name.ToLowerInvariant().Replace(" ", "_");
        }

        _baseFireRate = Mathf.Max(1, _baseFireRate);
        _baseMagazineSize = Mathf.Max(1, _baseMagazineSize);
        _baseDamage = Mathf.Max(0, _baseDamage);
        _baseReloadDuration = Mathf.Max(0.01f, _baseReloadDuration);
        _baseReloadEmptyDuration = Mathf.Max(0, _baseReloadEmptyDuration);
        _baseRange = Mathf.Max(0.01f, _baseRange);
        _baseNoiseRadius = BaseNoiseRadius;
        _spread = _spread.Sanitize();
        _recoil = _recoil.Sanitize();
    }
#endif
}
}
