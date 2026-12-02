using System;
using System.Collections.Generic;
using Project.Definitions.Input;
using Project.Definitions.Levels;
using Project.Definitions.Loot;
using Project.Definitions.Weapons;
using Project.Logging;
using UnityEngine;

namespace Project.Content
{
public static class GameContent
{
    private static ContentCatalog _catalog;
    private static bool _initialized;

    public static bool IsLoaded
    {
        get
        {
            if (!_initialized) Initialize();
            return _initialized && _catalog;
        }
    }

    public static LootRegistry LootRegistry
    {
        get
        {
            if (!_initialized) Initialize();
            return _catalog ? _catalog.LootRegistry : null;
        }
    }

    public static WeaponRegistry WeaponRegistry
    {
        get
        {
            if (!_initialized) Initialize();
            return _catalog ? _catalog.WeaponRegistry : null;
        }
    }

    public static WeaponAttachmentRegistry WeaponAttachmentRegistry
    {
        get
        {
            if (!_initialized) Initialize();
            return _catalog ? _catalog.WeaponAttachmentRegistry : null;
        }
    }

    public static InputGlyphLibrary InputGlyphs
    {
        get
        {
            if (!_initialized) Initialize();
            return _catalog ? _catalog.InputGlyphLibrary : null;
        }
    }

    public static IReadOnlyList<LevelDefinition> Levels
    {
        get
        {
            if (!_initialized) Initialize();
            return _catalog ? _catalog.Levels : Array.Empty<LevelDefinition>();
        }
    }

    public static LevelDefinition FindLevel(string sceneName)
    {
        if (!_initialized) Initialize();
        return _catalog ? _catalog.FindLevel(sceneName) : null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _catalog = null;
        _initialized = false;
    }

    public static bool Initialize()
    {
        if (_initialized && _catalog) return true;

        _catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourcePath);
        if (!_catalog)
        {
            AppLog.LogError(LogChannel.General,
                $"[GameContent] Missing ContentCatalog at Resources/{ContentCatalog.ResourcePath}.");
            _initialized = false;
            return false;
        }

        if (_catalog.LootRegistry) _catalog.LootRegistry.InitializeLookup();
        if (_catalog.WeaponRegistry) _catalog.WeaponRegistry.InitializeLookup();
        if (_catalog.WeaponAttachmentRegistry) _catalog.WeaponAttachmentRegistry.InitializeLookup();
        if (_catalog.InputGlyphLibrary) _catalog.InputGlyphLibrary.InitializeLookup();

        _initialized = true;
        return true;
    }

    public static void Shutdown()
    {
        _catalog = null;
        _initialized = false;
    }
}
}
