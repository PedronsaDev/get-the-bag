using System;
using KinematicCharacterController;
using Project.Core.Input;
using Project.Logging;
using Project.Player.FPSCamera;
using Project.Player.Input;
using PurrNet;
using UnityEngine;
using UnityPhysics = UnityEngine.Physics;

namespace Project.Player.Locomotion
{
// Runs after FPSCameraController (order 0) so move direction uses this frame's yaw.
[DefaultExecutionOrder(10)]
public class LocomotionController : NetworkBehaviour, ICharacterController
{
    [NonSerialized] public LocomotionState State;

    public event Action<LocomotionPhase> OnPhaseChanged;
    public event Action<float> OnMovementCompleted;
    public event Action<float> OnLandedAtSpeed;
    public event Action OnVaultStarted;

    [Header("References")]
    [SerializeField] private KinematicCharacterMotor _motor;
    [SerializeField] private NetworkTransform _networkTransform;
    [SerializeField] private LocalPlayerInputProvider _inputProvider;
    [SerializeField] private PlayerFacade _playerFacade;
    [SerializeField] private FPSCameraController _fpsCameraController;

    [Header("Stable Movement")]
    [SerializeField] private float _maxStableMoveSpeed = 6f;
    [SerializeField] private float _sprintSpeedMultiplier = 1.5f;
    [SerializeField] private float _crouchSpeedMultiplier = 0.5f;
    [SerializeField] private float _stableMovementSharpness = 15f;
    [SerializeField] private float _downhillSpeedMultiplier = 0.6f;
    [SerializeField] private float _uphillSpeedPenalty = 0.6f;

    [Header("Air Movement")]
    [SerializeField] private float _airAccelerationSpeed = 15f;
    [SerializeField] private float _drag = 0.1f;

    [Header("Jumping")]
    [SerializeField] private bool _allowJumpingWhenSliding = true;
    [SerializeField] private float _jumpSpeed = 11f;
    [SerializeField] private float _jumpPreGroundingGraceTime = 0.15f;
    [SerializeField] private float _jumpPostGroundingGraceTime = 0.2f;
    [SerializeField] private float _jumpBufferTime = 0.15f;

    [Header("Crouch & Dimensions")]
    [SerializeField] private float _standingHeight = 2f;
    [SerializeField] private float _crouchingHeight = 1.2f;
    [SerializeField] private float _crouchTransitionSpeed = 10f;
    [SerializeField] private LayerMask _ceilingCheckLayerMask = ~0;

    [Header("Ground Sliding")]
    [SerializeField] private float _slideEntryBoost = 2f;
    [SerializeField] private float _slideFriction = 1f;
    [SerializeField] private float _minSpeedToSlide = 5.1f;
    [SerializeField] private float _slideStopSpeed = 2f;
    [Tooltip("Hard cap on planar speed gained from slide entry boosts (stops slide-hop stacking).")]
    [SerializeField] private float _maxSlideSpeed = 9f;
    [SerializeField] private float _slideCooldown = 0.6f;
    [SerializeField] private float _slideSteerSpeed = 1.8f;
    [SerializeField] private float _slideJumpCancelBoost = 1f;

    [Header("Vaulting & Ledge Climb")]
    [SerializeField] private LayerMask _vaultLayerMask = ~0;
    [SerializeField] private float _vaultCheckDistance = 1.6f;
    [SerializeField] private float _minVaultHeight = 0.5f;
    [SerializeField] private float _maxVaultHeight = 2f;
    [SerializeField] private float _hurdleMaxHeight = 1.25f;
    [SerializeField] private float _maxHurdleDepth = 1.0f;
    [Tooltip("Duration for the tallest ledge (MaxVaultHeight). Shorter ledges scale down to Vault Min Duration.")]
    [SerializeField] private float _vaultDuration = 0.7f;
    [SerializeField] private float _vaultMinDuration = 0.3f;
    [Tooltip("How close (beyond the capsule radius) the wall must be to start a vault.")]
    [SerializeField] private float _vaultTriggerDistance = 0.5f;
    [Tooltip("Mantle automatically when a jump or fall brings a ledge into range.")]
    [SerializeField] private bool _autoMantleInAir = true;
    [SerializeField] private float _vaultCooldown = 0.35f;

    [Header("Dynamic Gravity")]
    [SerializeField] private float _fallGravityMultiplier = 1f;
    [SerializeField] private float _slideGravityMultiplier = 2.5f;
    [SerializeField] private Vector3 _gravity = new(0, -29f, 0);
    [SerializeField] private float _maxFallSpeed = 55f;

