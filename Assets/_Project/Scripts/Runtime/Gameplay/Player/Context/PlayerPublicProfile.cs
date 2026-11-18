using Project.Networking.Bootstrapping;
using Project.Player.Profile;
using PurrNet;
using UnityEngine;

namespace Project.Player
{
// What other players see about this pawn's player. The owner fills it in: Steam name and ID when Steam is
// running, otherwise the profile name.
[DisallowMultipleComponent]
public class PlayerPublicProfile : NetworkBehaviour
{
    private const string UnsetProfileName = "PLAYER_NAME";

    [SerializeField] private SyncVar<string> _displayName = new(string.Empty, ownerAuth: true);
    [SerializeField] private SyncVar<ulong> _steamId = new(0, ownerAuth: true);

    public string DisplayName => string.IsNullOrEmpty(_displayName.value) ? $"Player {owner}" : _displayName.value;
    public ulong SteamId => _steamId.value;

    protected override void OnSpawned()
    {
        base.OnSpawned();
        if (!isOwner) return;

        var steam = NetworkManager.main ? NetworkManager.main.GetComponent<SteamSession>() : null;
        bool hasSteam = steam && steam.IsAvailable;

        _steamId.value = hasSteam ? steam.LocalSteamId : 0;
        _displayName.value = hasSteam ? steam.LocalPersonaName : ProfileName();
    }

    private string ProfileName()
    {
        var profile = PlayerProfileManager.Instance;
        bool hasName = profile && !string.IsNullOrWhiteSpace(profile.Name) && profile.Name != UnsetProfileName;
        return hasName ? profile.Name : $"Player {owner}";
    }
}
}
