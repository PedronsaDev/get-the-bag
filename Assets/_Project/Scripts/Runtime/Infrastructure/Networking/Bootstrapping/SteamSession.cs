using System;
using System.Collections.Generic;
using Project.Logging;
using Steamworks;
using UnityEngine;

namespace Project.Networking.Bootstrapping
{
// Steam side of a session: Steam start-up, the friends lobby that advertises the host, invites and join requests.
// The network connection itself is ConnectionStarter's job.
public class SteamSession : MonoBehaviour
{
    private const string HostKey = "host";
    private const string VersionKey = "version";
    private const string StateKey = "state";
    private const string ConnectArgument = "+connect_lobby";

    [SerializeField, Min(1)] private int _maxPlayers = 4;

    private Callback<LobbyCreated_t> _lobbyCreated;
    private Callback<LobbyEnter_t> _lobbyEntered;
    private Callback<GameLobbyJoinRequested_t> _lobbyJoinRequested;
    private Callback<GameRichPresenceJoinRequested_t> _richPresenceJoinRequested;
    private CSteamID _lobby = CSteamID.Nil;
    private bool _ownsLobby;
    private bool _creatingLobby;
    private readonly Dictionary<ulong, Texture2D> _avatars = new();

    public bool IsAvailable { get; private set; }
    public bool IsInLobby => _lobby.IsValid();
    public int MaxPlayers => _maxPlayers;
    public ulong LocalSteamId => IsAvailable ? SteamUser.GetSteamID().m_SteamID : 0;
    public string LocalPersonaName => IsAvailable ? SteamFriends.GetPersonaName() : null;

    // Fired with the host's SteamID after this player entered someone else's lobby.
    public event Action<ulong> OnJoinHostRequested;
    // Joining leaves this player's own lobby first, so a failed join needs it reopened.
    public event Action OnJoinFailed;

    private void Awake()
    {
        IsAvailable = TryInitializeSteam();
        if (!IsAvailable) return;

        _lobbyCreated = Callback<LobbyCreated_t>.Create(HandleLobbyCreated);
        _lobbyEntered = Callback<LobbyEnter_t>.Create(HandleLobbyEntered);
        _lobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(r => JoinLobby(r.m_steamIDLobby));
        _richPresenceJoinRequested = Callback<GameRichPresenceJoinRequested_t>.Create(r => TryJoinFromConnectString(r.m_rgchConnect));
    }

    private static bool TryInitializeSteam()
    {
        try
        {
            if (!SteamAPI.IsSteamRunning())
            {
                AppLog.LogWarning(LogChannel.Network, "Steam is not running; playing without Steam sessions.");
                return false;
            }

            if (SteamAPI.Init()) return true;

            AppLog.LogWarning(LogChannel.Network, "SteamAPI.Init failed; playing without Steam sessions.");
            return false;
        }
        catch (DllNotFoundException exception)
        {
            AppLog.LogWarning(LogChannel.Network, $"Steamworks is not available: {exception.Message}");
            return false;
        }
    }

    private void Update()
    {
        if (IsAvailable) SteamAPI.RunCallbacks();
    }

    private void OnApplicationQuit()
    {
        if (!IsAvailable) return;

        LeaveLobby();
#if !UNITY_EDITOR
        SteamAPI.Shutdown();
#endif
        IsAvailable = false;
    }

    private void OnDestroy()
    {
        _lobbyCreated?.Dispose();
        _lobbyEntered?.Dispose();
        _lobbyJoinRequested?.Dispose();
        _richPresenceJoinRequested?.Dispose();
        _lobbyCreated = null;
        _lobbyEntered = null;
        _lobbyJoinRequested = null;
        _richPresenceJoinRequested = null;

        foreach (var avatar in _avatars.Values) Destroy(avatar);
        _avatars.Clear();
    }

    public void CreateLobby()
    {
        if (!IsAvailable) return;

        LeaveLobby();
        _creatingLobby = true;
        SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, _maxPlayers);
    }

    public void JoinLobby(CSteamID lobby)
    {
        if (!IsAvailable || lobby == _lobby) return;

        LeaveLobby();
        SteamMatchmaking.JoinLobby(lobby);
    }