    [Header("Noclip")]
    [SerializeField] private float _noclipSpeed = 12f;
    [SerializeField] private float _noclipSprintMultiplier = 2.5f;
    [SerializeField] private float _noclipSharpness = 20f;

    [Header("Downed Crawl")]
    [SerializeField] private float _crawlSpeed = 1.2f;
    [SerializeField] private float _downedCapsuleHeight = 0.8f;

    [Header("Movement Debug & Gizmos")]
    [SerializeField] private bool _enableGizmos = true;
    [SerializeField] private bool _drawOnlyWhenSelected;
    [SerializeField] private bool _drawVelocityVector = true;
    [SerializeField] private bool _drawInputVector = true;
    [SerializeField] private bool _drawGroundStatus = true;
    [SerializeField] private bool _drawCapsuleBounds;
    [SerializeField] private bool _drawCeilingCheck = true;
    [SerializeField] private bool _drawWallAndVaultChecks = true;
    [SerializeField] private bool _drawOverheadStatus = true;

    private Vector3 _moveInputVector;
    private Vector3 _lookInputVector;
    private Quaternion _cameraRotation = Quaternion.identity;
    private bool _isDowned;
    private bool _isRawSprintHeld;
    private bool _isSprintInputHeld;
    private bool _isCrouchInputHeld;
    private bool _isJumpInputHeld;
    private float _nextSlideAllowedTime;
    private float _lastVaultEndTime = -100f;
    private float _speedModifier = 1f;
    private float _carrySpeedMultiplier = 1f;
    private bool _carryAllowsSprint = true;
    private bool _carryAllowsVault = true;
    private float _lowestVerticalSpeed;
    private readonly SyncVar<PlayerStance> _replicatedStance = new(PlayerStance.Standing, ownerAuth: true);

    public static bool GlobalGizmosEnabled { get; set; } = true;

    public bool EnableGizmos
    {
        get => _enableGizmos;
        set => _enableGizmos = value;
    }

    public bool IsDowned => _isDowned;
    public bool IsNoclipEnabled => State.IsNoclipEnabled;
    public PlayerStance CurrentStance => isOwner
        ? PlayerStanceOrigin.ResolveStance(_isDowned, State.IsSliding, State.IsCrouching)
        : _replicatedStance.value;
    public KinematicCharacterMotor Motor => _motor;
    public Vector3 MoveInputVector => _moveInputVector;
    public Vector3 LookInputVector => _lookInputVector;
    public float StandingHeight => _standingHeight;
    public float CrouchingHeight => _crouchingHeight;
    public float DownedCapsuleHeight => _downedCapsuleHeight;
    public float MinVaultHeight => _minVaultHeight;
    public float MaxVaultHeight => _maxVaultHeight;
    public float HurdleMaxHeight => _hurdleMaxHeight;
    public float MaxHurdleDepth => _maxHurdleDepth;
    public float VaultCheckDistance => _vaultCheckDistance;
    public float VaultTriggerDistance => _vaultTriggerDistance;
    public LayerMask VaultLayerMask => _vaultLayerMask;
    public float LastLandingSpeed { get; private set; }

#if UNITY_EDITOR
    public bool GizmoDrawOnlyWhenSelected => _drawOnlyWhenSelected;
    public bool GizmoDrawCapsuleBounds => _drawCapsuleBounds;
    public bool GizmoDrawCeilingCheck => _drawCeilingCheck;
    public bool GizmoDrawVelocityVector => _drawVelocityVector;
    public bool GizmoDrawInputVector => _drawInputVector;
    public bool GizmoDrawGroundStatus => _drawGroundStatus;
    public bool GizmoDrawWallAndVaultChecks => _drawWallAndVaultChecks;
    public bool GizmoDrawOverheadStatus => _drawOverheadStatus;
    public LayerMask CeilingCheckLayerMask => _ceilingCheckLayerMask;
#endif

    public float SpeedModifier
    {
        get => _speedModifier;
        set => _speedModifier = Mathf.Max(0f, value);
    }

    private SlideConfig CurrentSlideConfig => new(
        _slideEntryBoost,
        _slideFriction,
        _minSpeedToSlide,
        _slideStopSpeed,
        _maxSlideSpeed,
        _slideGravityMultiplier,
        _slideSteerSpeed,
        _slideJumpCancelBoost);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => GlobalGizmosEnabled = true;

