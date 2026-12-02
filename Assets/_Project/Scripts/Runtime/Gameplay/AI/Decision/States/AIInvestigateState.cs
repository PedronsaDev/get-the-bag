using Project.AI.Blackboard;
using Project.AI.Locomotion;
using UnityEngine;

namespace Project.AI.Decision.States
{
/// <summary>
/// Moves to a suspicious sound or last-seen position and sweeps left/right on arrival to inspect the area.
/// </summary>
public class AIInvestigateState : IAIState
{
    private const float LookSweepDegrees = 55f;
    private const float LookSweepPeriod = 2.8f;
    private const float LookTurnSpeed = 140f;

    private Vector3 _goal;
    private bool _hasGoal;
    private bool _arrived;
    private float _lookBaseYaw;
    private float _lookElapsed;

    public void OnEnter(AIBlackboard blackboard)
    {
        _hasGoal = false;
        _arrived = false;
        _lookElapsed = 0f;
        BeginInvestigation(blackboard);
    }

    public void OnUpdate(AIBlackboard blackboard, float deltaTime)
    {
        if (blackboard.HasTargetPosition && (!_hasGoal || (blackboard.TargetPosition - _goal).sqrMagnitude > 0.25f))
            BeginInvestigation(blackboard);

        if (!_hasGoal)
            return;

        if (!_arrived)
        {
            if (blackboard.MoveStatus == MovementStatus.Failed || blackboard.IsAtDestination)
            {
                blackboard.ClearMoveDestination();
                _arrived = true;
                _lookBaseYaw = blackboard.transform.eulerAngles.y;
                _lookElapsed = 0f;
            }
            return;
        }

        // Sweep vision cone across the area where the silenced shot or disturbance happened.
        _lookElapsed += deltaTime;
        float sweep = LookSweepDegrees * Mathf.Sin(2f * Mathf.PI * _lookElapsed / LookSweepPeriod);
        Quaternion targetRot = Quaternion.Euler(0f, _lookBaseYaw + sweep, 0f);
        blackboard.transform.rotation = Quaternion.RotateTowards(blackboard.transform.rotation, targetRot, LookTurnSpeed * deltaTime);
    }

    public void OnExit(AIBlackboard blackboard)
    {
        blackboard.ClearMoveDestination();
        _hasGoal = false;
        _arrived = false;
    }

    private void BeginInvestigation(AIBlackboard blackboard)
    {
        if (!blackboard.HasTargetPosition)
        {
            _hasGoal = false;
            return;
        }

        _goal = blackboard.TargetPosition;
        _hasGoal = true;
        _arrived = false;
        blackboard.SetMoveDestination(_goal, blackboard.ArchetypeConfig.MovementConfig.InvestigateSpeed);
    }
}
}
