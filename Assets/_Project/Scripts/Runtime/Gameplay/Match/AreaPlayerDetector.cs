using System;
using System.Collections.Generic;
using Project.Core.Player;
using Project.Logging;
using PurrNet;
using UnityEngine;

namespace Project.Match
{
[RequireComponent(typeof(Collider))]
[RequireComponent(typeof(Rigidbody))]
public class AreaPlayerDetector : NetworkBehaviour
{
    [Header("Settings")]
    [SerializeField] private LayerMask _playerLayer;
    [SerializeField] private bool _enableDebugLogs = false;
    [SerializeField] private bool _startEnabled = true;
    [SerializeField] private bool _requireLivingPlayersOnly = true;

    private readonly Dictionary<Collider, PlayerID> _colliderToPlayer = new();
    private readonly Dictionary<PlayerID, HashSet<Collider>> _playerColliders = new();

    // Reusable scratch buffers (zero allocations in FixedUpdate / EvaluateAreaState).
    private readonly Collider[] _overlapBuffer = new Collider[64];
    private readonly HashSet<Collider> _currentScanColliders = new();
    private readonly List<Collider> _collidersToRemove = new();
    private readonly List<Collider> _deadCollidersBuffer = new();
    private readonly List<PlayerID> _playersToRemove = new();

    private Collider _cachedCollider;
    private BoxCollider _cachedBox;
    private SphereCollider _cachedSphere;

    [Header("Networked State")]
    public SyncVar<int> PlayersInsideCount = new(0);
    public SyncVar<int> TotalRequiredCount = new(0);
    public SyncVar<bool> AreAllPlayersInside = new(false);

    public IReadOnlyCollection<PlayerID> PlayersInside => _playerColliders.Keys;

    public event Action OnAllPlayersEntered;
    public event Action OnPlayerLeft;
    public event Action<PlayerID> OnPlayerEnteredArea;
    public event Action<PlayerID> OnPlayerExitedArea;
    public event Action OnAreaOccupancyChanged;

    private bool _isEnabled = true;

    private bool IsServerAuthority =>
        isServer || (NetworkManager.main && NetworkManager.main.isServer) ||
        (!NetworkManager.main || NetworkManager.main.isOffline);

    private void Awake()
    {
        _cachedCollider = GetComponent<Collider>();
        _cachedBox = _cachedCollider as BoxCollider;
        _cachedSphere = _cachedCollider as SphereCollider;
        _isEnabled = _startEnabled;

        if (_cachedCollider)
            _cachedCollider.isTrigger = true;

        if (TryGetComponent(out Rigidbody rb))
        {
            rb.isKinematic = true;
            rb.useGravity = false;
        }

        int selfLayer = LayerMask.NameToLayer("PlayerSelf");
        int othersLayer = LayerMask.NameToLayer("PlayerOthers");

        if (selfLayer != -1) _playerLayer |= 1 << selfLayer;
        if (othersLayer != -1) _playerLayer |= 1 << othersLayer;
    }

    private void FixedUpdate()
    {
        if (!IsServerAuthority || !_isEnabled)
            return;

        bool occupancyChanged = PerformSpatialScan();

        // Also re-evaluate whenever the required living/connected player count shifts outside this zone
        // (e.g., a teammate dies or disconnects while another player is already standing inside).
        int totalRequired = GetTotalRequiredPlayerCount();
        bool requiredChanged = totalRequired != TotalRequiredCount.value ||
                               _playerColliders.Count != PlayersInsideCount.value;

        if (occupancyChanged || requiredChanged)
            EvaluateAreaState();
    }

    private bool PerformSpatialScan()
    {
        _currentScanColliders.Clear();
        bool changed = false;

        int hitCount = QueryZoneOverlaps();
        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = _overlapBuffer[i];
            if (!hit)
                continue;

            // Ignore dead players when only living players qualify.
            if (!TryGetEligiblePlayerID(hit, out PlayerID playerId))
                continue;

            _currentScanColliders.Add(hit);
            if (RegisterColliderEnter(hit, playerId))
                changed = true;
        }

        _collidersToRemove.Clear();
        foreach (var trackedCollider in _colliderToPlayer.Keys)
        {
            if (!trackedCollider || !_currentScanColliders.Contains(trackedCollider))
                _collidersToRemove.Add(trackedCollider);
        }

        for (int i = 0; i < _collidersToRemove.Count; i++)
        {
            if (RegisterColliderExit(_collidersToRemove[i]))
                changed = true;
        }

        return changed;
    }

