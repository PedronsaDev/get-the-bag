using System.Collections.Generic;
using System.Linq;
using Project.Definitions.Loot;
using Project.Loot.Spawning;
using Project.Match;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project.Loot.Editor
{
[CustomEditor(typeof(LootSpawnDirector))]
internal class LootSpawnDirectorEditor : UnityEditor.Editor
{
    private int _runs = 500;
    private string _report;

    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);

        var levelHeader = new Label("Level loot");
        levelHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
        levelHeader.style.marginTop = 10;
        levelHeader.style.marginBottom = 4;
        root.Add(levelHeader);

        var countsLabel = new Label();
        var modifiersLabel = new Label();
        root.Add(countsLabel);
        root.Add(modifiersLabel);

        var openPlacerBtn = new Button(() => EditorApplication.ExecuteMenuItem("Tools/Loot/Loot Placer"))
        {
            text = "Open Loot Placer"
        };
        openPlacerBtn.style.marginTop = 6;
        root.Add(openPlacerBtn);

        var selectRow = new VisualElement();
        selectRow.style.flexDirection = FlexDirection.Row;
        selectRow.style.marginTop = 2;

        var selectAllBtn = new Button(() =>
        {
            var points = new List<LootSpawnPoint>();
            var groups = new List<LootSpawnGroup>();
            LootSpawnPlanner.FindInScene(points, groups);
            Selection.objects = points.Select(p => (UnityEngine.Object)p.gameObject).ToArray();
        }) { text = "Select All Spawn Points" };
        selectAllBtn.style.flexGrow = 1;
        selectRow.Add(selectAllBtn);

        var selectEmptyBtn = new Button(() =>
        {
            var points = new List<LootSpawnPoint>();
            var groups = new List<LootSpawnGroup>();
            LootSpawnPlanner.FindInScene(points, groups);
            Selection.objects = points
                .Where(p => !p.Tables.Any(t => t.HasEntries))
                .Select(p => (UnityEngine.Object)p.gameObject)
                .ToArray();
        }) { text = "Points Without Loot" };
        selectEmptyBtn.style.flexGrow = 1;
        selectRow.Add(selectEmptyBtn);

        root.Add(selectRow);

        var simHeader = new Label("Simulate (random seed each run, uses the modifiers above)");
        simHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
        simHeader.style.fontSize = 11;
        simHeader.style.marginTop = 10;
        simHeader.style.marginBottom = 4;
        root.Add(simHeader);

        var reportBox = new HelpBox(string.Empty, HelpBoxMessageType.None);
        reportBox.style.marginTop = 4;
        reportBox.style.display = string.IsNullOrEmpty(_report) ? DisplayStyle.None : DisplayStyle.Flex;
        if (!string.IsNullOrEmpty(_report))
            reportBox.text = _report;

        var simRow = new VisualElement();
        simRow.style.flexDirection = FlexDirection.Row;
        simRow.style.alignItems = Align.Center;

        var runsField = new IntegerField("Runs") { value = _runs };
        runsField.style.flexGrow = 1;
        runsField.RegisterValueChangedCallback(evt =>
        {
            _runs = Mathf.Clamp(evt.newValue, 1, 100000);
            runsField.SetValueWithoutNotify(_runs);
        });
        simRow.Add(runsField);

        var simulateBtn = new Button(() =>
        {
            if (!target) return;
            var director = (LootSpawnDirector)target;
            var points = new List<LootSpawnPoint>();
            var groups = new List<LootSpawnGroup>();
            LootSpawnPlanner.FindInScene(points, groups);
            _report = Simulate(points, groups, director.EffectiveModifiers, _runs);
            reportBox.text = _report;
            reportBox.style.display = DisplayStyle.Flex;
        }) { text = "Simulate" };
        simulateBtn.style.width = 90;
        simRow.Add(simulateBtn);

        root.Add(simRow);
        root.Add(reportBox);

        void RefreshSummary()
        {
            if (!target) return;
            var director = (LootSpawnDirector)target;
            var points = new List<LootSpawnPoint>();
            var groups = new List<LootSpawnGroup>();
            LootSpawnPlanner.FindInScene(points, groups);
            countsLabel.text = $"Spawn points / groups:  {points.Count} / {groups.Count}";
            modifiersLabel.text = $"Modifiers now:  {director.EffectiveModifiers}";
        }

        root.TrackSerializedObjectValue(serializedObject, _ => RefreshSummary());
        root.RegisterCallback<AttachToPanelEvent>(_ => EditorApplication.hierarchyChanged += RefreshSummary);
        root.RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.hierarchyChanged -= RefreshSummary);

        RefreshSummary();
        return root;
    }

    private static string Simulate(List<LootSpawnPoint> points, List<LootSpawnGroup> groups, LootRollModifiers mods, int runs)
    {
        var plan = new List<PlannedLoot>();
        var rng = new System.Random();
        var perRarity = new Dictionary<LootRarity, int>();
        long totalItems = 0, totalValue = 0;
        int minValue = int.MaxValue, maxValue = 0;

        for (int run = 0; run < runs; run++)
        {
            LootSpawnPlanner.Plan(points, groups, new System.Random(rng.Next()), mods, plan);
            int value = 0;
            foreach (var item in plan)
            {
                value += item.Loot.BaseValue;
                perRarity.TryGetValue(item.Loot.Rarity, out int c);
                perRarity[item.Loot.Rarity] = c + 1;
            }

            totalItems += plan.Count;
            totalValue += value;
            minValue = Mathf.Min(minValue, value);
            maxValue = Mathf.Max(maxValue, value);
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{runs} runs with {mods}");
        sb.AppendLine($"Items per run: {(double)totalItems / runs:0.0}");
        sb.AppendLine($"Value per run: avg ${(double)totalValue / runs:N0}, min ${minValue:N0}, max ${maxValue:N0}");
        foreach (var pair in perRarity.OrderBy(p => p.Key))
            sb.AppendLine($"  {pair.Key}: {(double)pair.Value / runs:0.00} per run");
        return sb.ToString().TrimEnd();
    }
}
}
