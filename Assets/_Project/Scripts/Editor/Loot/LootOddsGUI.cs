using System;
using System.Collections.Generic;
using Project.Definitions.Loot;
using Project.Loot.Spawning;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project.Loot.Editor
{
internal static class LootOddsGUI
{
    private const string QualityKey = "Loot.PreviewQuality";
    private const string QuantityKey = "Loot.PreviewQuantity";
    private static readonly List<KeyValuePair<LootDefinition, float>> Odds = new();

    /// <summary>Preview modifiers shared by all loot inspectors (editor only, not saved in the scene).</summary>
    public static LootRollModifiers PreviewModifiers => new()
    {
        QuantityMultiplier = SessionState.GetFloat(QuantityKey, 1f),
        QualityBias = SessionState.GetFloat(QualityKey, 0f)
    };

    public static VisualElement CreatePreviewSliders(Action onChanged)
    {
        var box = new VisualElement();
        box.style.marginTop = 4;
        box.style.marginBottom = 6;

        var header = new Label("Preview modifiers (inspector only)");
        header.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.style.fontSize = 11;
        header.style.marginBottom = 2;
        box.Add(header);

        var quantitySlider = new Slider("Quantity", 0f, 3f)
        {
            value = SessionState.GetFloat(QuantityKey, 1f),
            showInputField = true
        };
        quantitySlider.RegisterValueChangedCallback(evt =>
        {
            SessionState.SetFloat(QuantityKey, evt.newValue);
            onChanged?.Invoke();
        });
        box.Add(quantitySlider);

        var qualitySlider = new Slider("Quality", -3f, 3f)
        {
            value = SessionState.GetFloat(QualityKey, 0f),
            showInputField = true
        };
        qualitySlider.RegisterValueChangedCallback(evt =>
        {
            SessionState.SetFloat(QualityKey, evt.newValue);
            onChanged?.Invoke();
        });
        box.Add(qualitySlider);

        return box;
    }

    public static float PopulateOdds(VisualElement container, IReadOnlyList<LootTable> tables, LootRollModifiers mods)
    {
        container.Clear();

        LootTable.GetOdds(tables, mods, Odds);
        if (Odds.Count == 0)
        {
            container.Add(new HelpBox(
                "Nothing can be picked: add entries with loot and a weight above 0.",
                HelpBoxMessageType.Warning));
            return 0f;
        }

        float expected = 0f;
        foreach (var pair in Odds)
        {
            var loot = pair.Key;
            expected += pair.Value * loot.BaseValue;

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 2;

            var swatch = new VisualElement();
            swatch.style.width = 10;
            swatch.style.height = 10;
            swatch.style.marginRight = 6;
            swatch.style.flexShrink = 0;
            swatch.style.backgroundColor = LootGizmoColors.For(loot.Rarity);
            row.Add(swatch);

            var nameLabel = new Label(loot.Name);
            nameLabel.style.flexGrow = 1;
            nameLabel.style.flexBasis = Length.Percent(45);
            nameLabel.style.overflow = Overflow.Hidden;
            row.Add(nameLabel);

            var rarityLabel = new Label(loot.Rarity.ToString());
            rarityLabel.style.flexBasis = Length.Percent(22);
            rarityLabel.style.fontSize = 10;
            rarityLabel.style.color = new Color(0.7f, 0.7f, 0.7f);
            row.Add(rarityLabel);

            var chanceLabel = new Label(pair.Value.ToString("P1"));
            chanceLabel.style.flexBasis = Length.Percent(16);
            chanceLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            row.Add(chanceLabel);

            var valueLabel = new Label($"${loot.BaseValue:N0}");
            valueLabel.style.flexBasis = Length.Percent(17);
            valueLabel.style.fontSize = 10;
            valueLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            row.Add(valueLabel);

            container.Add(row);
        }

        var summaryRow = CreateKeyValueRow("Average value per pick", $"${expected:N0}", bold: true);
        summaryRow.style.marginTop = 4;
        container.Add(summaryRow);

        return expected;
    }

    public static VisualElement CreateKeyValueRow(string key, string value, bool bold = false)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.justifyContent = Justify.SpaceBetween;
        row.style.marginTop = 2;

        var keyLabel = new Label(key);
        var valueLabel = new Label(value);
        if (bold)
        {
            keyLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            valueLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        }

        row.Add(keyLabel);
        row.Add(valueLabel);
        return row;
    }
}

[CustomEditor(typeof(LootPool))]
internal class LootPoolEditor : UnityEditor.Editor
{
    private readonly List<LootTable> _tables = new(1);

    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);

        var header = new Label("Odds");
        header.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.style.marginTop = 10;
        root.Add(header);

        var oddsContainer = new VisualElement();
        void Refresh()
        {
            if (!target) return;
            _tables.Clear();
            _tables.Add(((LootPool)target).Table);
            LootOddsGUI.PopulateOdds(oddsContainer, _tables, LootOddsGUI.PreviewModifiers);
        }

        root.Add(LootOddsGUI.CreatePreviewSliders(Refresh));
        root.Add(oddsContainer);
        root.TrackSerializedObjectValue(serializedObject, _ => Refresh());

        Refresh();
        return root;
    }
}

[CustomEditor(typeof(LootSpawnPoint)), CanEditMultipleObjects]
internal class LootSpawnPointEditor : UnityEditor.Editor
{
    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);

        if (targets.Length > 1)
            return root;

        var header = new Label("Odds");
        header.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.style.marginTop = 10;
        root.Add(header);

        var dynamicSection = new VisualElement();
        void Refresh()
        {
            dynamicSection.Clear();
            if (!target) return;

            var point = (LootSpawnPoint)target;
            var mods = LootOddsGUI.PreviewModifiers;
            var group = point.GetComponentInParent<LootSpawnGroup>();

            if (group)
            {
                dynamicSection.Add(new HelpBox(
                    $"Controlled by group '{group.name}': only spawns if the group picks it.",
                    HelpBoxMessageType.Info));
            }
            else
            {
                dynamicSection.Add(LootOddsGUI.CreateKeyValueRow("Spawn chance", point.EffectiveChance(mods).ToString("P0")));
            }

            var oddsList = new VisualElement();
            oddsList.style.marginTop = 4;
            float perPick = LootOddsGUI.PopulateOdds(oddsList, point.Tables, mods);
            dynamicSection.Add(oddsList);

            if (!group)
            {
                dynamicSection.Add(LootOddsGUI.CreateKeyValueRow(
                    "Average value of this point",
                    $"${perPick * point.EffectiveChance(mods):N0}"));
            }
        }

        root.Add(LootOddsGUI.CreatePreviewSliders(Refresh));
        root.Add(dynamicSection);
        root.TrackSerializedObjectValue(serializedObject, _ => Refresh());

        Refresh();
        return root;
    }
}
}