    private void OnValidate()
    {
        if (_slideStopSpeed > _minSpeedToSlide)
        {
            AppLog.LogWarning(LogChannel.Player,
                $"[{nameof(LocomotionController)}] _slideStopSpeed ({_slideStopSpeed}) exceeds _minSpeedToSlide ({_minSpeedToSlide}); the lower value is used as the exit speed.",
                this);
        }
    }

    private void Awake()
    {
        if (!_motor) _motor = GetComponent<KinematicCharacterMotor>();
        if (_motor) _motor.CharacterController = this;

        if (!_inputProvider)
            _inputProvider = GetComponent<LocalPlayerInputProvider>() ??
                             GetComponentInParent<LocalPlayerInputProvider>() ??
                             GetComponentInChildren<LocalPlayerInputProvider>();

        if (!_playerFacade)
            _playerFacade = GetComponent<PlayerFacade>() ??
                            GetComponentInParent<PlayerFacade>() ?? GetComponentInChildren<PlayerFacade>();

        if (!_fpsCameraController)
            _fpsCameraController = GetComponent<FPSCameraController>() ?? GetComponentInChildren<FPSCameraController>();

        State.Phase = LocomotionPhase.Airborne;
    }

    protected override void OnSpawned()
    {
        _motor.enabled = isOwner;
        enabled = isOwner;

        if (!isOwner)
            return;

        SetPlayerPosition(transform.parent ? transform.parent.position : transform.position);

        State = new LocomotionState
        {
            TimeSinceJumpRequested = Mathf.Infinity,
            TimeSinceLastJump = Mathf.Infinity,
            LandingTime = -100f,
            CurrentJumpStatus = JumpStatus.None,
            Phase = LocomotionPhase.Airborne,
            TargetHeight = _standingHeight,
            IsDowned = _isDowned,
        };

        SwitchPhase(_motor.GroundingStatus.IsStableOnGround ? LocomotionPhase.Grounded : LocomotionPhase.Airborne);
        SyncStanceIfChanged();
    }

    public void SetDowned(bool downed)
    {
        _isDowned = downed;
        State.IsDowned = downed;
        if (downed)
        {
            State.IsSliding = false;
            _isSprintInputHeld = false;
            if (_motor && _motor.Capsule)
                _motor.SetCapsuleDimensions(_motor.Capsule.radius, _downedCapsuleHeight, _downedCapsuleHeight * 0.5f);
        }
        else if (_motor && _motor.Capsule)
        {
            _motor.SetCapsuleDimensions(_motor.Capsule.radius, _crouchingHeight, _crouchingHeight * 0.5f);
            State.TargetHeight = _crouchingHeight;
        }

        SyncStanceIfChanged();
    }

    private void SyncStanceIfChanged()
    {
        if (!isOwner || !isSpawned) return;
        PlayerStance stance = PlayerStanceOrigin.ResolveStance(_isDowned, State.IsSliding, State.IsCrouching);
        if (_replicatedStance.value != stance)
            _replicatedStance.value = stance;
    }

    public void SetCarryLimits(float speedMultiplier, bool canSprint, bool canVault)
    {
        _carrySpeedMultiplier = Mathf.Clamp(speedMultiplier, 0.1f, 1f);
        _carryAllowsSprint = canSprint;
        _carryAllowsVault = canVault;
        if (!canSprint) _isSprintInputHeld = false;
    }

    public bool SetNoclipEnabled(bool mode)
    {
        if (State.IsNoclipEnabled == mode) return false;

        State.IsNoclipEnabled = mode;
        SwitchPhase(mode
            ? LocomotionPhase.Noclip
            : (_motor.GroundingStatus.IsStableOnGround ? LocomotionPhase.Grounded : LocomotionPhase.Airborne));
        return true;
    }

    public VaultEvaluation EvaluateVault() => VaultDetector.Evaluate(this);

    private void SetPlayerPosition(Vector3 position)
    {
        _networkTransform.enabled = false;
        _motor.SetPosition(position);
        _networkTransform.enabled = true;
    }

    private void Update()
    {
        if (!isOwner) return;

        var input = _inputProvider
            ? _inputProvider.GetCurrentInput()
            : (_playerFacade ? _playerFacade.CurrentInput : default);

        Quaternion camRot = _fpsCameraController ? _fpsCameraController.CameraRotation : transform.rotation;
        ApplyInputs(in input, camRot);
    }

