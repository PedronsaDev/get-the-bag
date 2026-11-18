using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Project.Combat.Health;
using Project.Core.Player;
using Project.Core.Raid;
using Project.Logging;
using Project.Loot;
using Project.Loot.World;
using Project.Definitions.Loot;
using Project.Networking.Scenes;
using PurrNet;
using UnityEngine;

namespace Project.Match
{
public enum RaidState
{
    WaitingAtPlatform,
    InRaid,
    ExtractionAvailable,
    ExtractionHoldout,
    Completed,
    Failed
}

public class RaidManager : NetworkBehaviour
{
    public static RaidManager Instance { get; private set; }

    [Header("References")]
    [SerializeField] private RaidEventChannel _raidEvents;

    [Header("Start")]
    [Tooltip("Give every player without a bag an empty one when the raid goes live.")]
    [SerializeField] private bool _giveBagsOnStart = true;

    [Header("Payout")]
    [Tooltip("Extra percentage of the crew haul banked when the raid ends without an alarm.")]
    [SerializeField, Min(0)] private int _stealthBonusPercent = 20;
    [Tooltip("Money taken from the crew payout per civilian killed, before it is split.")]
    [SerializeField, Min(0)] private int _civilianKillPenalty = 500;

    [Header("Return")]
    [SerializeField] private string _hubSceneName = "Scene_Hub";
    [Tooltip("Seconds after the raid ends before everyone is sent back to the hub. 0 = only when the host calls ReturnToHub().")]
    [SerializeField, Min(0f)] private float _autoReturnSeconds = 15f;

    [Header("Networked State")]
    public SyncVar<RaidState> CurrentState = new();
    public SyncVar<float> TimeRemaining = new(1200f);
    public SyncVar<int> StandingPlayerCount = new();
    public SyncVar<int> DownedPlayerCount = new();
    public SyncVar<int> DeadPlayerCount = new();
    public SyncVar<RaidResults> Results = new();
    public SyncVar<float> ReturnCountdown = new();
    public SyncVar<int> SecuredBagCount = new();
    public SyncVar<int> SecuredValue = new();

    private static int _runCounter;

    private LevelReadyGate _gate;
    private bool _resolved;
    private bool _returning;
    private float _returnTimer;
    private int _lastAnnouncedRun;
    private readonly List<DuffleBagItemEntry> _securedItems = new();

    public bool IsRaidActive =>
        CurrentState.value is RaidState.InRaid or RaidState.ExtractionAvailable or RaidState.ExtractionHoldout;
    public bool IsResolved => CurrentState.value is RaidState.Completed or RaidState.Failed;

    private bool IsServerAuthority =>
        isServer || (NetworkManager.main && NetworkManager.main.isServer) || (!NetworkManager.main || NetworkManager.main.isOffline);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => _runCounter = 0;

    private void Awake()
    {
        TimeRemaining.sendIntervalInSeconds = MatchSync.CountdownSendInterval;

        if (!Instance)
        {
            Instance = this;
        }

        if (!_raidEvents)
        {
            _raidEvents = Resources.Load<RaidEventChannel>(RaidEventChannel.ResourcePath);
        }

        CurrentState.onChanged += HandleNetworkStateChanged;
        Results.onChanged += HandleResultsChanged;
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        CurrentState.onChanged -= HandleNetworkStateChanged;
        Results.onChanged -= HandleResultsChanged;
        if (_gate) _gate.OnPhaseChanged -= HandleGatePhaseChanged;
        if (Instance == this)
            Instance = null;
    }

    private void OnEnable()
    {
        if (_raidEvents)
            _raidEvents.OnInfilCompleted += HandleInfilCompleted;
    }

    private void OnDisable()
    {
        if (_raidEvents)
            _raidEvents.OnInfilCompleted -= HandleInfilCompleted;
    }

