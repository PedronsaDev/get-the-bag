using Project.Match;
using TMPro;
using UnityEngine;

namespace Project.UI.Match
{
public class RaidUI : MonoBehaviour
{
    private static readonly Color SoftRed = new(1f, 0.35f, 0.35f, 1f);

    [Header("References")] 
    [SerializeField] private RaidEventChannel _raidEventChannel;
    [SerializeField] private GameObject _rootContainer;
    [SerializeField] private TMP_Text _timeText;
    
    private RaidManager _raidManager;
    private int _lastDisplayedSeconds = -1;

    private void Awake()
    {
        if (!_raidEventChannel)
        {
            _raidEventChannel = Resources.Load<RaidEventChannel>(RaidEventChannel.ResourcePath);
        }
    }

    private void OnEnable()
    {
        if (_raidEventChannel)
        {
            _raidEventChannel.OnRaidManagerUpdated += OnRaidManagerUpdated;
            _raidEventChannel.OnStateChanged += OnStateChanged;
        }

        if (!_raidManager && RaidManager.Instance)
        {
            _raidManager = RaidManager.Instance;
        }

        _lastDisplayedSeconds = -1;
        UpdatePanelVisibility(_raidManager ? _raidManager.CurrentState.value : RaidState.Preparing);
    }

    private void OnDisable()
    {
        if (_raidEventChannel)
        {
            _raidEventChannel.OnRaidManagerUpdated -= OnRaidManagerUpdated;
            _raidEventChannel.OnStateChanged -= OnStateChanged;
        }

        _raidManager = null;
        _lastDisplayedSeconds = -1;
        UpdatePanelVisibility(RaidState.Preparing);
        if (_timeText)
            _timeText.text = string.Empty;
    }

    private void Update()
    {
        if (!_raidManager || !_raidManager.IsRaidActive)
        {
            if (_rootContainer && _rootContainer.activeSelf)
                UpdatePanelVisibility(RaidState.Preparing);
            return;
        }

        int wholeSeconds = Mathf.CeilToInt(Mathf.Max(0f, _raidManager.TimeRemaining.value));
        if (wholeSeconds == _lastDisplayedSeconds)
            return;

        _lastDisplayedSeconds = wholeSeconds;
        if (_timeText)
        {
            _timeText.SetText("{0:00}:{1:00}", (float)(wholeSeconds / 60), (float)(wholeSeconds % 60));
            _timeText.color = wholeSeconds < 300 ? SoftRed : Color.white;
        }
    }

    private void OnRaidManagerUpdated(RaidManager raidManager)
    {
        _raidManager = raidManager;
        _lastDisplayedSeconds = -1;
        UpdatePanelVisibility(_raidManager ? _raidManager.CurrentState.value : RaidState.Preparing);
    }

    private void OnStateChanged(RaidState newState)
    {
        UpdatePanelVisibility(newState);
    }

    private void UpdatePanelVisibility(RaidState state)
    {
        bool visible = state is RaidState.InRaid or RaidState.ExtractionHoldout;
        if (!visible)
            _lastDisplayedSeconds = -1;

        if (_rootContainer)
            _rootContainer.SetActive(visible);
    }
}
}