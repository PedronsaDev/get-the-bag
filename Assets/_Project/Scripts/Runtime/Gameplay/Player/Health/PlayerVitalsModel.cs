using System;
using Project.Combat;
using Project.Combat.Core;
using PurrNet;
using UnityEngine;

namespace Project.Player.Health
{
public enum PlayerLifeState : byte
{
    Alive,
    Downed,
    Dead
}

public readonly struct PlayerHealthConfig
{
    public readonly float MaxHealth;
    public readonly float MaxArmor;
    public readonly float ArmorRegenDelay;
    public readonly float ArmorRegenRate;
    public readonly bool InstantFullArmorRegen;
    public readonly bool EnableArmorGate;
    public readonly int MaxDowns;
    public readonly float BleedOutDuration;
    public readonly float ReviveHealthFraction;
    public readonly bool RestoreArmorOnRevive;

    public PlayerHealthConfig(
        float maxHealth = 100f,
        float maxArmor = 60f,
        float armorRegenDelay = 3.5f,
        float armorRegenRate = 30f,
        bool instantFullArmorRegen = false,
        bool enableArmorGate = true,
        int maxDowns = 3,
        float bleedOutDuration = 30f,
        float reviveHealthFraction = 0.35f,
        bool restoreArmorOnRevive = true)
    {
        MaxHealth = Mathf.Max(1f, maxHealth);
        MaxArmor = Mathf.Max(0f, maxArmor);
        ArmorRegenDelay = Mathf.Max(0f, armorRegenDelay);
        ArmorRegenRate = Mathf.Max(0f, armorRegenRate);
        InstantFullArmorRegen = instantFullArmorRegen;
        EnableArmorGate = enableArmorGate;
        MaxDowns = Mathf.Max(0, maxDowns);
        BleedOutDuration = Mathf.Max(1f, bleedOutDuration);
        ReviveHealthFraction = Mathf.Clamp(reviveHealthFraction, 0.05f, 1f);
        RestoreArmorOnRevive = restoreArmorOnRevive;
    }
}

/// <summary>
/// Read-only vitals snapshot for HUD & gameplay consumers.
/// </summary>
public readonly struct PlayerVitalsSnapshot
{
    public readonly float Health;
    public readonly float MaxHealth;
    public readonly float Armor;
    public readonly float MaxArmor;
    public readonly int DownsRemaining;
    public readonly int MaxDowns;
    public readonly PlayerLifeState LifeState;
    public readonly bool IsArmorRegenerating;
    public readonly float ArmorRegenDelayRemaining;
    public readonly float BleedOutRemaining;
    public readonly float BleedOutDuration;
    public readonly bool Invulnerable;

    public float HealthNormalized => MaxHealth > 0f ? Mathf.Clamp01(Health / MaxHealth) : 0f;
    public float ArmorNormalized => MaxArmor > 0f ? Mathf.Clamp01(Armor / MaxArmor) : 0f;
    public float BleedOutNormalized => BleedOutDuration > 0f ? Mathf.Clamp01(BleedOutRemaining / BleedOutDuration) : 0f;
    public bool IsAlive => LifeState == PlayerLifeState.Alive;
    public bool IsDowned => LifeState == PlayerLifeState.Downed;
    public bool IsDead => LifeState == PlayerLifeState.Dead;

    public PlayerVitalsSnapshot(
        float health,
        float maxHealth,
        float armor,
        float maxArmor,
        int downsRemaining,
        int maxDowns,
        PlayerLifeState lifeState,
        bool isArmorRegenerating,
        float armorRegenDelayRemaining,
        float bleedOutRemaining,
        float bleedOutDuration,
        bool invulnerable)
    {
        Health = health;
        MaxHealth = maxHealth;
        Armor = armor;
        MaxArmor = maxArmor;
        DownsRemaining = downsRemaining;
        MaxDowns = maxDowns;
        LifeState = lifeState;
        IsArmorRegenerating = isArmorRegenerating;
        ArmorRegenDelayRemaining = armorRegenDelayRemaining;
        BleedOutRemaining = bleedOutRemaining;
        BleedOutDuration = bleedOutDuration;
        Invulnerable = invulnerable;
    }
}

/// <summary>
/// Timestamp-replicated vitals state. Pure value type for deterministic EditMode tests and zero-spam networking.
/// </summary>
public struct PlayerVitalsState
{
    public float Health;
    public float AnchorArmor;
    public double ArmorRegenResumeTime;
    public int DownsRemaining;
    public PlayerLifeState LifeState;
    public double BleedOutEndTime;
    public bool Invulnerable;