    // Launched from a friend's invite while the game was closed: Steam passes "+connect_lobby <id>".
    public bool TryJoinFromLaunchArguments()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == ConnectArgument && TryParseLobby(args[i + 1], out var lobby))
            {
                JoinLobby(lobby);
                return true;
            }
        }

        return false;
    }

    private void TryJoinFromConnectString(string connect)
    {
        string prefix = ConnectArgument + " ";
        if (connect != null && connect.StartsWith(prefix) && TryParseLobby(connect.Substring(prefix.Length), out var lobby))
            JoinLobby(lobby);
    }

    private static bool TryParseLobby(string text, out CSteamID lobby)
    {
        bool parsed = ulong.TryParse(text, out ulong id);
        lobby = new CSteamID(id);
        return parsed && lobby.IsValid();
    }

    public void LeaveLobby()
    {
        _creatingLobby = false;
        if (!IsAvailable || !_lobby.IsValid()) return;

        SteamMatchmaking.LeaveLobby(_lobby);
        SteamFriends.ClearRichPresence();
        _lobby = CSteamID.Nil;
        _ownsLobby = false;
    }

    // Only the lobby owner changes this. Friends cannot join while a raid is running.
    public void SetJoinable(bool joinable, string state)
    {
        if (!IsAvailable || !_ownsLobby) return;

        SteamMatchmaking.SetLobbyJoinable(_lobby, joinable);
        SteamMatchmaking.SetLobbyData(_lobby, StateKey, state);
        SteamFriends.SetRichPresence("connect", joinable ? $"{ConnectArgument} {_lobby.m_SteamID}" : string.Empty);
    }

    // Null until Steam has the picture; Steam downloads it in the background, so callers can simply ask again later.
    public Texture2D GetAvatar(ulong steamId)
    {
        if (!IsAvailable || steamId == 0) return null;
        if (_avatars.TryGetValue(steamId, out var cached)) return cached;

        var user = new CSteamID(steamId);
        int image = SteamFriends.GetMediumFriendAvatar(user);
        if (image == -1) return null;
        if (image == 0)
        {
            SteamFriends.RequestUserInformation(user, false);
            return null;
        }

        var texture = CreateAvatarTexture(image);
        if (texture) _avatars[steamId] = texture;
        return texture;
    }

    private static Texture2D CreateAvatarTexture(int image)
    {
        if (!SteamUtils.GetImageSize(image, out uint width, out uint height) || width == 0 || height == 0) return null;

        var rgba = new byte[width * height * 4];
        if (!SteamUtils.GetImageRGBA(image, rgba, rgba.Length)) return null;

        // Steam rows run top to bottom; Unity textures run bottom to top.
        int rowBytes = (int)width * 4;
        var flipped = new byte[rgba.Length];
        for (int row = 0; row < height; row++)
            Buffer.BlockCopy(rgba, row * rowBytes, flipped, ((int)height - 1 - row) * rowBytes, rowBytes);

        var texture = new Texture2D((int)width, (int)height, TextureFormat.RGBA32, false);
        texture.LoadRawTextureData(flipped);
        texture.Apply();
        return texture;
    }

    public void OpenInviteOverlay()
    {
        if (IsAvailable && _lobby.IsValid())
            SteamFriends.ActivateGameOverlayInviteDialog(_lobby);
    }

    private void HandleLobbyCreated(LobbyCreated_t result)
    {
        _creatingLobby = false;
        if (result.m_eResult != EResult.k_EResultOK)
        {
            AppLog.LogWarning(LogChannel.Network, $"Could not create the Steam lobby: {result.m_eResult}.");
            return;
        }

        _lobby = new CSteamID(result.m_ulSteamIDLobby);
        _ownsLobby = true;
        SteamMatchmaking.SetLobbyData(_lobby, HostKey, SteamUser.GetSteamID().m_SteamID.ToString());
        SteamMatchmaking.SetLobbyData(_lobby, VersionKey, Application.version);
        SetJoinable(true, "hub");
        AppLog.Log(LogChannel.Network, $"Steam lobby {_lobby.m_SteamID} is open to friends.", this);
    }

    private void HandleLobbyEntered(LobbyEnter_t result)
    {
        var lobby = new CSteamID(result.m_ulSteamIDLobby);
        // Steam also reports entering a lobby this player just created, sometimes before LobbyCreated.
        if (_creatingLobby || (_ownsLobby && lobby == _lobby)) return;

        if (result.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
        {
            AppLog.LogWarning(LogChannel.Network, "Could not join that session: it is full, in a raid, or closed.");
            OnJoinFailed?.Invoke();
            return;
        }

        _lobby = lobby;
        _ownsLobby = false;

        string version = SteamMatchmaking.GetLobbyData(lobby, VersionKey);
        if (version != Application.version)
        {
            AppLog.LogWarning(LogChannel.Network, $"Host runs version {version}, you run {Application.version}. Not joining.");
            LeaveLobby();
            OnJoinFailed?.Invoke();
            return;
        }

        if (!ulong.TryParse(SteamMatchmaking.GetLobbyData(lobby, HostKey), out ulong host) || host == 0)
        {
            AppLog.LogWarning(LogChannel.Network, "That lobby has no host. Not joining.");
            LeaveLobby();
            OnJoinFailed?.Invoke();
            return;
        }

        OnJoinHostRequested?.Invoke(host);
    }
}
}
