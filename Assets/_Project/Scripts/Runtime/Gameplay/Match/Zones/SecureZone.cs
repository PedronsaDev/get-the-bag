using Project.Loot.World;
using PurrNet;
using UnityEngine;

namespace Project.Match.Zones
{
[RequireComponent(typeof(BoxCollider))]
public class SecureZone : MonoBehaviour
{
    [Tooltip("Accept bags from the moment the raid goes live. Off: only once extraction has been activated.")]
    [SerializeField] private bool _availableFromStart = true;
    [Tooltip("A bag is secured once it moves slower than this inside the zone.")]
    [SerializeField, Min(0f)] private float _restingSpeed = 0.5f;
    [SerializeField, Min(0.05f)] private float _scanInterval = 0.25f;
    [Tooltip("Layers world bags are on. Keeping level geometry out stops it filling the overlap buffer.")]
    [SerializeField] private LayerMask _bagLayers = ~0;

    private readonly Collider[] _overlapBuffer = new Collider[32];
    private BoxCollider _box;
    private float _nextScanTime;

    private void Awake()
    {
        _box = GetComponent<BoxCollider>();
        _box.isTrigger = true;
    }

    // Polled rather than trigger-driven: a sleeping rigidbody stops sending trigger callbacks,
    // so a bag that settled before the zone opened would never be seen.
    private void FixedUpdate()
    {
        if (Time.time < _nextScanTime) return;
        _nextScanTime = Time.time + _scanInterval;

        if (!IsServer || !IsAcceptingBags()) return;

        SecureRestingBags();
    }

    private void SecureRestingBags()
    {
        Vector3 center = transform.TransformPoint(_box.center);
        Vector3 halfExtents = Vector3.Scale(_box.size * 0.5f, transform.lossyScale);
        int hits = Physics.OverlapBoxNonAlloc(center, halfExtents, _overlapBuffer, transform.rotation,
            _bagLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits; i++)
        {
            var bag = _overlapBuffer[i].GetComponentInParent<WorldDuffleBag>();
            // Empty bags stay in the world: securing one would only take a player's way of looting.
            if (!bag || bag.ItemCount == 0 || !bag.IsResting(_restingSpeed)) continue;

            if (bag.TryTakeForSecuring(out var snapshot))
                RaidManager.Instance.SecureBag(snapshot);
        }
    }

    private bool IsAcceptingBags()
    {
        var raid = RaidManager.Instance;
        if (!raid || !raid.IsRaidActive) return false;

        return _availableFromStart || raid.CurrentState.value == RaidState.ExtractionHoldout;
    }

    private static bool IsServer
    {
        get
        {
            var manager = NetworkManager.main;
            return !manager || manager.isOffline || manager.isServer;
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (!TryGetComponent(out BoxCollider box)) return;

        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.25f);
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.9f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
#endif
}
}
