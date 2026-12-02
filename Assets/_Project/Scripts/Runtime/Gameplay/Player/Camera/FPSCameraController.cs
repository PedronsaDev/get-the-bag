using Project.Combat.Core;
using Project.Core;
using Project.Definitions.Weapons;
using Project.Player.Health;
using Project.Player.Input;
using Project.Player.Locomotion;
using PurrNet;
using UnityEngine;

namespace Project.Player.FPSCamera
{
public class FPSCameraController : NetworkBehaviour
{
    [Header("Settings")]
    [Header("Dynamic FOV")]
    [SerializeField] private float _baseFOV = 90f;
    [SerializeField] private float _sprintFOV = 105f;
    [SerializeField] private float _fovSmoothness = 8f;

    [Header("Dynamic Height")]
    [SerializeField] private float _standingHeight = PlayerStanceOrigin.StandingEyeHeight;
    [SerializeField] private float _crouchingHeight = PlayerStanceOrigin.CrouchingEyeHeight;
    [SerializeField] private float _slidingHeight = PlayerStanceOrigin.SlidingEyeHeight;
    [SerializeField] private float _downedHeight = PlayerStanceOrigin.DownedEyeHeight;
    [SerializeField] private float _heightSmoothness = 10f;
    [Tooltip("How far the camera dips while pulling up over a ledge.")]
    [SerializeField] private float _vaultDip = 0.3f;

    [Header("Look Settings")]
    [SerializeField] private float _maxPitch = 85f;
    [SerializeField] private float _minPitch = -85f;

    [Header("Fire Recoil (Fallback & Master Scaling)")]
    [Tooltip("Master scale for fire kick and damage flinch (accessibility). 0 turns the camera effects off.")]
    [Range(0f, 2f)] [SerializeField] private float _effectsIntensity = 1f;
    [Tooltip("Fallback climb per shot when no weapon profile is provided.")]
    [SerializeField] private float _climbPerShot = 0.35f;
    [Tooltip("Fallback sideways drift per shot (+/-) when no weapon profile is provided.")]
    [SerializeField] private float _yawDriftPerShot = 0.12f;
    [Tooltip("Fallback max accumulated climb when no weapon profile is provided.")]
    [SerializeField] private float _maxClimb = 6f;
    [Tooltip("Fallback recovery delay when no weapon profile is provided.")]
    [SerializeField] private float _recoverDelay = 0.08f;
    [Tooltip("Fallback recovery speed when no weapon profile is provided.")]
    [SerializeField] private float _recoverRate = 7f;
    [Tooltip("Fallback climb snappiness when no weapon profile is provided.")]
    [SerializeField] private float _climbApplyRate = 28f;
    [Tooltip("Fallback ADS kick scale when no weapon profile is provided.")]
    [Range(0f, 1f)] [SerializeField] private float _aimKickMultiplier = 0.6f;
    [Tooltip("Tiny FOV pulse per shot, in degrees. Sells the punch of each round.")]
    [SerializeField] private float _fireFovKick = 1.2f;
    [SerializeField] private float _fovKickMax = 3.5f;
    [SerializeField] private float _fovKickRecovery = 12f;

    [Header("Damage Flinch")]
    [Tooltip("Damage that gives a full-strength flinch.")]
    [SerializeField] private float _fullFlinchDamage = 40f;
    [Range(0f, 1f)] [SerializeField] private float _minFlinch = 0.25f;

    [Header("References")]
    [SerializeField] private Transform _pitchPivot;
    [SerializeField] private Transform _cameraTargetPoint;
    [SerializeField] private LocalPlayerInputProvider _inputProvider;
    [SerializeField] private LocomotionController _locomotionController;
    [SerializeField] private PlayerFacade _playerFacade;

    [Header("Camera References")]
    [SerializeField] private FPSCameraTilt _cameraTilt;
    [SerializeField] private FPSCameraImpact _cameraImpact;