    private void Start()
    {
        if (_raidEvents)
            _raidEvents.RaiseRaidManagerUpdated(this);

        if (IsServerAuthority)
        {
            SetState(RaidState.WaitingAtPlatform);

            _gate = LevelReadyGate.Instance;
            if (_gate)
            {
                _gate.OnPhaseChanged += HandleGatePhaseChanged;
                if (_gate.IsLive) HandleGatePhaseChanged(LevelPhase.Live);
            }
        }
    }

    private void HandleGatePhaseChanged(LevelPhase phase)
    {
        if (phase == LevelPhase.Live && CurrentState.value == RaidState.WaitingAtPlatform)
            SetState(RaidState.InRaid);
    }

    private void HandleInfilCompleted()
    {
        if (IsServerAuthority && CurrentState.value == RaidState.WaitingAtPlatform)
            SetState(RaidState.InRaid);
    }

    private void Update()
    {
        if (!IsServerAuthority)
            return;

        if (IsRaidActive)
        {
            TimeRemaining.value -= Time.deltaTime;
            EvaluatePlayerStatuses();
            if (TimeRemaining.value <= 0f)
            {
                AppLog.Log(LogChannel.Match, "[RaidManager] Raid timer expired.", this);
                Resolve(RaidOutcome.TimedOut, null);
            }
        }
        else if (_resolved && !_returning && _autoReturnSeconds > 0f)
        {
            _returnTimer -= Time.deltaTime;
            float shown = Mathf.Ceil(Mathf.Max(0f, _returnTimer));
            if (!Mathf.Approximately(ReturnCountdown.value, shown))
                ReturnCountdown.value = shown;

            if (_returnTimer <= 0f)
                ReturnToHub();
        }
    }

    private void EvaluatePlayerStatuses()
    {
        var activePlayers = PlayerIdentifier.ActivePlayers;
        int standing = 0;
        int downed = 0;
        int dead = 0;

        for (int i = 0; i < activePlayers.Count; i++)
        {
            var p = activePlayers[i];
            if (!p) continue;
            if (p.IsDead)
                dead++;
            else if (p.IsDowned)
                downed++;
            else
                standing++;
        }

        StandingPlayerCount.value = standing;
        DownedPlayerCount.value = downed;
        DeadPlayerCount.value = dead;

        if (activePlayers.Count > 0 && standing == 0)
        {
            AppLog.Log(LogChannel.Match, "[RaidManager] All players eliminated or downed. Raid failed.", this);
            Resolve(RaidOutcome.Wiped, null);
        }
    }

    public void Resolve(RaidOutcome outcome, IReadOnlyCollection<PlayerID> extracted)
    {
        if (!IsServerAuthority || _resolved || !IsRaidActive)
            return;

        _resolved = true;
        MakePlayersInvulnerable();

        var extractedSet = extracted != null ? new HashSet<PlayerID>(extracted) : new HashSet<PlayerID>();
        var results = BankAndBuildResults(outcome, extractedSet, ReadThreatSummary());

        Results.value = results;
        if (!isSpawned) HandleResultsChanged(results);

        SetState(outcome == RaidOutcome.Extracted ? RaidState.Completed : RaidState.Failed);

        _returnTimer = _autoReturnSeconds;
        ReturnCountdown.value = Mathf.Ceil(_autoReturnSeconds);

        AppLog.Log(LogChannel.Match,
            $"[RaidManager] Run {results.RunId} resolved: {outcome}, {extractedSet.Count} extracted, " +
            $"{(results.Stealth ? "stealth" : "loud")}, {results.CivilianKills} civilian(s) killed, " +
            $"assault {results.AssaultsReached}.", this);
    }

    // The raid is over, so nothing still firing should down a player on the results screen.
    private static void MakePlayersInvulnerable()
    {
        var activePlayers = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < activePlayers.Count; i++)
        {
            var pawn = activePlayers[i];
            if (!pawn) continue;

            var health = pawn.transform.root.GetComponentInChildren<HealthComponent>(true);
            if (health) health.SetInvulnerable(true);
        }
    }

