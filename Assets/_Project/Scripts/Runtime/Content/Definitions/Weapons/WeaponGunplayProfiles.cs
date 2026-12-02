using System;
using UnityEngine;

namespace Project.Definitions.Weapons
{
[Serializable]
public struct WeaponSpreadProfile
{
    [Min(0f)] public float HipBaseSpread;
    [Min(0f)] public float AdsBaseSpread;
    [Min(0f)] public float MaxSpread;
    [Min(0f)] public float SpreadPerShot;
    [Min(0f)] public float SpreadRecoveryDelay;
    [Min(0.1f)] public float SpreadRecoveryRate;

    [Header("Stance & Movement Penalties (Degrees)")]
    [Min(0f)] public float MoveSpreadPenalty;
    [Min(0f)] public float SprintSpreadPenalty;
    [Min(0f)] public float AirborneSpreadPenalty;
    [Range(0.25f, 1.5f)] public float CrouchSpreadMultiplier;
    [Min(0f)] public float HandBagSpreadPenalty;

    public static WeaponSpreadProfile Default => new()
    {
        HipBaseSpread = 1.5f,
        AdsBaseSpread = 0.25f,
        MaxSpread = 7.0f,
        SpreadPerShot = 1.35f,
        SpreadRecoveryDelay = 0.16f,
        SpreadRecoveryRate = 18.0f,
        MoveSpreadPenalty = 0.8f,
        SprintSpreadPenalty = 1.5f,
        AirborneSpreadPenalty = 2.5f,
        CrouchSpreadMultiplier = 0.75f,
        HandBagSpreadPenalty = 1.5f
    };

    public WeaponSpreadProfile Sanitize()
    {
        // Existing assets deserialized before this struct existed come in all-zero; fall back to defaults.
        bool uninitialized = MaxSpread <= 0.0001f && HipBaseSpread <= 0.0001f && SpreadRecoveryRate <= 0.0001f;
        if (uninitialized)
            return Default;

        var clean = this;
        clean.HipBaseSpread = FiniteNonNegative(clean.HipBaseSpread, Default.HipBaseSpread);
        clean.AdsBaseSpread = FiniteNonNegative(clean.AdsBaseSpread, Default.AdsBaseSpread);
        clean.MaxSpread = Mathf.Max(clean.HipBaseSpread, FiniteNonNegative(clean.MaxSpread, Default.MaxSpread));
        clean.SpreadPerShot = FiniteNonNegative(clean.SpreadPerShot, Default.SpreadPerShot);
        clean.SpreadRecoveryDelay = FiniteNonNegative(clean.SpreadRecoveryDelay, Default.SpreadRecoveryDelay);
        clean.SpreadRecoveryRate = float.IsFinite(clean.SpreadRecoveryRate) && clean.SpreadRecoveryRate > 0.01f
            ? clean.SpreadRecoveryRate
            : Default.SpreadRecoveryRate;
        clean.MoveSpreadPenalty = FiniteNonNegative(clean.MoveSpreadPenalty, Default.MoveSpreadPenalty);
        clean.SprintSpreadPenalty = FiniteNonNegative(clean.SprintSpreadPenalty, Default.SprintSpreadPenalty);
        clean.AirborneSpreadPenalty = FiniteNonNegative(clean.AirborneSpreadPenalty, Default.AirborneSpreadPenalty);
        clean.CrouchSpreadMultiplier = float.IsFinite(clean.CrouchSpreadMultiplier) && clean.CrouchSpreadMultiplier > 0.05f
            ? Mathf.Clamp(clean.CrouchSpreadMultiplier, 0.25f, 1.5f)
            : Default.CrouchSpreadMultiplier;
        clean.HandBagSpreadPenalty = FiniteNonNegative(clean.HandBagSpreadPenalty, Default.HandBagSpreadPenalty);
        return clean;
    }

