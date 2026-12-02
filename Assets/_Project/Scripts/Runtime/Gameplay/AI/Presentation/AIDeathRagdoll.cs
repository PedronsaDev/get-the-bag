using Project.AI.Perception;
using Project.Combat.Health;
using UnityEngine;
using UnityEngine.AI;

namespace Project.AI.Presentation
{
/// <summary>
/// Drives Human_AI locomotion Animator Speed while alive across all peers, and transitions cleanly
/// to Ragdoll + discoverable AICorpse on death.
/// </summary>
[DisallowMultipleComponent]
public class AIDeathRagdoll : MonoBehaviour
{
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private const float SpeedSmoothSharpness = 12f;

    [SerializeField] private HealthComponent _health;
    [SerializeField] private Ragdoll _ragdoll;
    [SerializeField] private NavMeshAgent _agent;
    [SerializeField] private AICorpse _corpse;
    [SerializeField] private Animator _animator;

    private bool _hasSpeedParameter;
    private bool _isDead;
    private Vector3 _lastPosition;
    private float _smoothedSpeed;

    private void Awake()
    {
        if (!_corpse)
            _corpse = GetComponent<AICorpse>();
        if (!_health)
            _health = GetComponent<HealthComponent>() ?? GetComponentInChildren<HealthComponent>(true);
        if (!_ragdoll)
            _ragdoll = GetComponentInChildren<Ragdoll>(true);
        if (!_agent)
            _agent = GetComponent<NavMeshAgent>();
        if (!_animator)
            _animator = GetComponentInChildren<Animator>(true);

        CacheAnimatorParameters();
        _lastPosition = transform.position;
    }

    private void OnEnable()
    {
        _lastPosition = transform.position;
        _smoothedSpeed = 0f;
        _isDead = _health && _health.IsDead;

        if (_health)
            _health.OnDeath += HandleDeath;
    }

    private void OnDisable()
    {
        if (_health)
            _health.OnDeath -= HandleDeath;
    }

    private void Update()
    {
        if (_isDead || !_hasSpeedParameter || !_animator || !_animator.isActiveAndEnabled)
            return;

        float dt = Time.deltaTime;
        if (dt <= 0.0001f)
            return;

        Vector3 planarVelocity;
        if (_agent && _agent.enabled && _agent.isOnNavMesh)
        {
            planarVelocity = _agent.velocity;
        }
        else
        {
            planarVelocity = (transform.position - _lastPosition) / dt;
        }

        _lastPosition = transform.position;
        planarVelocity.y = 0f;

        float targetSpeed = planarVelocity.magnitude;
        if (!float.IsFinite(targetSpeed))
            targetSpeed = 0f;

        _smoothedSpeed = Mathf.Lerp(_smoothedSpeed, targetSpeed, 1f - Mathf.Exp(-SpeedSmoothSharpness * dt));
        if (_smoothedSpeed < 0.02f)
            _smoothedSpeed = 0f;

        _animator.SetFloat(SpeedHash, _smoothedSpeed);
    }

    private void HandleDeath(Project.Combat.Core.DamageResult result)
    {
        _isDead = true;
        if (_agent)
            _agent.enabled = false;
        if (_ragdoll)
            _ragdoll.Activate();
        if (_corpse)
            _corpse.enabled = true;
    }

    private void CacheAnimatorParameters()
    {
        _hasSpeedParameter = false;
        if (!_animator || !_animator.runtimeAnimatorController)
            return;

        var parameters = _animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].nameHash == SpeedHash && parameters[i].type == AnimatorControllerParameterType.Float)
            {
                _hasSpeedParameter = true;
                break;
            }
        }
    }
}
}
