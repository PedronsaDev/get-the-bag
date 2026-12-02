using System;
using System.Text;
using PedronsaDev.Console;
using Project.Combat;
using Project.Combat.Core;
using Project.Core.Player;
using Project.Core.Raid;
using Project.Player.Health;
using UnityEngine;
using Console = PedronsaDev.Console.Console;

namespace Project.Player.Commands
{
[CommandGroup("Combat & Health")]
public static class HealthCommands
{
    [Command("hp_friendly_fire", "Gets or sets server friendly fire mode. Usage: hp_friendly_fire [true/false]")]
    public static void ToggleFriendlyFire(string state = "")
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            Console.Log($"[Combat & Health] Friendly Fire is currently {(MatchRules.FriendlyFireEnabled ? "ON" : "OFF")}.");
            return;
        }

        bool enabled;
        if (bool.TryParse(state, out bool parsed))
            enabled = parsed;
        else if (state.Equals("on", StringComparison.OrdinalIgnoreCase) || state == "1")
            enabled = true;
        else if (state.Equals("off", StringComparison.OrdinalIgnoreCase) || state == "0")
            enabled = false;
        else
        {
            Console.LogWarning("[Combat & Health] Usage: hp_friendly_fire [true|false|on|off]");
            return;
        }

        MatchRules.SetFriendlyFire(enabled);
        Console.Log($"[Combat & Health] Friendly Fire set to {(enabled ? "ON" : "OFF")}.");
    }

    [Command("hp_status", "Displays Payday vitals (armor, health, downs, life state, bleedout) for a player. Usage: hp_status [playerId]")]
    public static void HealthStatus(int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health, requireServer: false))
            return;

        StringBuilder sb = new();
        sb.AppendLine("=== PLAYER HEALTH & VITALS ===");
        sb.AppendLine($"Target: {player.gameObject.name} (PlayerID: {(player.TryGetComponent<PlayerIdentifier>(out var id) && id.PlayerID.HasValue ? id.PlayerID.Value.ToString() : "N/A")})");
        sb.AppendLine($"Friendly Fire: {(MatchRules.FriendlyFireEnabled ? "ON" : "OFF")}");

        if (health)
        {
            var s = health.GetSnapshot();
            sb.AppendLine($"LifeState: {s.LifeState} | Downs: {s.DownsRemaining}/{s.MaxDowns} | Invulnerable: {s.Invulnerable}");
            sb.AppendLine($"Health: {s.Health:F1} / {s.MaxHealth:F1} ({s.HealthNormalized * 100f:F0}%)");
            sb.AppendLine($"Armor: {s.Armor:F1} / {s.MaxArmor:F1} (Regen: {s.IsArmorRegenerating}, Delay: {s.ArmorRegenDelayRemaining:F1}s)");
            if (s.IsDowned)
                sb.AppendLine($"Bleedout Remaining: {s.BleedOutRemaining:F1}s / {s.BleedOutDuration:F1}s");
        }
        else
        {
            sb.AppendLine("PlayerHealthSystem: None");
        }

        if (player.LocomotionController)
        {
            var loco = player.LocomotionController;
            sb.AppendLine($"Locomotion Phase: {loco.State.Phase} | IsDowned: {loco.IsDowned}");
        }

        Console.Log(sb.ToString());
    }

    [Command("hp_damage", "Deals damage to the player (absorbed by armor first). Usage: hp_damage <amount> [playerId]")]
    public static void Damage(float amount = 25f, int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        if (!health.IsAlive)
        {
            Console.LogWarning($"[Combat & Health] {player.gameObject.name} is {health.LifeState}. Use 'hp_revive' first.");
            return;
        }

        var result = health.TakeDamage(new DamagePayload(
            amount: amount,
            location: HitLocation.Core,
            hitPoint: player.transform.position + Vector3.up,
            hitNormal: Vector3.up));

        if (!result.Applied)
        {
            Console.LogWarning($"[Combat & Health] Damage was not applied to {player.gameObject.name} (Invulnerable: {health.Invulnerable}, State: {health.LifeState}).");
            return;
        }

        var s = health.GetSnapshot();
        Console.Log($"[Combat & Health] Dealt {result.EffectiveDamage:F1} damage to {player.gameObject.name} " +
                    $"(Armor: -{result.DamageToShield:F1}, HP: -{result.DamageToHealth:F1}) | " +
                    $"Armor: {s.Armor:F1}/{s.MaxArmor:F1} | HP: {s.Health:F1}/{s.MaxHealth:F1} | State: {s.LifeState} | Downs: {s.DownsRemaining}/{s.MaxDowns}");
    }

    [Command("hp_heal", "Heals the player by specified amount. Usage: hp_heal <amount> [playerId]")]
    public static void Heal(float amount = 50f, int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        health.Heal(amount);
        Console.Log($"[Combat & Health] Healed {player.gameObject.name}. HP: {health.CurrentHealth:F1}/{health.MaxHealth:F1}");
    }

    [Command("hp_heal_full", "Fully restores health, armor, downs, and revives if downed/dead. Usage: hp_heal_full [playerId]")]
    public static void HealFull(int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        if (!health.IsAlive)
            health.ReviveServer(1f, resetDowns: true);

        health.RestoreDowns();
        health.Heal(health.MaxHealth);
        health.RestoreArmor(health.MaxArmor);
        Console.Log($"[Combat & Health] Fully restored vitals for {player.gameObject.name} (HP: {health.MaxHealth:F0}, Armor: {health.MaxArmor:F0}, Downs: {health.MaxDowns}).");
    }

    [Command("hp_down", "Forces the target player into the downed state. Usage: hp_down [playerId]")]
    public static void Down(int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        if (!health.IsAlive)
        {
            Console.LogWarning($"[Combat & Health] {player.gameObject.name} is already {health.LifeState}.");
            return;
        }

        health.DownServer();
        Console.Log($"[Combat & Health] {player.gameObject.name} -> {health.LifeState} (Downs remaining: {health.DownsRemaining}/{health.MaxDowns}).");
    }

    [Command("hp_revive", "Revives a downed or dead player. Usage: hp_revive [playerId]")]
    public static void Revive(int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        if (health.IsAlive)
        {
            Console.LogWarning($"[Combat & Health] {player.gameObject.name} is already alive (HP: {health.CurrentHealth:F1}).");
            return;
        }

        health.ReviveServer();
        Console.Log($"[Combat & Health] Revived {player.gameObject.name} (HP: {health.CurrentHealth:F1}, Armor: {health.CurrentArmor:F1}, Downs: {health.DownsRemaining}/{health.MaxDowns}).");
    }

    [Command("hp_bleedout_set", "Sets remaining bleedout seconds on a downed player. Usage: hp_bleedout_set <seconds> [playerId]")]
    public static void SetBleedout(float seconds = 5f, int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        if (!health.IsDowned)
        {
            Console.LogWarning($"[Combat & Health] {player.gameObject.name} is not downed.");
            return;
        }

        health.SetBleedOutRemainingServer(seconds);
        Console.Log($"[Combat & Health] Set bleedout timer to {seconds:F1}s for {player.gameObject.name}.");
    }

    [Command("hp_god", "Toggles invulnerability on the player. Usage: hp_god [playerId]")]
    public static void ToggleGodMode(int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        bool next = !health.Invulnerable;
        health.SetInvulnerable(next);
        Console.Log($"[Combat & Health] Invulnerability for {player.gameObject.name}: {next}");
    }

    [Command("hp_kill", "Instantly executes true death on the player. Usage: hp_kill [playerId]")]
    public static void Kill(int playerId = -1)
    {
        if (!TryResolveTarget(playerId, out var player, out var health))
            return;

        health.KillServer();
        Console.Log($"[Combat & Health] Executed true death for {player.gameObject.name}.");
    }

    private static bool TryResolveTarget(int playerId, out PlayerFacade player, out PlayerHealthSystem health, bool requireServer = true)
    {
        player = PlayerFacade.Find(playerId);
        health = null;
        if (!player)
        {
            Console.LogError($"[Combat & Health] Could not find player {playerId} (negative ID selects local player).");
            return false;
        }

        health = player.Health;
        if (!health)
        {
            Console.LogError($"[Combat & Health] {player.gameObject.name} has no PlayerHealthSystem.");
            return false;
        }

        if (requireServer && !player.isServer)
        {
            Console.LogWarning("[Combat & Health] Run health-changing commands on the host/server.");
            return false;
        }

        return true;
    }
}
}
