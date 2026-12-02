using System;
using System.Collections.Generic;
using Project.Definitions.Weapons;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project.Weapons.Editor
{
public static class WeaponEditorUtilities
{
    private static readonly Color NeutralDeltaColor = new(0.5f, 0.5f, 0.5f);
    private static readonly Color PositiveDeltaColor = new(0.35f, 0.75f, 0.35f);
    private static readonly Color NegativeDeltaColor = new(0.85f, 0.4f, 0.4f);

    public static List<WeaponAttachmentDefinition> FindAllProjectAttachments()
    {
        var list = new List<WeaponAttachmentDefinition>();
        var guids = AssetDatabase.FindAssets("t:WeaponAttachmentDefinition");
        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var asset = AssetDatabase.LoadAssetAtPath<WeaponAttachmentDefinition>(path);
            if (asset && !list.Contains(asset))
                list.Add(asset);
        }
        list.Sort((a, b) =>
        {
            var slotCmp = a.Slot.CompareTo(b.Slot);
            return slotCmp != 0 ? slotCmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });
        return list;
    }

    public static List<WeaponDefinition> FindAllProjectWeapons()
    {
        var list = new List<WeaponDefinition>();
        var guids = AssetDatabase.FindAssets("t:WeaponDefinition");
        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var asset = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(path);
            if (asset && !list.Contains(asset))
                list.Add(asset);
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    public static void SyncAllWeaponsInProject()
    {
        var attachments = FindAllProjectAttachments();
        var weapons = FindAllProjectWeapons();

        for (var i = 0; i < weapons.Count; i++)
        {
            var weapon = weapons[i];
            if (!weapon) continue;
            weapon.SyncCompatibleAttachments(attachments);
        }

        AssetDatabase.SaveAssets();
    }

    public static void AddSeparator(VisualElement root)
    {
        root.Add(new VisualElement
        {
            style =
            {
                height = 1,
                backgroundColor = new Color(0f, 0f, 0f, 0.15f),
                marginTop = 8,
                marginBottom = 8
            }
        });
    }

    internal static void FormatIntDelta(Label valueLabel, Label deltaLabel, int baseVal, int resolvedVal, bool lowerIsBetter, string suffix)
    {
        if (valueLabel == null || deltaLabel == null) return;
        valueLabel.text = $"{baseVal} -> {resolvedVal}{suffix}";
        int diff = resolvedVal - baseVal;
        if (diff == 0)
        {
            deltaLabel.text = "-";
            deltaLabel.style.color = NeutralDeltaColor;
            return;
        }

        bool isGood = lowerIsBetter ? diff < 0 : diff > 0;
        string sign = diff > 0 ? "+" : "";
        float pct = baseVal != 0 ? (float)diff / baseVal * 100f : 0f;
        deltaLabel.text = $"{sign}{diff} ({sign}{pct:F0}%)";
        deltaLabel.style.color = isGood ? PositiveDeltaColor : NegativeDeltaColor;
    }

    internal static void FormatFloatDelta(Label valueLabel, Label deltaLabel, float baseVal, float resolvedVal, bool lowerIsBetter, string suffix, string extraTag = "")
    {
        if (valueLabel == null || deltaLabel == null) return;
        valueLabel.text = $"{baseVal:F2}{suffix} -> {resolvedVal:F2}{suffix}{extraTag}";
        float diff = resolvedVal - baseVal;
        if (Mathf.Abs(diff) < 0.001f)
        {
            deltaLabel.text = string.IsNullOrEmpty(extraTag) ? "-" : extraTag.Trim();
            deltaLabel.style.color = NeutralDeltaColor;
            return;
        }

        bool isGood = lowerIsBetter ? diff < 0 : diff > 0;
        string sign = diff > 0 ? "+" : "";
        float pct = Mathf.Abs(baseVal) > 0.0001f ? diff / baseVal * 100f : 0f;
        deltaLabel.text = $"{sign}{diff:F2} ({sign}{pct:F0}%)";
        deltaLabel.style.color = isGood ? PositiveDeltaColor : NegativeDeltaColor;
    }
}

/// <summary>
/// Shared UI Toolkit stat comparison table used by both WeaponDefinitionEditor and WeaponAttachmentDefinitionEditor.
/// </summary>
internal sealed class WeaponStatPreviewTable
{
    public VisualElement Root { get; }

    private readonly Label _damageVal;
    private readonly Label _damageDelta;
    private readonly Label _magVal;
    private readonly Label _magDelta;
    private readonly Label _reloadVal;
    private readonly Label _reloadDelta;
    private readonly Label _fireRateVal;
    private readonly Label _fireRateDelta;
    private readonly Label _dpsVal;
    private readonly Label _dpsDelta;
    private readonly Label _rangeVal;
    private readonly Label _rangeDelta;
    private readonly Label _spreadVal;
    private readonly Label _spreadDelta;
    private readonly Label _recoilVal;
    private readonly Label _recoilDelta;
    private readonly Label _adsSpeedVal;
    private readonly Label _adsSpeedDelta;
    private readonly Label _noiseVal;
    private readonly Label _noiseDelta;

    public WeaponStatPreviewTable(string resolvedHeader)
    {
        Root = new VisualElement();
        Root.Add(CreateHeaderRow("Stat", resolvedHeader, "Delta"));
        Root.Add(CreateStatRow("Damage", out _damageVal, out _damageDelta));
        Root.Add(CreateStatRow("Magazine Size", out _magVal, out _magDelta));
        Root.Add(CreateStatRow("Reload Duration", out _reloadVal, out _reloadDelta));
        Root.Add(CreateStatRow("Fire Rate", out _fireRateVal, out _fireRateDelta));
        Root.Add(CreateStatRow("Effective DPS", out _dpsVal, out _dpsDelta));
        Root.Add(CreateStatRow("Effective Range", out _rangeVal, out _rangeDelta));
        Root.Add(CreateStatRow("Hip Spread", out _spreadVal, out _spreadDelta));
        Root.Add(CreateStatRow("Vertical Kick", out _recoilVal, out _recoilDelta));
        Root.Add(CreateStatRow("ADS Speed", out _adsSpeedVal, out _adsSpeedDelta));
        Root.Add(CreateStatRow("Noise Radius", out _noiseVal, out _noiseDelta));
    }

    public void SetError(string message)
    {
        if (_damageVal != null) _damageVal.text = $"Err: {message}";
    }

    public void Update(WeaponDefinition weapon, in WeaponResolvedStats resolved)
    {
        if (!weapon) return;

        WeaponEditorUtilities.FormatIntDelta(_damageVal, _damageDelta, weapon.BaseDamage, resolved.Damage, false, "");
        WeaponEditorUtilities.FormatIntDelta(_magVal, _magDelta, weapon.BaseMagazineSize, resolved.MagazineSize, false, " rds");
        WeaponEditorUtilities.FormatFloatDelta(_reloadVal, _reloadDelta, weapon.BaseReloadDuration, resolved.ReloadDuration, true, "s");
        WeaponEditorUtilities.FormatIntDelta(_fireRateVal, _fireRateDelta, weapon.BaseFireRate, resolved.FireRate, false, " RPM");

        float baseDps = weapon.BaseDamage * (weapon.BaseFireRate / 60f);
        float resolvedDps = resolved.Damage * (resolved.FireRate / 60f);
        WeaponEditorUtilities.FormatFloatDelta(_dpsVal, _dpsDelta, baseDps, resolvedDps, false, "");
        WeaponEditorUtilities.FormatFloatDelta(_rangeVal, _rangeDelta, weapon.BaseRange, resolved.Range, false, "m");

        WeaponSpreadProfile baseSpread = weapon.SpreadProfile;
        WeaponRecoilProfile baseRecoil = weapon.RecoilProfile;
        WeaponEditorUtilities.FormatFloatDelta(_spreadVal, _spreadDelta, baseSpread.HipBaseSpread, resolved.Spread.HipBaseSpread, true, "°");
        WeaponEditorUtilities.FormatFloatDelta(_recoilVal, _recoilDelta, baseRecoil.VerticalKick, resolved.Recoil.VerticalKick, true, "°");
        WeaponEditorUtilities.FormatFloatDelta(_adsSpeedVal, _adsSpeedDelta, 1f, resolved.AdsSpeedMultiplier, false, "x");

        string stealthTag = resolved.IsSuppressed ? " [Suppressed]" : "";
        WeaponEditorUtilities.FormatFloatDelta(_noiseVal, _noiseDelta, weapon.BaseNoiseRadius, resolved.NoiseRadius, true, "m", stealthTag);
    }

    private static VisualElement CreateHeaderRow(string col1, string col2, string col3)
    {
        var row = new VisualElement
        {
            style =
            {
                flexDirection = FlexDirection.Row,
                justifyContent = Justify.SpaceBetween,
                alignItems = Align.Center,
                paddingBottom = 3,
                marginBottom = 3,
                borderBottomWidth = 1,
                borderBottomColor = new Color(0f, 0f, 0f, 0.2f)
            }
        };

        row.Add(new Label(col1) { style = { width = 105, fontSize = 11, unityFontStyleAndWeight = FontStyle.Bold } });
        row.Add(new Label(col2) { style = { width = 135, fontSize = 11, unityFontStyleAndWeight = FontStyle.Bold } });
        row.Add(new Label(col3) { style = { flexGrow = 1, fontSize = 11, unityFontStyleAndWeight = FontStyle.Bold, unityTextAlign = TextAnchor.MiddleRight } });
        return row;
    }

    private static VisualElement CreateStatRow(string label, out Label valLabel, out Label deltaLabel)
    {
        var row = new VisualElement
        {
            style =
            {
                flexDirection = FlexDirection.Row,
                justifyContent = Justify.SpaceBetween,
                alignItems = Align.Center,
                paddingTop = 2,
                paddingBottom = 2
            }
        };

        var nameLbl = new Label(label) { style = { width = 105, fontSize = 11 } };
        valLabel = new Label("--") { style = { width = 135, fontSize = 11 } };
        deltaLabel = new Label("--") { style = { flexGrow = 1, fontSize = 11, unityTextAlign = TextAnchor.MiddleRight } };

        row.Add(nameLbl);
        row.Add(valLabel);
        row.Add(deltaLabel);
        return row;
    }
}
}
