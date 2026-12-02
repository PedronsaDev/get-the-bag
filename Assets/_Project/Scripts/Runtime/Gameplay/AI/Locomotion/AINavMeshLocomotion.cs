using Project.AI.Blackboard;
using UnityEngine;
using UnityEngine.AI;

namespace Project.AI.Locomotion
{
/// <summary>
/// Server-driven NavMesh pathing component ticked by <see cref="Project.AI.Decision.AIBrain"/>.
/// Plain MonoBehaviour (no NetworkBehaviour overhead); transforms replicate via NetworkTransform.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
public class AINavMeshLocomotion : MonoBehaviour
{
    private const float MinimumArrivalTolerance = 0.01f;
    private const float SnapDistance = 1f;

    [Header("References")]
    [SerializeField] private AIBlackboard _blackboard;
    [SerializeField] private NavMeshAgent _agent;

    [Header("Settings")]
    [SerializeField] private float _repathInterval = 0.2f; // 5Hz

    private float _repathTimer;
    private Vector3 _lastSetDestination;
    private int _submittedRequestVersion;
    private int _submittedFrame;
    private bool _hasRequestedPath;
    private bool _active;

    private void Awake()
    {
        if (!_blackboard)
            _blackboard = GetComponentInChildren<AIBlackboard>();
        if (!_agent)
            _agent = GetComponent<NavMeshAgent>();
    }

    public void ActivateServer()
    {
        if (!_blackboard)
            _blackboard = GetComponentInChildren<AIBlackboard>();
        if (!_agent)
            _agent = GetComponent<NavMeshAgent>();

        if (!_blackboard || !_blackboard.IsArchetypeReady || !_agent)
        {
            DeactivateServer();
            return;
        }

        _active = true;
        _agent.enabled = true;
        ResetNavigation();
    }

    public void DeactivateServer()
    {
        StopNavigation();
        _active = false;
        if (_agent)
            _agent.enabled = false;
    }

    public void StopNavigation()
    {
        if (_active && _blackboard && _blackboard.HasMoveDestination)
            _blackboard.ReportMoveResult(_blackboard.MoveRequestVersion, MovementStatus.Failed);

        ResetNavigation();
    }

    private void OnDisable() => StopNavigation();

    private void ResetNavigation()
    {
        if (_agent && _agent.isActiveAndEnabled && _agent.isOnNavMesh)
        {
            if (_agent.hasPath || _agent.pathPending)
                _agent.ResetPath();
        }
        _hasRequestedPath = false;
        _lastSetDestination = Vector3.positiveInfinity;
        _submittedRequestVersion = 0;
        _submittedFrame = -1;
        _repathTimer = 0f;
    }

    public void TickServer(float deltaTime)
    {
        if (!_active || !_blackboard || !_blackboard.IsArchetypeReady)
            return;

        if (!_agent || !_agent.isActiveAndEnabled || !_agent.isOnNavMesh)
        {
            StopNavigation();
            return;
        }

        UpdateNavigation(deltaTime);
        CheckArrival();
    }

    private void UpdateNavigation(float deltaTime)
    {
        if (!_blackboard.HasMoveDestination || _blackboard.MoveStatus == MovementStatus.Failed)
        {
            ResetNavigation();
            return;
        }

        if (!Mathf.Approximately(_agent.speed, _blackboard.DesiredSpeed))
            _agent.speed = _blackboard.DesiredSpeed;

        if (_repathTimer > 0f)
            _repathTimer -= deltaTime;

        bool needsSubmission = !_hasRequestedPath || _submittedRequestVersion != _blackboard.MoveRequestVersion;
        if (!needsSubmission || _repathTimer > 0f || _agent.pathPending)
            return;

        Vector3 requestedDestination = _blackboard.MoveDestination;
        int requestedVersion = _blackboard.MoveRequestVersion;
        _repathTimer = float.IsFinite(_repathInterval) && _repathInterval > 0f ? _repathInterval : 0.2f;

        if (!_agent.SetDestination(requestedDestination))
        {
            FailRequest(requestedVersion);
            return;
        }

        _agent.isStopped = false;
        _lastSetDestination = NavMesh.SamplePosition(requestedDestination, out NavMeshHit onMesh, SnapDistance,
            NavMesh.AllAreas)
            ? onMesh.position
            : requestedDestination;
        _submittedRequestVersion = requestedVersion;
        _submittedFrame = Time.frameCount;
        _hasRequestedPath = true;
        _blackboard.ReportMoveResult(_submittedRequestVersion, MovementStatus.Moving);
    }

    private void CheckArrival()
    {
        if (!_blackboard.HasMoveDestination || !_hasRequestedPath ||
            _submittedRequestVersion != _blackboard.MoveRequestVersion ||
            _blackboard.MoveStatus == MovementStatus.Failed ||
            _agent.pathPending || _submittedFrame == Time.frameCount)
            return;

        if (_agent.pathStatus != NavMeshPathStatus.PathComplete)
        {
            FailRequest(_submittedRequestVersion);
            return;
        }

        float stoppingDistance = Mathf.Max(_agent.stoppingDistance, MinimumArrivalTolerance);
        float remainingDistance = _agent.hasPath
            ? _agent.remainingDistance
            : Vector3.Distance(transform.position, _lastSetDestination);
        if (float.IsNaN(remainingDistance) || remainingDistance < 0f ||
            (!_agent.hasPath && remainingDistance > stoppingDistance))
        {
            FailRequest(_submittedRequestVersion);
            return;
        }

        bool arrived = remainingDistance <= stoppingDistance && _agent.velocity.sqrMagnitude < 0.01f;
        _blackboard.ReportMoveResult(_submittedRequestVersion, arrived ? MovementStatus.Arrived : MovementStatus.Moving);
    }

    private void FailRequest(int requestVersion)
    {
        _blackboard.ReportMoveResult(requestVersion, MovementStatus.Failed);
        ResetNavigation();
    }
}
}
