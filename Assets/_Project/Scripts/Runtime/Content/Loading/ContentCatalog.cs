using System;
using System.Collections.Generic;
using Project.Definitions.Input;
using Project.Definitions.Levels;
using Project.Definitions.Loot;
using Project.Definitions.Weapons;
using UnityEngine;

namespace Project.Content
{
[CreateAssetMenu(fileName = "ContentCatalog", menuName = "Project/Content/Content Catalog")]
public class ContentCatalog : ScriptableObject
{
    public const string ResourcePath = "Core/ContentCatalog";

    [SerializeField] private LootRegistry _lootRegistry;
    [SerializeField] private WeaponRegistry _weaponRegistry;
    [SerializeField] private WeaponAttachmentRegistry _weaponAttachmentRegistry;
    [SerializeField] private InputGlyphLibrary _inputGlyphLibrary;
    [SerializeField] private List<LevelDefinition> _levels = new();

    public LootRegistry LootRegistry => _lootRegistry;
    public WeaponRegistry WeaponRegistry => _weaponRegistry;
    public WeaponAttachmentRegistry WeaponAttachmentRegistry => _weaponAttachmentRegistry;
    public InputGlyphLibrary InputGlyphLibrary => _inputGlyphLibrary;
    public IReadOnlyList<LevelDefinition> Levels => _levels;

    public LevelDefinition FindLevel(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName) || _levels == null)
            return null;

        for (int i = 0; i < _levels.Count; i++)
        {
            var level = _levels[i];
            if (level && string.Equals(level.SceneName, sceneName, StringComparison.OrdinalIgnoreCase))
                return level;
        }

        return null;
    }
}
}
