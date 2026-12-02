using System;
using System.Collections.Generic;
using Project.AI.Blackboard;
using Project.AI.Combat;
using Project.AI.Configuration;
using Project.AI.Decision.States;
using Project.AI.Locomotion;
using Project.AI.Perception;
using Project.AI.Threat;
using Project.Combat.Health;
using Project.Core.Raid;
using Project.Logging;
using PurrNet;
using UnityEngine;

namespace Project.AI.Decision
{
/// <summary>
/// Single server-side AI orchestrator. Activates, ticks, and cleanly shuts down plain MonoBehaviour
/// perception, memory, locomotion, aim, and weapon subsystems, and broadcasts fire feedback to clients.
/// </summary>
public class AIBrain : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private AIBlackboard _blackboard;
    [SerializeField, Min(0f)] private float _corpseSeconds = 15f;

    private readonly AIIdleState _idleState = new();
    private readonly AIPatrolState _patrolState = new();
    private readonly AIFleeState _fleeState = new();
    private readonly AIInvestigateState _investigationState = new();
    private AICombatState _combatState;

    private static readonly List<AIBrain> _all = new(32);

    public static IReadOnlyList<AIBrain> All => _all;
    public AIBlackboard Blackboard => _blackboard;
    public IAIState CurrentState { get; private set; }

    private HealthComponent _health;
    private AINavMeshLocomotion _locomotion;
    private AIVisionSensor _vision;
    private AITargetMemory _memory;
    private AIAimLookController _aim;
    private AIWeaponExecutor _weaponExecutor;

    private bool _running;
    private bool _waitingForRaid;
    private bool _standingDown;
    private bool _escapeDespawnRequested;
    private float _despawnAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => _all.Clear();