    private readonly struct ThreatSummary
    {
        public readonly bool Stealth;
        public readonly byte AlarmReason;
        public readonly int CivilianKills;
        public readonly int AssaultsReached;

        public ThreatSummary(bool stealth, byte alarmReason, int civilianKills, int assaultsReached)
        {
            Stealth = stealth;
            AlarmReason = alarmReason;
            CivilianKills = civilianKills;
            AssaultsReached = assaultsReached;
        }
    }

    // The AI's counters are final at resolve time; its phase may lag a frame, so it is not used here.
    private static ThreatSummary ReadThreatSummary()
    {
        var threat = ThreatStatus.Current;
        if (threat == null)
            return new ThreatSummary(true, ThreatStatus.NoAlarmReason, 0, 0);

        bool stealth = threat.AlarmReason == ThreatStatus.NoAlarmReason;
        return new ThreatSummary(stealth, threat.AlarmReason, threat.CivilianKills, threat.AssaultNumber);
    }

    public void SecureBag(DuffleBagSnapshot bag)
    {
        if (!IsServerAuthority || !IsRaidActive) return;

        DuffleBagItems.MergeAll(_securedItems, bag.Items);
        SecuredBagCount.value++;
        SecuredValue.value += bag.TotalValue;
        AppLog.Log(LogChannel.Match, $"[RaidManager] Bag secured (${bag.TotalValue:N0}). Crew haul ${SecuredValue.value:N0}.", this);
    }

    private RaidResults BankAndBuildResults(RaidOutcome outcome, HashSet<PlayerID> extracted, ThreatSummary threat)
    {
        var haulItems = new List<DuffleBagItemEntry>(_securedItems);
        int haulValue = SecuredValue.value;
        int bagsSecured = SecuredBagCount.value;
        int bagsLost = CountLooseBagsWithLoot();
        var players = new List<RaidPlayerResult>();
        int extractedCount = 0;

        var activePlayers = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < activePlayers.Count; i++)
        {
            var pawn = activePlayers[i];
            if (!pawn || !pawn.PlayerID.HasValue) continue;

            PlayerID id = pawn.PlayerID.Value;
            bool didExtract = outcome == RaidOutcome.Extracted && extracted.Contains(id) && !pawn.IsDead;
            var carrier = pawn.transform.root.GetComponentInChildren<IDuffleBagCarrier>(true);

            if (carrier != null)
            {
                int carriedBags = CountBagsWithLoot(carrier);
                if (didExtract)
                {
                    carrier.CopyCarriedItems(haulItems);
                    haulValue += carrier.CarriedValue;
                    bagsSecured += carriedBags;
                }
                else
                {
                    bagsLost += carriedBags;
                }

                carrier.ClearBagContents();
            }

            if (didExtract) extractedCount++;
            players.Add(new RaidPlayerResult { Player = id, Extracted = didExtract });
        }

