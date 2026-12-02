using System;
using System.Collections.Generic;
using Project.Combat.Core;
using Project.Core.Input;
using Project.Core.Interaction;
using Project.Core.UI;
using Project.Player.FPSCamera;
using Project.Player.Health;
using Project.Player.Input;
using Project.Player.Loot;
using PurrNet;
using UnityEngine;

namespace Project.Player.Interaction
{
public class PlayerInteractor : NetworkBehaviour, IPlayerInteractor
{
    private const float LookAroundRangeGraceMeters = 0.5f;

    [Header("Detection Settings")]
    [SerializeField] private float _detectionRange = 3.5f;
    [SerializeField] private float _assistRadius = 0.5f;
    [SerializeField] private LayerMask _interactableLayers;
    [Tooltip("Solid geometry layers that block line-of-sight to interactables.")]
    [SerializeField] private LayerMask _occlusionLayers = 1;

    [Header("References")]
    [SerializeField] private LocalPlayerInputProvider _inputProvider;
    [SerializeField] private PlayerFacade _playerFacade;
    [SerializeField] private FPSCameraController _cameraController;
    [SerializeField] private PlayerHealthSystem _health;
    [SerializeField] private PlayerDuffleBagController _bagController;

    private readonly InteractionScanner _scanner = new();
    private readonly InteractionInputResolver _resolver = new();
    private readonly List<InteractionOption> _optionsBuffer = new(4);
    private readonly List<InteractionOptionSnapshot> _visibleSnapshots = new(4);

    private IInteractable _currentTarget;
    private float _currentDistance;
    private IInteractable _lockedHoldTarget;
    private InteractionPromptSnapshot _currentPrompt = InteractionPromptSnapshot.Empty;

    public GameObject InteractorGameObject => gameObject;
    public Transform AimTransform => _cameraController ? _cameraController.PitchPivot : transform;
    public IInteractable CurrentTarget => _lockedHoldTarget ?? _currentTarget;
    public float CurrentHoldProgress => _resolver.HoldProgress;
    public InputControlPrompt InteractPrompt => _inputProvider ? _inputProvider.InteractPrompt : InputControlPrompt.DefaultInteract;
    public string InteractKeyDisplayName => InteractPrompt.DisplayName;
    public InteractionPromptSnapshot CurrentPrompt => _currentPrompt;

    private bool IsIncapacitated => _health && !_health.IsAlive;

    public event Action<IInteractable> OnTargetChanged;
    public event Action<InteractionPromptSnapshot> OnPromptStateChanged;
    public event Action<IInteractable, InteractionOption> OnHoldStarted;
    public event Action<float> OnHoldProgressChanged;
    public event Action<IInteractable, InteractionOption> OnHoldCancelled;
    public event Action<IInteractable, InteractionOption> OnInteractionExecuted;
    public event Action<IInteractable, InteractionOption, string> OnInteractionDenied;

    private void Awake()
    {
        int interactableLayer = LayerMask.NameToLayer(InteractableHelpers.InteractableLayerName);
        if (interactableLayer >= 0)
            _interactableLayers |= 1 << interactableLayer;

        if (!_inputProvider)
            _inputProvider = GetComponent<LocalPlayerInputProvider>() ??
                             GetComponentInParent<LocalPlayerInputProvider>() ??
                             GetComponentInChildren<LocalPlayerInputProvider>();

        if (!_playerFacade)
            _playerFacade = GetComponentInParent<PlayerFacade>();

        if (!_cameraController)
            _cameraController = GetComponentInChildren<FPSCameraController>();

        if (!_health)
            _health = GetComponent<PlayerHealthSystem>() ?? GetComponentInParent<PlayerHealthSystem>();

        if (!_bagController)
            _bagController = GetComponent<PlayerDuffleBagController>() ?? GetComponentInParent<PlayerDuffleBagController>();
    }

    private void OnEnable()
    {
        if (_health)
            _health.OnDamaged += HandleLocalPlayerDamaged;

        if (_inputProvider)
            _inputProvider.OnInteractPromptChanged += HandleInteractPromptChanged;
    }