    private int QueryZoneOverlaps()
    {
        if (_cachedBox)
        {
            Vector3 center = _cachedBox.transform.TransformPoint(_cachedBox.center);
            Vector3 halfExtents = Vector3.Scale(_cachedBox.size * 0.5f, _cachedBox.transform.lossyScale);
            halfExtents = new Vector3(Mathf.Abs(halfExtents.x), Mathf.Abs(halfExtents.y), Mathf.Abs(halfExtents.z));
            return UnityEngine.Physics.OverlapBoxNonAlloc(center, halfExtents, _overlapBuffer,
                _cachedBox.transform.rotation, _playerLayer, QueryTriggerInteraction.Collide);
        }

        if (_cachedSphere)
        {
            Vector3 center = _cachedSphere.transform.TransformPoint(_cachedSphere.center);
            Vector3 scale = _cachedSphere.transform.lossyScale;
            float radius = _cachedSphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return UnityEngine.Physics.OverlapSphereNonAlloc(center, radius, _overlapBuffer, _playerLayer,
                QueryTriggerInteraction.Collide);
        }

        if (_cachedCollider)
        {
            return UnityEngine.Physics.OverlapBoxNonAlloc(_cachedCollider.bounds.center,
                _cachedCollider.bounds.extents, _overlapBuffer, Quaternion.identity, _playerLayer,
                QueryTriggerInteraction.Collide);
        }

        return 0;
    }

    private bool RegisterColliderEnter(Collider other, PlayerID playerId)
    {
        if (_colliderToPlayer.ContainsKey(other))
            return false;

        _colliderToPlayer[other] = playerId;

        if (!_playerColliders.TryGetValue(playerId, out var colliders))
        {
            colliders = new HashSet<Collider>();
            _playerColliders[playerId] = colliders;
        }

        bool isFirstCollider = colliders.Count == 0;
        colliders.Add(other);

        if (isFirstCollider)
        {
            if (_enableDebugLogs)
            {
                AppLog.Log(LogChannel.Match,
                    $"[AreaPlayerDetector] Player '{playerId}' ENTERED zone '{name}'. Inside: {_playerColliders.Count}", this);
            }

            OnPlayerEnteredArea?.Invoke(playerId);
            return true;
        }

        return false;
    }

    private bool RegisterColliderExit(Collider other)
    {
        // Destroyed Unity colliders still have dictionary keys that must be removed.
        if (ReferenceEquals(other, null))
            return false;

        if (!_colliderToPlayer.Remove(other, out PlayerID playerId))
            return false;

        if (_playerColliders.TryGetValue(playerId, out var colliders))
        {
            colliders.Remove(other);

            if (colliders.Count == 0)
            {
                _playerColliders.Remove(playerId);

                if (_enableDebugLogs)
                {
                    AppLog.Log(LogChannel.Match,
                        $"[AreaPlayerDetector] Player '{playerId}' EXITED zone '{name}'. Remaining: {_playerColliders.Count}", this);
                }

                OnPlayerExitedArea?.Invoke(playerId);
                OnPlayerLeft?.Invoke();
                return true;
            }
        }

        return false;
    }

    private bool TryGetEligiblePlayerID(Collider other, out PlayerID playerId)
    {
        playerId = default;

        if (!other || (_playerLayer.value & (1 << other.gameObject.layer)) == 0)
            return false;

        var playerIdentifier = other.GetComponentInParent<PlayerIdentifier>();
        if (_requireLivingPlayersOnly && playerIdentifier && playerIdentifier.IsDead)
            return false;

        if (playerIdentifier && playerIdentifier.PlayerID.HasValue)
        {
            playerId = playerIdentifier.PlayerID.Value;
            return true;
        }

        var identity = other.GetComponentInParent<NetworkIdentity>();
        if (identity && identity.owner.HasValue)
        {
            playerId = identity.owner.Value;
            return true;
        }

        // Offline singleplayer fallback only.
        if (!NetworkManager.main || NetworkManager.main.isOffline)
        {
            if (playerIdentifier || identity || other.CompareTag("Player") ||
                other.transform.root.name.Contains("Player"))
            {
                playerId = PurrNet.PlayerID.Server;
                return true;
            }
        }

        return false;
    }

    public void EvaluateAreaState()
    {
        CleanNullColliders();
        PruneDisconnectedPlayers();

        int totalRequired = GetTotalRequiredPlayerCount();
        int insideCount = _playerColliders.Count;

        PlayersInsideCount.value = insideCount;
        TotalRequiredCount.value = totalRequired;

        bool allInside = totalRequired > 0 && insideCount >= totalRequired;

        if (allInside && !AreAllPlayersInside.value)
        {
            AreAllPlayersInside.value = true;
            if (_enableDebugLogs)
            {
                AppLog.Log(LogChannel.Match,
                    $"[AreaPlayerDetector] All required players are INSIDE zone '{name}' ({insideCount}/{totalRequired})!", this);
            }

            OnAllPlayersEntered?.Invoke();
        }
        else if (!allInside && AreAllPlayersInside.value)
        {
            AreAllPlayersInside.value = false;
            if (_enableDebugLogs)
            {
                AppLog.Log(LogChannel.Match,
                    $"[AreaPlayerDetector] Players are no longer all inside zone '{name}' ({insideCount}/{totalRequired}).", this);
            }
        }

        OnAreaOccupancyChanged?.Invoke();
    }

