using Project.Core.Math;
using Project.Definitions.Weapons;
using UnityEngine;

namespace Project.Player.FPSCamera
{
/// <summary>
/// Pure, testable Payday-style camera recoil solver using velocity-continuous critically-damped springs:
/// - Firing kicks a pitch/yaw target with soft headroom near MaxVerticalClimb (no hard brick-wall freeze).
/// - A critically-damped spring follows the target smoothly up and cushions organically back to rest
///   with zero velocity jump, zero overshoot, and smooth yaw blending.
/// - Pulling the mouse down absorbs recoil 1:1 so active recoil control never dips below target afterward.
/// </summary>
public sealed class CameraRecoilSolver
{
    private const float ReturnDampingRatio = 1.0f;
    private const float KickDampingRatio = 0.95f;
    private const float RestEpsilon = 0.001f;

    private WeaponRecoilProfile _activeProfile = WeaponRecoilProfile.Default;
    private Vector2 _targetOffset;   // x = vertical climb (positive = up), y = horizontal yaw
    private Vector2 _currentOffset;  // x = applied pitch offset (positive = up), y = applied yaw offset
    private Vector2 _velocity;
    private float _timeSinceLastShot = float.PositiveInfinity;

    public float PitchOffset => _currentOffset.x;
    public float YawOffset => _currentOffset.y;
    public float TargetPitchOffset => _targetOffset.x;
    public float PitchVelocity => _velocity.x;

    public void Reset()
    {
        _activeProfile = WeaponRecoilProfile.Default;
        _targetOffset = Vector2.zero;
        _currentOffset = Vector2.zero;
        _velocity = Vector2.zero;
        _timeSinceLastShot = float.PositiveInfinity;
    }

    public void AddPitchRecoil(float recoilDegrees, float maxClimb)
    {
        if (!float.IsFinite(recoilDegrees) || recoilDegrees <= 0f)
            return;

        float safeMax = float.IsFinite(maxClimb) && maxClimb > 0f ? maxClimb : _activeProfile.MaxVerticalClimb;
        // Soft diminishing headroom near MaxVerticalClimb so rapid spam stays alive instead of slamming a brick wall.
        float headroom = safeMax > 0.001f ? Mathf.Clamp01(1f - _targetOffset.x / safeMax) : 0f;
        float scaledKick = recoilDegrees * Mathf.Lerp(0.25f, 1f, headroom);
        _targetOffset.x = Mathf.Min(safeMax, _targetOffset.x + scaledKick);
        _timeSinceLastShot = 0f;
    }

    public void ApplyShot(in WeaponRecoilProfile rawProfile, float aimProgress, float effectsIntensity, float yawSampleNormalized)
    {
        if (!float.IsFinite(effectsIntensity) || effectsIntensity <= 0f)
            return;

        WeaponRecoilProfile profile = rawProfile.Sanitize();
        _activeProfile = profile;

        float smoothAim = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(aimProgress));
        float scale = Mathf.Lerp(1f, profile.AdsRecoilMultiplier, smoothAim) * effectsIntensity;

        AddPitchRecoil(profile.VerticalKick * scale, profile.MaxVerticalClimb);

        float t = Mathf.Clamp01(yawSampleNormalized);
        float yawKick = Mathf.Lerp(profile.HorizontalKickMin, profile.HorizontalKickMax, t) * scale;
        if (float.IsFinite(yawKick))
        {
            float maxYaw = Mathf.Max(Mathf.Abs(profile.HorizontalKickMin), Mathf.Abs(profile.HorizontalKickMax)) * 3f;
            _targetOffset.y = maxYaw > 0.001f
                ? Mathf.Clamp(_targetOffset.y + yawKick, -maxYaw, maxYaw)
                : 0f;
        }
    }

    /// <summary>
    /// Absorbs downward mouse pull (negative lookDeltaY) directly out of active vertical recoil so
    /// the camera responds 1:1 while preventing downward dip once firing stops.
    /// Returns any remaining lookDeltaY that should be applied to base aim pitch.
    /// </summary>
    public float CounteractWithLookDelta(float lookDeltaY)
    {
        if (lookDeltaY >= 0f || (_currentOffset.x <= 0f && _targetOffset.x <= 0f))
            return lookDeltaY;

        float pullDown = -lookDeltaY;
        float absorbCurrent = Mathf.Min(_currentOffset.x, pullDown);
        _currentOffset.x = Mathf.Max(0f, _currentOffset.x - absorbCurrent);
        _targetOffset.x = Mathf.Max(0f, _targetOffset.x - pullDown);

        // Cancel upward kick velocity when the player actively pulls down against it.
        if (_velocity.x > 0f)
            _velocity.x = 0f;

        float remainingPullDown = pullDown - absorbCurrent;
        return -remainingPullDown;
    }

    public void Step(float deltaTime)
    {
        if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
            return;

        if (float.IsFinite(_timeSinceLastShot))
            _timeSinceLastShot += deltaTime;

        // Smoothly decay the climb target back to zero once the brief apex hold finishes.
        if (_timeSinceLastShot >= _activeProfile.RecoveryDelay)
        {
            float recoverDecay = 1f - Mathf.Exp(-Mathf.Max(0.5f, _activeProfile.RecoverySpeed) * deltaTime);
            _targetOffset = Vector2.Lerp(_targetOffset, Vector2.zero, recoverDecay);
            if (_targetOffset.sqrMagnitude < RestEpsilon * RestEpsilon)
                _targetOffset = Vector2.zero;
        }

        // Kick-up uses a crisp high-frequency spring; return uses a softer critically-damped spring
        // so velocity passes smoothly through zero at the apex and cushions organically into rest.
        bool climbing = _targetOffset.x > _currentOffset.x + 0.005f;
        float pitchFreq = climbing
            ? Mathf.Max(6f, _activeProfile.KickSnappiness)
            : Mathf.Max(2f, _activeProfile.RecoverySpeed * 1.35f);
        float pitchDamping = climbing ? KickDampingRatio : ReturnDampingRatio;

        float yawFreq = climbing
            ? Mathf.Max(6f, _activeProfile.KickSnappiness * 0.85f)
            : Mathf.Max(2f, _activeProfile.RecoverySpeed * 1.35f);

        StepAxis(ref _currentOffset.x, ref _velocity.x, _targetOffset.x, pitchFreq, pitchDamping, deltaTime);
        StepAxis(ref _currentOffset.y, ref _velocity.y, _targetOffset.y, yawFreq, ReturnDampingRatio, deltaTime);

        if (_currentOffset.x < 0f && _targetOffset.x <= 0f)
        {
            _currentOffset.x = 0f;
            if (_velocity.x < 0f) _velocity.x = 0f;
        }

        if (_targetOffset == Vector2.zero &&
            _currentOffset.sqrMagnitude < RestEpsilon * RestEpsilon &&
            _velocity.sqrMagnitude < RestEpsilon * RestEpsilon)
        {
            _currentOffset = Vector2.zero;
            _velocity = Vector2.zero;
        }
    }

    private static void StepAxis(ref float position, ref float velocity, float target, float frequency, float dampingRatio, float dt)
    {
        var pos = new Vector3(position, 0f, 0f);
        var vel = new Vector3(velocity, 0f, 0f);
        DampedSpring.Step(ref pos, ref vel, new Vector3(target, 0f, 0f), frequency, dampingRatio, dt);
        position = pos.x;
        velocity = vel.x;
    }
}
}
