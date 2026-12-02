using System;
using System.Collections.Generic;
using Project.Definitions.Weapons;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Project.Weapons.Editor
{
[CustomEditor(typeof(WeaponDefinition))]
public class WeaponDefinitionEditor : UnityEditor.Editor
{
    private WeaponDefinition _targetWeapon;
    private readonly Dictionary<WeaponAttachmentSlot, WeaponAttachmentDefinition> _selectedSimAttachments = new();

    private HelpBox _compatHelpBox;
    private WeaponStatPreviewTable _statTable;

    private void OnEnable()
    {
        _targetWeapon = (WeaponDefinition)target;
        _selectedSimAttachments.Clear();
        foreach (WeaponAttachmentSlot slot in Enum.GetValues(typeof(WeaponAttachmentSlot)))
            _selectedSimAttachments[slot] = null;
    }

    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        root.style.paddingTop = 4;
        root.style.paddingBottom = 8;

        var headerBox = new HelpBox($"Category: {_targetWeapon.Category}  |  ID: {_targetWeapon.Id}", HelpBoxMessageType.None);
        headerBox.style.marginBottom = 8;
        root.Add(headerBox);

        var prop = serializedObject.GetIterator();
        if (prop.NextVisible(true))
        {
            do
            {
                if (prop.name is "m_Script") continue;

                var field = new PropertyField(prop);
                field.Bind(serializedObject);

                if (prop.name is "_baseDamage" or "_baseMagazineSize" or "_baseReloadDuration" or "_baseFireRate"
                    or "_baseRange" or "_baseNoiseRadius" or "_spread" or "_recoil" or "_category")
                {
                    field.RegisterValueChangeCallback(_ =>
                    {
                        serializedObject.ApplyModifiedProperties();
                        RefreshCompatibilitySummary();
                        UpdateSimulationResults();
                    });
                }

                root.Add(field);
            }
            while (prop.NextVisible(false));
        }

        WeaponEditorUtilities.AddSeparator(root);

        var compatFoldout = new Foldout { text = "Attachment Compatibility Management", value = false };
        compatFoldout.style.marginBottom = 6;

        _compatHelpBox = new HelpBox("", HelpBoxMessageType.Info);
        _compatHelpBox.style.marginBottom = 6;
        compatFoldout.Add(_compatHelpBox);

        var syncButton = new Button(OnSyncButtonClicked)
        {
            text = "Sync Attachments with Project",
            tooltip = "Scans all attachments and updates this weapon based on category rules and overrides."
        };
        syncButton.style.height = 24;
        syncButton.style.marginBottom = 6;
        compatFoldout.Add(syncButton);

        root.Add(compatFoldout);

        WeaponEditorUtilities.AddSeparator(root);

        var simFoldout = new Foldout { text = "Live Stat Simulator (Loadout Preview)", value = true };
        simFoldout.style.marginBottom = 6;

        var simBox = new Box();
        simBox.style.paddingLeft = 8;
        simBox.style.paddingRight = 8;
        simBox.style.paddingTop = 8;
        simBox.style.paddingBottom = 8;
        simBox.style.marginBottom = 6;

        var slotSelectorsContainer = new VisualElement { style = { marginBottom = 8 } };
        BuildSlotSelectors(slotSelectorsContainer);
        simBox.Add(slotSelectorsContainer);

        _statTable = new WeaponStatPreviewTable("Resolved");
        simBox.Add(_statTable.Root);

        simFoldout.Add(simBox);
        root.Add(simFoldout);

        RefreshCompatibilitySummary();
        UpdateSimulationResults();

        return root;
    }

    private void BuildSlotSelectors(VisualElement container)
    {
        container.Clear();
        var allAttachments = _targetWeapon.CompatibleAttachments;
        var attachmentsBySlot = new Dictionary<WeaponAttachmentSlot, List<WeaponAttachmentDefinition>>();

        foreach (WeaponAttachmentSlot slot in Enum.GetValues(typeof(WeaponAttachmentSlot)))
            attachmentsBySlot[slot] = new List<WeaponAttachmentDefinition>();

        for (var i = 0; i < allAttachments.Count; i++)
        {
            var att = allAttachments[i];
            if (att && attachmentsBySlot.TryGetValue(att.Slot, out var list))
                list.Add(att);
        }

        foreach (WeaponAttachmentSlot slot in Enum.GetValues(typeof(WeaponAttachmentSlot)))
        {
            var available = attachmentsBySlot[slot];
            var choices = new List<string> { "(None)" };
            var listRef = new List<WeaponAttachmentDefinition> { null };

            for (var i = 0; i < available.Count; i++)
            {
                var att = available[i];
                choices.Add(att.DisplayName);
                listRef.Add(att);
            }

            var dropdown = new PopupField<string>(slot.ToString(), choices, 0);
            dropdown.style.marginBottom = 2;
            var currentSlot = slot;
            dropdown.RegisterValueChangedCallback(evt =>
            {
                var index = choices.IndexOf(evt.newValue);
                _selectedSimAttachments[currentSlot] = index >= 0 && index < listRef.Count ? listRef[index] : null;
                UpdateSimulationResults();
            });

            container.Add(dropdown);
        }
    }

    private void UpdateSimulationResults()
    {
        if (!_targetWeapon || _statTable == null) return;

        var selected = new List<WeaponAttachmentDefinition>();
        foreach (var kvp in _selectedSimAttachments)
        {
            if (kvp.Value) selected.Add(kvp.Value);
        }

        try
        {
            var resolved = WeaponStatResolver.Resolve(_targetWeapon, selected, out _, strictValidation: false, enforceCompatibility: true);
            _statTable.Update(_targetWeapon, in resolved);
        }
        catch (Exception ex)
        {
            _statTable.SetError(ex.Message);
        }
    }

    private void RefreshCompatibilitySummary()
    {
        if (_compatHelpBox == null || _targetWeapon == null) return;
        var count = _targetWeapon.CompatibleAttachments.Count;
        _compatHelpBox.text = $"Auto-Match By Category: {(_targetWeapon.AutoMatchByCategory ? "Enabled" : "Disabled")}\nTotal Compatible Attachments: {count}";
    }

    private void OnSyncButtonClicked()
    {
        var all = WeaponEditorUtilities.FindAllProjectAttachments();
        _targetWeapon.SyncCompatibleAttachments(all);
        RefreshCompatibilitySummary();
        UpdateSimulationResults();
    }
}
}
