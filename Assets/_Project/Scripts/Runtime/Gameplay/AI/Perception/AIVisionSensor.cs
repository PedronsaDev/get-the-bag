using Project.AI.Alarm;
using Project.AI.Blackboard;
using Project.AI.Configuration;
using Project.AI.Threat;
using Project.Combat.Health;
using Project.Core.Player;
using Project.Core.Raid;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif
using Random = UnityEngine.Random;

namespace Project.AI.Perception
{
/// <summary>
/// Server-driven vision & sensory receiver ticked by <see cref="Project.AI.Decision.AIBrain"/>.
/// Immediately unregisters on death/deactivation to prevent dead-guard perception leaks,
/// and prioritizes standing players over downed players.
/// </summary>
public class AIVisionSensor : MonoBehaviour, IAISensoryReceiver
{
    [Header("References")]
    [SerializeField] private AIBlackboard _blackboard;
    [SerializeField] private AITargetMemory _targetMemory;

    [Header("Settings")]
    [SerializeField] private float _visionTickInterval = 0.1f; // 10Hz

    private AIVisionConfig VisionConfig => _blackboard && _blackboard.ArchetypeConfig
        ? _blackboard.ArchetypeConfig.VisionConfig : null;

    public Vector3 SensoryOrigin => transform.position + Vector3.up * (VisionConfig?.EyeHeight ?? 0f);

    private HealthComponent _health;
    private float _tickTimer;
    private float _cosPrimaryFOV;
    private float _cosPeripheralFOV;
    private bool _isPeripheral;
    private bool _active;
    private AIPerceptionBus _registeredBus;

    private void Awake()
    {
        _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard)
            _blackboard = GetComponent<AIBlackboard>();
        if (!_targetMemory)
            _targetMemory = GetComponent<AITargetMemory>();
    }

    public void ActivateServer()
    {
        if (!_health)
            _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_blackboard)
            _blackboard = GetComponent<AIBlackboard>();
        if (!_targetMemory)
            _targetMemory = GetComponent<AITargetMemory>();

        UnregisterReceiver();
        if (!_blackboard || !_blackboard.IsArchetypeReady || !_targetMemory ||
            !float.IsFinite(_visionTickInterval) || _visionTickInterval <= 0f)
        {
            _active = false;
            return;
        }

