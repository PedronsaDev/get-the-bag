using System;
using System.Collections.Generic;
using Project.Definitions.Weapons;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Project.Weapons.Editor
{
[CustomEditor(typeof(WeaponAttachmentDefinition))]
public class WeaponAttachmentDefinitionEditor : UnityEditor.Editor
{
    private WeaponAttachmentDefinition _targetAttachment;
    private WeaponDefinition _previewWeapon;

    private HelpBox _headerHelpBox;
    private HelpBox _previewCompatHelpBox;
    private WeaponStatPreviewTable _statTable;

    private void OnEnable()
    {
        _targetAttachment = (WeaponAttachmentDefinition)target;
        var allWeapons = WeaponEditorUtilities.FindAllProjectWeapons();
        if (allWeapons.Count > 0 && _previewWeapon == null)
        {
            for (var i = 0; i < allWeapons.Count; i++)
            {
                if (_targetAttachment.IsCompatibleWith(allWeapons[i].Category))
                {
                    _previewWeapon = allWeapons[i];
                    break;
                }
            }
            if (_previewWeapon == null) _previewWeapon = allWeapons[0];
        }
    }

    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        root.style.paddingTop = 4;
        root.style.paddingBottom = 8;

        _headerHelpBox = new HelpBox($"Slot: {_targetAttachment.Slot}  |  Categories: {_targetAttachment.CompatibleCategories}", HelpBoxMessageType.None);
        _headerHelpBox.style.marginBottom = 8;
        root.Add(_headerHelpBox);

        var prop = serializedObject.GetIterator();
        if (prop.NextVisible(true))
        {
            do
            {
                if (prop.name is "m_Script") continue;

                var field = new PropertyField(prop);
                field.Bind(serializedObject);

                field.RegisterValueChangeCallback(_ =>
                {
                    serializedObject.ApplyModifiedProperties();
                    _headerHelpBox.text = $"Slot: {_targetAttachment.Slot}  |  Categories: {_targetAttachment.CompatibleCategories}";
                    UpdatePreviewResults();
                });

                root.Add(field);
            }
            while (prop.NextVisible(false));
        }

        WeaponEditorUtilities.AddSeparator(root);

        var previewFoldout = new Foldout { text = "Preview on Weapon", value = true };
        previewFoldout.style.marginBottom = 6;

        var previewBox = new Box();
        previewBox.style.paddingLeft = 8;
        previewBox.style.paddingRight = 8;
        previewBox.style.paddingTop = 8;
        previewBox.style.paddingBottom = 8;
        previewBox.style.marginBottom = 6;

        var allWeapons = WeaponEditorUtilities.FindAllProjectWeapons();
        var weaponChoices = new List<string>();
        var weaponMap = new List<WeaponDefinition>();

        var selectedIndex = 0;
        for (var i = 0; i < allWeapons.Count; i++)
        {
            var w = allWeapons[i];
            weaponChoices.Add($"{w.Name} ({w.Category})");
            weaponMap.Add(w);
            if (w == _previewWeapon) selectedIndex = i;
        }

        if (weaponChoices.Count > 0)
        {
            var weaponDropdown = new PopupField<string>("Select Weapon", weaponChoices, selectedIndex);
            weaponDropdown.style.marginBottom = 6;
            weaponDropdown.RegisterValueChangedCallback(evt =>
            {
                var idx = weaponChoices.IndexOf(evt.newValue);
                if (idx >= 0 && idx < weaponMap.Count)
                {
                    _previewWeapon = weaponMap[idx];
                    UpdatePreviewResults();
                }
            });
            previewBox.Add(weaponDropdown);
        }

        _previewCompatHelpBox = new HelpBox("", HelpBoxMessageType.Info);
        _previewCompatHelpBox.style.marginBottom = 6;
        previewBox.Add(_previewCompatHelpBox);

        _statTable = new WeaponStatPreviewTable("With Mod");
        previewBox.Add(_statTable.Root);

        var syncAllBtn = new Button(WeaponEditorUtilities.SyncAllWeaponsInProject)
        {
            text = "Sync All Weapons in Project",
            tooltip = "Applies compatibility changes to all weapons across the project."
        };
        syncAllBtn.style.height = 24;
        syncAllBtn.style.marginTop = 6;
        previewBox.Add(syncAllBtn);

        previewFoldout.Add(previewBox);
        root.Add(previewFoldout);

        UpdatePreviewResults();

        return root;
    }

    private void UpdatePreviewResults()
    {
        if (!_previewWeapon || !_targetAttachment || _statTable == null) return;

        bool isCompat = _targetAttachment.IsCompatibleWith(_previewWeapon.Category);
        if (_previewCompatHelpBox != null)
        {
            _previewCompatHelpBox.text = isCompat
                ? $"Compatible with {_previewWeapon.Name} ({_previewWeapon.Category})"
                : $"Incompatible with {_previewWeapon.Name} ({_previewWeapon.Category} is not in allowed mask)";
            _previewCompatHelpBox.messageType = isCompat ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning;
        }

        try
        {
            // Preview uses the exact same WeaponStatResolver pipeline as runtime (with compatibility bypassed for previewing).
            var resolved = WeaponStatResolver.Resolve(
                _previewWeapon,
                new[] { _targetAttachment },
                out _,
                strictValidation: false,
                enforceCompatibility: false);
            _statTable.Update(_previewWeapon, in resolved);
        }
        catch (Exception ex)
        {
            _statTable.SetError(ex.Message);
        }
    }
}
}