    private void OnDisable()
    {
        if (_health)
            _health.OnDamaged -= HandleLocalPlayerDamaged;

        if (_inputProvider)
            _inputProvider.OnInteractPromptChanged -= HandleInteractPromptChanged;

        ClearTarget();
    }

    private void Update()
    {
        if (!isOwner)
            return;

        if (UIBlockerSystem.IsActionsBlocked || IsIncapacitated)
        {
            ClearTarget();
            return;
        }

        UpdateTargetDetection();
        UpdateInteractionInput();
        PublishPromptSnapshotIfChanged(force: false);
    }

    private void HandleLocalPlayerDamaged(DamageResult result)
    {
        if (!result.Applied || !_resolver.IsHolding)
            return;

        if (_resolver.ActiveHoldOption.HoldPolicy.CancelOnDamage)
            CancelActiveHold();
    }

    private void HandleInteractPromptChanged(InputControlPrompt _)
    {
        PublishPromptSnapshotIfChanged(force: true);
    }

    private void ClearTarget()
    {
        CancelActiveHold();

        var previous = _currentTarget;
        _currentTarget = null;
        _lockedHoldTarget = null;
        _currentDistance = 0f;

        if (IsAliveInteractable(previous))
            previous.OnHoverExit(BuildContext(0f));

        if (previous != null)
            OnTargetChanged?.Invoke(null);

        if (_currentPrompt.HasTarget)
        {
            _currentPrompt = InteractionPromptSnapshot.Empty;
            OnPromptStateChanged?.Invoke(_currentPrompt);
        }
    }

    private void UpdateTargetDetection()
    {
        var aim = AimTransform;
        Vector3 origin = aim.position;
        Vector3 forward = aim.forward;

        // If actively holding with AllowLookAround, validate distance + LOS to the locked target instead of cancelling on look-away.
        if (_lockedHoldTarget != null)
        {
            if (CanMaintainLookAroundHold(_lockedHoldTarget, origin, out float lockedDistance))
            {
                _currentDistance = lockedDistance;
                return;
            }

            CancelActiveHold();
        }

        _scanner.Scan(
            origin,
            forward,
            transform.root,
            _detectionRange,
            _assistRadius,
            _interactableLayers,
            _occlusionLayers,
            out IInteractable found,
            out float distance);

        _currentDistance = distance;

        if (!ReferenceEquals(found, _currentTarget))
        {
            CancelActiveHold();

            var previous = _currentTarget;
            if (IsAliveInteractable(previous))
                previous.OnHoverExit(BuildContext(0f));

            _currentTarget = found;

            if (IsAliveInteractable(_currentTarget))
                _currentTarget.OnHoverEnter(BuildContext(_currentDistance));

            OnTargetChanged?.Invoke(_currentTarget);
        }
    }

    private bool CanMaintainLookAroundHold(IInteractable target, Vector3 origin, out float distance)
    {
        distance = 0f;
        if (!IsAliveInteractable(target))
            return false;

        Transform focus = target.FocusTransform;
        if (!focus)
            return false;

        Vector3 point = focus.position;
        distance = Vector3.Distance(origin, point);
        float allowedRange = (target.MaxRange > 0f ? target.MaxRange : _detectionRange) + LookAroundRangeGraceMeters;
        if (distance > allowedRange)
            return false;

        return InteractionScanner.HasLineOfSight(origin, focus.root, point, transform.root, _occlusionLayers);
    }

