using Project.AI.Alarm;
using Project.AI.Blackboard;
using Project.AI.Configuration;
using Project.AI.Locomotion;
using Project.AI.Threat;
using UnityEngine;
using UnityEngine.AI;

namespace Project.AI.Decision.States
{
/// <summary>
/// Civilian panic & opportunistic escape state:
/// - In Stealth, tries to call an <see cref="AIPhonePoint"/> or flee to cover / an <see cref="AIEscapePoint"/>.
/// - Drops prone/cowering when cornered or after calling.
/// - If left unwatched for 4–8s while cowering, gets back up and bolts for a phone (in Stealth),
///   an <see cref="AIEscapePoint"/> off-map (raising <see cref="AlarmReason.CivilianEscaped"/> in Stealth), or cover.
/// </summary>
public class AIFleeState : IAIState
{
    private enum Phase : byte
    {
        RunningToPhone,
        Calling,
        RunningToEscape,
        RunningToAwayPoint,
        Cowering,
        Escaped
    }

    private const float AwaySampleRadius = 5f;
    private const int MaxFleeRetries = 3;
    private const float DefaultMinUnwatchedGrace = 4f;
    private const float DefaultMaxUnwatchedGrace = 8f;

    private readonly float _minUnwatchedGrace;
    private readonly float _maxUnwatchedGrace;

    private Phase _phase = Phase.Cowering;
    private AIPhonePoint _phone;
    private AIEscapePoint _escapePoint;
    private EntityId _id;
    private float _callTimer;
    private float _unwatchedTimer;
    private float _unwatchedGraceTarget;
    private int _fleeRetries;

    public bool IsBusy => _phase is Phase.RunningToPhone or Phase.Calling or Phase.RunningToEscape or Phase.RunningToAwayPoint;
    public bool HasEscaped => _phase == Phase.Escaped;

    public AIFleeState(float minUnwatchedGrace = DefaultMinUnwatchedGrace, float maxUnwatchedGrace = DefaultMaxUnwatchedGrace)
    {
        _minUnwatchedGrace = Mathf.Max(0.1f, minUnwatchedGrace);
        _maxUnwatchedGrace = Mathf.Max(_minUnwatchedGrace, maxUnwatchedGrace);
    }

    public void OnEnter(AIBlackboard blackboard)
    {
        _id = blackboard.gameObject.GetEntityId();
        _phone = null;
        _escapePoint = null;
        _fleeRetries = 0;
        _unwatchedTimer = 0f;
        _unwatchedGraceTarget = NextGraceDuration();

        ChooseFleeAction(blackboard, allowAwayFallback: true);
    }

    public void OnUpdate(AIBlackboard blackboard, float deltaTime)
    {
        switch (_phase)
        {
            case Phase.RunningToPhone:
            case Phase.RunningToEscape:
            case Phase.RunningToAwayPoint:
                UpdateRunning(blackboard);
                break;
            case Phase.Calling:
                UpdateCalling(blackboard, deltaTime);
                break;
            case Phase.Cowering:
                UpdateCowering(blackboard, deltaTime);
                break;
        }
    }

    public void OnExit(AIBlackboard blackboard)
    {
        ReleasePhone();
        _escapePoint = null;
        blackboard.ClearMoveDestination();
        blackboard.SetLieDown(false);
        _phase = Phase.Cowering;
    }

    private void ChooseFleeAction(AIBlackboard blackboard, bool allowAwayFallback)
    {
        var role = blackboard.ArchetypeConfig.Role;

        // Only dial 911 while the raid is still in Stealth!
        if (role.CallsPolice() && RaidThreatDirector.IsStealth &&
            AIPhonePoint.TryReserveNearest(blackboard.AgentPosition, _id, out _phone))
        {
            blackboard.SetLieDown(false);
            RunTo(blackboard, _phone.Position, Phase.RunningToPhone);
            return;
        }

        if (AIEscapePoint.TryFindNearest(blackboard.AgentPosition, out _escapePoint))
        {
            blackboard.SetLieDown(false);
            RunTo(blackboard, _escapePoint.Position, Phase.RunningToEscape);
            return;
        }

        if (allowAwayFallback && TryFindAwayPoint(blackboard, out Vector3 away))
        {
            blackboard.SetLieDown(false);
            RunTo(blackboard, away, Phase.RunningToAwayPoint);
            return;
        }

        Cower(blackboard);
    }

