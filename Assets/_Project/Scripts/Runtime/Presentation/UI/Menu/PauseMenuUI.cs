using Project.Core.Player;
using Project.Core.UI;
using Project.Logging;
using Project.Networking.Bootstrapping;
using Project.Player;
using PurrNet;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Project.UI.Menu
{
// ESC menu: party list with invites, plus Continue, Settings and Quit. The game keeps running underneath.
public class PauseMenuUI : InputBlockerUI
{
    [Header("References")]
    [SerializeField] private GameObject _root;
    [SerializeField] private PartySlotUI[] _partySlots;
    [SerializeField] private Button _continueButton;
    [SerializeField] private Button _settingsButton;
    [SerializeField] private Button _quitButton;

    [Header("Events")]
    public UnityEvent OnSettingsRequested;

    [SerializeField, Min(0.1f)] private float _partyRefreshInterval = 0.5f;

    private float _nextPartyRefresh;
    private bool _openRequested;

    private void Awake()
    {
        // Opened by ESC, not by being enabled.
        _registerOnEnable = false;

        if (_continueButton) _continueButton.onClick.AddListener(Close);
        if (_settingsButton) _settingsButton.onClick.AddListener(RequestSettings);
        if (_quitButton) _quitButton.onClick.AddListener(QuitGame);

        foreach (var slot in _partySlots)
        {
            if (slot && slot.InviteButton) slot.InviteButton.onClick.AddListener(OpenInvites);
        }

        SetRootVisible(false);
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        UIInput.OnCancel += HandleCancel;
    }

    protected override void OnDisable()
    {
        UIInput.OnCancel -= HandleCancel;
        base.OnDisable();
    }

    // The input provider raises Cancel and then closes the top blocker in the same frame, so opening here would
    // be undone at once. Decide now, while any other open window is still on the stack, and open in LateUpdate.
    private void HandleCancel()
    {
        if (!IsOpen && !UIBlockerSystem.HasActiveBlocker) _openRequested = true;
    }

    private void LateUpdate()
    {
        if (!_openRequested) return;

        _openRequested = false;
        Open();
    }

    public override void Open()
    {
        base.Open();
        SetRootVisible(true);
        RefreshParty();
    }

    public override void Close()
    {
        base.Close();
        SetRootVisible(false);
    }

    private void Update()
    {
        if (!IsOpen || Time.unscaledTime < _nextPartyRefresh) return;
        RefreshParty();
    }

    private void RefreshParty()
    {
        _nextPartyRefresh = Time.unscaledTime + _partyRefreshInterval;

        var players = PlayerIdentifier.ActivePlayers;
        bool canInvite = TryGetConnection(out var connection) && connection.CanInvite;
        var steam = connection ? connection.GetComponent<SteamSession>() : null;
        int filled = 0;

        for (int i = 0; i < players.Count && filled < _partySlots.Length; i++)
        {
            var player = players[i];
            if (!player || !player.TryGetComponent(out PlayerPublicProfile profile)) continue;

            string label = player.PlayerID == LocalPlayer ? $"{profile.DisplayName} (You)" : profile.DisplayName;
            Texture2D avatar = steam ? steam.GetAvatar(profile.SteamId) : null;
            _partySlots[filled++].ShowPlayer(label, avatar);
        }

        for (int i = filled; i < _partySlots.Length; i++)
            _partySlots[i].ShowEmpty(canInvite);
    }

    private static PlayerID? LocalPlayer => NetworkManager.main ? NetworkManager.main.localPlayer : null;

    private static bool TryGetConnection(out ConnectionStarter connection)
    {
        connection = null;
        var manager = NetworkManager.main;
        return manager && manager.TryGetComponent(out connection);
    }

    private void OpenInvites()
    {
        if (TryGetConnection(out var connection)) connection.OpenInviteOverlay();
    }

    private void RequestSettings()
    {
        if (OnSettingsRequested.GetPersistentEventCount() == 0)
            AppLog.Log(LogChannel.UI, "Settings menu is not built yet.", this);

        OnSettingsRequested?.Invoke();
    }

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void SetRootVisible(bool visible)
    {
        if (_root) _root.SetActive(visible);
    }
}
}