    private void ApplyInputs(in PlayerInputData input, Quaternion cameraRotation)
    {
        _cameraRotation = cameraRotation;
        _isRawSprintHeld = input.SprintHeld;

        Vector3 localMove = Vector3.ClampMagnitude(new Vector3(input.MoveVector.x, 0f, input.MoveVector.y), 1f);
        Vector3 cameraPlanarForward =
            Vector3.ProjectOnPlane(cameraRotation * Vector3.forward, _motor.CharacterUp).normalized;
        if (cameraPlanarForward.sqrMagnitude == 0f)
            cameraPlanarForward = Vector3.ProjectOnPlane(cameraRotation * Vector3.up, _motor.CharacterUp).normalized;

        _lookInputVector = cameraPlanarForward;
        _moveInputVector = Quaternion.LookRotation(cameraPlanarForward, _motor.CharacterUp) * localMove;

        bool canAct = !_isDowned;
        _isSprintInputHeld = canAct && _carryAllowsSprint && input.SprintHeld && !input.CrouchHeld && input.MoveVector.y > 0.1f;
        _isCrouchInputHeld = input.CrouchHeld;
        _isJumpInputHeld = canAct && input.JumpHeld;

        State.MoveInput = input.MoveVector;
        State.MoveInputMagnitude = localMove.magnitude;

        if (canAct && input.JumpPressed && State.CurrentJumpStatus == JumpStatus.None)
            State.JumpBufferTimer = _jumpBufferTime;

        TryQueueJumpFromBuffer();
    }

    public void UpdateRotation(ref Quaternion currentRotation, float deltaTime)
    {
        if (_fpsCameraController)
            currentRotation = Quaternion.Euler(0f, _fpsCameraController.CurrentYaw, 0f);
        else if (_lookInputVector.sqrMagnitude > 0.001f)
            currentRotation = Quaternion.LookRotation(_lookInputVector, _motor.CharacterUp);
    }

    public void UpdateVelocity(ref Vector3 currentVelocity, float deltaTime)
    {
        UpdatePhaseFromGrounding();
        TryAutoMantle();

        switch (State.Phase)
        {
            case LocomotionPhase.Grounded:
                UpdateGroundedVelocity(ref currentVelocity, deltaTime);
                break;
            case LocomotionPhase.Airborne:
                UpdateAirborneVelocity(ref currentVelocity, deltaTime);
                break;
            case LocomotionPhase.Vaulting:
                UpdateVaultVelocity(ref currentVelocity, deltaTime);
                break;
            case LocomotionPhase.Noclip:
                UpdateNoclipVelocity(ref currentVelocity, deltaTime);
                break;
        }

        ApplyJumpIfRequested(ref currentVelocity);
    }

    private void UpdateGroundedVelocity(ref Vector3 currentVelocity, float deltaTime)
    {
        var slideConfig = CurrentSlideConfig;
        Vector3 groundNormal = _motor.GroundingStatus.GroundNormal;
        float currentSpeed = currentVelocity.magnitude;

        if (_isDowned)
        {
            State.IsSliding = false;
        }
        else if (LocomotionSlideSolver.CanStartSlide(
                     _isDowned,
                     State.IsSliding,
                     _isCrouchInputHeld,
                     State.WasCrouchingLastFrame,
                     _isRawSprintHeld && _carryAllowsSprint,
                     State.MoveInput.y,
                     currentSpeed,
                     Time.time,
                     _nextSlideAllowedTime,
                     slideConfig))
        {
            State.IsSliding = true;
            State.SlideTimer = 0f;
            _nextSlideAllowedTime = Time.time + _slideCooldown;
            currentVelocity = LocomotionSlideSolver.ComputeEntryVelocity(currentVelocity, groundNormal, slideConfig);
            State.SlideDirection = currentVelocity.sqrMagnitude > 0.001f ? currentVelocity.normalized : _lookInputVector;
            currentSpeed = currentVelocity.magnitude;
        }
        else if (State.IsSliding && !LocomotionSlideSolver.ShouldContinueSlide(_isCrouchInputHeld, currentSpeed, slideConfig))
        {
            State.IsSliding = false;
        }

        if (State.IsSliding)
        {
            State.SlideTimer += deltaTime;
            currentVelocity = LocomotionSlideSolver.StepVelocity(
                currentVelocity, _moveInputVector, groundNormal, _motor.CharacterUp, _gravity, deltaTime, slideConfig);
            if (currentVelocity.sqrMagnitude > 0.01f)
                State.SlideDirection = currentVelocity.normalized;

            if (!LocomotionSlideSolver.ShouldContinueSlide(_isCrouchInputHeld, currentVelocity.magnitude, slideConfig))
                State.IsSliding = false;
            return;
        }

        currentVelocity = _motor.GetDirectionTangentToSurface(currentVelocity, groundNormal) * currentSpeed;

        Vector3 inputRight = Vector3.Cross(_moveInputVector, _motor.CharacterUp);
        Vector3 reorientedInput = Vector3.Cross(groundNormal, inputRight).normalized * _moveInputVector.magnitude;

        float baseSpeed = GetGroundMoveSpeed();
        float targetSpeed = baseSpeed;

        if (reorientedInput.sqrMagnitude > 0f)
        {
            float slopeDot = Vector3.Dot(reorientedInput.normalized, -_motor.CharacterUp);
            if (slopeDot > 0f)
                targetSpeed += baseSpeed * slopeDot * _downhillSpeedMultiplier;
            else if (slopeDot < 0f)
                targetSpeed = Mathf.Max(1f, targetSpeed - baseSpeed * Mathf.Abs(slopeDot) * _uphillSpeedPenalty);
        }

        Vector3 targetVelocity = reorientedInput * targetSpeed;
        currentVelocity = Vector3.Lerp(currentVelocity, targetVelocity, 1f - Mathf.Exp(-_stableMovementSharpness * deltaTime));
    }

