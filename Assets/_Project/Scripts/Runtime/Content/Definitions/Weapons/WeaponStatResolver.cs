using System;
using System.Collections.Generic;
using Project.Content;
using Project.Logging;
using UnityEngine;

namespace Project.Definitions.Weapons
{
public static class WeaponStatResolver
{
    public static WeaponResolvedStats Resolve(WeaponDefinition weapon, IReadOnlyList<string> attachmentIds = null)
        => Resolve(weapon, attachmentIds, out _, false);

    public static WeaponResolvedStats Resolve(WeaponDefinition weapon, IReadOnlyList<string> attachmentIds,
        out string[] canonicalIds)
        => Resolve(weapon, attachmentIds, out canonicalIds, false);

    public static WeaponResolvedStats Resolve(WeaponDefinition weapon, IReadOnlyList<string> attachmentIds,
        out string[] canonicalIds, bool strictValidation)
    {
        ValidateBaseStats(weapon);
        var compatible = BuildCompatibleLookup(weapon, strictValidation);
        var resolvedAttachments = new List<WeaponAttachmentDefinition>();

        if (attachmentIds != null)
        {
            for (int i = 0; i < attachmentIds.Count; i++)
            {
                var id = attachmentIds[i];
                if (string.IsNullOrWhiteSpace(id))
                {
                    if (strictValidation) throw new ArgumentException("Attachment IDs cannot be empty.");
                    continue;
                }

                if (!compatible.TryGetValue(id, out var attachment))
                {
                    var registry = GameContent.WeaponAttachmentRegistry;
                    if (registry != null && registry.TryGetById(id, out var lookedUp) &&
                        string.Equals(lookedUp.Id, id, StringComparison.OrdinalIgnoreCase) &&
                        weapon.IsAttachmentCompatible(lookedUp))
                    {
                        attachment = lookedUp;
                        compatible[id] = attachment;
                    }
                }

                if (!attachment)
                {
                    if (strictValidation)
                        throw new ArgumentException($"Attachment '{id}' is not compatible with weapon '{weapon.Id}'.");
                    AppLog.LogWarning(LogChannel.Combat, $"Attachment '{id}' is not compatible with weapon '{weapon.Id}'. Ignoring.", weapon);
                    continue;
                }

                resolvedAttachments.Add(attachment);
            }
        }

        return ResolveFromDefinitions(weapon, resolvedAttachments, out canonicalIds, strictValidation, enforceCompatibility: false);
    }

    public static WeaponResolvedStats Resolve(
        WeaponDefinition weapon,
        IReadOnlyList<WeaponAttachmentDefinition> attachments,
        out string[] canonicalIds,
        bool strictValidation = false,
        bool enforceCompatibility = true)
    {
        ValidateBaseStats(weapon);
        return ResolveFromDefinitions(weapon, attachments, out canonicalIds, strictValidation, enforceCompatibility);
    }

