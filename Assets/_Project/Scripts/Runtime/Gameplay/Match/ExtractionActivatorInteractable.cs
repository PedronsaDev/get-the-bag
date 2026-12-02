using System.Collections.Generic;
using Project.Core.Interaction;
using Project.Logging;
using Project.Match.Zones;
using PurrNet;
using UnityEngine;

namespace Project.Match
{
public class ExtractionActivatorInteractable : NetworkedInteractableBehaviour
{
    public const string ActivateOptionId = "activate_extraction";
    private const float MaxServerInteractDistance = 5.0f;

    [Header("References")]
    [SerializeField] private ExtractionZone _extractionZone;

    public SyncVar<bool> ExtractionActivated = new();

    public override string TargetName => string.IsNullOrEmpty(_targetName) ? "Extraction" : _targetName;
    public override InteractionPriority Priority => InteractionPriority.High;

    protected override void Awake()
    {
        base.Awake();
        if (!_extractionZone)
            _extractionZone = FindAnyObjectByType<ExtractionZone>();
    }

    private static bool RaidAllowsExtraction => !RaidManager.Instance || RaidManager.Instance.IsRaidActive;

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        bool allowed = !ExtractionActivated.value && RaidAllowsExtraction;
        string disabledReason = allowed
            ? null
            : (!RaidAllowsExtraction ? "The raid is not active." : "Extraction is already active.");

        options.Add(InteractionOption.Press(ActivateOptionId, "Activate Extraction", allowed, disabledReason));
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (ExtractionActivated.value)
            return;

        if (IsServerAuthority)
            TriggerActivationServer();
        else
            RpcRequestActivateExtraction();
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcRequestActivateExtraction(RPCInfo info = default)
    {
        if (!TryValidateServerSender(info, out _, MaxServerInteractDistance))
            return;

        TriggerActivationServer();
    }

    private void TriggerActivationServer()
    {
        if (ExtractionActivated.value || !RaidAllowsExtraction)
            return;

        ExtractionActivated.value = true;

        if (!_extractionZone)
            _extractionZone = FindAnyObjectByType<ExtractionZone>();

        if (_extractionZone)
            _extractionZone.ActivateExtraction();
        else
            AppLog.LogError(LogChannel.Match, $"[{nameof(ExtractionActivatorInteractable)}] ExtractionZone not found in scene!", this);
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (!_extractionZone)
        {
            Gizmos.color = Color.yellowNice;
            Gizmos.DrawWireSphere(transform.position, 0.5f);
            return;
        }

        Gizmos.color = _extractionZone.IsActivated.value ? Color.green : Color.red;
        Gizmos.DrawLine(transform.position, _extractionZone.transform.position);
    }
#endif
}
}
