using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Project.Logging;
using Project.Networking.Scenes;
using PurrNet;
using PurrNet.Steam;
using PurrNet.Transports;
using Unity.Multiplayer.PlayMode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Project.Networking.Bootstrapping
{
// Every player hosts their own hub. Friends join through Steam (see SteamSession) and load into the host's hub.
// Without Steam the game hosts over UDP, which is also what the Editor and Multiplayer Play Mode use.
public class ConnectionStarter : MonoBehaviour
{
    private const string LocalSteamAddress = "127.0.0.1";

    [SerializeField] private UDPTransport _udpTransport;
    [SerializeField] private SteamTransport _steamTransport;
    [SerializeField] private SteamSession _steam;
    [SerializeField] private string _hubSceneName = "Scene_Hub";
    [SerializeField, Min(1f)] private float _connectionTimeoutSeconds = 30f;

    private NetworkManager _networkManager;
    private CancellationTokenSource _operation;
    private bool _isRemoteClient;
    private bool _isSwitching;
    private bool _joinsLocked;
    private bool _waitingOnLaunchInvite;

    private bool UseSteam => _steam && _steam.IsAvailable && _steamTransport;

    public bool CanInvite => _steam && _steam.IsAvailable && _steam.IsInLobby;

    private void Awake()
    {
        if (NetworkManager.main && NetworkManager.main != GetComponent<NetworkManager>())
        {
            Destroy(gameObject);
            return;
        }

        _networkManager = GetComponent<NetworkManager>();
        if (!_steam) _steam = GetComponent<SteamSession>();

        _networkManager.onClientConnectionState += HandleClientConnectionState;
        NetworkSceneCoordinator.OnLoadingScreenRequested += HandleSceneTransitionRequested;
        NetworkSceneCoordinator.OnTransitionFinished += HandleSceneTransitionFinished;
        if (_steam)
        {
            _steam.OnJoinHostRequested += JoinHost;
            _steam.OnJoinFailed += HandleJoinFailed;
        }
    }

    private void OnDestroy()
    {
        _operation?.Cancel();
        if (_networkManager)
        {
            _networkManager.onClientConnectionState -= HandleClientConnectionState;
            if (_networkManager.playerModule != null)
                _networkManager.playerModule.onPlayerJoined -= HandlePlayerJoined;
        }
        NetworkSceneCoordinator.OnLoadingScreenRequested -= HandleSceneTransitionRequested;
        NetworkSceneCoordinator.OnTransitionFinished -= HandleSceneTransitionFinished;
        if (_steam)
        {
            _steam.OnJoinHostRequested -= JoinHost;
            _steam.OnJoinFailed -= HandleJoinFailed;
        }
    }

    // Normal game start: join the friend whose invite launched the game, otherwise host a solo hub.
    public void StartSession()
    {
        if (TryStartFromLaunchInvite())
            return;

        HostSolo();
    }

    // Attempts to join a Steam lobby passed via +connect_lobby command-line args.
    // Returns true when an invite join has been kicked off (caller should bypass the Intro screen).
    public bool TryStartFromLaunchInvite()
    {
        if (_steam && _steam.IsAvailable && _steam.TryJoinFromLaunchArguments())
        {
            _waitingOnLaunchInvite = true;
            return true;
        }

        return false;
    }

    // Editor play from a level scene: the main Editor hosts and Multiplayer Play Mode clones join over UDP.
    public void StartEditorSession()
    {
        if (_networkManager.isServer || _networkManager.isClient) return;

        _networkManager.transport = _udpTransport;
        if (CurrentPlayer.IsMainEditor) _networkManager.StartHost();
        else _networkManager.StartClient();
    }

    public void HostSolo()
    {
        _waitingOnLaunchInvite = false;
        RunOperation(HostSoloAsync);
    }

    public void JoinHost(ulong hostSteamId)
    {
        _waitingOnLaunchInvite = false;
        RunOperation(token => JoinHostAsync(hostSteamId, token));
    }

    public void LeaveSession()
    {
        if (!_isRemoteClient) return;

        _steam?.LeaveLobby();
        HostSolo();
    }

    public void OpenInviteOverlay() => _steam?.OpenInviteOverlay();

    public void StopPendingConnection() => _operation?.Cancel();

    private void RunOperation(Func<CancellationToken, UniTask> operation)
    {
        _operation?.Cancel();
        _operation = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        RunAsync(operation, _operation.Token).Forget();
    }

    private async UniTaskVoid RunAsync(Func<CancellationToken, UniTask> operation, CancellationToken token)
    {
        try
        {
            await operation(token);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { AppLog.LogException(LogChannel.Network, exception, this); }
    }

    private async UniTask HostSoloAsync(CancellationToken token)
    {
        await StopNetworkAsync(token);

        if (UseSteam)
        {
            _steamTransport.address = LocalSteamAddress;
            _networkManager.transport = _steamTransport;
        }
        else
        {
            _networkManager.transport = _udpTransport;
        }

        _networkManager.StartHost();
        // Wait for the host's own player too, so the hub load includes it.
        if (!await WaitUntilAsync(() => _networkManager.isServer && _networkManager.isLocalPlayerReady, token))
        {
            AppLog.LogError(LogChannel.Network, "Could not start the local session.", this);
            return;
        }

        _isRemoteClient = false;
        _joinsLocked = false;
        _networkManager.playerModule.onPlayerJoined += HandlePlayerJoined;

        if (SceneManager.GetActiveScene().name != _hubSceneName)
        {
            if (NetworkSceneCoordinator.Instance)
                NetworkSceneCoordinator.Instance.TransitionToScene(_hubSceneName);
            else
                AppLog.LogError(LogChannel.Network, "NetworkSceneCoordinator not found while loading the hideout.", this);
        }

        _steam?.CreateLobby();
    }

    private async UniTask JoinHostAsync(ulong hostSteamId, CancellationToken token)
    {
        if (!UseSteam) return;

        await StopNetworkAsync(token);

        _steamTransport.address = hostSteamId.ToString();
        _networkManager.transport = _steamTransport;
        _networkManager.StartClient();

        if (!await WaitUntilAsync(() => _networkManager.clientState == ConnectionState.Connected, token))
        {
            AppLog.LogWarning(LogChannel.Network, "Could not reach the host. Back to your own hideout.", this);
            _steam.LeaveLobby();
            await HostSoloAsync(token);
            return;
        }

        _isRemoteClient = true;
        AppLog.Log(LogChannel.Network, "Joined the host's session.", this);
    }

    private async UniTask StopNetworkAsync(CancellationToken token)
    {
        if (!_networkManager.isServer && !_networkManager.isClient) return;

        _isSwitching = true;
        try
        {
            if (_networkManager.playerModule != null)
                _networkManager.playerModule.onPlayerJoined -= HandlePlayerJoined;
            if (_networkManager.isClient) _networkManager.StopClient();
            if (_networkManager.isServer) _networkManager.StopServer();
            await WaitUntilAsync(() => !_networkManager.isServer && !_networkManager.isClient, token);
        }
        finally
        {
            _isSwitching = false;
        }
    }

    private async UniTask<bool> WaitUntilAsync(Func<bool> condition, CancellationToken token)
    {
        float deadline = Time.realtimeSinceStartup + _connectionTimeoutSeconds;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > deadline) return false;
            await UniTask.Yield(PlayerLoopTiming.Update, token);
        }

        return true;
    }

    private void HandleClientConnectionState(ConnectionState state)
    {
        if (state != ConnectionState.Disconnected || !_isRemoteClient || _isSwitching) return;

        AppLog.LogWarning(LogChannel.Network, "Lost the host. Back to your own hideout.", this);
        _isRemoteClient = false;
        NetworkSceneCoordinator.Instance?.CancelClientTransition();
        _steam?.LeaveLobby();
        HostSolo();
    }

    private void HandleJoinFailed()
    {
        if (_networkManager.isServer)
        {
            _steam?.CreateLobby();
            return;
        }

        if (_waitingOnLaunchInvite || !_networkManager.isClient)
        {
            _waitingOnLaunchInvite = false;
            AppLog.LogWarning(LogChannel.Network, "Launch invite failed; falling back to your own hideout.", this);
            HostSolo();
        }
    }

    private void HandleSceneTransitionRequested(string sceneName)
    {
        if (!_networkManager.isServer) return;

        bool toHub = sceneName == _hubSceneName;
        _joinsLocked = !toHub;
        _steam?.SetJoinable(toHub, toHub ? "hub" : "raid");
    }

    private void HandleSceneTransitionFinished(string activeSceneName, bool succeeded)
    {
        if (!_networkManager || !_networkManager.isServer || succeeded) return;

        bool inHub = activeSceneName == _hubSceneName;
        _joinsLocked = !inHub;
        _steam?.SetJoinable(inHub, inHub ? "hub" : "raid");
    }

    // Steam already hides a locked lobby; this also stops anyone who connects anyway.
    private void HandlePlayerJoined(PlayerID player, bool isReconnect, bool asServer)
    {
        if (!asServer) return;

        int maxPlayers = _steam ? _steam.MaxPlayers : 4;
        bool crewFull = _networkManager.playerModule.players.Count > maxPlayers;
        if (!_joinsLocked && !crewFull) return;

        AppLog.LogWarning(LogChannel.Network, $"Refused player {player}: {(crewFull ? "crew is full" : "a raid is running")}.", this);
        _networkManager.playerModule.KickPlayer(player);
    }
}
}