    public WeaponSpreadProfile ScaleByMultiplier(float multiplier)
    {
        var clean = Sanitize();
        float scale = float.IsFinite(multiplier) && multiplier > 0.01f ? multiplier : 1f;
        clean.HipBaseSpread *= scale;
        clean.AdsBaseSpread *= scale;
        clean.MaxSpread = Mathf.Max(clean.HipBaseSpread, clean.MaxSpread * scale);
        clean.SpreadPerShot *= scale;
        return clean;
    }

    private static float FiniteNonNegative(float value, float fallback)
        => float.IsFinite(value) ? Mathf.Max(0f, value) : fallback;
}

[Serializable]
public struct WeaponRecoilProfile
{
    [Min(0f)] public float VerticalKick;
    public float HorizontalKickMin;
    public float HorizontalKickMax;
    [Min(0f)] public float MaxVerticalClimb;
    [Range(0f, 1.5f)] public float AdsRecoilMultiplier;
    [Min(0f)] public float RecoveryDelay;
    [Min(0.1f)] public float RecoverySpeed;
    [Min(1f)] public float KickSnappiness;

    public static WeaponRecoilProfile Default => new()
    {
        VerticalKick = 0.9f,
        HorizontalKickMin = -0.3f,
        HorizontalKickMax = 0.3f,
        MaxVerticalClimb = 7.0f,
        AdsRecoilMultiplier = 0.6f,
        RecoveryDelay = 0.09f,
        RecoverySpeed = 8.0f,
        KickSnappiness = 28.0f
    };

    public WeaponRecoilProfile Sanitize()
    {
        bool uninitialized = VerticalKick <= 0.0001f && MaxVerticalClimb <= 0.0001f && KickSnappiness <= 0.0001f;
        if (uninitialized)
            return Default;

        var clean = this;
        clean.VerticalKick = float.IsFinite(clean.VerticalKick) ? Mathf.Max(0f, clean.VerticalKick) : Default.VerticalKick;
        float hMin = float.IsFinite(clean.HorizontalKickMin) ? clean.HorizontalKickMin : Default.HorizontalKickMin;
        float hMax = float.IsFinite(clean.HorizontalKickMax) ? clean.HorizontalKickMax : Default.HorizontalKickMax;
        clean.HorizontalKickMin = Mathf.Min(hMin, hMax);
        clean.HorizontalKickMax = Mathf.Max(hMin, hMax);
        clean.MaxVerticalClimb = float.IsFinite(clean.MaxVerticalClimb) && clean.MaxVerticalClimb > 0f
            ? clean.MaxVerticalClimb
            : Default.MaxVerticalClimb;
        clean.AdsRecoilMultiplier = float.IsFinite(clean.AdsRecoilMultiplier)
            ? Mathf.Clamp(clean.AdsRecoilMultiplier, 0f, 1.5f)
            : Default.AdsRecoilMultiplier;
        clean.RecoveryDelay = float.IsFinite(clean.RecoveryDelay) ? Mathf.Max(0f, clean.RecoveryDelay) : Default.RecoveryDelay;
        clean.RecoverySpeed = float.IsFinite(clean.RecoverySpeed) && clean.RecoverySpeed > 0.01f
            ? clean.RecoverySpeed
            : Default.RecoverySpeed;
        clean.KickSnappiness = float.IsFinite(clean.KickSnappiness) && clean.KickSnappiness > 0.5f
            ? clean.KickSnappiness
            : Default.KickSnappiness;
        return clean;
    }

    public WeaponRecoilProfile ScaleByMultiplier(float multiplier)
    {
        var clean = Sanitize();
        float scale = float.IsFinite(multiplier) && multiplier > 0.01f ? multiplier : 1f;
        clean.VerticalKick *= scale;
        clean.HorizontalKickMin *= scale;
        clean.HorizontalKickMax *= scale;
        clean.MaxVerticalClimb = Mathf.Max(clean.VerticalKick, clean.MaxVerticalClimb * scale);
        return clean;
    }
}
}