    private void CleanNullColliders()
    {
        _playersToRemove.Clear();

        foreach (var kvp in _playerColliders)
        {
            _deadCollidersBuffer.Clear();
            foreach (var col in kvp.Value)
            {
                if (!col)
                    _deadCollidersBuffer.Add(col);
            }

            for (int i = 0; i < _deadCollidersBuffer.Count; i++)
            {
                var deadCol = _deadCollidersBuffer[i];
                kvp.Value.Remove(deadCol);
                _colliderToPlayer.Remove(deadCol);
            }

            if (kvp.Value.Count == 0)
                _playersToRemove.Add(kvp.Key);
        }

        for (int i = 0; i < _playersToRemove.Count; i++)
        {
            var playerId = _playersToRemove[i];
            _playerColliders.Remove(playerId);
            OnPlayerExitedArea?.Invoke(playerId);
            OnPlayerLeft?.Invoke();
        }
    }

    private int GetTotalRequiredPlayerCount()
    {
        if (!NetworkManager.main || NetworkManager.main.isOffline)
            return 1;

        if (_requireLivingPlayersOnly)
        {
            var activePlayers = PlayerIdentifier.ActivePlayers;
            if (activePlayers != null && activePlayers.Count > 0)
            {
                int livingCount = 0;
                for (int i = 0; i < activePlayers.Count; i++)
                {
                    var p = activePlayers[i];
                    if (p && !p.IsDead)
                        livingCount++;
                }

                return livingCount;
            }
        }

        var playerModule = (networkManager ? networkManager.playerModule : null)
                           ?? NetworkManager.main.playerModule;

        if (playerModule != null && playerModule.players.Count > 0)
            return playerModule.players.Count;

        return 1;
    }

    private void PruneDisconnectedPlayers()
    {
        if (!NetworkManager.main || NetworkManager.main.isOffline)
            return;

        var playerModule = (networkManager ? networkManager.playerModule : null)
                           ?? NetworkManager.main.playerModule;

        if (playerModule == null)
            return;

        var connectedPlayers = playerModule.players;
        _playersToRemove.Clear();

        foreach (var playerId in _playerColliders.Keys)
        {
            bool stillConnected = false;
            for (int i = 0; i < connectedPlayers.Count; i++)
            {
                if (connectedPlayers[i] == playerId)
                {
                    stillConnected = true;
                    break;
                }
            }

            if (!stillConnected)
                _playersToRemove.Add(playerId);
        }

        for (int i = 0; i < _playersToRemove.Count; i++)
        {
            var playerId = _playersToRemove[i];
            if (_playerColliders.TryGetValue(playerId, out var colliders))
            {
                foreach (var col in colliders)
                {
                    if (!ReferenceEquals(col, null))
                        _colliderToPlayer.Remove(col);
                }

                _playerColliders.Remove(playerId);
                OnPlayerExitedArea?.Invoke(playerId);
                OnPlayerLeft?.Invoke();
            }
        }
    }

    public bool IsPlayerInside(PlayerID playerId) => _playerColliders.ContainsKey(playerId);

    private void OnDisable()
    {
        _colliderToPlayer.Clear();
        _playerColliders.Clear();
        _currentScanColliders.Clear();
        _collidersToRemove.Clear();
        _deadCollidersBuffer.Clear();
        _playersToRemove.Clear();

        if (IsServerAuthority && isSpawned)
        {
            PlayersInsideCount.value = 0;
            AreAllPlayersInside.value = false;
        }
    }

    public void Activate() => _isEnabled = true;

    public void Deactivate() => _isEnabled = false;

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        var gizmoColor = AreAllPlayersInside.value
            ? new Color(0f, 1f, 0f, 0.35f)
            : (_playerColliders.Count > 0 ? new Color(1f, 0.9f, 0f, 0.35f) : new Color(0f, 0.7f, 1f, 0.2f));

        if (!_isEnabled)
            gizmoColor = new Color(1f, 0.0f, 0.0f, 0.35f);

        Gizmos.color = gizmoColor;

        BoxCollider box = _cachedBox ? _cachedBox : GetComponent<BoxCollider>();
        if (box)
        {
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = new Color(gizmoColor.r, gizmoColor.g, gizmoColor.b, 0.9f);
            Gizmos.DrawWireCube(box.center, box.size);
        }
    }
#endif
}
}