        var payout = RaidPayout.Calculate(haulValue, extractedCount, threat.Stealth, threat.CivilianKills,
            _stealthBonusPercent, _civilianKillPenalty);

        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player.Extracted) player.Share = payout.Share;
            players[i] = player;
        }

        var ids = new string[haulItems.Count];
        var quantities = new int[haulItems.Count];
        var damage = new float[haulItems.Count];
        for (int i = 0; i < haulItems.Count; i++)
        {
            ids[i] = haulItems[i].ItemId;
            quantities[i] = haulItems[i].Quantity;
            damage[i] = haulItems[i].Damage;
        }

        return new RaidResults
        {
            RunId = ++_runCounter,
            Outcome = outcome,
            Players = players.ToArray(),
            HaulItemIds = ids,
            HaulItemQuantities = quantities,
            HaulItemDamage = damage,
            HaulValue = haulValue,
            BagsSecured = bagsSecured,
            BagsLost = bagsLost,
            StealthBonus = payout.StealthBonus,
            CivilianPenalty = payout.CivilianPenalty,
            CrewPayout = payout.CrewPayout,
            Stealth = threat.Stealth,
            AlarmReason = threat.AlarmReason,
            CivilianKills = threat.CivilianKills,
            AssaultsReached = threat.AssaultsReached
        };
    }

    private static int CountBagsWithLoot(IDuffleBagCarrier carrier)
    {
        int bags = carrier.StowedItems.Count > 0 ? 1 : 0;
        if (carrier.HasHandBag) bags++;
        return bags;
    }

    private static int CountLooseBagsWithLoot()
    {
        int bags = 0;
        foreach (var bag in FindObjectsByType<WorldDuffleBag>())
        {
            if (bag.ItemCount > 0) bags++;
        }

        return bags;
    }

    public void ReturnToHub()
    {
        if (!IsServerAuthority || !_resolved || _returning)
            return;

        ReturnToHubAsync().Forget();
    }

    private async UniTaskVoid ReturnToHubAsync()
    {
        var coordinator = NetworkSceneCoordinator.Instance;
        if (!coordinator)
        {
            AppLog.LogError(LogChannel.Match, "[RaidManager] Cannot return to hub: NetworkSceneCoordinator missing.", this);
            return;
        }

        _returning = true;
        bool ok = await coordinator.TransitionToSceneAsync(_hubSceneName);
        if (this && !ok)
        {
            AppLog.LogWarning(LogChannel.Match, "[RaidManager] Return to hub failed; host can try again.", this);
            _returning = false;
        }
    }

    public void ChangeState(RaidState newState)
    {
        if (newState is RaidState.Completed or RaidState.Failed)
        {
            AppLog.LogWarning(LogChannel.Match, $"[RaidManager] Use Resolve() to end a raid, not ChangeState({newState}).", this);
            return;
        }

        if (_resolved) return;
        SetState(newState);
    }

    private void SetState(RaidState newState)
    {
        if (!IsServerAuthority)
            return;

        if (CurrentState.value != newState)
        {
            var previous = CurrentState.value;
            CurrentState.value = newState;
            if (newState == RaidState.WaitingAtPlatform)
                TimeRemaining.value = 1200f;
            if (newState == RaidState.InRaid && previous == RaidState.WaitingAtPlatform && _giveBagsOnStart)
                GiveStartingBags();
        }
    }

    private void GiveStartingBags()
    {
        int given = 0;
        var activePlayers = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < activePlayers.Count; i++)
        {
            var pawn = activePlayers[i];
            if (!pawn) continue;

            var carrier = pawn.transform.root.GetComponentInChildren<IDuffleBagCarrier>(true);
            if (carrier == null || carrier.HasBag) continue;

            carrier.EquipBag(DuffleBagSnapshot.Empty);
            given++;
        }

        AppLog.Log(LogChannel.Match, $"[RaidManager] Gave {given} starting bag(s).", this);
    }

    private void HandleNetworkStateChanged(RaidState newState)
    {
        PublishToLifecycle(newState);

        if (!_raidEvents)
            return;

        switch (newState)
        {
            case RaidState.Completed:
                _raidEvents.RaiseRaidCompleted();
                break;
            case RaidState.Failed:
                _raidEvents.RaiseRaidFailed();
                break;
        }

        _raidEvents.RaiseStateChanged(newState);
    }

    // Runs on every peer (SyncVar change), so the lifecycle is correct on clients too.
    private static void PublishToLifecycle(RaidState state)
    {
        switch (state)
        {
            case RaidState.ExtractionHoldout:
                RaidLifecycle.MarkExtraction();
                break;
            case RaidState.Completed:
            case RaidState.Failed:
                RaidLifecycle.MarkEnded();
                break;
        }
    }

    private void HandleResultsChanged(RaidResults results)
    {
        if (!results.IsValid || results.RunId == _lastAnnouncedRun) return;

        _lastAnnouncedRun = results.RunId;

        // Deposit first, so the results screen already shows the new bank total.
        RaidPayoutDeposit.DepositForLocalPlayer(results);
        if (_raidEvents) _raidEvents.RaiseResultsReady(results);
    }
}
}