    private void UpdateRunning(AIBlackboard blackboard)
    {
        // If alarm went loud while running for a phone, don't waste time calling 911 — bolt for exit or cower.
        if (_phase == Phase.RunningToPhone && !RaidThreatDirector.IsStealth)
        {
            ReleasePhone();
            blackboard.ClearMoveDestination();
            ChooseFleeAction(blackboard, allowAwayFallback: true);
            return;
        }

        if (blackboard.MoveStatus == MovementStatus.Failed)
        {
            ReleasePhone();
            _escapePoint = null;
            blackboard.ClearMoveDestination();
            _fleeRetries++;

            // Cap unreachable NavMesh retries so civilians never loop infinitely.
            if (_fleeRetries < MaxFleeRetries && TryFindAwayPoint(blackboard, out Vector3 away))
                RunTo(blackboard, away, Phase.RunningToAwayPoint);
            else
                Cower(blackboard);
            return;
        }

        if (!blackboard.IsAtDestination)
            return;

        blackboard.ClearMoveDestination();

        if (_phase == Phase.RunningToPhone && _phone)
        {
            if (!RaidThreatDirector.IsStealth)
            {
                ReleasePhone();
                Cower(blackboard);
                return;
            }
            _phase = Phase.Calling;
            _callTimer = _phone.CallSeconds;
        }
        else if (_phase == Phase.RunningToEscape)
        {
            CompleteMapEscape(blackboard);
        }
        else
        {
            Cower(blackboard);
        }
    }

    private void UpdateCalling(AIBlackboard blackboard, float deltaTime)
    {
        if (!RaidThreatDirector.IsStealth)
        {
            ReleasePhone();
            Cower(blackboard);
            return;
        }

        _callTimer -= deltaTime;
        if (_callTimer > 0f)
            return;

        if (RaidThreatDirector.Instance)
            RaidThreatDirector.Instance.RaiseAlarm(AlarmReason.CivilianCall, blackboard.AgentPosition);
        ReleasePhone();
        Cower(blackboard);
    }

    private void UpdateCowering(AIBlackboard blackboard, float deltaTime)
    {
        LayerMask obstacleMask = blackboard.ArchetypeConfig.VisionConfig.ObstacleMask;
        bool watched = CivilianWatchEvaluator.IsWatchedByAnyLivingPlayer(blackboard.AgentPosition, obstacleMask);
        if (watched)
        {
            _unwatchedTimer = 0f;
            return;
        }

        _unwatchedTimer += deltaTime;
        if (_unwatchedTimer < _unwatchedGraceTarget)
            return;

        // Left unwatched past the grace window: get back up and bolt!
        _unwatchedTimer = 0f;
        _unwatchedGraceTarget = NextGraceDuration();
        _fleeRetries = 0;

        ChooseFleeAction(blackboard, allowAwayFallback: true);
    }

    private void CompleteMapEscape(AIBlackboard blackboard)
    {
        _phase = Phase.Escaped;
        _escapePoint = null;

        if (RaidThreatDirector.IsStealth && RaidThreatDirector.Instance)
            RaidThreatDirector.Instance.RaiseAlarm(AlarmReason.CivilianEscaped, blackboard.AgentPosition);

        var brain = blackboard.GetComponent<AIBrain>();
        if (brain)
            brain.RequestEscapeDespawn();
    }

    private void Cower(AIBlackboard blackboard)
    {
        _phase = Phase.Cowering;
        _unwatchedTimer = 0f;
        _unwatchedGraceTarget = NextGraceDuration();
        blackboard.SetLieDown(true);
    }

    private void RunTo(AIBlackboard blackboard, Vector3 destination, Phase nextPhase)
    {
        _phase = nextPhase;
        blackboard.SetMoveDestination(destination, blackboard.ArchetypeConfig.MovementConfig.FleeSpeed);
    }

    private float NextGraceDuration() =>
        Mathf.Approximately(_minUnwatchedGrace, _maxUnwatchedGrace)
            ? _minUnwatchedGrace
            : Random.Range(_minUnwatchedGrace, _maxUnwatchedGrace);

    private static bool TryFindAwayPoint(AIBlackboard blackboard, out Vector3 escape)
    {
        Vector3 away = blackboard.HasTargetPosition
            ? blackboard.AgentPosition - blackboard.TargetPosition
            : -blackboard.transform.forward;
        away.y = 0f;
        away = away.sqrMagnitude > 0.01f ? away.normalized : -blackboard.transform.forward;

        Vector3 wanted = blackboard.AgentPosition + away * blackboard.ArchetypeConfig.MovementConfig.FleeDistance;
        if (NavMesh.SamplePosition(wanted, out NavMeshHit hit, AwaySampleRadius, NavMesh.AllAreas))
        {
            escape = hit.position;
            return true;
        }

        escape = default;
        return false;
    }

    private void ReleasePhone()
    {
        if (_phone)
            _phone.Release(_id);
        _phone = null;
    }
}
}