    private void UpdateInteractionInput()
    {
        var target = CurrentTarget;
        if (!IsAliveInteractable(target))
        {
            if (_currentTarget != null || _lockedHoldTarget != null)
                ClearTarget();
            return;
        }

        var context = BuildContext(_currentDistance);
        _optionsBuffer.Clear();
        target.PopulateOptions(context, _optionsBuffer);

        var input = _inputProvider
            ? _inputProvider.GetCurrentInput()
            : (_playerFacade ? _playerFacade.CurrentInput : default);

        var step = _resolver.Step(_optionsBuffer, input.InteractPressed, input.InteractHeld, Time.deltaTime);

        if (step.HoldStarted)
        {
            if (step.Option.DropsHandBag)
                DropHandBagIfCarried();

            if (step.Option.HoldPolicy.AllowLookAround)
                _lockedHoldTarget = target;

            target.OnHoldStart(context, step.Option);
            OnHoldStarted?.Invoke(target, step.Option);
        }

        if (step.HoldProgressChanged)
            OnHoldProgressChanged?.Invoke(step.HoldProgress);

        if (step.HoldCancelled)
        {
            _lockedHoldTarget = null;
            if (IsAliveInteractable(target))
                target.OnHoldCancel(context, step.Option);
            OnHoldCancelled?.Invoke(target, step.Option);
        }

        if (step.Executed)
        {
            _lockedHoldTarget = null;
            if (step.Option.DropsHandBag)
                DropHandBagIfCarried();

            target.OnInteract(context, step.Option);
            OnInteractionExecuted?.Invoke(target, step.Option);
        }
        else if (step.Denied)
        {
            OnInteractionDenied?.Invoke(target, step.Option, step.DeniedReason);
        }
    }

    private void CancelActiveHold()
    {
        var holdTarget = _lockedHoldTarget ?? _currentTarget;
        _lockedHoldTarget = null;

        var result = _resolver.CancelIfActive();
        if (!result.HoldCancelled)
            return;

        OnHoldProgressChanged?.Invoke(0f);
        if (IsAliveInteractable(holdTarget))
            holdTarget.OnHoldCancel(BuildContext(_currentDistance), result.Option);
        OnHoldCancelled?.Invoke(holdTarget, result.Option);
    }

    private void PublishPromptSnapshotIfChanged(bool force)
    {
        var target = CurrentTarget;
        if (!IsAliveInteractable(target))
        {
            if (_currentPrompt.HasTarget)
            {
                _currentPrompt = InteractionPromptSnapshot.Empty;
                OnPromptStateChanged?.Invoke(_currentPrompt);
            }
            return;
        }

        _visibleSnapshots.Clear();
        for (int i = 0; i < _optionsBuffer.Count; i++)
        {
            var opt = _optionsBuffer[i];
            if (!opt.IsEnabled && opt.HideWhenDisabled)
                continue;

            _visibleSnapshots.Add(new InteractionOptionSnapshot(opt));
        }

        string activeHoldId = _resolver.IsHolding ? (_resolver.ActiveHoldOption.Id ?? string.Empty) : string.Empty;
        float progress = _resolver.HoldProgress;

        var candidate = new InteractionPromptSnapshot(
            hasTarget: true,
            targetName: target.TargetName,
            subtext: target.Subtext,
            accentColor: target.AccentColor,
            inputPrompt: InteractPrompt,
            options: _visibleSnapshots,
            activeHoldOptionId: activeHoldId,
            holdProgress: progress);

        if (!force && _currentPrompt.ContentEquals(candidate))
            return;

        // Copy visible options into a stable small array only when content actually changed.
        var stableOptions = _visibleSnapshots.Count > 0 ? _visibleSnapshots.ToArray() : Array.Empty<InteractionOptionSnapshot>();
        _currentPrompt = new InteractionPromptSnapshot(
            candidate.HasTarget,
            candidate.TargetName,
            candidate.Subtext,
            candidate.AccentColor,
            candidate.InputPrompt,
            stableOptions,
            candidate.ActiveHoldOptionId,
            candidate.HoldProgress);

        OnPromptStateChanged?.Invoke(_currentPrompt);
    }

    private InteractionContext BuildContext(float distance) =>
        new(this, gameObject, AimTransform, distance);

    private void DropHandBagIfCarried()
    {
        if (_bagController && _bagController.HasHandBag)
            _bagController.DropHandBag();
    }

    private static bool IsAliveInteractable(IInteractable target)
    {
        if (target == null) return false;
        if (target is UnityEngine.Object unityObj && !unityObj) return false;
        if (target is Behaviour behaviour && !behaviour.isActiveAndEnabled) return false;
        return true;
    }
}
}
