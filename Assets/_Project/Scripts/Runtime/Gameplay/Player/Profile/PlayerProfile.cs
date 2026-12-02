using System;
using Project.Networking.Bootstrapping;
using PurrNet;
using UnityEngine;

namespace Project.Player.Profile
{
// Single networked profile component on each player pawn.
// The owner populates Steam persona name + SteamId when Steam is active, falling back to the local profile name.
[DisallowMultipleComponent]
public class PlayerProfile : NetworkBehaviour
{
    [SerializeField] private SyncVar<string> _displayName = new(string.Empty, ownerAuth: true);
    [SerializeField] private SyncVar<ulong> _steamId = new(0, ownerAuth: true);

    private bool _usingSteamName;
    private bool _subscribed;

    public string DisplayName => string.IsNullOrEmpty(_displayName.value) ? $"Player {owner}" : _displayName.value;
    public ulong SteamId => _steamId.value;

    public event Action<string> OnDisplayNameChanged;

    protected override void OnSpawned()
    {
        base.OnSpawned();

        Unsubscribe();
        _displayName.onChanged += HandleReplicatedDisplayNameChanged;
        _subscribed = true;

        if (!isOwner)
            return;

        var steam = NetworkManager.main ? NetworkManager.main.GetComponent<SteamSession>() : null;
        _usingSteamName = steam && steam.IsAvailable;

        _steamId.value = _usingSteamName ? steam.LocalSteamId : 0;
        _displayName.value = _usingSteamName ? steam.LocalPersonaName : ResolveLocalProfileName();

        if (!_usingSteamName && PlayerProfileManager.Instance)
            PlayerProfileManager.Instance.OnNameChanged += HandleLocalProfileNameChanged;
    }

    protected override void OnDespawned()
    {
        Unsubscribe();
        base.OnDespawned();
    }

    protected override void OnDestroy()
    {
        Unsubscribe();
        base.OnDestroy();
    }

    private void Unsubscribe()
    {
        if (_subscribed)
        {
            _displayName.onChanged -= HandleReplicatedDisplayNameChanged;
            _subscribed = false;
        }

        if (PlayerProfileManager.Instance)
            PlayerProfileManager.Instance.OnNameChanged -= HandleLocalProfileNameChanged;
    }

    private void HandleLocalProfileNameChanged(string newName)
    {
        if (!isOwner || _usingSteamName)
            return;

        _displayName.value = ResolveLocalProfileName(newName);
    }

    private void HandleReplicatedDisplayNameChanged(string _)
    {
        OnDisplayNameChanged?.Invoke(DisplayName);
    }

    private string ResolveLocalProfileName(string overrideName = null)
    {
        string candidate = overrideName ?? (PlayerProfileManager.Instance ? PlayerProfileManager.Instance.Name : null);
        bool hasName = !string.IsNullOrWhiteSpace(candidate) && candidate != PlayerProfileManager.DefaultPlayerName;
        return hasName ? candidate : $"Player {owner}";
    }
}
}
