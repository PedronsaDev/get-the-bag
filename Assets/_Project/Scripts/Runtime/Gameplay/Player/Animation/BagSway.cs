using System;
using UnityEngine;

namespace Project.Player.Animation
{
[Serializable]
public class BagSwaySettings
{
    [Tooltip("Swing spring for an empty and a full bag. Lower = slower, heavier swing.")]
    public float LightStiffness = 60f;
    public float HeavyStiffness = 25f;
    public float LightDamping = 6f;
    public float HeavyDamping = 7f;

    [Tooltip("Degrees of swing per m/s² of body acceleration, for an empty and a full bag.")]
    public float LightAccelerationDrive = 2.5f;
    public float HeavyAccelerationDrive = 1.5f;
    [Tooltip("Degrees of sideways swing per degree/second of turning.")]
    public float TurnDrive = 0.03f;
    public float MaxSwingDegrees = 35f;

    [Tooltip("Walk bounce height in meters at full walking speed.")]
    public float BounceHeight = 0.015f;
    [Tooltip("Bounces per meter travelled.")]
    public float BouncesPerMeter = 1.4f;
    [Tooltip("Speed at which the walk bounce reaches full height.")]
    public float FullBounceSpeed = 4f;
    [Tooltip("Downward kick per m/s of landing speed.")]
    public float LandingKick = 0.08f;
    public float BounceStiffness = 140f;
    public float BounceDamping = 12f;

    [Tooltip("Share of the bag's swing that pulls the carrying hand along.")]
    public float HandPull = 0.25f;
    [Tooltip("How far a full bag drags the hand down, in meters.")]
    public float FullWeightSag = 0.06f;

    public static BagSwaySettings BackBag() => new()
    {
        LightStiffness = 120f,
        HeavyStiffness = 70f,
        LightDamping = 10f,
        HeavyDamping = 11f,
        LightAccelerationDrive = 0.8f,
        HeavyAccelerationDrive = 0.5f,
        TurnDrive = 0.01f,
        MaxSwingDegrees = 10f,
        BounceHeight = 0.01f,
        LandingKick = 0.05f,
        HandPull = 0f,
        FullWeightSag = 0f
    };
}

// Secondary motion for a carried bag: a damped pendulum driven by how the carrier's body moves, plus a walk
// bounce and landing jolts. Reads only the body transform, so it gives the same result on every peer.
public sealed class BagSway
{
    private const float TeleportDistance = 3f;
    private const float MaxAcceleration = 40f;

    private Vector3 _lastPosition;
    private Vector3 _lastVelocity;
    private float _lastYaw;
    private bool _hasHistory;

    private Vector2 _swing;
    private Vector2 _swingVelocity;
    private float _bounce;
    private float _bounceVelocity;
    private float _stepPhase;

    public Quaternion Swing { get; private set; } = Quaternion.identity;
    public Vector3 Bounce { get; private set; }
    public Vector3 HandOffset { get; private set; }

    public void Reset()
    {
        _hasHistory = false;
        _swing = _swingVelocity = Vector2.zero;
        _bounce = _bounceVelocity = 0f;
        Swing = Quaternion.identity;
        Bounce = HandOffset = Vector3.zero;
    }

    public void Tick(Transform body, float weight01, float hangLength, BagSwaySettings settings, float deltaTime)
    {
        if (deltaTime <= 0f) return;

        Vector3 position = body.position;
        float yaw = body.eulerAngles.y;
        if (!_hasHistory || (position - _lastPosition).sqrMagnitude > TeleportDistance * TeleportDistance)
        {
            _lastPosition = position;
            _lastVelocity = Vector3.zero;
            _lastYaw = yaw;
            _hasHistory = true;
            return;
        }

        Vector3 velocity = (position - _lastPosition) / deltaTime;
        Vector3 acceleration = Vector3.ClampMagnitude((velocity - _lastVelocity) / deltaTime, MaxAcceleration);
        float yawRate = Mathf.DeltaAngle(_lastYaw, yaw) / deltaTime;
        float landingSpeed = _lastVelocity.y < -2f && velocity.y > -0.5f ? -_lastVelocity.y : 0f;

        _lastPosition = position;
        _lastVelocity = velocity;
        _lastYaw = yaw;

        weight01 = Mathf.Clamp01(weight01);
        Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
        TickSwing(flat, acceleration, yawRate, weight01, settings, deltaTime);
        TickBounce(velocity, landingSpeed, weight01, settings, deltaTime);
        ComposeOutputs(flat, weight01, hangLength, settings);
    }

    private void TickSwing(Quaternion flat, Vector3 acceleration, float yawRate, float weight01, BagSwaySettings settings, float deltaTime)
    {
        float stiffness = Mathf.Lerp(settings.LightStiffness, settings.HeavyStiffness, weight01);
        float damping = Mathf.Lerp(settings.LightDamping, settings.HeavyDamping, weight01);
        float drive = Mathf.Lerp(settings.LightAccelerationDrive, settings.HeavyAccelerationDrive, weight01);

        Vector3 localAcceleration = Quaternion.Inverse(flat) * acceleration;

        // x: forward swing, y: swing to the right. The bag lags behind acceleration and swings out of turns.
        Vector2 push = new(-localAcceleration.z * drive, -localAcceleration.x * drive - yawRate * settings.TurnDrive);
        Vector2 angularAcceleration = push * stiffness - _swing * stiffness - _swingVelocity * damping;

        _swingVelocity += angularAcceleration * deltaTime;
        _swing += _swingVelocity * deltaTime;

        float limit = settings.MaxSwingDegrees;
        if (_swing.sqrMagnitude > limit * limit)
        {
            _swing = _swing.normalized * limit;
            _swingVelocity *= 0.5f;
        }
    }

    private void TickBounce(Vector3 velocity, float landingSpeed, float weight01, BagSwaySettings settings, float deltaTime)
    {
        float speed = new Vector2(velocity.x, velocity.z).magnitude;
        _stepPhase = Mathf.Repeat(_stepPhase + speed * settings.BouncesPerMeter * deltaTime, 1f);

        float walkAmount = settings.FullBounceSpeed > 0f ? Mathf.Clamp01(speed / settings.FullBounceSpeed) : 0f;
        float height = settings.BounceHeight * Mathf.Lerp(1f, 0.7f, weight01);
        float target = Mathf.Sin(_stepPhase * Mathf.PI * 2f) * height * walkAmount;

        _bounceVelocity -= landingSpeed * settings.LandingKick;
        _bounceVelocity += (-(_bounce - target) * settings.BounceStiffness - _bounceVelocity * settings.BounceDamping) * deltaTime;
        _bounce += _bounceVelocity * deltaTime;
    }

    private void ComposeOutputs(Quaternion flat, float weight01, float hangLength, BagSwaySettings settings)
    {
        Vector3 right = flat * Vector3.right;
        Vector3 forward = flat * Vector3.forward;

        Swing = Quaternion.AngleAxis(-_swing.x, right) * Quaternion.AngleAxis(_swing.y, forward);
        Bounce = Vector3.up * _bounce;

        Vector3 swingDisplacement = Swing * Vector3.down * hangLength - Vector3.down * hangLength;
        HandOffset = swingDisplacement * settings.HandPull + Bounce * settings.HandPull +
                     Vector3.down * (settings.FullWeightSag * weight01);
    }
}
}
