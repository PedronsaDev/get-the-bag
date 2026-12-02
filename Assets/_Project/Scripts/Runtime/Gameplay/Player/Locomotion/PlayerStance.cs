using UnityEngine;

namespace Project.Player.Locomotion
{
public enum PlayerStance : byte
{
    Standing = 0,
    Crouching = 1,
    Sliding = 2,
    Downed = 3
}

/// <summary>
/// Single source of truth for stance-based eye and chest heights across local camera,
/// server-side weapon hitscan origin, and server-side duffle bag throw origin.
/// </summary>
public static class PlayerStanceOrigin
{
    public const float StandingEyeHeight = 1.75f;
    public const float CrouchingEyeHeight = 1.10f;
    public const float SlidingEyeHeight = 0.80f;
    public const float DownedEyeHeight = 0.50f;

    public static PlayerStance ResolveStance(bool isDowned, bool isSliding, bool isCrouching)
    {
        if (isDowned) return PlayerStance.Downed;
        if (isSliding) return PlayerStance.Sliding;
        if (isCrouching) return PlayerStance.Crouching;
        return PlayerStance.Standing;
    }

    public static float GetEyeHeight(PlayerStance stance) => stance switch
    {
        PlayerStance.Crouching => CrouchingEyeHeight,
        PlayerStance.Sliding => SlidingEyeHeight,
        PlayerStance.Downed => DownedEyeHeight,
        _ => StandingEyeHeight
    };

    public static float GetChestHeight(PlayerStance stance) => GetEyeHeight(stance) * 0.72f;

    public static Vector3 GetEyePosition(Transform bodyTransform, PlayerStance stance)
    {
        Vector3 basePos = bodyTransform ? bodyTransform.position : Vector3.zero;
        return basePos + Vector3.up * GetEyeHeight(stance);
    }

    public static Vector3 GetChestPosition(Transform bodyTransform, PlayerStance stance)
    {
        Vector3 basePos = bodyTransform ? bodyTransform.position : Vector3.zero;
        return basePos + Vector3.up * GetChestHeight(stance);
    }
}
}