    public static PlayerVitalsState CreateFull(in PlayerHealthConfig config, bool invulnerable = false)
    {
        return new PlayerVitalsState
        {
            Health = config.MaxHealth,
            AnchorArmor = config.MaxArmor,
            ArmorRegenResumeTime = double.PositiveInfinity,
            DownsRemaining = config.MaxDowns,
            LifeState = PlayerLifeState.Alive,
            BleedOutEndTime = 0d,
            Invulnerable = invulnerable
        };
    }
}

/// <summary>
/// Pure Payday-style health, armor, armor-gate, downs, bleed-out, and friendly-fire logic.
/// </summary>
public static class PlayerVitalsModel
{
    public static bool IsFriendlyFireBlocked(PlayerID? attackerId, PlayerID? victimId, bool friendlyFireEnabled)
    {
        // Non-player damage (AI, environment, console) is never blocked by friendly fire.
        if (!attackerId.HasValue)
            return false;

        // Self-damage (own explosives/hazards) is not friendly fire.
        if (victimId.HasValue && attackerId.Value == victimId.Value)
            return false;

        return !friendlyFireEnabled;
    }

    public static float EvaluateArmorAtTime(
        in PlayerVitalsState state,
        double now,
        in PlayerHealthConfig config)
    {
        if (state.LifeState != PlayerLifeState.Alive || config.MaxArmor <= 0f)
            return 0f;

        float anchor = Mathf.Clamp(state.AnchorArmor, 0f, config.MaxArmor);
        if (anchor >= config.MaxArmor)
            return config.MaxArmor;

        if (!double.IsFinite(state.ArmorRegenResumeTime) || now < state.ArmorRegenResumeTime)
            return anchor;

        if (config.InstantFullArmorRegen)
            return config.MaxArmor;

        if (config.ArmorRegenRate <= 0f)
            return anchor;

        double elapsed = Math.Max(0d, now - state.ArmorRegenResumeTime);
        return Mathf.Min(config.MaxArmor, anchor + (float)(elapsed * config.ArmorRegenRate));
    }

    public static float EvaluateBleedOutRemaining(in PlayerVitalsState state, double now)
    {
        if (state.LifeState != PlayerLifeState.Downed || !double.IsFinite(state.BleedOutEndTime))
            return 0f;

        return Mathf.Max(0f, (float)(state.BleedOutEndTime - now));
    }

    public static PlayerVitalsSnapshot CaptureSnapshot(
        in PlayerVitalsState state,
        double now,
        in PlayerHealthConfig config)
    {
        float liveArmor = EvaluateArmorAtTime(state, now, config);
        bool needsRegen = state.LifeState == PlayerLifeState.Alive && config.MaxArmor > 0f && liveArmor < config.MaxArmor - 0.001f;
        bool hasResumeTime = double.IsFinite(state.ArmorRegenResumeTime);
        float delayRemaining = needsRegen && hasResumeTime
            ? Mathf.Max(0f, (float)(state.ArmorRegenResumeTime - now))
            : 0f;
        bool isRegenerating = needsRegen && hasResumeTime && now >= state.ArmorRegenResumeTime &&
                              (config.InstantFullArmorRegen || config.ArmorRegenRate > 0f);
        float bleedOutRemaining = EvaluateBleedOutRemaining(state, now);

        return new PlayerVitalsSnapshot(
            state.Health,
            config.MaxHealth,
            liveArmor,
            config.MaxArmor,
            state.DownsRemaining,
            config.MaxDowns,
            state.LifeState,
            isRegenerating,
            delayRemaining,
            bleedOutRemaining,
            config.BleedOutDuration,
            state.Invulnerable);
    }

