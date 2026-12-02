using System;
using System.Collections.Generic;
using Project.Content;
using Project.Core.Interaction;
using Project.Definitions.Loot;
using Project.Logging;
using Project.Loot;
using PurrNet;
using UnityEngine;

namespace Project.Development.Spawners
{
[Serializable]
class SpawnDef
{
    public LootDefinition Definition;
    public Transform SpawnTransform;

    public GameObject SpawnedObject { get; set; }
    public bool IsValid => Definition && SpawnTransform;
    public bool IsSpawned => SpawnedObject;
}

public class DEV_LootSpawner : InteractableBehaviour
{
    public const string SpawnOptionId = "spawn_loot";

    [SerializeField] private List<SpawnDef> _spawnDefs = new();

    public override string TargetName => string.IsNullOrEmpty(_targetName) ? "Loot Spawner" : _targetName;

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        bool ready = CanSpawn(out string reason);
        options.Add(InteractionOption.Press(SpawnOptionId, "Spawn Loot", ready, reason));
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (!CanSpawn(out _)) return;

        foreach (var spawnDef in _spawnDefs)
        {
            if (spawnDef == null || !spawnDef.IsValid || spawnDef.IsSpawned)
                continue;

            try
            {
                var loot = LootSpawnService.Spawn(spawnDef.Definition.Id,
                    spawnDef.SpawnTransform.position, spawnDef.SpawnTransform.rotation);
                spawnDef.SpawnedObject = loot.gameObject;
            }
            catch (Exception exception)
            {
                AppLog.LogException(LogChannel.Network, exception, this);
            }
        }
    }

    private bool CanSpawn(out string disabledReason)
    {
        if (!isActiveAndEnabled)
        {
            disabledReason = "Spawner disabled.";
            return false;
        }

        if (!GameContent.IsLoaded)
        {
            disabledReason = "Game content is not ready.";
            return false;
        }

        if (!NetworkManager.main || !NetworkManager.main.isServer)
        {
            disabledReason = "Only the host can spawn test loot.";
            return false;
        }

        disabledReason = null;
        return true;
    }
}
}