    private readonly CameraRecoilSolver _recoilSolver = new();
    private UnityEngine.Camera _cam;
    private float _aimProgress;
    private float _aimFov = 75f;
    private float _fovCurrent;
    private float _fovKick;
    private PlayerHealthSystem _health;

    private float _aimPitch;
    private float _aimYaw;

    public Transform PitchPivot => _pitchPivot;
    public float CurrentYaw => _aimYaw + _recoilSolver.YawOffset;
    public float CurrentPitch => Mathf.Clamp(_aimPitch - _recoilSolver.PitchOffset, _minPitch, _maxPitch);
    public Quaternion CameraRotation => Quaternion.Euler(CurrentPitch, CurrentYaw, 0f);
    public Quaternion PlanarRotation => Quaternion.Euler(0f, CurrentYaw, 0f);

    private LocomotionState CurrentLocomotionState => _locomotionController
        ? _locomotionController.State
        : (_playerFacade ? _playerFacade.LocomotionState : default);

    public void SetAimPresentation(float progress, float fov)
    {
        _aimProgress = Mathf.Clamp01(progress);
        _aimFov = Mathf.Clamp(fov, 20f, 120f);
    }

    public void AddPitchRecoil(float recoilDegrees)
    {
        _recoilSolver.AddPitchRecoil(recoilDegrees, _maxClimb);
    }

    /// <summary>Fallback fire kick using controller default recoil settings.</summary>
    public void OnWeaponFired()
    {
        var fallback = new WeaponRecoilProfile
        {
            VerticalKick = _climbPerShot,
            HorizontalKickMin = -_yawDriftPerShot,
            HorizontalKickMax = _yawDriftPerShot,
            MaxVerticalClimb = _maxClimb,
            AdsRecoilMultiplier = _aimKickMultiplier,
            RecoveryDelay = _recoverDelay,
            RecoverySpeed = _recoverRate,
            KickSnappiness = _climbApplyRate
        };
        OnWeaponFired(in fallback);
    }

    /// <summary>Applies per-weapon controllable camera recoil kick, smooth yaw sway, and subtle FOV/impact punch.</summary>
    public void OnWeaponFired(in WeaponRecoilProfile profile)
    {
        if (!isOwner || _effectsIntensity <= 0f) return;

        WeaponRecoilProfile clean = profile.Sanitize();
        _recoilSolver.ApplyShot(in clean, _aimProgress, _effectsIntensity, Random.value);

        float impactScale = Mathf.Lerp(1f, clean.AdsRecoilMultiplier, Mathf.SmoothStep(0f, 1f, _aimProgress)) * _effectsIntensity;
        _fovKick = Mathf.Min(_fovKick + _fireFovKick * impactScale, _fovKickMax);

        if (_cameraImpact) _cameraImpact.AddFireKick(impactScale);
    }

    private void Awake()
    {
        if (!_inputProvider)
            _inputProvider = GetComponent<LocalPlayerInputProvider>() ??
                             GetComponentInParent<LocalPlayerInputProvider>() ??
                             GetComponentInChildren<LocalPlayerInputProvider>();
        if (!_locomotionController)
            _locomotionController = GetComponent<LocomotionController>() ??
                                    GetComponentInParent<LocomotionController>() ??
                                    GetComponentInChildren<LocomotionController>();
        if (!_playerFacade)
            _playerFacade = GetComponent<PlayerFacade>() ??
                            GetComponentInParent<PlayerFacade>() ?? GetComponentInChildren<PlayerFacade>();
    }

    protected override void OnSpawned()
    {
        enabled = isOwner;

        if (!isOwner)
            return;

        _aimYaw = transform.eulerAngles.y;
        _aimPitch = 0f;

        if (CameraRig.Instance && _cameraTargetPoint)
        {
            CameraRig.Instance.Follow(_cameraTargetPoint);
            _cam = CameraRig.Instance.Camera;
        }

        _fovCurrent = _cam ? _cam.fieldOfView : _baseFOV;
        _fovKick = 0f;
        _recoilSolver.Reset();

        _health = _playerFacade ? _playerFacade.Health : null;
        if (_health) _health.OnDamaged += HandleDamaged;
    }

