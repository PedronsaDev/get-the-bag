using System.Collections.Generic;
using Project.Core.Interaction;
using PurrNet;
using UnityEngine;
using UnityEngine.Events;

namespace Project.Combat.Props
{
[RequireComponent(typeof(Collider))]
public class NetworkedToggle : NetworkedInteractableBehaviour
{
    public const string ToggleOptionId = "toggle";
    private const float MaxServerToggleDistance = 5.0f;

    [Header("Prompts")]
    [SerializeField] private string _onPrompt = "Turn Off";
    [SerializeField] private string _offPrompt = "Turn On";
    [SerializeField] private InteractionTrigger _trigger = InteractionTrigger.Press;
    [SerializeField, Min(0.1f)] private float _holdDuration = 0.75f;
    [SerializeField] private InteractionHoldPolicy _holdPolicy;

    [Header("Targets (applied on every peer)")]
    [SerializeField] private bool _startOn = true;
    [SerializeField] private GameObject[] _enableWhenOn;
    [SerializeField] private AudioSource[] _audioWhenOn;
    [SerializeField] private UnityEvent<bool> _onChanged;

    public SyncVar<bool> IsOn = new(true);
    private bool _localOn;

    public bool On => isSpawned ? IsOn.value : _localOn;

    public override string TargetName => string.IsNullOrEmpty(_targetName) ? "Switch" : _targetName;
    public override string Subtext => On ? "On" : "Off";

    protected override void Reset()
    {
        base.Reset();
        _targetName = "Switch";
        _priority = InteractionPriority.Low;
    }

    protected override void Awake()
    {
        base.Awake();
        _localOn = _startOn;
        IsOn.onChanged += Apply;
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        IsOn.onChanged -= Apply;
    }

    protected override void OnSpawned()
    {
        if (isServer) IsOn.value = _startOn;
        Apply(IsOn.value);
    }

    private void Start()
    {
        if (!isSpawned) Apply(_localOn);
    }

    private void Apply(bool on)
    {
        if (_enableWhenOn != null)
        {
            foreach (var go in _enableWhenOn)
                if (go) go.SetActive(on);
        }

        if (_audioWhenOn != null)
        {
            foreach (var src in _audioWhenOn)
            {
                if (!src) continue;
                if (on && !src.isPlaying) src.Play();
                else if (!on) src.Stop();
            }
        }

        _onChanged?.Invoke(on);
    }

    public override void PopulateOptions(in InteractionContext context, List<InteractionOption> options)
    {
        string label = On ? _onPrompt : _offPrompt;
        bool allowed = context.InteractorGameObject != null;

        if (_trigger == InteractionTrigger.Hold)
        {
            options.Add(InteractionOption.Hold(
                ToggleOptionId,
                label,
                _holdDuration,
                isEnabled: allowed,
                holdPolicy: _holdPolicy));
        }
        else
        {
            options.Add(InteractionOption.Press(ToggleOptionId, label, isEnabled: allowed));
        }
    }

    public override void OnInteract(in InteractionContext context, in InteractionOption option)
    {
        if (!isSpawned)
        {
            _localOn = !_localOn;
            Apply(_localOn);
        }
        else if (isServer)
            IsOn.value = !IsOn.value;
        else
            RpcToggle();
    }

    [ServerRpc(requireOwnership: false)]
    private void RpcToggle(RPCInfo info = default)
    {
        if (!TryValidateServerSender(info, out _, MaxServerToggleDistance))
            return;

        IsOn.value = !IsOn.value;
    }
}
}
