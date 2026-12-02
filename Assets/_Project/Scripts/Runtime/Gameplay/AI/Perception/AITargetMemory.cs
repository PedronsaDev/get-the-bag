using System;
using Project.AI.Alarm;
using Project.AI.Blackboard;
using Project.AI.Configuration;
using Project.AI.Threat;
using Project.Combat.Core;
using Project.Combat.Health;
using Project.Core.Player;
using Project.Core.Raid;
using UnityEngine;

namespace Project.AI.Perception
{
/// <summary>
/// Server-driven suspicion & alert memory writing directly to <see cref="AIBlackboard"/> as the single belief store.
/// Differentiates suppressed vs loud gunfire so suppressed shots cause guards to investigate without instant global alarm.
/// </summary>
public class AITargetMemory : MonoBehaviour
{
    private const float SuppressedSuspicionBump = 0.55f;
    private const float SuppressedSuspicionCap = 0.75f;
    private const float LoudGunfireThreshold = 20f;

    [Header("Detection Tuning")]
    [SerializeField] private float _baseDetectionRate = 3.5f;
    [SerializeField] private float _decayRate = 0.25f;
    [SerializeField] private float _searchDuration = 5.0f;
    [SerializeField, Range(0f, 0.99f), Tooltip("Suspicion after finding a body. Below 1 so it never alerts by itself.")]
    private float _bodySuspicion = 0.95f;

    [Header("References")]
    [SerializeField] private AIBlackboard _blackboard;

    private HealthComponent _health;
    private float _searchTimer;
    private bool _huntPending;
    private bool _active;

    public AlertState CurrentState => _blackboard ? _blackboard.CurrentAlertState : AlertState.Unaware;
    public bool HasTarget => _blackboard && _blackboard.Target;

    public event Action<AlertState> OnStateChanged;

    private void Awake()
    {
        _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard)
            _blackboard = GetComponent<AIBlackboard>();
    }

    public void ActivateServer()
    {
        if (!_health)
            _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard)
            _blackboard = GetComponent<AIBlackboard>();

        if (!_blackboard || !_blackboard.IsArchetypeReady)
        {
            DeactivateServer();
            return;
        }

        _active = true;
        _searchTimer = 0f;
        _huntPending = true;
        _blackboard.ClearTarget();
        _blackboard.SetAlertState(AlertState.Unaware);