    private void UpdateAirborneVelocity(ref Vector3 currentVelocity, float deltaTime)
    {
        Vector3 up = _motor.CharacterUp;
        Vector3 planar = Vector3.ProjectOnPlane(currentVelocity, up);
        Vector3 vertical = currentVelocity - planar;

        if (_moveInputVector.sqrMagnitude > 0f)
        {
            float speedToMaintain = Mathf.Max(planar.magnitude, GetGroundMoveSpeed());
            Vector3 targetMovement = _moveInputVector * speedToMaintain;

            if (_motor.GroundingStatus.FoundAnyGround)
            {
                Vector3 obstructionNormal = Vector3.Cross(
                    Vector3.Cross(up, _motor.GroundingStatus.GroundNormal), up).normalized;
                if (Vector3.Dot(targetMovement, obstructionNormal) < 0f)
                    targetMovement = Vector3.ProjectOnPlane(targetMovement, obstructionNormal);
            }

            planar = Vector3.MoveTowards(planar, targetMovement, _airAccelerationSpeed * deltaTime);
        }

        currentVelocity = planar + vertical;

        float gravityMultiplier = currentVelocity.y <= 0f ? _fallGravityMultiplier : 1f;
        currentVelocity += _gravity * (gravityMultiplier * deltaTime);
        currentVelocity *= 1f / (1f + _drag * deltaTime);

        float verticalSpeed = Vector3.Dot(currentVelocity, up);
        if (verticalSpeed < -_maxFallSpeed)
            currentVelocity += up * (-_maxFallSpeed - verticalSpeed);

        _lowestVerticalSpeed = Mathf.Min(_lowestVerticalSpeed, verticalSpeed);
    }

    private void UpdateVaultVelocity(ref Vector3 currentVelocity, float deltaTime)
    {
        // Bail out cleanly if geometry moved or obstructed the player mid-vault.
        if (State.VaultTimer > 0f && Vector3.Distance(State.VaultExpectedPosition, _motor.TransientPosition) > 0.45f)
        {
            EndVault(ref currentVelocity, completed: false);
            return;
        }

        float duration = Mathf.Max(0.05f, State.VaultDuration);
        State.VaultTimer += deltaTime;
        float progress = Mathf.Clamp01(State.VaultTimer / duration);

        if (progress >= 1f)
        {
            EndVault(ref currentVelocity, completed: true);
            return;
        }

        Vector3 desired = VaultMotion.EvaluateArcPosition(
            State.VaultStartPosition, State.VaultApexPosition, State.VaultTargetPosition, State.VaultKind, progress);

        State.VaultExpectedPosition = desired;
        currentVelocity = deltaTime > 0f ? (desired - _motor.TransientPosition) / deltaTime : Vector3.zero;
    }

    private void UpdateNoclipVelocity(ref Vector3 currentVelocity, float deltaTime)
    {
        Quaternion camRot = _fpsCameraController ? _fpsCameraController.CameraRotation : _cameraRotation;
        Vector3 up = _motor ? _motor.CharacterUp : Vector3.up;
        Vector3 moveDir = camRot * Vector3.forward * State.MoveInput.y + camRot * Vector3.right * State.MoveInput.x;

        if (_isJumpInputHeld) moveDir += up;
        if (_isCrouchInputHeld) moveDir -= up;
        if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();

        float speed = _isRawSprintHeld ? _noclipSpeed * _noclipSprintMultiplier : _noclipSpeed;
        currentVelocity = Vector3.Lerp(currentVelocity, moveDir * speed, 1f - Mathf.Exp(-_noclipSharpness * deltaTime));
    }

