using System;
using System.Collections.Generic;
using Project.Core.Interaction;
using Project.Logging;
using PurrNet;
using UnityEngine;

namespace Project.Match
{
[RequireComponent(typeof(NetworkIdentity))]
public class LevelSelectorConsole : NetworkedInteractableBehaviour
{
    public const string SelectOptionId = "select";
    public const string CancelOptionId = "cancel";

    public static event Action<LevelSelectorConsole> OnConsoleInteracted;

    [Header("References")]
    [SerializeField] private LevelLaunchController _launchController;

    [Header("Settings")]
    [SerializeField, Min(0.2f)] private float _clearHoldSeconds = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        OnConsoleInteracted = null;
    }

    private bool HasSelection => Launcher && Launcher.HasSelection;
    private string SelectedName => Launcher ? LevelLaunchController.DisplayName(Launcher.Pending) : string.Empty;

    public override string TargetName => string.IsNullOrEmpty(_targetName) ? "Level Selector" : _targetName;
    public override string Subtext => HasSelection ? $"Job: {SelectedName}" : "Choose the next job";
    public override Color AccentColor => new(0.2f, 0.8f, 1.0f);
    public override InteractionPriority Priority => InteractionPriority.High;

    private bool IsHostOrOffline
    {
        get
        {
            bool isOffline = !NetworkManager.main || NetworkManager.main.isOffline;
            bool isHost = isServer || (NetworkManager.main && NetworkManager.main.isServer);
            return isOffline || isHost;
        }
    }

    private LevelLaunchController Launcher
    {
        get
        {
            if (!_launchController)
                _launchController = LevelLaunchController.Instance
                    ? LevelLaunchController.Instance
                    : FindAnyObjectByType<LevelLaunchController>();
            return _launchController;
        }
    }

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        string commonReason = GetCommonDisabledReason();
        bool allowed = string.IsNullOrEmpty(commonReason);

        string selectLabel = HasSelection ? "Change Level" : "Select Level";
        options.Add(InteractionOption.Press(SelectOptionId, selectLabel, allowed, commonReason));

        if (HasSelection)
        {
            options.Add(InteractionOption.Hold(
                CancelOptionId,
                "Cancel Job",
                _clearHoldSeconds,
                allowed,
                commonReason));
        }
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (string.Equals(option.Id, CancelOptionId, StringComparison.Ordinal))
        {
            if (Launcher) Launcher.ClearSelection();
            return;
        }

        OnConsoleInteracted?.Invoke(this);
    }

    private string GetCommonDisabledReason()
    {
        if (!IsHostOrOffline)
            return HasSelection ? $"Host only. Job: {SelectedName}" : "Host only";

        if (Launcher && Launcher.IsLoading)
            return "Deployment in progress";

        return string.Empty;
    }

    public void SelectLevel(string sceneName)
    {
        if (IsHostOrOffline)
            SelectLevelInternal(sceneName);
        else
            RpcRequestSelectLevel(sceneName);
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestSelectLevel(string sceneName, RPCInfo info = default)
    {
        if (networkManager && !networkManager.isOffline && info.sender != networkManager.localPlayer)
        {
            AppLog.LogWarning(LogChannel.Match,
                $"{nameof(LevelSelectorConsole)}: Non-host player {info.sender} attempted to select a level.", this);
            return;
        }

        SelectLevelInternal(sceneName);
    }

    private void SelectLevelInternal(string sceneName)
    {
        if (!Launcher)
        {
            AppLog.LogError(LogChannel.Match, "LevelLaunchController not found in scene. Cannot select level.", this);
            return;
        }

        Launcher.TrySelectLevel(sceneName);
    }
}
}
