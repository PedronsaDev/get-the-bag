using System;
using Project.AI.Blackboard;
using Project.AI.Decision;
using Project.AI.Locomotion;
using Project.AI.Perception;
using Project.Combat.Health;
using Project.Combat.Presentation;
using Project.Combat.Weapons;
using Project.Core.Raid;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Project.AI.Combat
{
/// <summary>
/// Server-driven burst weapon executor ticked by <see cref="AIBrain"/>.
/// Uses shared <see cref="HitscanUtility"/> for damage and delegates client tracer/muzzle/audio feedback via <see cref="AIBrain"/>.
/// </summary>
[DisallowMultipleComponent]
public class AIWeaponExecutor : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private AIBlackboard _blackboard;
    [SerializeField] private AIAimLookController _aimController;
    [SerializeField] private Transform _muzzlePoint;
    [SerializeField] private ParticleSystem _muzzleFlash;
    [SerializeField] private AudioSource _fireAudioSource;
    [SerializeField] private AudioClip _fireClip;

    private AIWeaponConfig WeaponConfig => _blackboard.ArchetypeConfig.WeaponConfig;

    private AIBrain _brain;
    private HealthComponent _health;
    private float _shotTimer;
    private int _shotsFiredInCurrentBurst;
    private int _targetBurstCount;
    private bool _active;
    private readonly Collider[] _muzzleOverlaps = new Collider[32];
    private readonly RaycastHit[] _firingObstructions = new RaycastHit[32];

    public event Action OnBurstCompleted;

    private void Awake()
    {
        _brain = GetComponent<AIBrain>();
        _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard)
            _blackboard = GetComponent<AIBlackboard>();
        if (!_aimController)
            _aimController = GetComponent<AIAimLookController>();
        if (!_muzzleFlash && _muzzlePoint)
            _muzzleFlash = _muzzlePoint.GetComponentInChildren<ParticleSystem>(true);
        if (!_fireAudioSource)
            _fireAudioSource = GetComponent<AudioSource>();
    }

    public void ActivateServer()
    {
        if (!_brain) _brain = GetComponent<AIBrain>();
        if (!_health) _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard) _blackboard = GetComponent<AIBlackboard>();
        if (!_aimController) _aimController = GetComponent<AIAimLookController>();

        if (!_blackboard || !_blackboard.IsArchetypeReady || !_aimController)
        {
            DeactivateServer();
            return;
        }

        _active = true;
        ResetBurstCycle();
    }

    public void DeactivateServer()
    {
        _active = false;
        ResetExecutionState();
    }

    private void OnDisable() => ResetExecutionState();

    private void ResetExecutionState()
    {
        _shotTimer = 0f;
        _shotsFiredInCurrentBurst = 0;
        _targetBurstCount = 0;
    }

    public void TickServer(float deltaTime)
    {
        if (!_active || !RaidLifecycle.AllowsAI || !_blackboard || !_blackboard.IsArchetypeReady || !_aimController ||
            (_health && _health.IsDead))
            return;

        UpdateBurstCadence(deltaTime);
    }

    private void UpdateBurstCadence(float deltaTime)
    {
        bool canShoot = _blackboard.Target && _blackboard.WantsToShoot && _aimController.IsAimAligned && _blackboard.HasLineOfSight;
        if (!canShoot)
            return;

        _shotTimer -= deltaTime;
        if (_shotTimer > 0f)
            return;

        float shotInterval = 60.0f / WeaponConfig.RoundsPerMinute;
        if (!FireSingleShot())
            return;

        _shotTimer = shotInterval;
        _shotsFiredInCurrentBurst++;

        if (_shotsFiredInCurrentBurst >= _targetBurstCount)
        {
            ResetBurstCycle();
            OnBurstCompleted?.Invoke();
        }
    }

    public bool TryGetFiringGeometry(out Vector3 muzzlePosition, out Vector3 aimPoint)
    {
        muzzlePosition = default;
        aimPoint = default;
        if (!_blackboard || !_blackboard.IsArchetypeReady || !_blackboard.Target || !_aimController)
            return false;

        Vector3 muzzle = _muzzlePoint ? _muzzlePoint.position : transform.position + Vector3.up * 1.4f;
        Vector3 aim = _aimController.GetAimPoint(_blackboard.TargetPosition);
        float distanceSqr = (aim - muzzle).sqrMagnitude;
        if (!Finite(muzzle) || !Finite(aim) || !float.IsFinite(distanceSqr) || distanceSqr <= 0.000001f)
            return false;

        muzzlePosition = muzzle;
        aimPoint = aim;
        return true;
    }

    public bool HasClearFiringLine(Vector3 origin, Vector3 aim)
    {
        if (!_blackboard || !_blackboard.IsArchetypeReady || !Finite(origin) || !Finite(aim))
            return false;

        Vector3 ray = aim - origin;
        float distance = ray.magnitude;
        if (!float.IsFinite(distance) || distance < 0.001f || distance > WeaponConfig.MaxRange)
            return false;

        LayerMask mask = _blackboard.ArchetypeConfig.VisionConfig.ObstacleMask;
        Transform self = _blackboard.transform;

        int count = Physics.OverlapSphereNonAlloc(origin, Mathf.Max(Physics.defaultContactOffset, 0.001f),
            _muzzleOverlaps, mask, QueryTriggerInteraction.Ignore);
        bool blocked = count == _muzzleOverlaps.Length;
        for (int i = 0; i < count; i++)
        {
            Collider hit = _muzzleOverlaps[i];
            if (hit && !hit.transform.IsChildOf(self)) blocked = true;
            _muzzleOverlaps[i] = null;
        }
        if (blocked) return false;

        count = Physics.RaycastNonAlloc(origin, ray / distance, _firingObstructions, distance, mask, QueryTriggerInteraction.Ignore);
        blocked = count == _firingObstructions.Length;
        for (int i = 0; i < count; i++)
        {
            Collider hit = _firingObstructions[i].collider;
            if (hit && !hit.transform.IsChildOf(self)) blocked = true;
            _firingObstructions[i] = default;
        }
        return !blocked;
    }

    private bool FireSingleShot()
    {
        if (!TryGetFiringGeometry(out Vector3 muzzlePos, out Vector3 aimPoint) || !HasClearFiringLine(muzzlePos, aimPoint))
            return false;

        Vector3 aimDirection = (aimPoint - muzzlePos).normalized;
        Vector3 shotDirection = HitscanUtility.ApplyConeSpread(aimDirection, WeaponConfig.SpreadAngleDegrees);

        HitscanResult result = HitscanUtility.FireRay(
            origin: muzzlePos,
            direction: shotDirection,
            maxRange: WeaponConfig.MaxRange,
            hitMask: WeaponConfig.HitMask,
            damage: WeaponConfig.DamagePerShot,
            shooterRoot: _blackboard.transform);

        AIPerceptionBus.EmitSound(muzzlePos, WeaponConfig.GunshotAcousticIntensity, gameObject);

        if (_brain)
            _brain.BroadcastFireFeedback(muzzlePos, result.EndPoint);
        else
            PlayLocalFireFeedback(muzzlePos, result.EndPoint);

        return true;
    }

    /// <summary>Runs on every client via AIBrain ObserversRpc to render bullet tracer, muzzle flash, and gunshot SFX.</summary>
    public void PlayLocalFireFeedback(Vector3 muzzlePos, Vector3 endPoint)
    {
        BulletTracers.Spawn(muzzlePos, endPoint);

        if (_muzzleFlash)
            _muzzleFlash.Play();

        if (_fireAudioSource && _fireClip)
            _fireAudioSource.PlayOneShot(_fireClip);
    }

    private static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private void ResetBurstCycle()
    {
        _shotsFiredInCurrentBurst = 0;
        _targetBurstCount = Random.Range(WeaponConfig.MinBurstCount, WeaponConfig.MaxBurstCount + 1);
        _shotTimer = 0f;
    }
}
}
