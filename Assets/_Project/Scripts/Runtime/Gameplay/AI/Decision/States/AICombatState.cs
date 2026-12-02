using System;
using Project.AI.Blackboard;
using Project.AI.Combat;
using Project.AI.Cover;
using Project.AI.Locomotion;
using Project.AI.Threat;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace Project.AI.Decision.States
{
/// <summary>
/// Clean, dynamic combat loop: Take viable cover (only if peekable or low cover) -> Burst Engage ->
/// Reposition / Flank automatically if line of sight stays blocked for > 2.5s or the player rushes in.
/// </summary>
public class AICombatState : IAIState
{
    private const float BlockedLosAbandonSeconds = 2.5f;
    private const float CoverRetryCooldown = 3.0f;

    private enum CombatStance : byte
    {
        Engaging,
        MovingToCover,
        InCover,
        PeekingFromCover,
        Flanking
    }

    private readonly Action _burstCompletedHandler;

    private AIBlackboard _blackboard;
    private AIWeaponExecutor _weaponExecutor;
    private CoverPoint _activeCover;
    private EntityId _entityId;

    private CombatStance _stance;
    private CoverPeekDirection _peekDirection;
    private bool _hasAttackSlot;
    private float _burstPauseTimer;
    private float _reflankTimer;
    private float _coverCheckTimer;
    private float _coverRetryTimer;
    private float _blockedLosTimer;

    public bool IsUsingCover => _activeCover && _activeCover.isActiveAndEnabled &&
        _stance is CombatStance.MovingToCover or CombatStance.InCover or CombatStance.PeekingFromCover;

    public AICombatState()
    {
        _burstCompletedHandler = HandleBurstCompleted;
    }

    public void OnEnter(AIBlackboard blackboard)
    {
        _blackboard = blackboard;
        _entityId = blackboard.gameObject.GetEntityId();

        if (!_weaponExecutor)
            _weaponExecutor = blackboard.GetComponent<AIWeaponExecutor>();
        if (_weaponExecutor)
            _weaponExecutor.OnBurstCompleted += _burstCompletedHandler;

        _hasAttackSlot = false;
        _burstPauseTimer = 0f;
        _reflankTimer = 0f;
        _coverCheckTimer = 0f;
        _coverRetryTimer = 0f;
        _blockedLosTimer = 0f;
        _peekDirection = CoverPeekDirection.None;

        ChooseInitialStance(blackboard);
    }

    public void OnUpdate(AIBlackboard blackboard, float deltaTime)
    {
        var movement = blackboard.ArchetypeConfig.MovementConfig;
        TickTimers(blackboard, deltaTime);

        if (_hasAttackSlot && !RaidThreatDirector.TryRenewAttackSlot(_entityId))
            ReleaseAttackSlot(blackboard);

        // No visible or known live target: chase the last remembered position cleanly.
        if (!blackboard.Target)
        {
            AbandonCover(blackboard);
            if (blackboard.HasTargetPosition)
                blackboard.SetMoveDestination(blackboard.TargetPosition, movement.CombatRunSpeed);
            return;
        }

        // Anti-stall rule: if LOS stays blocked for > 2.5s (e.g. player moved behind pillar or wall),
        // immediately break cover and flank/advance so cops never freeze behind walls.
        if (_blockedLosTimer >= BlockedLosAbandonSeconds)
        {
            _blockedLosTimer = 0f;
            if (IsUsingCover)
            {
                AbandonCover(blackboard);
                _coverRetryTimer = CoverRetryCooldown;
            }
            BeginFlankOrAdvance(blackboard, movement);
            return;
        }

        if (IsUsingCover)
            CheckCoverSafety(blackboard, movement);

        switch (_stance)
        {
            case CombatStance.MovingToCover:
                UpdateMovingToCover(blackboard);
                break;
            case CombatStance.InCover:
                UpdateInCover(blackboard, movement);
                break;
            case CombatStance.PeekingFromCover:
                UpdatePeekingFromCover(blackboard, movement);
                break;
            case CombatStance.Engaging:
                UpdateEngaging(blackboard, movement);
                break;
            case CombatStance.Flanking:
                UpdateFlanking(blackboard, movement);
                break;
        }
    }

    public void OnExit(AIBlackboard blackboard)
    {
        if (_weaponExecutor)
            _weaponExecutor.OnBurstCompleted -= _burstCompletedHandler;

        ReleaseAttackSlot(blackboard);
        ReleaseCover();
        blackboard.SetCoverStance(false, CoverHeight.Low, CoverPeekDirection.None);
        blackboard.SetCombatIntent(false);
        blackboard.ClearMoveDestination();
        _blackboard = null;
    }

    private void TickTimers(AIBlackboard blackboard, float deltaTime)
    {
        if (_burstPauseTimer > 0f) _burstPauseTimer -= deltaTime;
        if (_reflankTimer > 0f) _reflankTimer -= deltaTime;
        if (_coverCheckTimer > 0f) _coverCheckTimer -= deltaTime;
        if (_coverRetryTimer > 0f) _coverRetryTimer -= deltaTime;

        bool canCurrentlyShootTarget = blackboard.HasLineOfSight &&
            (!_weaponExecutor || (_weaponExecutor.TryGetFiringGeometry(out var m, out var a) && _weaponExecutor.HasClearFiringLine(m, a)));

        // Count blocked LOS whenever we're trying to fight/peek or chasing in the open without sight.
        bool tryingToFight = _stance is CombatStance.Engaging or CombatStance.PeekingFromCover or CombatStance.Flanking ||
                             (_stance == CombatStance.InCover && _burstPauseTimer <= 0f);

        if (tryingToFight && !canCurrentlyShootTarget)
            _blockedLosTimer += deltaTime;
        else if (canCurrentlyShootTarget)
            _blockedLosTimer = 0f;
    }

    private void ChooseInitialStance(AIBlackboard blackboard)
    {
        var movement = blackboard.ArchetypeConfig.MovementConfig;

        if (_burstPauseTimer <= 0f && blackboard.HasLineOfSight && RaidThreatDirector.TryAcquireAttackSlot(_entityId))
        {
            _hasAttackSlot = true;
            _stance = CombatStance.Engaging;
            return;
        }

        if (TryTakeViableCover(blackboard, movement))
            return;

        BeginFlankOrAdvance(blackboard, movement);
    }

    private bool TryTakeViableCover(AIBlackboard blackboard, AIMovementConfig movement)
    {
        var archetype = blackboard.ArchetypeConfig;
        if (!archetype.CanUseCover || _coverRetryTimer > 0f || !blackboard.TargetTransform)
            return false;

        if (!CoverScoringEngine.TryFindBestCover(
                blackboard.AgentPosition,
                blackboard.TargetTransform,
                _entityId,
                movement,
                archetype.CoverConfig,
                out CoverPoint cover))
            return false;

        // Only take high cover if it actually has a lateral peek angle; low cover can always shoot over.
        if (cover.Height == CoverHeight.High && cover.PeekDirections == CoverPeekDirection.None)
        {
            cover.Release(_entityId);
            return false;
        }

        _activeCover = cover;
        _peekDirection = CoverPeekDirection.None;
        blackboard.SetMoveDestination(_activeCover.Position, movement.CombatRunSpeed);
        blackboard.SetCombatIntent(false);
        _stance = CombatStance.MovingToCover;
        return true;
    }

    private void CheckCoverSafety(AIBlackboard blackboard, AIMovementConfig movement)
    {
        if (_coverCheckTimer > 0f)
            return;

        _coverCheckTimer = blackboard.ArchetypeConfig.CombatTuning.CoverCheckInterval;

        if (!_activeCover || !_activeCover.isActiveAndEnabled || !_activeCover.TryReserve(_entityId))
        {
            AbandonCover(blackboard);
            return;
        }

        // Player rushed too close or flanked behind our cover wall: break cover and fight!
        bool playerTooClose = blackboard.DistanceToTarget < movement.MinCombatDistance * 0.75f;
        bool coverCompromised = !CoverScoringEngine.IsThreatOccluded(_activeCover, blackboard.TargetPosition,
            blackboard.ArchetypeConfig.CoverConfig.ObstacleMask);

        if (playerTooClose || coverCompromised)
        {
            AbandonCover(blackboard);
            BeginFlankOrAdvance(blackboard, movement);
        }
    }

    private void UpdateMovingToCover(AIBlackboard blackboard)
    {
        if (blackboard.MoveStatus == MovementStatus.Failed)
        {
            AbandonCover(blackboard);
            _coverRetryTimer = CoverRetryCooldown;
            return;
        }

        if (blackboard.IsAtDestination)
        {
            blackboard.ClearMoveDestination();
            blackboard.SetCombatIntent(false, inCover: true, _activeCover.Position);
            _stance = CombatStance.InCover;
        }
    }

    private void UpdateInCover(AIBlackboard blackboard, AIMovementConfig movement)
    {
        blackboard.SetCoverStance(false, _activeCover.Height, CoverPeekDirection.None);
        blackboard.SetCombatIntent(false, inCover: true, _activeCover.Position);

        if (_burstPauseTimer > 0f)
            return;

        if (!_hasAttackSlot && !RaidThreatDirector.TryAcquireAttackSlot(_entityId))
            return;

        _hasAttackSlot = true;

        if (_activeCover.Height == CoverHeight.Low)
        {
            _peekDirection = CoverPeekDirection.Over;
            blackboard.ClearMoveDestination();
            _stance = CombatStance.PeekingFromCover;
            return;
        }

        // High cover: step to the closest valid lateral peek side.
        if (TryPickLateralPeek(_activeCover, blackboard.TargetPosition, out CoverPeekDirection dir, out Vector3 peekPos))
        {
            _peekDirection = dir;
            blackboard.SetMoveDestination(peekPos, movement.InvestigateSpeed);
            _stance = CombatStance.PeekingFromCover;
        }
        else
        {
            AbandonCover(blackboard);
            _coverRetryTimer = CoverRetryCooldown;
            BeginFlankOrAdvance(blackboard, movement);
        }
    }

    private void UpdatePeekingFromCover(AIBlackboard blackboard, AIMovementConfig movement)
    {
        if (!_hasAttackSlot)
        {
            ReturnToCoverAnchor(blackboard, movement);
            return;
        }

        if (_activeCover.Height == CoverHeight.Low)
        {
            blackboard.SetCoverStance(true, CoverHeight.Low, CoverPeekDirection.Over);
            blackboard.SetCombatIntent(true, inCover: true, _activeCover.Position);
            return;
        }

        if (blackboard.MoveStatus == MovementStatus.Failed)
        {
            AbandonCover(blackboard);
            _coverRetryTimer = CoverRetryCooldown;
            BeginFlankOrAdvance(blackboard, movement);
            return;
        }

        bool readyToShoot = !blackboard.HasMoveDestination || blackboard.IsAtDestination || blackboard.HasLineOfSight;
        if (blackboard.IsAtDestination)
            blackboard.ClearMoveDestination();

        blackboard.SetCoverStance(readyToShoot, CoverHeight.High, _peekDirection);
        blackboard.SetCombatIntent(readyToShoot, inCover: true, _activeCover.Position);
    }

    private void ReturnToCoverAnchor(AIBlackboard blackboard, AIMovementConfig movement)
    {
        _peekDirection = CoverPeekDirection.None;
        blackboard.SetCoverStance(false, _activeCover.Height, CoverPeekDirection.None);
        blackboard.SetCombatIntent(false, inCover: true, _activeCover.Position);

        if (_activeCover.Height == CoverHeight.High)
            blackboard.SetMoveDestination(_activeCover.Position, movement.InvestigateSpeed);

        _stance = CombatStance.InCover;
    }

    private void UpdateEngaging(AIBlackboard blackboard, AIMovementConfig movement)
    {
        if (!blackboard.HasLineOfSight)
        {
            blackboard.SetCombatIntent(false);
            if (blackboard.HasTargetPosition)
                blackboard.SetMoveDestination(blackboard.TargetPosition, movement.CombatRunSpeed);
            return;
        }

        if (!_hasAttackSlot)
        {
            if (_burstPauseTimer <= 0f && RaidThreatDirector.TryAcquireAttackSlot(_entityId))
                _hasAttackSlot = true;
            else
            {
                if (!TryTakeViableCover(blackboard, movement))
                    BeginFlankOrAdvance(blackboard, movement);
                return;
            }
        }

        blackboard.SetCombatIntent(true);

        if (blackboard.DistanceToTarget > movement.MaxCombatDistance)
            blackboard.SetMoveDestination(blackboard.TargetPosition, movement.CombatRunSpeed);
        else if (blackboard.DistanceToTarget < movement.MinCombatDistance)
            StepBackFromTarget(blackboard, movement);
        else
            blackboard.ClearMoveDestination();
    }

    private void UpdateFlanking(AIBlackboard blackboard, AIMovementConfig movement)
    {
        blackboard.SetCombatIntent(false);

        if (_burstPauseTimer <= 0f && blackboard.HasLineOfSight && RaidThreatDirector.TryAcquireAttackSlot(_entityId))
        {
            _hasAttackSlot = true;
            _stance = CombatStance.Engaging;
            return;
        }

        if (_reflankTimer <= 0f || blackboard.IsAtDestination || blackboard.MoveStatus == MovementStatus.Failed)
        {
            if (TryTakeViableCover(blackboard, movement))
                return;

            BeginFlankOrAdvance(blackboard, movement);
        }
    }

    private void BeginFlankOrAdvance(AIBlackboard blackboard, AIMovementConfig movement)
    {
        _stance = CombatStance.Flanking;
        blackboard.SetCombatIntent(false);

        var tuning = blackboard.ArchetypeConfig.CombatTuning;
        _reflankTimer = Random.Range(tuning.ReflankMinDelay, tuning.ReflankMaxDelay);

        Vector3 dest = blackboard.HasLineOfSight
            ? CalculateFlankPosition(blackboard, movement)
            : blackboard.TargetPosition;

        blackboard.SetMoveDestination(dest, movement.CombatRunSpeed);
    }

    private void HandleBurstCompleted()
    {
        if (_blackboard == null)
            return;

        var weapon = _blackboard.ArchetypeConfig.WeaponConfig;
        _burstPauseTimer = Random.Range(weapon.MinBurstPause, weapon.MaxBurstPause);
        ReleaseAttackSlot(_blackboard);

        if (_activeCover && _stance == CombatStance.PeekingFromCover)
        {
            ReturnToCoverAnchor(_blackboard, _blackboard.ArchetypeConfig.MovementConfig);
        }
        else if (_stance == CombatStance.Engaging)
        {
            if (!TryTakeViableCover(_blackboard, _blackboard.ArchetypeConfig.MovementConfig))
                BeginFlankOrAdvance(_blackboard, _blackboard.ArchetypeConfig.MovementConfig);
        }
    }

    private void AbandonCover(AIBlackboard blackboard)
    {
        ReleaseAttackSlot(blackboard);
        ReleaseCover();
        _peekDirection = CoverPeekDirection.None;
        blackboard.SetCoverStance(false, CoverHeight.Low, CoverPeekDirection.None);
        blackboard.SetCombatIntent(false);
        blackboard.ClearMoveDestination();
        _stance = CombatStance.Flanking;
    }

    private void ReleaseAttackSlot(AIBlackboard blackboard)
    {
        if (_hasAttackSlot)
            RaidThreatDirector.ReleaseAttackSlot(_entityId);
        _hasAttackSlot = false;
        if (blackboard)
            blackboard.SetCombatIntent(false, blackboard.InCover, blackboard.CoverPosition);
    }

    private void ReleaseCover()
    {
        if (_activeCover)
            _activeCover.Release(_entityId);
        _activeCover = null;
    }

    private static bool TryPickLateralPeek(CoverPoint cover, Vector3 targetPos, out CoverPeekDirection direction, out Vector3 destination)
    {
        bool hasLeft = cover.TryGetPeekDestination(CoverPeekDirection.Left, out Vector3 leftPos);
        bool hasRight = cover.TryGetPeekDestination(CoverPeekDirection.Right, out Vector3 rightPos);

        if (hasLeft && hasRight)
        {
            bool leftCloserToTarget = (leftPos - targetPos).sqrMagnitude < (rightPos - targetPos).sqrMagnitude;
            direction = leftCloserToTarget ? CoverPeekDirection.Left : CoverPeekDirection.Right;
            destination = leftCloserToTarget ? leftPos : rightPos;
            return true;
        }

        if (hasRight) { direction = CoverPeekDirection.Right; destination = rightPos; return true; }
        if (hasLeft) { direction = CoverPeekDirection.Left; destination = leftPos; return true; }

        direction = CoverPeekDirection.None;
        destination = default;
        return false;
    }

    private static Vector3 CalculateFlankPosition(AIBlackboard blackboard, AIMovementConfig movement)
    {
        Vector3 toSelf = blackboard.AgentPosition - blackboard.TargetPosition;
        toSelf.y = 0f;
        toSelf = toSelf.sqrMagnitude > 0.01f ? toSelf.normalized : -blackboard.transform.forward;

        var tuning = blackboard.ArchetypeConfig.CombatTuning;
        float side = (blackboard.gameObject.GetEntityId().GetHashCode() % 2 == 0 ? 1f : -1f);
        Vector3 flankDir = Quaternion.Euler(0f, side * tuning.FlankAngleDegrees, 0f) * toSelf;
        Vector3 desired = blackboard.TargetPosition + flankDir * movement.IdealCombatDistance;

        return NavMesh.SamplePosition(desired, out NavMeshHit hit, tuning.FlankSampleRadius, NavMesh.AllAreas)
            ? hit.position
            : blackboard.TargetPosition;
    }

    private static void StepBackFromTarget(AIBlackboard blackboard, AIMovementConfig movement)
    {
        Vector3 away = blackboard.AgentPosition - blackboard.TargetPosition;
        away.y = 0f;
        away = away.sqrMagnitude > 0.001f ? away.normalized : -blackboard.transform.forward;

        var tuning = blackboard.ArchetypeConfig.CombatTuning;
        Vector3 desired = blackboard.AgentPosition + away * tuning.RetreatStepDistance;
        if (NavMesh.SamplePosition(desired, out NavMeshHit hit, tuning.RetreatSampleRadius, NavMesh.AllAreas))
            blackboard.SetMoveDestination(hit.position, movement.CombatRunSpeed);
    }
}
}
