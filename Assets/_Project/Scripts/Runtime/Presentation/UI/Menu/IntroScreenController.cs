using Project.Core.UI;
using Project.Logging;
using Project.Networking.Bootstrapping;
using Project.UI.Core;
using PurrNet;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Project.UI.Menu
{
public class IntroScreenController : InputBlockerUI
{
    [Header("References")]
    [SerializeField] private Button _playButton;
    [SerializeField] private Button _settingsButton;
    [SerializeField] private Button _quitButton;
    [SerializeField] private TMP_Text _statusText;

    [Header("Events")]
    public UnityEvent OnSettingsRequested;

    private bool _enteringHideout;
    private bool _hidHudCanvas;
    private bool _hudCanvasWasEnabled;

    private void Awake()
    {
        if (_playButton) _playButton.onClick.AddListener(HandlePlayClicked);
        if (_settingsButton) _settingsButton.onClick.AddListener(HandleSettingsClicked);
        if (_quitButton) _quitButton.onClick.AddListener(HandleQuitClicked);

        SetStatus(string.Empty);
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        HideInGameHud();
    }

    protected override void OnDisable()
    {
        RestoreInGameHud();
        base.OnDisable();
    }

    protected override void OnDestroy()
    {
        RestoreInGameHud();

        if (_playButton) _playButton.onClick.RemoveListener(HandlePlayClicked);
        if (_settingsButton) _settingsButton.onClick.RemoveListener(HandleSettingsClicked);
        if (_quitButton) _quitButton.onClick.RemoveListener(HandleQuitClicked);

        base.OnDestroy();
    }

    public void HandlePlayClicked()
    {
        if (_enteringHideout)
            return;

        var manager = NetworkManager.main;
        if (!manager || !manager.TryGetComponent(out ConnectionStarter starter))
        {
            AppLog.LogError(LogChannel.UI,
                "[IntroScreenController] Cannot enter hideout: ConnectionStarter not found on NetworkManager.", this);
            SetStatus("Unable to start session.");
            return;
        }

        _enteringHideout = true;
        if (_playButton) _playButton.interactable = false;
        SetStatus("Entering hideout...");
        starter.HostSolo();
    }

    public void HandleSettingsClicked()
    {
        if (OnSettingsRequested.GetPersistentEventCount() == 0)
        {
            AppLog.Log(LogChannel.UI, "[IntroScreenController] Settings menu is not built yet.", this);
            SetStatus("Settings coming soon.");
        }

        OnSettingsRequested?.Invoke();
    }

    public void HandleQuitClicked()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void SetStatus(string message)
    {
        if (_statusText)
            _statusText.text = message;
    }

    private void HideInGameHud()
    {
        var uiRoot = UIRoot.Instance;
        if (!uiRoot || !uiRoot.HUDCanvas || _hidHudCanvas)
            return;

        _hudCanvasWasEnabled = uiRoot.HUDCanvas.enabled;
        uiRoot.HUDCanvas.enabled = false;
        _hidHudCanvas = true;
    }

    private void RestoreInGameHud()
    {
        if (!_hidHudCanvas)
            return;

        _hidHudCanvas = false;
        var uiRoot = UIRoot.Instance;
        if (uiRoot && uiRoot.HUDCanvas)
            uiRoot.HUDCanvas.enabled = _hudCanvasWasEnabled;
    }
}
}
