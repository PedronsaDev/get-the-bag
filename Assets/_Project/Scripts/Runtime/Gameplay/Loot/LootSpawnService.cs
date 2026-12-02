using System;
using Project.Content;
using PurrNet;
using UnityEngine;

namespace Project.Loot
{
public static class LootSpawnService
{
    public static LootInteractable Spawn(string id, Vector3 position, Quaternion rotation)
    {
        var manager = NetworkManager.main;
        if (!GameContent.IsLoaded || !manager || !manager.isServer)
            throw new InvalidOperationException("Loot spawning requires loaded content and an active server.");

        if (!GameContent.LootRegistry.TryGetById(id, out var definition))
            throw new ArgumentException($"Loot ID '{id}' is not registered.", nameof(id));

        if (!definition.Prefab)
            throw new InvalidOperationException($"Loot '{id}' has no assigned prefab.");

        var instance = UnityEngine.Object.Instantiate(definition.Prefab, position, rotation);
        try
        {
            manager.Spawn(instance);

            if (!instance.TryGetComponent<LootInteractable>(out var loot))
                throw new InvalidOperationException($"Prefab for '{id}' needs a LootInteractable on its root.");

            loot.Initialize(definition);

            if (!loot.Definition || !string.Equals(loot.Definition.Id, definition.Id, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"LootInteractable for '{id}' failed to initialize with the correct definition.");

            return loot;
        }
        catch
        {
            if (instance) UnityEngine.Object.Destroy(instance);
            throw;
        }
    }
}
}