        if (_health)
        {
            _health.OnDamaged -= HandleDamaged;
            _health.OnDamaged += HandleDamaged;
        }
    }

    public void DeactivateServer()
    {
        _active = false;
        if (_health)
            _health.OnDamaged -= HandleDamaged;
        _searchTimer = 0f;
        _huntPending = false;
    }

    private void OnDisable() => DeactivateServer();

    private void HandleDamaged(DamageResult damage)
    {
        if (!_active || !damage.Applied || !damage.AttackerId.HasValue || (_health && _health.IsDead))
            return;

        if (PlayerIdentifier.TryGetPlayer(damage.AttackerId.Value, out var attacker) && !attacker.IsDead)
            ReportDamage(attacker.gameObject, attacker.BodyTransform.position);
    }

    public void TickServer(float deltaTime)
    {
        if (!CanReceiveReports)
            return;

        if (_huntPending)
        {
            _huntPending = false;
            if (ShouldHunt())
                HuntNearestPlayer();
        }

        if (_blackboard.HasLineOfSight)
        {
            if (_blackboard.SuspicionLevel >= 1.0f)
                ChangeState(AlertState.Alerted);
            else if (_blackboard.SuspicionLevel > 0f)
                ChangeState(AlertState.Suspicious);
            return;
        }

        float nextSuspicion = Mathf.Clamp01(_blackboard.SuspicionLevel - (_decayRate * deltaTime));
        _blackboard.SetSuspicion(nextSuspicion);

        AlertState state = _blackboard.CurrentAlertState;
        if (state == AlertState.Searching)
        {
            _searchTimer -= deltaTime;
            if (_searchTimer <= 0f)
            {
                if (ShouldHunt() && HuntNearestPlayer())
                    return;

                if (nextSuspicion > 0f)
                {
                    ChangeState(AlertState.Suspicious);
                }
                else
                {
                    _blackboard.ClearTarget();
                    ChangeState(AlertState.Unaware);
                }
            }
        }
        else if (state == AlertState.Alerted)
        {
            _searchTimer = _searchDuration;
            ChangeState(AlertState.Searching);
        }
        else if (state == AlertState.Suspicious && nextSuspicion <= 0f)
        {
            _blackboard.ClearTarget();
            ChangeState(AlertState.Unaware);
        }
    }

    public void ReportVisualContact(GameObject target, Vector3 worldPosition, float distance, float maxDistance,
        bool isPeripheral, float deltaTime)
    {
        if (!CanReceiveReports || !target)
            return;

        float suspicion = _blackboard.Target && _blackboard.Target != target ? 0f : _blackboard.SuspicionLevel;
        float proximity = 1f - Mathf.Clamp01(distance / Mathf.Max(1f, maxDistance));
        float coneModifier = isPeripheral ? 0.35f : 1.0f;
        float buildRate = _baseDetectionRate * (proximity * proximity) * coneModifier;
        suspicion = Mathf.Clamp01(suspicion + (buildRate * deltaTime));

        // Update belief BEFORE state transitions so listeners always read fresh target/LOS data.
        _blackboard.SetTargetBelief(target, worldPosition, hasLOS: true, distance, suspicion, Time.time);

        if (_blackboard.CurrentAlertState == AlertState.Searching)
            ChangeState(AlertState.Alerted);
        else if (suspicion >= 1.0f)
            ChangeState(AlertState.Alerted);
        else if (suspicion > 0f && _blackboard.CurrentAlertState == AlertState.Unaware)
            ChangeState(AlertState.Suspicious);
    }

    public void ReportLostSight()
    {
        if (!CanReceiveReports || !_blackboard.HasLineOfSight)
            return;

        // Clear LOS on the blackboard BEFORE changing state so listeners immediately see HasLineOfSight == false.
        _blackboard.SetLineOfSight(false);

        if (_blackboard.CurrentAlertState == AlertState.Alerted)
        {
            _searchTimer = _searchDuration;
            ChangeState(AlertState.Searching);
        }
    }

    public void ReportNoise(Vector3 soundPosition, float intensity, bool isSuppressed = false)
    {
        if (!CanReceiveReports)
            return;

        // Unrelated noise must not replace a visible or actively hunted combat target's position.
        if (_blackboard.HasLineOfSight ||
            (_blackboard.Target && _blackboard.CurrentAlertState is AlertState.Alerted or AlertState.Searching))
            return;

        float distance = Vector3.Distance(transform.position, soundPosition);

        if (isSuppressed)
        {
            // Silencer stealth rule: nearby guards become Suspicious and investigate the sound
            // instead of raising an instant global alarm.
            float nextSuspicion = Mathf.Min(SuppressedSuspicionCap, _blackboard.SuspicionLevel + SuppressedSuspicionBump);
            _blackboard.SetInvestigatePosition(soundPosition, distance, nextSuspicion, Time.time);
            if (_blackboard.CurrentAlertState == AlertState.Unaware)
                ChangeState(AlertState.Suspicious);
            return;
        }

        float bump = intensity >= LoudGunfireThreshold ? 1.0f : 0.4f;
        float suspicion = Mathf.Clamp01(_blackboard.SuspicionLevel + bump);
        _blackboard.SetInvestigatePosition(soundPosition, distance, suspicion, Time.time);

        if (suspicion >= 1.0f)
            ChangeState(AlertState.Alerted);
        else if (_blackboard.CurrentAlertState == AlertState.Unaware)
            ChangeState(AlertState.Suspicious);
    }

    public void ReportBodyFound(Vector3 bodyPosition)
    {
        if (!CanReceiveReports)
            return;
        if (_blackboard.HasLineOfSight ||
            (_blackboard.Target && _blackboard.CurrentAlertState is AlertState.Alerted or AlertState.Searching))
            return;

        float distance = Vector3.Distance(transform.position, bodyPosition);
        float suspicion = Mathf.Max(_blackboard.SuspicionLevel, _bodySuspicion);
        _blackboard.SetInvestigatePosition(bodyPosition, distance, suspicion, Time.time);

        if (_blackboard.CurrentAlertState == AlertState.Unaware)
            ChangeState(AlertState.Suspicious);
    }

    public void ReportAlarm(Vector3 alarmPosition)
    {
        if (!CanReceiveReports || !_blackboard.ArchetypeConfig.Role.Fights() || _blackboard.HasLineOfSight)
            return;

        float distance = Vector3.Distance(transform.position, alarmPosition);
        _blackboard.SetInvestigatePosition(alarmPosition, distance, 1.0f, Time.time);
        ChangeState(AlertState.Alerted);
    }

    public void ReportDamage(GameObject attacker, Vector3 attackerPosition)
    {
        if (!CanReceiveReports)
            return;

        float distance = Vector3.Distance(transform.position, attackerPosition);
        _blackboard.SetTargetBelief(attacker, attackerPosition, hasLOS: false, distance, 1.0f, Time.time);
        ChangeState(AlertState.Alerted);
    }

    public void ClearTarget()
    {
        if (!_blackboard)
            return;
        _blackboard.ClearTarget();
    }

    private bool ShouldHunt()
    {
        var director = RaidThreatDirector.Instance;
        return director && director.Phase != ThreatPhase.Stealth && _blackboard && _blackboard.IsArchetypeReady &&
               _blackboard.ArchetypeConfig.Role.Fights();
    }

    private bool HuntNearestPlayer()
    {
        Vector3 here = transform.position;
        Vector3 nearestStanding = default;
        float standingDistSqr = float.MaxValue;
        Vector3 nearestDowned = default;
        float downedDistSqr = float.MaxValue;

        var players = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (!player || player.IsDead)
                continue;

            Vector3 pos = player.BodyTransform.position;
            float distSqr = (pos - here).sqrMagnitude;

            if (!player.IsDowned)
            {
                if (distSqr < standingDistSqr)
                {
                    standingDistSqr = distSqr;
                    nearestStanding = pos;
                }
            }
            else if (distSqr < downedDistSqr)
            {
                downedDistSqr = distSqr;
                nearestDowned = pos;
            }
        }

        if (standingDistSqr < float.MaxValue)
        {
            ReportAlarm(nearestStanding);
            return true;
        }

        if (downedDistSqr < float.MaxValue)
        {
            ReportAlarm(nearestDowned);
            return true;
        }

        return false;
    }

    private bool CanReceiveReports =>
        _active && RaidLifecycle.AllowsAI && isActiveAndEnabled && _blackboard && _blackboard.IsArchetypeReady &&
        !(_health && _health.IsDead);

    private void ChangeState(AlertState newState)
    {
        if (!_blackboard || _blackboard.CurrentAlertState == newState)
            return;

        _blackboard.SetAlertState(newState);
        OnStateChanged?.Invoke(newState);

        if (newState == AlertState.Alerted && _blackboard.ArchetypeConfig.Role.Fights() &&
            RaidThreatDirector.Instance)
        {
            RaidThreatDirector.Instance.RaiseAlarm(AlarmReason.GuardAlerted, _blackboard.TargetPosition);
        }
    }
}
}