    private bool CanVault(out VaultEvaluation eval)
    {
        if (!_carryAllowsVault)
        {
            eval = default;
            return false;
        }

        eval = EvaluateVault();
        return eval.CanVault;
    }

    private void StartVault(in VaultEvaluation eval)
    {
        // Notify bag controller so carrying a hand bag auto-drops cleanly at feet before vaulting.
        OnVaultStarted?.Invoke();

        State.VaultKind = eval.Kind;
        State.VaultDuration = VaultMotion.ComputeDuration(
            eval.Kind, eval.LedgeHeight, _minVaultHeight, _maxVaultHeight, _vaultMinDuration, _vaultDuration);
        State.VaultApexPosition = eval.ApexPos;
        State.VaultTargetPosition = eval.TargetFootPos;
        State.VaultInward = eval.InwardDirection;
        State.VaultEntrySpeed = Vector3.ProjectOnPlane(_motor.BaseVelocity, _motor.CharacterUp).magnitude;

        SwitchPhase(LocomotionPhase.Vaulting);

        State.CurrentJumpStatus = JumpStatus.None;
        State.HasJumped = true;
        State.CoyoteJumpQueued = false;
        State.JumpBufferTimer = 0f;
        State.TimeSinceLastJump = 0f;
    }

    private void EndVault(ref Vector3 currentVelocity, bool completed)
    {
        currentVelocity = completed
            ? VaultMotion.ComputeExitVelocity(
                _moveInputVector, State.VaultInward, State.VaultEntrySpeed, GetGroundMoveSpeed(), State.VaultKind)
            : Vector3.zero;

        State.VaultKind = VaultKind.None;
        State.HasJumped = false;
        _lowestVerticalSpeed = 0f;
        _lastVaultEndTime = Time.time;
        SwitchPhase(LocomotionPhase.Airborne);
    }

    private void TryAutoMantle()
    {
        if (!_autoMantleInAir || State.Phase != LocomotionPhase.Airborne || _isDowned) return;
        if (Time.time < _lastVaultEndTime + _vaultCooldown) return;

        float verticalSpeed = Vector3.Dot(_motor.BaseVelocity, _motor.CharacterUp);
        if (verticalSpeed < -6f || !(verticalSpeed > 0f || _isJumpInputHeld)) return;

        if (CanVault(out VaultEvaluation eval))
            StartVault(eval);
    }

    private void TryQueueJumpFromBuffer()
    {
        if (_isDowned || State.Phase is LocomotionPhase.Vaulting or LocomotionPhase.Noclip) return;
        if (State.JumpBufferTimer <= 0f || State.CurrentJumpStatus != JumpStatus.None) return;
        if (State.TimeSinceLastJump < 0.2f) return;

        bool inCoyoteTime = !State.HasJumped
                            && !_motor.GroundingStatus.IsStableOnGround
                            && !_motor.MustUnground()
                            && State.TimeSinceLastAbleToJump <= _jumpPostGroundingGraceTime;

        bool canJumpFromGround = IsGroundedForJump() || inCoyoteTime;
        bool canVault = Time.time >= _lastVaultEndTime + _vaultCooldown && CanVault(out _);

        if (canJumpFromGround || canVault)
        {
            State.TimeSinceJumpRequested = 0f;
            State.CurrentJumpStatus = JumpStatus.Requested;
            State.CoyoteJumpQueued = inCoyoteTime;
            State.JumpBufferTimer = 0f;
        }
    }

    private void ApplyJumpIfRequested(ref Vector3 currentVelocity)
    {
        if (_isDowned || State.Phase == LocomotionPhase.Noclip) return;
        if (State.CurrentJumpStatus != JumpStatus.Requested) return;

        if (Time.time >= _lastVaultEndTime + _vaultCooldown && CanVault(out VaultEvaluation vaultEval))
        {
            StartVault(vaultEval);
            return;
        }

        bool canGroundJump = IsGroundedForJump() || State.CoyoteJumpQueued ||
                             (!State.HasJumped && !_motor.MustUnground() &&
                              State.TimeSinceLastAbleToJump <= _jumpPostGroundingGraceTime);
        if (!canGroundJump)
            return;

        _motor.ForceUnground();

        if (State.IsSliding)
        {
            State.IsSliding = false;
            _nextSlideAllowedTime = Mathf.Max(_nextSlideAllowedTime, Time.time + _slideCooldown);
            currentVelocity = LocomotionSlideSolver.ComputeJumpCancelVelocity(
                currentVelocity, _motor.CharacterUp, _jumpSpeed, CurrentSlideConfig);
        }
        else
        {
            currentVelocity += _motor.CharacterUp * _jumpSpeed - Vector3.Project(currentVelocity, _motor.CharacterUp);
        }

        State.CurrentJumpStatus = JumpStatus.None;
        State.HasJumped = true;
        State.CoyoteJumpQueued = false;
        State.TimeSinceLastJump = 0f;
        SwitchPhase(LocomotionPhase.Airborne);
    }

