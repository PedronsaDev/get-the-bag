using Project.Definitions.Weapons;
using UnityEngine;

namespace Project.Combat.Weapons
{
public readonly struct SpreadContext
{
    public float AimProgress { get; }
    public bool IsMoving { get; }
    public bool IsSprinting { get; }
    public bool IsAirborne { get; }
    public bool IsCrouching { get; }
    public bool HasHandBag { get; }

    public SpreadContext(
        float aimProgress,
        bool isMoving,
        bool isSprinting,
        bool isAirborne,
        bool isCrouching,
        bool hasHandBag)
    {
        AimProgress = Mathf.Clamp01(aimProgress);
        IsMoving = isMoving;
        IsSprinting = isSprinting;
        IsAirborne = isAirborne;
        IsCrouching = isCrouching;
        HasHandBag = hasHandBag;
    }
}

/// <summary>
/// Pure, testable Payday-style weapon spread & bloom solver:
/// firing expands bloom, a brief recovery delay holds bloom during rapid fire,
/// and stance / locomotion penalties dynamically widen or tighten the cone.
/// </summary>
public sealed class WeaponSpreadSolver
{
    private float _bloomDegrees;
    private float _timeSinceLastShot = float.PositiveInfinity;

    public float CurrentBloomDegrees => _bloomDegrees;
    public float TimeSinceLastShot => _timeSinceLastShot;

    public void Reset()
    {
        _bloomDegrees = 0f;
        _timeSinceLastShot = float.PositiveInfinity;
    }

    public void AddShotBloom(in WeaponSpreadProfile profile, float aimProgress = 0f)
    {
        float maxBloom = Mathf.Max(0f, profile.MaxSpread - profile.HipBaseSpread);
        float adsScale = Mathf.Lerp(1f, 0.6f, Mathf.Clamp01(aimProgress));
        _bloomDegrees = Mathf.Min(_bloomDegrees + profile.SpreadPerShot * adsScale, maxBloom);
        _timeSinceLastShot = 0f;
    }

    public void Tick(in WeaponSpreadProfile profile, float deltaTime)
    {
        if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
            return;

        if (float.IsFinite(_timeSinceLastShot))
            _timeSinceLastShot += deltaTime;

        if (_bloomDegrees <= 0f || _timeSinceLastShot < profile.SpreadRecoveryDelay)
            return;

        _bloomDegrees = Mathf.MoveTowards(_bloomDegrees, 0f, profile.SpreadRecoveryRate * deltaTime);
    }

    public float EvaluateSpread(in WeaponSpreadProfile profile, in SpreadContext context)
    {
        float baseSpread = Mathf.Lerp(profile.HipBaseSpread, profile.AdsBaseSpread, context.AimProgress);

        float penalty = 0f;
        if (context.IsAirborne)
            penalty += profile.AirborneSpreadPenalty;
        else if (context.IsSprinting)
            penalty += profile.SprintSpreadPenalty;
        else if (context.IsMoving)
            penalty += profile.MoveSpreadPenalty * Mathf.Lerp(1f, 0.4f, context.AimProgress);

        if (context.HasHandBag)
            penalty += profile.HandBagSpreadPenalty;

        float total = baseSpread + _bloomDegrees + penalty;
        if (context.IsCrouching && !context.IsAirborne)
            total *= profile.CrouchSpreadMultiplier;

        float hardMax = Mathf.Max(profile.MaxSpread, baseSpread) + profile.AirborneSpreadPenalty + profile.HandBagSpreadPenalty;
        return Mathf.Clamp(total, 0f, hardMax);
    }
}
}
