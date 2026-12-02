using System.Text;
using Project.Content;
using Project.Core.UI;
using Project.Definitions.Loot;
using Project.Logging;
using Project.Match;
using Project.Player.Profile;
using TMPro;
using UnityEngine;

namespace Project.UI.Match
{
/// <summary>
/// Post-raid results panel. Fills every text at once when <see cref="RaidEventChannel.OnResultsReady"/> fires,
/// updates the return countdown, and hides when the loading screen appears.
/// </summary>
public class RaidResultsUI : MonoBehaviour, IInputBlocker
{
    [Header("References")]
    [SerializeField] private RaidEventChannel _raidEventChannel;
    [SerializeField] private CanvasGroup _canvasGroup;

    [Header("Input")]
    [Tooltip("Registers with UIBlockerSystem while visible so gameplay actions stay blocked and the cursor unlocks for host actions.")]
    [SerializeField] private bool _blockInputWhileVisible = true;

    [Header("Texts")]
    [SerializeField] private TMP_Text _outcomeText;
    [SerializeField] private TMP_Text _itemsText;
    [SerializeField] private TMP_Text _runValueText;
    [SerializeField] private TMP_Text _summaryText;
    [SerializeField] private TMP_Text _bonusText;
    [SerializeField] private TMP_Text _bankedText;
    [SerializeField] private TMP_Text _returnText;

    [Header("Outcome headers")]
    [SerializeField] private string _extractedHeader = "JOB COMPLETE";
    [SerializeField] private string _leftBehindHeader = "LEFT BEHIND";
    [SerializeField] private string _nobodyExtractedHeader = "NOBODY GOT OUT";
    [SerializeField] private string _wipedHeader = "CREW DOWN";
    [SerializeField] private string _timedOutHeader = "OUT OF TIME";
    [SerializeField] private string _noDataHeader = "RAID OVER";

    [Header("Alarm reasons, indexed by the AI's AlarmReason: GuardAlerted, BodyFound, CivilianCall, CivilianKilled, CivilianEscaped")]
    [SerializeField] private string[] _alarmReasonTexts =
    {
        "A guard raised the alarm",
        "A body was found",
        "A civilian called the police",
        "A civilian was killed",
        "A civilian escaped and alerted the police"
    };
    [SerializeField] private string _unknownAlarmReasonText = "The alarm was raised";
    [SerializeField] private string _noAlarmText = "No alarm raised";

    private bool _visible;
    private int _shownRunId;
    private int _shownReturnSeconds = -1;

    string IInputBlocker.BlockerId => nameof(RaidResultsUI);
    bool IInputBlocker.BlocksMovement => true;
    bool IInputBlocker.BlocksLook => true;
    bool IInputBlocker.BlocksActions => true;
    bool IInputBlocker.UnlocksCursor => true;
    bool IInputBlocker.ClosesOnCancel => false;
    void IInputBlocker.Close() => Hide();

    private void Awake()
    {
        if (!_raidEventChannel)
            _raidEventChannel = Resources.Load<RaidEventChannel>(RaidEventChannel.ResourcePath);

        if (!_canvasGroup && !TryGetComponent(out _canvasGroup))
            _canvasGroup = gameObject.AddComponent<CanvasGroup>();

        SetVisible(false);
    }

    private void OnEnable()
    {
        if (_raidEventChannel)
        {
            _raidEventChannel.OnResultsReady += HandleResultsReady;
            _raidEventChannel.OnRaidManagerUpdated += HandleRaidManagerUpdated;
        }

        var raid = RaidManager.Instance;
        if (raid && raid.Results.value.IsValid)
            HandleResultsReady(raid.Results.value);
    }

    private void OnDisable()
    {
        if (_raidEventChannel)
        {
            _raidEventChannel.OnResultsReady -= HandleResultsReady;
            _raidEventChannel.OnRaidManagerUpdated -= HandleRaidManagerUpdated;
        }

        _shownRunId = 0;
        SetVisible(false);
    }

    private void OnDestroy()
    {
        UIBlockerSystem.Unregister(this);
    }

    private void Update()
    {
        if (!_visible) return;

        if (LevelLoadingStatus.IsShowing)
        {
            _shownRunId = 0;
            Hide();
            return;
        }

        UpdateReturnText();
    }

    public void Hide() => SetVisible(false);

    /// <summary>Host-only HUD hook for an optional "Return to Hideout" button on the results panel.</summary>
    public void RequestReturnToHub()
    {
        var raid = RaidManager.Instance;
        if (raid)
            raid.ReturnToHub();
    }

    private void HandleRaidManagerUpdated(RaidManager raid)
    {
        if (!raid || !raid.IsResolved)
        {
            _shownRunId = 0;
            if (_visible)
                Hide();
        }
    }

    private void HandleResultsReady(RaidResults results)
    {
        if (!results.IsValid)
        {
            AppLog.LogError(LogChannel.Match, $"[RaidResultsUI] Invalid raid results (outcome {results.Outcome}).", this);
            return;
        }

        if (results.RunId == _shownRunId) return;
        _shownRunId = results.RunId;

        Show(results);
    }

    private void Show(RaidResults results)
    {
        ClearTexts();

        bool hasPlayer = results.TryGetLocalPlayer(out var me);

        SetText(_outcomeText, hasPlayer ? HeaderFor(results.Outcome, me.Extracted) : _noDataHeader);
        if (hasPlayer)
        {
            bool crewGotOut = results.Outcome == RaidOutcome.Extracted;
            SetText(_itemsText, BuildItemsText(results, crewGotOut));
            SetText(_runValueText, BuildTakeText(results, crewGotOut));
            SetText(_summaryText, BuildSummaryText(results));
            SetText(_bonusText, BuildBonusText(results));
            SetText(_bankedText, BuildBankedText(me));
        }

        _shownReturnSeconds = -1;
        SetVisible(true);
        UpdateReturnText();
    }