    private void UpdateCrouchHeight(float deltaTime)
    {
        if (State.Phase == LocomotionPhase.Noclip)
        {
            State.IsCrouching = false;
            if (_motor && _motor.Capsule && !Mathf.Approximately(State.TargetHeight, _standingHeight))
            {
                State.TargetHeight = _standingHeight;
                _motor.SetCapsuleDimensions(_motor.Capsule.radius, _standingHeight, _standingHeight * 0.5f);
            }
            return;
        }

        if (_isDowned)
        {
            State.IsCrouching = false;
            State.TargetHeight = _downedCapsuleHeight;
            float downedHeight = Mathf.Lerp(_motor.Capsule.height, State.TargetHeight, deltaTime * _crouchTransitionSpeed);
            _motor.SetCapsuleDimensions(_motor.Capsule.radius, downedHeight, downedHeight * 0.5f);
            return;
        }

        bool wantsToCrouch = _isCrouchInputHeld || State.IsSliding;

        // Check overhead clearance every tick while shorter than standing so releasing crouch under a ceiling stays crouched.
        if (!wantsToCrouch && _motor.Capsule.height < _standingHeight - 0.01f)
        {
            float radius = _motor.Capsule.radius * 0.95f;
            Vector3 castOrigin = _motor.TransientPosition + _motor.CharacterUp * (_motor.Capsule.height - radius);
            float castDistance = _standingHeight - _motor.Capsule.height;

            if (UnityPhysics.SphereCast(castOrigin, radius, _motor.CharacterUp, out _, castDistance,
                    _ceilingCheckLayerMask, QueryTriggerInteraction.Ignore))
            {
                wantsToCrouch = true;
            }
        }

        State.IsCrouching = wantsToCrouch;
        State.TargetHeight = wantsToCrouch ? _crouchingHeight : _standingHeight;
        float newHeight = Mathf.Lerp(_motor.Capsule.height, State.TargetHeight, deltaTime * _crouchTransitionSpeed);
        _motor.SetCapsuleDimensions(_motor.Capsule.radius, newHeight, newHeight * 0.5f);
    }

    private void UpdateSprintState()
    {
        Vector3 planarVelocity = Vector3.ProjectOnPlane(_motor.BaseVelocity, _motor.CharacterUp);
        bool moving = _motor.GroundingStatus.IsStableOnGround && planarVelocity.magnitude > 0.1f;
        State.IsSprinting = _isSprintInputHeld && moving && State.Phase == LocomotionPhase.Grounded &&
                            !State.IsCrouching && !State.IsSliding && !_isDowned;
    }

    private float GetGroundMoveSpeed()
    {
        if (_isDowned)
            return _crawlSpeed;

        float multiplier = State.IsCrouching
            ? _crouchSpeedMultiplier
            : (_isSprintInputHeld ? _sprintSpeedMultiplier : 1f);

        return _maxStableMoveSpeed * multiplier * _speedModifier * _carrySpeedMultiplier;
    }

    private bool IsGroundedForJump()
    {
        if (!_motor || _motor.MustUnground()) return false;
        if (State.Phase is LocomotionPhase.Noclip or LocomotionPhase.Vaulting) return false;

        return _allowJumpingWhenSliding
            ? (_motor.GroundingStatus.IsStableOnGround || _motor.GroundingStatus.FoundAnyGround)
            : _motor.GroundingStatus.IsStableOnGround;
    }

    private void UpdatePhaseFromGrounding()
    {
        if (State.Phase is LocomotionPhase.Vaulting or LocomotionPhase.Noclip) return;

        LocomotionPhase target = _motor.GroundingStatus.IsStableOnGround
            ? LocomotionPhase.Grounded
            : LocomotionPhase.Airborne;
        if (target != State.Phase)
            SwitchPhase(target);
    }

