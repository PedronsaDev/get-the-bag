using NUnit.Framework;
using Project.Combat.Core;
using Project.Core.Raid;
using Project.Player.Health;
using PurrNet;

namespace Project.Player.Tests
{
public class PlayerHealthSystemTests
{
    private static PlayerHealthConfig DefaultConfig(
        bool armorGate = true,
        bool instantFullRegen = false,
        int maxDowns = 3) => new(
        maxHealth: 100f,
        maxArmor: 60f,
        armorRegenDelay: 3.5f,
        armorRegenRate: 30f,
        instantFullArmorRegen: instantFullRegen,
        enableArmorGate: armorGate,
        maxDowns: maxDowns,
        bleedOutDuration: 30f,
        reviveHealthFraction: 0.35f,
        restoreArmorOnRevive: true);

    [TearDown]
    public void TearDown()
    {
        MatchRules.SetFriendlyFire(false);
    }

    [Test]
    public void ArmorAbsorbsDamageFirst_AndArmorGateBlocksOverflowIntoHealth()
    {
        var cfg = DefaultConfig(armorGate: true);
        var state = PlayerVitalsState.CreateFull(cfg);

        // 25 damage -> hits armor only (60 -> 35), health untouched (100)
        var r1 = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(25f), 10d, cfg, null, false, false, out bool broken1, out _);
        Assert.That(r1.Applied, Is.True);
        Assert.That(r1.DamageToShield, Is.EqualTo(25f).Within(0.001f));
        Assert.That(r1.DamageToHealth, Is.EqualTo(0f));
        Assert.That(broken1, Is.False);
        Assert.That(state.AnchorArmor, Is.EqualTo(35f).Within(0.001f));
        Assert.That(state.Health, Is.EqualTo(100f).Within(0.001f));

        // 80 damage while 35 armor remains -> armor gate absorbs all 45 overflow! Health stays 100!
        var r2 = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(80f), 11d, cfg, null, false, false, out bool broken2, out _);
        Assert.That(r2.Applied, Is.True);
        Assert.That(r2.DamageToShield, Is.EqualTo(35f).Within(0.001f));
        Assert.That(r2.DamageToHealth, Is.EqualTo(0f));
        Assert.That(broken2, Is.True);
        Assert.That(state.AnchorArmor, Is.EqualTo(0f));
        Assert.That(state.Health, Is.EqualTo(100f).Within(0.001f));