    public static DamageResult ApplyDamage(
        ref PlayerVitalsState state,
        in DamagePayload payload,
        double now,
        in PlayerHealthConfig config,
        PlayerID? victimId,
        bool friendlyFireEnabled,
        bool teamWipedIfDowned,
        out bool armorBroken,
        out PlayerLifeState previousLifeState)
    {
        armorBroken = false;
        previousLifeState = state.LifeState;

        if (state.LifeState != PlayerLifeState.Alive || state.Invulnerable ||
            !float.IsFinite(payload.Amount) || payload.Amount <= 0f)
            return default;

        if (IsFriendlyFireBlocked(payload.AttackerId, victimId, friendlyFireEnabled))
            return default;

        float liveArmor = EvaluateArmorAtTime(state, now, config);
        float armorDamage = 0f;
        float healthDamage = 0f;
        float newArmor = liveArmor;
        float newHealth = state.Health;

        if (!payload.PiercesArmor && liveArmor > 0f)
        {
            armorDamage = Mathf.Min(liveArmor, payload.Amount);
            newArmor = liveArmor - armorDamage;
            float overflow = payload.Amount - armorDamage;

            if (newArmor <= 0.0001f)
            {
                newArmor = 0f;
                armorBroken = true;
            }

            // Classic Payday armor-gate: breaking remaining armor absorbs overflow instead of chipping health.
            if (overflow > 0f && !config.EnableArmorGate)
            {
                healthDamage = Mathf.Min(newHealth, overflow);
                newHealth -= healthDamage;
            }
        }
        else
        {
            healthDamage = Mathf.Min(newHealth, payload.Amount);
            newHealth -= healthDamage;
        }

        if (newHealth <= 0.0001f)
            newHealth = 0f;

        state.Health = newHealth;

        if (newHealth <= 0f)
        {
            if (state.DownsRemaining > 0 && !teamWipedIfDowned)
            {
                state.DownsRemaining--;
                state.LifeState = PlayerLifeState.Downed;
                state.AnchorArmor = 0f;
                state.ArmorRegenResumeTime = double.PositiveInfinity;
                state.BleedOutEndTime = now + config.BleedOutDuration;
            }
            else
            {
                state.LifeState = PlayerLifeState.Dead;
                state.AnchorArmor = 0f;
                state.ArmorRegenResumeTime = double.PositiveInfinity;
                state.BleedOutEndTime = 0d;
            }
        }
        else
        {
            state.AnchorArmor = newArmor;
            // Any hit resets armor regeneration delay when armor is not full.
            state.ArmorRegenResumeTime = newArmor < config.MaxArmor
                ? now + config.ArmorRegenDelay
                : double.PositiveInfinity;
        }

        return new DamageResult
        {
            Applied = true,
            RawDamage = payload.Amount,
            EffectiveDamage = armorDamage + healthDamage,
            DamageToShield = armorDamage,
            DamageToHealth = healthDamage,
            IsCritical = payload.Location is HitLocation.Head or HitLocation.WeakPoint,
            IsFatal = state.LifeState == PlayerLifeState.Dead,
            Location = payload.Location,
            HitPoint = payload.HitPoint,
            HitNormal = payload.HitNormal,
            AttackerId = payload.AttackerId,
            RemainingHealth = state.Health,
            RemainingShield = state.AnchorArmor
        };
    }

    public static bool ApplyHeal(ref PlayerVitalsState state, float amount, in PlayerHealthConfig config)
    {
        if (state.LifeState != PlayerLifeState.Alive || !float.IsFinite(amount) || amount <= 0f ||
            state.Health >= config.MaxHealth)
            return false;

        state.Health = Mathf.Min(config.MaxHealth, state.Health + amount);
        return true;
    }

    public static bool ApplyRestoreArmor(ref PlayerVitalsState state, float amount, double now, in PlayerHealthConfig config)
    {
        if (state.LifeState != PlayerLifeState.Alive || config.MaxArmor <= 0f ||
            !float.IsFinite(amount) || amount <= 0f)
            return false;

        float liveArmor = EvaluateArmorAtTime(state, now, config);
        if (liveArmor >= config.MaxArmor)
            return false;

        float nextArmor = Mathf.Min(config.MaxArmor, liveArmor + amount);
        state.AnchorArmor = nextArmor;
        state.ArmorRegenResumeTime = nextArmor >= config.MaxArmor
            ? double.PositiveInfinity
            : Math.Max(now, double.IsFinite(state.ArmorRegenResumeTime) ? state.ArmorRegenResumeTime : now + config.ArmorRegenDelay);
        return true;
    }

    public static bool ApplyRevive(
        ref PlayerVitalsState state,
        double now,
        in PlayerHealthConfig config,
        float? healthFractionOverride = null)
    {
        if (state.LifeState == PlayerLifeState.Alive)
            return false;

        float fraction = healthFractionOverride ?? config.ReviveHealthFraction;
        if (!float.IsFinite(fraction) || fraction <= 0f)
            return false;

        state.LifeState = PlayerLifeState.Alive;
        state.Health = Mathf.Clamp(config.MaxHealth * Mathf.Clamp01(fraction), 1f, config.MaxHealth);
        state.BleedOutEndTime = 0d;

        if (config.RestoreArmorOnRevive)
        {
            state.AnchorArmor = config.MaxArmor;
            state.ArmorRegenResumeTime = double.PositiveInfinity;
        }
        else
        {
            state.AnchorArmor = 0f;
            state.ArmorRegenResumeTime = now + config.ArmorRegenDelay;
        }

        return true;
    }

    public static bool CheckBleedOutExpired(ref PlayerVitalsState state, double now)
    {
        if (state.LifeState != PlayerLifeState.Downed || !double.IsFinite(state.BleedOutEndTime))
            return false;

        if (now < state.BleedOutEndTime)
            return false;

        state.LifeState = PlayerLifeState.Dead;
        state.Health = 0f;
        state.AnchorArmor = 0f;
        state.ArmorRegenResumeTime = double.PositiveInfinity;
        state.BleedOutEndTime = 0d;
        return true;
    }
}
}