    private void SwitchPhase(LocomotionPhase nextPhase)
    {
        if (State.Phase == nextPhase) return;

        // Exit previous phase
        switch (State.Phase)
        {
            case LocomotionPhase.Grounded:
                State.IsSliding = false;
                break;
            case LocomotionPhase.Noclip:
                if (_motor)
                {
                    _motor.SetCapsuleCollisionsActivation(true);
                    _motor.SetMovementCollisionsSolvingActivation(true);
                    _motor.SetGroundSolvingActivation(true);
                }
                State.IsNoclipEnabled = false;
                State.TimeSinceLastJump = 0f;
                State.CurrentJumpStatus = JumpStatus.None;
                State.JumpBufferTimer = 0f;
                break;
        }

        State.Phase = nextPhase;

        // Enter next phase
        switch (nextPhase)
        {
            case LocomotionPhase.Grounded:
                if (_isCrouchInputHeld) State.WasCrouchingLastFrame = false;
                break;
            case LocomotionPhase.Vaulting:
                State.VaultTimer = 0f;
                State.VaultStartPosition = _motor.TransientPosition;
                State.VaultExpectedPosition = _motor.TransientPosition;
                _motor.ForceUnground();
                break;
            case LocomotionPhase.Noclip:
                if (_motor)
                {
                    _motor.SetCapsuleCollisionsActivation(false);
                    _motor.SetMovementCollisionsSolvingActivation(false);
                    _motor.SetGroundSolvingActivation(false);
                    _motor.ForceUnground();
                }
                State.IsNoclipEnabled = true;
                State.IsSliding = false;
                break;
        }

        OnPhaseChanged?.Invoke(nextPhase);
    }

    public void BeforeCharacterUpdate(float deltaTime) { }

    public void PostGroundingUpdate(float deltaTime)
    {
        if (State.Phase is LocomotionPhase.Noclip or LocomotionPhase.Vaulting) return;

        if (_motor.GroundingStatus.IsStableOnGround && !_motor.LastGroundingStatus.IsStableOnGround)
            OnLanded();
    }

    public void AfterCharacterUpdate(float deltaTime)
    {
        State.TimeSinceJumpRequested += deltaTime;
        State.TimeSinceLastJump += deltaTime;

        if (State.Phase == LocomotionPhase.Noclip)
        {
            State.JumpBufferTimer = 0f;
            UpdateCrouchHeight(deltaTime);
            UpdateSprintState();
            State.WasCrouchingLastFrame = _isCrouchInputHeld;
            OnMovementCompleted?.Invoke(deltaTime);
            return;
        }

        State.JumpBufferTimer = Mathf.Max(0f, State.JumpBufferTimer - deltaTime);

        if (State.CurrentJumpStatus == JumpStatus.Requested &&
            State.TimeSinceJumpRequested >= Mathf.Max(_jumpPreGroundingGraceTime, _jumpBufferTime))
        {
            State.CurrentJumpStatus = JumpStatus.None;
            State.CoyoteJumpQueued = false;
        }

        State.TimeSinceLastAbleToJump = IsGroundedForJump() ? 0f : State.TimeSinceLastAbleToJump + deltaTime;

        TryQueueJumpFromBuffer();
        UpdateCrouchHeight(deltaTime);
        UpdateSprintState();
        SyncStanceIfChanged();

        State.WasCrouchingLastFrame = _isCrouchInputHeld;
        OnMovementCompleted?.Invoke(deltaTime);
    }

    private void OnLanded()
    {
        LastLandingSpeed = Mathf.Max(0f, -_lowestVerticalSpeed);
        _lowestVerticalSpeed = 0f;

        State.HasJumped = false;
        State.CoyoteJumpQueued = false;
        State.CurrentJumpStatus = JumpStatus.None;
        State.TimeSinceJumpRequested = 0f;
        State.TimeSinceLastJump = Mathf.Infinity;
        State.LandingTime = Time.time;
        SwitchPhase(LocomotionPhase.Grounded);
        OnLandedAtSpeed?.Invoke(LastLandingSpeed);
    }

    public bool IsColliderValidForCollisions(Collider coll) => State.Phase != LocomotionPhase.Noclip;

    public void OnGroundHit(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint,
        ref HitStabilityReport hitStabilityReport) { }

    public void ProcessHitStabilityReport(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint,
        Vector3 atCharacterPosition, Quaternion atCharacterRotation, ref HitStabilityReport hitStabilityReport) { }

    public void OnDiscreteCollisionDetected(Collider hitCollider) { }

    public void OnMovementHit(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint,
        ref HitStabilityReport hitStabilityReport) { }
}
}