        CacheVisionParameters();
        _tickTimer = Random.Range(0f, _visionTickInterval);
        _active = true;
        RegisterReceiver();
    }

    public void DeactivateServer()
    {
        _active = false;
        UnregisterReceiver();
    }

    private void OnEnable()
    {
        if (_active && _blackboard && _blackboard.IsArchetypeReady)
            RegisterReceiver();
    }

    private void OnDisable() => UnregisterReceiver();

    private void RegisterReceiver()
    {
        if (_registeredBus)
            return;
        _registeredBus = AIPerceptionBus.Instance;
        if (_registeredBus)
            _registeredBus.RegisterReceiver(this);
    }

    private void UnregisterReceiver()
    {
        if (_registeredBus)
            _registeredBus.UnregisterReceiver(this);
        _registeredBus = null;
    }

    public void TickServer(float deltaTime)
    {
        if (!CanPerceive)
            return;

        if (!_registeredBus)
            RegisterReceiver();

        _tickTimer -= deltaTime;
        if (_tickTimer > 0f)
            return;

        _tickTimer = _visionTickInterval;
        EvaluateVision();
    }

    private bool CanPerceive =>
        _active && RaidLifecycle.AllowsAI && isActiveAndEnabled && _blackboard &&
        _blackboard.IsArchetypeReady && _targetMemory && !(_health && _health.IsDead);

    private void EvaluateVision()
    {
        PlayerIdentifier closestStanding = null;
        Vector3 standingPos = default;
        float standingDistSqr = float.MaxValue;
        bool standingPeripheral = false;

        PlayerIdentifier closestDowned = null;
        Vector3 downedPos = default;
        float downedDistSqr = float.MaxValue;
        bool downedPeripheral = false;

        var players = PlayerIdentifier.ActivePlayers;
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (!player || player.IsDead)
                continue;

            var body = player.BodyTransform;
            if (!CanSeeTargetBody(body, player.transform))
                continue;

            Vector3 position = body.position;
            float distSqr = (position - SensoryOrigin).sqrMagnitude;

            if (!player.IsDowned)
            {
                if (distSqr < standingDistSqr)
                {
                    standingDistSqr = distSqr;
                    closestStanding = player;
                    standingPos = position;
                    standingPeripheral = _isPeripheral;
                }
            }
            else if (distSqr < downedDistSqr)
            {
                downedDistSqr = distSqr;
                closestDowned = player;
                downedPos = position;
                downedPeripheral = _isPeripheral;
            }
        }

        // Prioritize standing threats over downed players; only engage downed players if no standing threat is visible.
        PlayerIdentifier chosen = closestStanding ? closestStanding : closestDowned;
        if (chosen)
        {
            Vector3 chosenPos = closestStanding ? standingPos : downedPos;
            float chosenDistSqr = closestStanding ? standingDistSqr : downedDistSqr;
            bool chosenPeripheral = closestStanding ? standingPeripheral : downedPeripheral;

            float distance = Mathf.Sqrt(chosenDistSqr);
            float maxRange = chosenPeripheral ? VisionConfig.PeripheralDistance : VisionConfig.ViewDistance;
            _targetMemory.ReportVisualContact(chosen.gameObject, chosenPos, distance, maxRange, chosenPeripheral, _visionTickInterval);
        }
        else
        {
            _targetMemory.ReportLostSight();
        }

        if (_blackboard.ArchetypeConfig.Role.Investigates())
            ScanForBodies();
    }

    private void ScanForBodies()
    {
        var bodies = AICorpse.All;
        for (int i = 0; i < bodies.Count; i++)
        {
            var body = bodies[i];
            if (body.Discovered || !CanSeePoint(body.Position) || !body.TryDiscover())
                continue;

            _targetMemory.ReportBodyFound(body.Position);
            var director = RaidThreatDirector.Instance;
            if (director && director.BodyFoundRaisesAlarm)
                director.RaiseAlarm(AlarmReason.BodyFound, body.Position);
        }
    }

    private bool CanSeePoint(Vector3 point)
    {
        Vector3 eyePosition = SensoryOrigin;
        Vector3 direction = point - eyePosition;
        float distance = direction.magnitude;
        if (distance <= 0.001f)
            return false;

        var config = VisionConfig;
        if (!IsInCone(direction, distance, _cosPrimaryFOV, config.ViewDistance) &&
            !IsInCone(direction, distance, _cosPeripheralFOV, config.PeripheralDistance))
            return false;

        return !Physics.Linecast(eyePosition, point, config.ObstacleMask, QueryTriggerInteraction.Ignore);
    }

    public bool CanSeeTarget(Transform target)
    {
        if (target && target.TryGetComponent(out PlayerIdentifier player))
            return CanSeeTargetBody(player.BodyTransform, player.transform);

        return CanSeeTargetBody(target, target);
    }

    private bool CanSeeTargetBody(Transform targetBody, Transform targetIdentity)
    {
        _isPeripheral = false;

        if (!CanPerceive || !targetBody || !targetIdentity)
            return false;

        Vector3 eyePosition = SensoryOrigin;
        Vector3 targetEyePosition = targetBody.position + (Vector3.up * 1.5f);
        Vector3 directionToTarget = targetEyePosition - eyePosition;
        float distanceToTarget = directionToTarget.magnitude;
        if (distanceToTarget <= 0.001f)
            return false;

        var config = VisionConfig;
        bool inPrimaryCone = IsInCone(directionToTarget, distanceToTarget, _cosPrimaryFOV, config.ViewDistance);
        bool inPeripheralCone = IsInCone(directionToTarget, distanceToTarget, _cosPeripheralFOV, config.PeripheralDistance);

        if (!inPrimaryCone && !inPeripheralCone)
            return false;

        if (Physics.Raycast(eyePosition, directionToTarget / distanceToTarget, out RaycastHit hit, distanceToTarget,
                config.ObstacleMask | config.TargetMask, QueryTriggerInteraction.Ignore))
        {
            if (((1 << hit.transform.gameObject.layer) & config.TargetMask) != 0 &&
                (hit.transform == targetIdentity || hit.transform.IsChildOf(targetIdentity)))
            {
                _isPeripheral = !inPrimaryCone;
                return true;
            }
        }

        return false;
    }

    private bool IsInCone(Vector3 directionToTarget, float distanceToTarget, float cosFOV, float maxDistance)
    {
        if (distanceToTarget > maxDistance)
            return false;

        Vector3 normalizedDirection = directionToTarget / distanceToTarget;
        float dotProduct = Vector3.Dot(transform.forward, normalizedDirection);
        return dotProduct >= cosFOV;
    }

    private void CacheVisionParameters()
    {
        var config = VisionConfig;
        _cosPrimaryFOV = Mathf.Cos(config.FieldOfView * 0.5f * Mathf.Deg2Rad);
        _cosPeripheralFOV = Mathf.Cos(config.PeripheralFOV * 0.5f * Mathf.Deg2Rad);
    }

    public void ReceiveStimulus(in StimulusPayload stimulus)
    {
        if (!CanPerceive)
            return;

        switch (stimulus.Type)
        {
            case StimulusType.Sound:
                if (stimulus.Source == gameObject)
                    return;
                _targetMemory.ReportNoise(stimulus.Position, stimulus.Intensity, stimulus.IsSuppressed);
                break;
            case StimulusType.Damage:
                _targetMemory.ReportDamage(stimulus.Source, stimulus.Position);
                break;
            case StimulusType.Tactical:
                _targetMemory.ReportAlarm(stimulus.Position);
                break;
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (!_blackboard)
            TryGetComponent(out _blackboard);
        var config = VisionConfig;
        if (config == null)
            return;

        Vector3 eyePosition = SensoryOrigin;
        DrawVisionFan(eyePosition, transform.forward, config.FieldOfView, config.ViewDistance, new Color(1f, 0.2f, 0.2f));
        DrawVisionFan(eyePosition, transform.forward, config.PeripheralFOV, config.PeripheralDistance, new Color(1f, 0.8f, 0.2f));
    }

    private static void DrawVisionFan(Vector3 origin, Vector3 forward, float fov, float distance, Color color)
    {
        if (fov <= 0f || distance <= 0f) return;
        float halfFov = fov * 0.5f;
        Vector3 startDirection = Quaternion.Euler(0, -halfFov, 0) * forward;

        Handles.color = new Color(color.r, color.g, color.b, 0.08f);
        Handles.DrawSolidArc(origin, Vector3.up, startDirection, fov, distance);

        Handles.color = color;
        Handles.DrawWireArc(origin, Vector3.up, startDirection, fov, distance);

        if (fov < 360f)
        {
            Handles.DrawLine(origin, origin + (startDirection * distance));
            Vector3 endDirection = Quaternion.Euler(0, halfFov, 0) * forward;
            Handles.DrawLine(origin, origin + (endDirection * distance));
        }
    }
#endif
}
}
