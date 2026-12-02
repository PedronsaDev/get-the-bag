using System;
using System.Collections.Generic;
using ImprovedTimers;
using Project.Core.Player;
using Project.Logging;
using PurrNet;
using UnityEngine;

namespace Project.Match.Zones
{
[RequireComponent(typeof(AreaPlayerDetector))]
public class ExtractionZone : NetworkBehaviour
{
    public static ExtractionZone Active { get; private set; }

    [Header("References")] 
    [SerializeField] private AreaPlayerDetector _detector;
    
    [Header("Settings")]
    [SerializeField] private float _countdownDuration = 30f;

    public SyncVar<bool> IsActivated = new();
    public SyncVar<bool> IsCountdownActive = new();
    public SyncVar<float> CountdownRemaining = new();

    public float CountdownDuration => _countdownDuration;
    public float HoldoutNormalized => _countdownDuration > 0.001f && IsCountdownActive.value
        ? Mathf.Clamp01(1f - CountdownRemaining.value / _countdownDuration)
        : 0f;
    
    public event Action OnExtractionActivated;
    public event Action<PlayerID, bool> OnPlayerExtractionResolved; // player, extracted or not
    
    private CountdownTimer _exfilTimer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = null;
    
    private bool IsServerAuthority =>
        isServer || (NetworkManager.main && NetworkManager.main.isServer) ||
        (!NetworkManager.main || NetworkManager.main.isOffline);

    private void Awake()
    {
        Active = this;
        CountdownRemaining.sendIntervalInSeconds = MatchSync.CountdownSendInterval;

        if (!_detector)
        {
            _detector = GetComponent<AreaPlayerDetector>() ?? GetComponentInChildren<AreaPlayerDetector>();
        }

        _exfilTimer = new CountdownTimer(_countdownDuration);
        _exfilTimer.OnTimerStop += HandleExfilTimerStop;
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (Active == this)
            Active = null;
    }

    private void OnDisable()
    {
        if (_exfilTimer != null)
        {
            _exfilTimer.OnTimerStop -= HandleExfilTimerStop;
            _exfilTimer.Dispose();
            _exfilTimer = null;
        }
    }
    
    private void Update()
    {
        if (!IsServerAuthority)
            return;

        if (!IsActivated.value)
            return;

        if (_exfilTimer is { IsRunning: true })
        {
            CountdownRemaining.value = Mathf.Max(0f, _exfilTimer.CurrentTime);
            if (!IsCountdownActive.value)
                IsCountdownActive.value = true;
        }
        else if (IsCountdownActive.value && _exfilTimer is not { IsRunning: true })
        {
            IsCountdownActive.value = false;
            CountdownRemaining.value = 0f;
        }
    }
    
    public void ActivateExtraction()
    {
        if (IsActivated.value)
            return;

        if (RaidManager.Instance && !RaidManager.Instance.IsRaidActive)
            return;

        _detector.Activate();
        IsActivated.value = true;

        if (_exfilTimer == null)
        {
            _exfilTimer = new CountdownTimer(_countdownDuration);
            _exfilTimer.OnTimerStop += HandleExfilTimerStop;
        }
        else
        {
            _exfilTimer.Reset(_countdownDuration);
        }

        IsCountdownActive.value = true;
        CountdownRemaining.value = _countdownDuration;
        _exfilTimer.Start();

        if (RaidManager.Instance)
        {
            RaidManager.Instance.ChangeState(RaidState.ExtractionHoldout);
        }
        
        OnExtractionActivated?.Invoke();
    }

    private void HandleExfilTimerStop()
    {
        if (!IsServerAuthority || _exfilTimer == null)
            return;

        if (!_exfilTimer.IsFinished)
            return;

        IsCountdownActive.value = false;
        CountdownRemaining.value = 0f;

        if (RaidManager.Instance && !RaidManager.Instance.IsRaidActive)
            return;

        var activePlayers = PlayerIdentifier.ActivePlayers;
        var extractedPlayers = new List<PlayerID>();
        var leftBehindPlayers = new List<PlayerID>();

        for (int i = 0; i < activePlayers.Count; i++)
        {
            var p = activePlayers[i];
            if (!p || !p.PlayerID.HasValue)
                continue;

            PlayerID playerID = p.PlayerID.Value;

            if (p.IsDead)
            {
                leftBehindPlayers.Add(playerID);
                continue;
            }

            if (_detector && _detector.IsPlayerInside(playerID))
            {
                extractedPlayers.Add(playerID);
            }
            else
            {
                leftBehindPlayers.Add(playerID);
            }
        }

        RpcBroadcastExtractionResults(extractedPlayers.ToArray(), leftBehindPlayers.ToArray());

        if (RaidManager.Instance)
        {
            var outcome = extractedPlayers.Count > 0 ? RaidOutcome.Extracted : RaidOutcome.NobodyExtracted;
            RaidManager.Instance.Resolve(outcome, extractedPlayers);
        }

        AppLog.Log(LogChannel.Match, $"[ExfilZone] Exfil countdown complete. {extractedPlayers.Count} extracted, {leftBehindPlayers.Count} left behind.");
    }

    [ObserversRpc]
    private void RpcBroadcastExtractionResults(PlayerID[] extracted, PlayerID[] leftBehind)
    {
        PlayerID? localID = NetworkManager.main ? NetworkManager.main.localPlayer : null;

        foreach (var id in extracted)
        {
            bool isLocal = localID.HasValue && localID.Value == id;
            OnPlayerExtractionResolved?.Invoke(id, true);

            if (isLocal)
            {
                HandleLocalPlayerExtracted();
            }
        }

        foreach (var id in leftBehind)
        {
            bool isLocal = localID.HasValue && localID.Value == id;
            OnPlayerExtractionResolved?.Invoke(id, false);

            if (isLocal)
            {
                HandleLocalPlayerLeftBehind();
            }
        }
    }

    private void HandleLocalPlayerLeftBehind()
    {
        AppLog.Log(LogChannel.Match, "[Extraction] <color=red>You were left behind and failed to extract.</color>");
    }

    private void HandleLocalPlayerExtracted()
    {
        AppLog.Log(LogChannel.Match, "[Extraction] <color=green>You successfully extracted.</color>");
    }
}
}