    private void Awake()
    {
        _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard) _blackboard = GetComponent<AIBlackboard>();
        _locomotion = GetComponent<AINavMeshLocomotion>();
        _vision = GetComponent<AIVisionSensor>();
        _memory = GetComponent<AITargetMemory>();
        _aim = GetComponent<AIAimLookController>();
        _weaponExecutor = GetComponent<AIWeaponExecutor>();
    }

    public bool IsLivingFighter =>
        _blackboard && _blackboard.IsArchetypeReady && _blackboard.ArchetypeConfig.Role.Fights() &&
        !(_health && _health.IsDead);

    private void OnEnable()
    {
        if (!_all.Contains(this))
            _all.Add(this);
    }

    protected override void OnSpawned()
    {
        StopBrain();
        _despawnAt = 0f;
        _standingDown = false;
        _escapeDespawnRequested = false;

        if (!isServer)
        {
            DeactivateSubsystems();
            enabled = false;
            return;
        }

        if (!_blackboard)
        {
            AppLog.LogError(LogChannel.AI, "AI brain requires a blackboard.", this);
            DeactivateSubsystems();
            enabled = false;
            return;
        }

        if (!_blackboard.TryInitializeArchetype())
        {
            DeactivateSubsystems();
            enabled = false;
            return;
        }

        // Lazy-allocate combat state ONLY for fighting roles (civilians never allocate combat state).
        if (_blackboard.ArchetypeConfig.Role.Fights())
            _combatState ??= new AICombatState();
        else
            _combatState = null;

        _blackboard.ResetRuntimeState();
        ActivateSubsystems();
        enabled = true;
        _waitingForRaid = true;
    }

    protected override void OnDespawned()
    {
        StopBrain();
        DeactivateSubsystems();
    }

    private void OnDisable()
    {
        _all.Remove(this);
        StopBrain();
        DeactivateSubsystems();
    }

    public void RequestEscapeDespawn()
    {
        if (!isServer) return;
        _escapeDespawnRequested = true;
    }

    public void BroadcastFireFeedback(Vector3 muzzlePos, Vector3 endPoint)
    {
        if (!isServer) return;
        if (isSpawned)
            RpcPlayFireFeedback(muzzlePos, endPoint);
        else if (_weaponExecutor)
            _weaponExecutor.PlayLocalFireFeedback(muzzlePos, endPoint);
    }

    [ObserversRpc(runLocally: true)]
    private void RpcPlayFireFeedback(Vector3 muzzlePos, Vector3 endPoint)
    {
        if (_weaponExecutor)
            _weaponExecutor.PlayLocalFireFeedback(muzzlePos, endPoint);
    }

    private void ActivateSubsystems()
    {
        if (_locomotion) _locomotion.ActivateServer();
        if (_memory) _memory.ActivateServer();
        if (_vision) _vision.ActivateServer();
        if (_aim) _aim.ActivateServer();
        if (_weaponExecutor) _weaponExecutor.ActivateServer();
    }

    private void DeactivateSubsystems()
    {
        if (_weaponExecutor) _weaponExecutor.DeactivateServer();
        if (_aim) _aim.StopAiming();
        if (_vision) _vision.DeactivateServer();
        if (_memory) _memory.DeactivateServer();
        if (_locomotion) _locomotion.DeactivateServer();
    }

    private void BeginThinking()
    {
        _waitingForRaid = false;
        _running = true;
        _blackboard.OnAlertStateChanged += HandleStateChanged;
        HandleStateChanged(_blackboard.CurrentAlertState);
    }

    private void StopBrain()
    {
        _running = false;
        if (_blackboard)
        {
            _blackboard.OnAlertStateChanged -= HandleStateChanged;
            CurrentState?.OnExit(_blackboard);
        }
        CurrentState = null;
    }

    private void Update()
    {
        if (!isServer)
            return;

        if (_escapeDespawnRequested)
        {
            StopBrain();
            DeactivateSubsystems();
            if (isSpawned) Despawn();
            else Destroy(gameObject);
            return;
        }

        if (_despawnAt > 0f && Time.time >= _despawnAt)
        {
            Despawn();
            return;
        }

        if (!_blackboard || !_blackboard.IsArchetypeReady || !RaidAllowsThinking())
            return;

        if (!_running)
            return;

        if (_health && _health.IsDead)
        {
            if (_blackboard.ArchetypeConfig.Role.Flees() && RaidThreatDirector.Instance)
                RaidThreatDirector.Instance.ReportCivilianKilled(transform.position);

            // Immediately stop brain AND all subsystems so dead guards never perceive, aim, or raise alarms.
            StopBrain();
            DeactivateSubsystems();
            _despawnAt = Time.time + _corpseSeconds;
            return;
        }

        float dt = Time.deltaTime;
        if (_memory) _memory.TickServer(dt);
        if (_vision) _vision.TickServer(dt);
        CurrentState?.OnUpdate(_blackboard, dt);
        if (_locomotion) _locomotion.TickServer(dt);
        if (_aim) _aim.TickServer(dt);
        if (_weaponExecutor) _weaponExecutor.TickServer(dt);
    }

    private bool RaidAllowsThinking()
    {
        if (RaidLifecycle.Phase == RaidPhase.Ended)
        {
            StandDown();
            return false;
        }

        if (!RaidLifecycle.AllowsAI)
            return false;

        if (_waitingForRaid)
            BeginThinking();

        return true;
    }

    private void StandDown()
    {
        if (_standingDown)
            return;

        _standingDown = true;
        _waitingForRaid = false;
        StopBrain();

        // Stop combat & movement cleanly for both fighters and civilians (keeps civilian prone pose intact).
        if (_weaponExecutor) _weaponExecutor.DeactivateServer();
        if (_aim) _aim.StopAiming();
        if (_vision) _vision.DeactivateServer();
        if (_memory) _memory.DeactivateServer();
        if (_locomotion) _locomotion.StopNavigation();
        if (_blackboard)
        {
            _blackboard.SetCombatIntent(false);
            _blackboard.ClearMoveDestination();
        }
    }

    private void HandleStateChanged(AlertState newState)
    {
        if (!_running || !isServer || !_blackboard.IsArchetypeReady)
            return;

        // A civilian who is actively running to a phone, calling, or escaping finishes first.
        if (CurrentState == _fleeState && _fleeState.IsBusy)
            return;

        // Taking cover breaks line of sight briefly on purpose, so combat in cover survives Searching.
        if (newState == AlertState.Searching && _combatState != null && CurrentState == _combatState &&
            _combatState.IsUsingCover && _blackboard.Target)
            return;

        var kind = AIStateSelection.Select(_blackboard.ArchetypeConfig.Role, newState, _blackboard.HasPatrolRoute);
        TransitionTo(StateFor(kind));
    }

    private IAIState StateFor(AIStateKind kind) => kind switch
    {
        AIStateKind.Idle => _idleState,
        AIStateKind.Patrol => _patrolState,
        AIStateKind.Flee => _fleeState,
        AIStateKind.Investigate => _investigationState,
        AIStateKind.Combat => _combatState ?? (IAIState)_idleState,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    public void TransitionTo(IAIState newState)
    {
        if (!_running || !isServer || !_blackboard || !_blackboard.IsArchetypeReady)
            return;
        if (CurrentState == newState)
            return;

        CurrentState?.OnExit(_blackboard);
        CurrentState = newState;
        CurrentState?.OnEnter(_blackboard);
    }
}
}