    protected override void OnDespawned()
    {
        _aimProgress = 0f;
        _fovKick = 0f;
        _recoilSolver.Reset();

        if (_health)
        {
            _health.OnDamaged -= HandleDamaged;
            _health = null;
        }

        if (isOwner && CameraRig.Instance)
        {
            CameraRig.Instance.StopFollowing();
        }
    }

    private void HandleDamaged(DamageResult result)
    {
        if (!isOwner || _effectsIntensity <= 0f || !_cameraImpact || result.EffectiveDamage <= 0f) return;

        float strength = Mathf.Clamp01(result.EffectiveDamage / Mathf.Max(1f, _fullFlinchDamage));
        strength = Mathf.Max(strength, _minFlinch) * _effectsIntensity;

        // HitNormal points out of the body toward whoever shot, so its side tells us which way to roll.
        var local = Quaternion.Inverse(PlanarRotation) * result.HitNormal;
        _cameraImpact.AddDamageKick(strength, Mathf.Clamp(local.x * 2f, -1f, 1f));
    }

    private void Update()
    {
        if (!isOwner)
            return;

        var dt = Time.deltaTime;

        HandleLookInput();
        _recoilSolver.Step(dt);

        HandleDynamicFOV(dt);
        ApplyTransforms(dt);

        if (_cameraTilt) _cameraTilt.OnUpdate(dt);
        if (_cameraImpact) _cameraImpact.OnUpdate(dt, _aimProgress);
    }

    private void HandleDynamicFOV(float dt)
    {
        if (!_cam) return;

        var loco = CurrentLocomotionState;
        var wantsFastFOV = loco.IsSprinting || loco.IsSliding || loco.Phase == LocomotionPhase.Vaulting;
        var targetFOV = wantsFastFOV ? _sprintFOV : _baseFOV;
        targetFOV = Mathf.Lerp(targetFOV, _aimFov, Mathf.SmoothStep(0f, 1f, _aimProgress));

        _fovCurrent = Mathf.Lerp(_fovCurrent, targetFOV, 1f - Mathf.Exp(-_fovSmoothness * dt));
        _fovKick *= Mathf.Exp(-_fovKickRecovery * dt);
        if (_fovKick < 0.001f) _fovKick = 0f;

        _cam.fieldOfView = _fovCurrent + _fovKick;
    }

    private void HandleLookInput()
    {
        Vector2 look = _inputProvider
            ? _inputProvider.GetCurrentInput().LookVector
            : (_playerFacade ? _playerFacade.CurrentInput.LookVector : Vector2.zero);

        float remainingLookY = _recoilSolver.CounteractWithLookDelta(look.y);

        _aimYaw += look.x;
        _aimPitch -= remainingLookY;
        _aimPitch = Mathf.Clamp(_aimPitch, _minPitch, _maxPitch);
    }

    private void ApplyTransforms(float dt)
    {
        float targetY;
        var loco = CurrentLocomotionState;

        if (loco.IsDowned)
            targetY = _downedHeight;
        else if (loco.IsSliding)
            targetY = _slidingHeight;
        else if (loco.IsCrouching)
            targetY = _crouchingHeight;
        else
            targetY = _standingHeight;

        if (loco.Phase == LocomotionPhase.Vaulting && loco.VaultDuration > 0.01f)
        {
            float vaultProgress = Mathf.Clamp01(loco.VaultTimer / loco.VaultDuration);
            targetY -= _vaultDip * Mathf.Sin(vaultProgress * Mathf.PI);
        }

        Vector3 pitchNodePos = _pitchPivot.localPosition;
        pitchNodePos.y = Mathf.Lerp(pitchNodePos.y, targetY, 1f - Mathf.Exp(-_heightSmoothness * dt));
        _pitchPivot.localPosition = pitchNodePos;

        _pitchPivot.rotation = Quaternion.Euler(CurrentPitch, CurrentYaw, 0f);
    }
}
}