        // Next hit with 0 armor chips health directly
        var r3 = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(40f), 12d, cfg, null, false, false, out bool broken3, out _);
        Assert.That(r3.DamageToHealth, Is.EqualTo(40f).Within(0.001f));
        Assert.That(broken3, Is.False);
        Assert.That(state.Health, Is.EqualTo(60f).Within(0.001f));
    }

    [Test]
    public void ArmorGateDisabled_OverflowsIntoHealth_AndPiercingBypassesArmor()
    {
        var cfg = DefaultConfig(armorGate: false);
        var state = PlayerVitalsState.CreateFull(cfg);

        // 80 damage with armor gate OFF -> 60 armor + 20 health
        var r1 = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(80f), 5d, cfg, null, false, false, out bool broken, out _);
        Assert.That(broken, Is.True);
        Assert.That(r1.DamageToShield, Is.EqualTo(60f).Within(0.001f));
        Assert.That(r1.DamageToHealth, Is.EqualTo(20f).Within(0.001f));
        Assert.That(state.Health, Is.EqualTo(80f).Within(0.001f));

        // Piercing damage bypasses full armor completely even with armor gate ON
        var gateCfg = DefaultConfig(armorGate: true);
        var state2 = PlayerVitalsState.CreateFull(gateCfg);
        var piercePayload = new DamagePayload(30f, piercesArmor: true);
        var r2 = PlayerVitalsModel.ApplyDamage(ref state2, piercePayload, 5d, gateCfg, null, false, false, out bool broken2, out _);
        Assert.That(broken2, Is.False);
        Assert.That(r2.DamageToShield, Is.EqualTo(0f));
        Assert.That(r2.DamageToHealth, Is.EqualTo(30f).Within(0.001f));
        Assert.That(state2.AnchorArmor, Is.EqualTo(60f).Within(0.001f));
        Assert.That(state2.Health, Is.EqualTo(70f).Within(0.001f));
    }

    [Test]
    public void TimestampArmorRegen_WaitsDelay_RegensLinearlyOrInstantBurst_AndResetsOnHit()
    {
        var cfg = DefaultConfig(instantFullRegen: false); // delay 3.5s, rate 30/s
        var state = PlayerVitalsState.CreateFull(cfg);

        // Take 60 damage at t = 10 -> armor 0, resumeTime = 13.5
        PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(60f), 10d, cfg, null, false, false, out _, out _);
        Assert.That(state.ArmorRegenResumeTime, Is.EqualTo(13.5d).Within(0.0001d));

        // Before delay finishes (t = 12.0): still 0
        Assert.That(PlayerVitalsModel.EvaluateArmorAtTime(state, 12.0d, cfg), Is.EqualTo(0f));
        var snapWaiting = PlayerVitalsModel.CaptureSnapshot(state, 12.0d, cfg);
        Assert.That(snapWaiting.IsArmorRegenerating, Is.False);
        Assert.That(snapWaiting.ArmorRegenDelayRemaining, Is.EqualTo(1.5f).Within(0.001f));

        // 1 second into regen (t = 14.5): 30 armor recovered
        Assert.That(PlayerVitalsModel.EvaluateArmorAtTime(state, 14.5d, cfg), Is.EqualTo(30f).Within(0.001f));
        Assert.That(PlayerVitalsModel.CaptureSnapshot(state, 14.5d, cfg).IsArmorRegenerating, Is.True);

        // Taking a 10-damage hit mid-regen at t = 14.5 deducts from the 30 live armor (-> 20) and resets delay to 18.0!
        PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(10f), 14.5d, cfg, null, false, false, out _, out _);
        Assert.That(state.AnchorArmor, Is.EqualTo(20f).Within(0.001f));
        Assert.That(state.ArmorRegenResumeTime, Is.EqualTo(18.0d).Within(0.0001d));
        Assert.That(PlayerVitalsModel.EvaluateArmorAtTime(state, 17.0d, cfg), Is.EqualTo(20f).Within(0.001f));
        Assert.That(PlayerVitalsModel.EvaluateArmorAtTime(state, 20.0d, cfg), Is.EqualTo(60f).Within(0.001f));

        // Payday 2 instant full-regen mode snaps straight to MaxArmor once delay elapses
        var burstCfg = DefaultConfig(instantFullRegen: true);
        var burstState = PlayerVitalsState.CreateFull(burstCfg);
        PlayerVitalsModel.ApplyDamage(ref burstState, new DamagePayload(60f), 10d, burstCfg, null, false, false, out _, out _);
        Assert.That(PlayerVitalsModel.EvaluateArmorAtTime(burstState, 13.49d, burstCfg), Is.EqualTo(0f));
        Assert.That(PlayerVitalsModel.EvaluateArmorAtTime(burstState, 13.50d, burstCfg), Is.EqualTo(60f));
    }

    [Test]
    public void DownsCounter_RevivePartialHealth_AndZeroDownsLeadsToTrueDeath()
    {
        var cfg = DefaultConfig(armorGate: false, maxDowns: 2);
        var state = PlayerVitalsState.CreateFull(cfg);

        // Down #1 (2 -> 1 remaining)
        PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(200f), 10d, cfg, null, false, false, out _, out _);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Downed));
        Assert.That(state.DownsRemaining, Is.EqualTo(1));
        Assert.That(PlayerVitalsModel.EvaluateBleedOutRemaining(state, 20d), Is.EqualTo(20f).Within(0.001f));

        // Revive -> Alive with 35% HP (35) and restored armor (60)
        Assert.That(PlayerVitalsModel.ApplyRevive(ref state, 20d, cfg), Is.True);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Alive));
        Assert.That(state.Health, Is.EqualTo(35f).Within(0.001f));
        Assert.That(state.AnchorArmor, Is.EqualTo(60f).Within(0.001f));

        // Down #2 (1 -> 0 remaining)
        PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(200f), 25d, cfg, null, false, false, out _, out _);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Downed));
        Assert.That(state.DownsRemaining, Is.EqualTo(0));

        // Revive again -> now on last life (0 downs left)
        Assert.That(PlayerVitalsModel.ApplyRevive(ref state, 30d, cfg), Is.True);

        // Fatal hit with 0 downs remaining -> straight to Dead / Custody!
        var fatal = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(200f), 35d, cfg, null, false, false, out _, out _);
        Assert.That(fatal.IsFatal, Is.True);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Dead));
    }

    [Test]
    public void BleedOutExpiration_AndTeamWipe_TriggerTrueDeath()
    {
        var cfg = DefaultConfig(armorGate: false, maxDowns: 3);
        var state = PlayerVitalsState.CreateFull(cfg);

        PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(200f), 10d, cfg, null, false, false, out _, out _);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Downed));

        Assert.That(PlayerVitalsModel.CheckBleedOutExpired(ref state, 39.9d), Is.False);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Downed));

        Assert.That(PlayerVitalsModel.CheckBleedOutExpired(ref state, 40.0d), Is.True);
        Assert.That(state.LifeState, Is.EqualTo(PlayerLifeState.Dead));

        // Team wipe bypasses Downed even when downs remain
        var state2 = PlayerVitalsState.CreateFull(cfg);
        var wipe = PlayerVitalsModel.ApplyDamage(ref state2, new DamagePayload(200f), 10d, cfg, null, false, teamWipedIfDowned: true, out _, out _);
        Assert.That(wipe.IsFatal, Is.True);
        Assert.That(state2.LifeState, Is.EqualTo(PlayerLifeState.Dead));
    }

    [Test]
    public void FriendlyFireToggle_BlocksTeammateDamageWhenOff_AllowsWhenOn_NeverBlocksAIOrSelf()
    {
        var cfg = DefaultConfig();
        var attacker = new PlayerID(1, false);
        var victim = new PlayerID(2, false);

        // Friendly Fire OFF: teammate shot is blocked
        var state = PlayerVitalsState.CreateFull(cfg);
        var ffOff = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(30f, attackerId: attacker), 5d, cfg, victim, friendlyFireEnabled: false, false, out _, out _);
        Assert.That(ffOff.Applied, Is.False);
        Assert.That(state.AnchorArmor, Is.EqualTo(60f));

        // Friendly Fire ON: teammate shot applies cleanly
        var ffOn = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(30f, attackerId: attacker), 5d, cfg, victim, friendlyFireEnabled: true, false, out _, out _);
        Assert.That(ffOn.Applied, Is.True);
        Assert.That(state.AnchorArmor, Is.EqualTo(30f).Within(0.001f));

        // AI shot (AttackerId == null) always applies even with Friendly Fire OFF
        var aiHit = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(15f, attackerId: null), 6d, cfg, victim, friendlyFireEnabled: false, false, out _, out _);
        Assert.That(aiHit.Applied, Is.True);
        Assert.That(state.AnchorArmor, Is.EqualTo(15f).Within(0.001f));

        // Self-damage (attacker == victim) applies even with Friendly Fire OFF
        var selfHit = PlayerVitalsModel.ApplyDamage(ref state, new DamagePayload(15f, attackerId: victim), 7d, cfg, victim, friendlyFireEnabled: false, false, out _, out _);
        Assert.That(selfHit.Applied, Is.True);
        Assert.That(state.AnchorArmor, Is.EqualTo(0f));
    }
}
}