    private string HeaderFor(RaidOutcome outcome, bool extracted) => outcome switch
    {
        RaidOutcome.Extracted => extracted ? _extractedHeader : _leftBehindHeader,
        RaidOutcome.NobodyExtracted => _nobodyExtractedHeader,
        RaidOutcome.Wiped => _wipedHeader,
        RaidOutcome.TimedOut => _timedOutHeader,
        _ => _noDataHeader
    };

    private static string BuildItemsText(RaidResults results, bool crewGotOut)
    {
        int count = results.HaulItemIds?.Length ?? 0;
        if (count == 0) return "HAUL\nNothing";

        var sb = new StringBuilder(crewGotOut ? "HAUL\n" : "HAUL (lost)\n");
        var registry = GameContent.LootRegistry;
        for (int i = 0; i < count; i++)
        {
            string id = results.HaulItemIds[i];
            int quantity = results.HaulItemQuantities != null && i < results.HaulItemQuantities.Length
                ? results.HaulItemQuantities[i]
                : 1;

            float damage = results.HaulItemDamage != null && i < results.HaulItemDamage.Length ? results.HaulItemDamage[i] : 0f;
            var entry = new DuffleBagItemEntry(id, quantity, damage);

            string name = id;
            int value = 0;
            if (registry && registry.TryGetById(id, out var definition))
            {
                name = definition.Name;
                value = DuffleBagItems.ValueOf(entry, definition);
            }

            sb.Append(name).Append("  x").Append(quantity);
            if (damage > 0.005f) sb.Append("  ").Append(Mathf.RoundToInt((1f - damage) * 100f)).Append('%');
            sb.Append("   $").Append(value.ToString("N0")).Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildTakeText(RaidResults results, bool crewGotOut)
    {
        string take = crewGotOut ? $"CREW TAKE  ${results.HaulValue:N0}" : $"CREW TAKE  ${results.HaulValue:N0}  LOST";
        return $"{take}\nBags secured {results.BagsSecured}   Bags lost {results.BagsLost}";
    }

    private string BuildSummaryText(RaidResults results)
    {
        if (results.Stealth)
            return $"STEALTH - {_noAlarmText}";

        return $"LOUD - {AlarmReasonText(results.AlarmReason)}\n" +
               $"Assaults survived {results.AssaultsReached}   Civilians killed {results.CivilianKills}";
    }

    private static string BuildBonusText(RaidResults results)
    {
        if (results.StealthBonus > 0) return $"Stealth bonus  +${results.StealthBonus:N0}";
        if (results.CivilianPenalty > 0) return $"Civilian penalty  -${results.CivilianPenalty:N0}";
        return string.Empty;
    }

    // RaidManager deposits the share into the local profile before this panel is filled.
    private static string BuildBankedText(RaidPlayerResult me)
    {
        string share = me.Extracted ? $"YOUR SHARE  ${me.Share:N0}" : "YOUR SHARE  $0  (left behind)";
        var profile = PlayerProfileManager.Instance;
        return profile ? $"{share}   TOTAL  ${profile.Scrip:N0}" : share;
    }

    private string AlarmReasonText(byte reason)
    {
        bool known = _alarmReasonTexts != null && reason < _alarmReasonTexts.Length &&
                     !string.IsNullOrEmpty(_alarmReasonTexts[reason]);
        return known ? _alarmReasonTexts[reason] : _unknownAlarmReasonText;
    }

    private void UpdateReturnText()
    {
        if (!_returnText) return;

        int seconds = Mathf.CeilToInt(GetReturnSeconds());
        if (seconds == _shownReturnSeconds) return;

        _shownReturnSeconds = seconds;
        _returnText.text = seconds > 0 ? $"Back to the hideout in {seconds}" : string.Empty;
    }

    private float GetReturnSeconds()
    {
        var raid = RaidManager.Instance;
        if (raid) return raid.IsResolved ? raid.ReturnCountdown.value : 0f;
#if UNITY_EDITOR
        if (_previewReturnEnd > 0f) return Mathf.Max(0f, _previewReturnEnd - Time.unscaledTime);
#endif
        return 0f;
    }

    private void ClearTexts()
    {
        SetText(_outcomeText, string.Empty);
        SetText(_itemsText, string.Empty);
        SetText(_runValueText, string.Empty);
        SetText(_summaryText, string.Empty);
        SetText(_bonusText, string.Empty);
        SetText(_bankedText, string.Empty);
        SetText(_returnText, string.Empty);
    }

    private static void SetText(TMP_Text text, string value)
    {
        if (text) text.text = value;
    }

    private void SetVisible(bool visible)
    {
        _visible = visible;
        if (_canvasGroup)
        {
            _canvasGroup.alpha = visible ? 1f : 0f;
            _canvasGroup.blocksRaycasts = visible;
            _canvasGroup.interactable = visible;
        }

        if (visible && _blockInputWhileVisible)
            UIBlockerSystem.Register(this);
        else
            UIBlockerSystem.Unregister(this);
    }

#if UNITY_EDITOR
    private float _previewReturnEnd = -1f;

    public void StartPreviewReturnCountdown(float seconds) => _previewReturnEnd = Time.unscaledTime + seconds;
#endif
}
}
