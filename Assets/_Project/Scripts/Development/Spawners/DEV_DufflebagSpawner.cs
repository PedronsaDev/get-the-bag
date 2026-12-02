using System.Collections;
using System.Collections.Generic;
using Project.Core.Interaction;
using Project.Definitions.Loot;
using Project.Loot.World;
using PurrNet;
using UnityEngine;

namespace Project.Development.Spawners
{
public class DEV_DufflebagSpawner : InteractableBehaviour
{
    public const string SpawnOptionId = "spawn_bag";

    [SerializeField] private GameObject _dufflebagPrefab;
    [SerializeField] private Transform _spawnPoint;

    public override string TargetName => string.IsNullOrEmpty(_targetName) ? "Duffle Bag Spawner" : _targetName;

    private IEnumerator Start()
    {
        yield return new WaitUntil(() => NetworkManager.main && !NetworkManager.main.isOffline);
        CreateBag();
    }

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        bool allowed = NetworkManager.main && NetworkManager.main.isServer;
        options.Add(InteractionOption.Press(
            SpawnOptionId,
            "Spawn Duffle Bag",
            isEnabled: allowed,
            disabledReason: allowed ? null : "Only the host can spawn a test bag."));
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        CreateBag();
    }

    private void CreateBag()
    {
        if (!NetworkManager.main || !NetworkManager.main.isServer || !_dufflebagPrefab || !_spawnPoint)
            return;

        if (Instantiate(_dufflebagPrefab, _spawnPoint.position, _spawnPoint.rotation).TryGetComponent(out WorldDuffleBag bag))
            bag.Initialize(DuffleBagSnapshot.Empty);
    }
}
}