    private static WeaponResolvedStats ResolveFromDefinitions(
        WeaponDefinition weapon,
        IReadOnlyList<WeaponAttachmentDefinition> attachments,
        out string[] canonicalIds,
        bool strictValidation,
        bool enforceCompatibility)
    {
        var selected = new List<WeaponAttachmentDefinition>();
        var slots = new HashSet<WeaponAttachmentSlot>();

        if (attachments != null)
        {
            for (int i = 0; i < attachments.Count; i++)
            {
                var attachment = attachments[i];
                if (!attachment)
                {
                    if (strictValidation) throw new ArgumentException("Attachment entry cannot be null.");
                    continue;
                }

                if (enforceCompatibility && !weapon.IsAttachmentCompatible(attachment))
                {
                    if (strictValidation)
                        throw new ArgumentException($"Attachment '{attachment.Id}' is not compatible with weapon '{weapon.Id}'.");
                    AppLog.LogWarning(LogChannel.Combat, $"Attachment '{attachment.Id}' is not compatible with weapon '{weapon.Id}'. Ignoring.", weapon);
                    continue;
                }

                if (!Enum.IsDefined(typeof(WeaponAttachmentSlot), attachment.Slot))
                {
                    if (strictValidation)
                        throw new ArgumentException($"Attachment '{attachment.Id}' has an invalid slot.");
                    AppLog.LogWarning(LogChannel.Combat, $"Attachment '{attachment.Id}' has an invalid slot. Ignoring.", weapon);
                    continue;
                }

                if (!slots.Add(attachment.Slot))
                {
                    if (strictValidation)
                        throw new ArgumentException($"Only one attachment may occupy slot '{attachment.Slot}'.");
                    AppLog.LogWarning(LogChannel.Combat, $"Duplicate attachment for slot '{attachment.Slot}' on weapon '{weapon.Id}'. Ignoring.", weapon);
                    continue;
                }

                selected.Add(attachment);
            }
        }

        selected.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        canonicalIds = new string[selected.Count];
        for (int i = 0; i < selected.Count; i++)
            canonicalIds[i] = selected[i].Id;

        float spreadMultiplier = 1f;
        float recoilMultiplier = 1f;
        float adsSpeedMultiplier = 1f;
        float noiseRadiusMultiplier = 1f;
        bool isSuppressed = false;
        bool suppressMuzzleFlash = false;
        AudioClip overrideFireAudio = null;

        for (int i = 0; i < selected.Count; i++)
        {
            var mod = selected[i];
            spreadMultiplier *= mod.SpreadMultiplier;
            recoilMultiplier *= mod.RecoilMultiplier;
            adsSpeedMultiplier *= mod.AdsSpeedMultiplier;
            noiseRadiusMultiplier *= mod.NoiseRadiusMultiplier;
            isSuppressed |= mod.IsSuppressed;
            suppressMuzzleFlash |= mod.SuppressMuzzleFlash;
            if (!overrideFireAudio && mod.OverrideFireAudio)
                overrideFireAudio = mod.OverrideFireAudio;
        }

        spreadMultiplier = Mathf.Clamp(spreadMultiplier, 0.1f, 5f);
        recoilMultiplier = Mathf.Clamp(recoilMultiplier, 0.1f, 5f);
        adsSpeedMultiplier = Mathf.Clamp(adsSpeedMultiplier, 0.2f, 5f);
        noiseRadiusMultiplier = Mathf.Clamp(noiseRadiusMultiplier, 0.05f, 5f);

        float resolvedNoiseRadius = Mathf.Max(1f, weapon.BaseNoiseRadius * noiseRadiusMultiplier);
        var resolvedSpread = weapon.SpreadProfile.ScaleByMultiplier(spreadMultiplier);
        var resolvedRecoil = weapon.RecoilProfile.ScaleByMultiplier(recoilMultiplier);

        return new WeaponResolvedStats(
            damage: Round(ResolveValue(weapon.BaseDamage, selected, a => a.Damage, 0, int.MaxValue)),
            magazineSize: Round(ResolveValue(weapon.BaseMagazineSize, selected, a => a.MagazineSize, 1, int.MaxValue)),
            reloadDuration: (float)ResolveValue(weapon.BaseReloadDuration, selected, a => a.ReloadDuration, 0.01, float.MaxValue),
            reloadDurationEmpty: (float)ResolveValue(weapon.BaseReloadEmptyDuration, selected, a => a.ReloadDuration, 0.01, float.MaxValue),
            fireRate: Round(ResolveValue(weapon.BaseFireRate, selected, a => a.FireRate, 1, int.MaxValue)),
            range: (float)ResolveValue(weapon.BaseRange, selected, a => a.Range, 0.01, float.MaxValue),
            spread: resolvedSpread,
            recoil: resolvedRecoil,
            spreadMultiplier: spreadMultiplier,
            recoilMultiplier: recoilMultiplier,
            adsSpeedMultiplier: adsSpeedMultiplier,
            noiseRadius: resolvedNoiseRadius,
            isSuppressed: isSuppressed,
            suppressMuzzleFlash: suppressMuzzleFlash,
            overrideFireAudio: overrideFireAudio);
    }

    private static Dictionary<string, WeaponAttachmentDefinition> BuildCompatibleLookup(WeaponDefinition weapon, bool strictValidation)
    {
        var compatible = new Dictionary<string, WeaponAttachmentDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var attachment in weapon.CompatibleAttachments)
        {
            if (!attachment || string.IsNullOrWhiteSpace(attachment.Id))
            {
                if (strictValidation)
                    throw new ArgumentException($"Weapon '{weapon.Id}' has an empty compatible attachment.");
                AppLog.LogWarning(LogChannel.Combat, $"Weapon '{weapon.Id}' has an unassigned compatible attachment entry.", weapon);
                continue;
            }

            if (!weapon.IsAttachmentCompatible(attachment)) continue;

            if (!compatible.TryAdd(attachment.Id, attachment))
            {
                if (strictValidation)
                    throw new ArgumentException($"Weapon '{weapon.Id}' lists duplicate attachment ID '{attachment.Id}'.");
                AppLog.LogWarning(LogChannel.Combat, $"Weapon '{weapon.Id}' lists duplicate attachment ID '{attachment.Id}'.", weapon);
            }
        }

        return compatible;
    }

    private static double ResolveValue(double baseValue, List<WeaponAttachmentDefinition> attachments,
        Func<WeaponAttachmentDefinition, WeaponStatModifier> select, double minimum, double maximum)
    {
        double add = 0, percent = 0;
        foreach (var attachment in attachments)
        {
            var modifier = select(attachment);
            if (!float.IsFinite(modifier.Add) || !float.IsFinite(modifier.Percent))
                throw new ArgumentException($"Attachment '{attachment.Id}' has a nonfinite modifier.");
            add += modifier.Add;
            percent += modifier.Percent;
        }
        return Math.Clamp((baseValue + add) * (1 + percent), minimum, maximum);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static void ValidateBaseStats(WeaponDefinition weapon)
    {
        if (!weapon) throw new ArgumentNullException(nameof(weapon));
        if (string.IsNullOrWhiteSpace(weapon.Id) || weapon.BaseDamage < 0 || weapon.BaseMagazineSize < 1 ||
            weapon.BaseFireRate < 1 || !float.IsFinite(weapon.BaseReloadDuration) || weapon.BaseReloadDuration <= 0 ||
            !float.IsFinite(weapon.BaseReloadEmptyDuration) || weapon.BaseReloadEmptyDuration <= 0 ||
            !float.IsFinite(weapon.BaseRange) || weapon.BaseRange <= 0)
            throw new ArgumentException($"Weapon '{weapon.Id}' has invalid base stats.", nameof(weapon));
    }
}
}
