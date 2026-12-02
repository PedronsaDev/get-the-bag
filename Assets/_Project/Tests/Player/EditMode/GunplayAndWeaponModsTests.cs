using System;
using System.Collections.Generic;
using NUnit.Framework;
using Project.Combat;
using Project.Combat.Core;
using Project.Combat.Weapons;
using Project.Definitions.Weapons;
using Project.Player.FPSCamera;
using Project.Player.Locomotion;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
public sealed class GunplayAndWeaponModsTests
{
    private readonly List<UnityEngine.Object> _created = new();

    [TearDown]
    public void TearDown()
    {
        for (int i = _created.Count - 1; i >= 0; i--)
        {
            if (_created[i])
                UnityEngine.Object.DestroyImmediate(_created[i]);
        }
        _created.Clear();
    }

    private sealed class RecordingDamageable : MonoBehaviour, IDamageable
    {
        public int Hits;
        public DamagePayload LastPayload;

        public DamageResult TakeDamage(DamagePayload payload)
        {
            Hits++;
            LastPayload = payload;
            return new DamageResult { Applied = true, RawDamage = payload.Amount, EffectiveDamage = payload.Amount, Location = payload.Location };
        }
    }

    private WeaponDefinition CreateTestWeapon(string id = "weap_test", WeaponCategory category = WeaponCategory.Pistol,
        int damage = 28, int magSize = 15, float noiseRadius = 35f, params WeaponAttachmentDefinition[] compatible)
    {
        var weapon = ScriptableObject.CreateInstance<WeaponDefinition>();
        _created.Add(weapon);

        var so = new SerializedObject(weapon);
        so.FindProperty("_id").stringValue = id;
        so.FindProperty("_name").stringValue = id;
        so.FindProperty("_category").enumValueIndex = (int)category;
        so.FindProperty("_baseDamage").intValue = damage;
        so.FindProperty("_baseMagazineSize").intValue = magSize;
        so.FindProperty("_baseReloadDuration").floatValue = 1.5f;
        so.FindProperty("_baseFireRate").intValue = 450;
        so.FindProperty("_baseRange").floatValue = 100f;
        so.FindProperty("_baseNoiseRadius").floatValue = noiseRadius;
        so.FindProperty("_autoMatchByCategory").boolValue = true;

        var compatProp = so.FindProperty("_compatibleAttachments");
        compatProp.arraySize = compatible.Length;
        for (int i = 0; i < compatible.Length; i++)
            compatProp.GetArrayElementAtIndex(i).objectReferenceValue = compatible[i];

        so.ApplyModifiedPropertiesWithoutUndo();
        return weapon;
    }

    private WeaponAttachmentDefinition CreateTestMod(
        string id,
        WeaponAttachmentSlot slot,
        WeaponCategoryMask categories = WeaponCategoryMask.All,
        float dmgPct = 0f,
        float magAdd = 0f,
        float spreadMult = 1f,
        float recoilMult = 1f,
        float adsSpeedMult = 1f,
        float noiseMult = 1f,
        bool suppressed = false,
        bool suppressFlash = false)
    {
        var mod = ScriptableObject.CreateInstance<WeaponAttachmentDefinition>();
        _created.Add(mod);

        var so = new SerializedObject(mod);
        so.FindProperty("_id").stringValue = id;
        so.FindProperty("_displayName").stringValue = id;
        so.FindProperty("_slot").enumValueIndex = (int)slot;
        so.FindProperty("_compatibleCategories").intValue = (int)categories;
        so.FindProperty("_damage").FindPropertyRelative("_percent").floatValue = dmgPct;
        so.FindProperty("_magazineSize").FindPropertyRelative("_add").floatValue = magAdd;
        so.FindProperty("_spreadMultiplier").floatValue = spreadMult;
        so.FindProperty("_recoilMultiplier").floatValue = recoilMult;
        so.FindProperty("_adsSpeedMultiplier").floatValue = adsSpeedMult;
        so.FindProperty("_noiseRadiusMultiplier").floatValue = noiseMult;
        so.FindProperty("_isSuppressed").boolValue = suppressed;
        so.FindProperty("_suppressMuzzleFlash").boolValue = suppressFlash;
        so.ApplyModifiedPropertiesWithoutUndo();
        return mod;
    }

    [Test]
    public void SpreadSolver_BloomsOnRapidFire_HoldsDuringDelay_ThenRecovers()
    {
        var profile = new WeaponSpreadProfile
        {
            HipBaseSpread = 1.2f,
            AdsBaseSpread = 0.25f,
            MaxSpread = 6.0f,
            SpreadPerShot = 1.2f,
            SpreadRecoveryDelay = 0.16f,
            SpreadRecoveryRate = 18.0f,
            MoveSpreadPenalty = 0.8f,
            SprintSpreadPenalty = 1.5f,
            AirborneSpreadPenalty = 2.5f,
            CrouchSpreadMultiplier = 0.75f,
            HandBagSpreadPenalty = 1.5f
        };

        var solver = new WeaponSpreadSolver();
        var hipStanding = new SpreadContext(0f, false, false, false, false, false);

        Assert.AreEqual(1.2f, solver.EvaluateSpread(in profile, in hipStanding), 0.001f);

        // 4 rapid shots reach MaxSpread (1.2 + 4 * 1.2 = 6.0)
        for (int i = 0; i < 4; i++)
            solver.AddShotBloom(in profile, 0f);

        Assert.AreEqual(6.0f, solver.EvaluateSpread(in profile, in hipStanding), 0.001f);

        // During the 0.16s recovery cooldown, bloom must not decay.
        solver.Tick(in profile, 0.10f);
        Assert.AreEqual(6.0f, solver.EvaluateSpread(in profile, in hipStanding), 0.001f);

        // Once cooldown passes, bloom recovers smoothly back to HipBaseSpread.
        solver.Tick(in profile, 0.10f);
        Assert.Less(solver.EvaluateSpread(in profile, in hipStanding), 6.0f);

        solver.Tick(in profile, 1.0f);
        Assert.AreEqual(1.2f, solver.EvaluateSpread(in profile, in hipStanding), 0.001f);
    }

    [Test]
    public void SpreadSolver_AppliesStanceAdsAndHandBagModifiers()
    {
        var profile = WeaponSpreadProfile.Default;
        var solver = new WeaponSpreadSolver();

        float hip = solver.EvaluateSpread(in profile, new SpreadContext(0f, false, false, false, false, false));
        float ads = solver.EvaluateSpread(in profile, new SpreadContext(1f, false, false, false, false, false));
        float crouch = solver.EvaluateSpread(in profile, new SpreadContext(0f, false, false, false, true, false));
        float sprint = solver.EvaluateSpread(in profile, new SpreadContext(0f, true, true, false, false, false));
        float airborne = solver.EvaluateSpread(in profile, new SpreadContext(0f, true, false, true, false, false));
        float handBag = solver.EvaluateSpread(in profile, new SpreadContext(0f, false, false, false, false, true));

        Assert.Less(ads, hip);
        Assert.Less(crouch, hip);
        Assert.AreEqual(hip + profile.SprintSpreadPenalty, sprint, 0.001f);
        Assert.AreEqual(hip + profile.AirborneSpreadPenalty, airborne, 0.001f);
        Assert.AreEqual(hip + profile.HandBagSpreadPenalty, handBag, 0.001f);
    }

    [Test]
    public void CameraRecoilSolver_ClampsMaxClimb_PaysOffDebtOnCounterPull_AndRecoversSmoothly()
    {
        var profile = new WeaponRecoilProfile
        {
            VerticalKick = 1.0f,
            HorizontalKickMin = -0.3f,
            HorizontalKickMax = 0.3f,
            MaxVerticalClimb = 4.0f,
            AdsRecoilMultiplier = 0.5f,
            RecoveryDelay = 0.05f,
            RecoverySpeed = 7.0f,
            KickSnappiness = 28.0f
        };

        var solver = new CameraRecoilSolver();

        // Rapid spam climbs smoothly toward MaxVerticalClimb and never exceeds it.
        for (int i = 0; i < 12; i++)
            solver.ApplyShot(in profile, 0f, 1f, i % 2 == 0 ? 0f : 1f);

        Assert.LessOrEqual(solver.TargetPitchOffset, 4.001f);

        // Step kick-up before recovery delay finishes.
        for (int i = 0; i < 4; i++)
            solver.Step(0.01f);

        float peakPitch = solver.PitchOffset;
        Assert.Greater(peakPitch, 1.5f);
        Assert.LessOrEqual(peakPitch, 4.05f);

        // Pulling mouse down absorbs active recoil 1:1 without over-consuming beyond offset.
        float halfPull = peakPitch * 0.5f;
        float unconsumed = solver.CounteractWithLookDelta(-halfPull);
        Assert.AreEqual(0f, unconsumed, 0.001f);
        Assert.AreEqual(peakPitch - halfPull, solver.PitchOffset, 0.01f);

        // Pulling down MORE than current recoil returns only the leftover delta for base aim.
        float currentBeforeOverPull = solver.PitchOffset;
        float extraLook = solver.CounteractWithLookDelta(-(currentBeforeOverPull + 1.25f));
        Assert.AreEqual(-1.25f, extraLook, 0.001f);
        Assert.AreEqual(0f, solver.PitchOffset, 0.001f);

        // Fire a single semi-auto shot and verify smooth return to zero with zero negative overshoot.
        solver.ApplyShot(in profile, 0f, 1f, 0.5f);
        for (int i = 0; i < 120; i++)
        {
            solver.Step(0.016f);
            Assert.GreaterOrEqual(solver.PitchOffset, 0f, "Critically damped return must never dip below zero.");
        }

        Assert.AreEqual(0f, solver.PitchOffset, 0.005f);
        Assert.AreEqual(0f, solver.YawOffset, 0.005f);
    }

    [Test]
    public void PlayerStanceOrigin_MatchesExpectedHeightsAndPriority()
    {
        Assert.AreEqual(PlayerStance.Downed, PlayerStanceOrigin.ResolveStance(true, true, true));
        Assert.AreEqual(PlayerStance.Sliding, PlayerStanceOrigin.ResolveStance(false, true, true));
        Assert.AreEqual(PlayerStance.Crouching, PlayerStanceOrigin.ResolveStance(false, false, true));
        Assert.AreEqual(PlayerStance.Standing, PlayerStanceOrigin.ResolveStance(false, false, false));

        var go = new GameObject("StanceOriginDummy");
        _created.Add(go);
        go.transform.position = new Vector3(2f, 10f, -3f);

        Assert.AreEqual(11.75f, PlayerStanceOrigin.GetEyePosition(go.transform, PlayerStance.Standing).y, 0.001f);
        Assert.AreEqual(11.10f, PlayerStanceOrigin.GetEyePosition(go.transform, PlayerStance.Crouching).y, 0.001f);
        Assert.AreEqual(10.80f, PlayerStanceOrigin.GetEyePosition(go.transform, PlayerStance.Sliding).y, 0.001f);
        Assert.AreEqual(10.50f, PlayerStanceOrigin.GetEyePosition(go.transform, PlayerStance.Downed).y, 0.001f);
    }

    [Test]
    public void HitscanUtility_SkipsShooter_IgnoresNonDamageableTrigger_AppliesHeadshotHitbox()
    {
        // Shooter root with own collider directly in front of ray origin.
        var shooter = new GameObject("ShooterRoot");
        _created.Add(shooter);
        shooter.transform.position = new Vector3(0f, 500f, 0f);
        var selfCollider = shooter.AddComponent<BoxCollider>();
        selfCollider.size = Vector3.one;

        // Trigger volume without IDamageable between shooter and target (must be ignored).
        var volume = new GameObject("TriggerVolume");
        _created.Add(volume);
        volume.transform.position = new Vector3(0f, 500f, 3f);
        var volCol = volume.AddComponent<BoxCollider>();
        volCol.isTrigger = true;
        volCol.size = Vector3.one;

        // Target with RecordingDamageable on root and a trigger Head Hitbox (2.0x multiplier) on child.
        var targetRoot = new GameObject("TargetRoot");
        _created.Add(targetRoot);
        targetRoot.transform.position = new Vector3(0f, 500f, 6f);
        var receiver = targetRoot.AddComponent<RecordingDamageable>();

        var head = new GameObject("HeadHitbox");
        head.transform.SetParent(targetRoot.transform, false);
        var headCol = head.AddComponent<SphereCollider>();
        headCol.isTrigger = true;
        headCol.radius = 0.6f;
        var hitbox = head.AddComponent<Hitbox>();
        var hbSo = new SerializedObject(hitbox);
        hbSo.FindProperty("_location").enumValueIndex = (int)HitLocation.Head;
        hbSo.FindProperty("_damageMultiplier").floatValue = 2.0f;
        hbSo.ApplyModifiedPropertiesWithoutUndo();

        Physics.SyncTransforms();

        HitscanResult res = HitscanUtility.FireRay(
            origin: new Vector3(0f, 500f, 0f),
            direction: Vector3.forward,
            maxRange: 20f,
            hitMask: ~0,
            damage: 25f,
            shooterRoot: shooter.transform);

        Assert.IsTrue(res.Hit);
        Assert.AreEqual(headCol, res.Collider);
        Assert.AreEqual(1, receiver.Hits);
        Assert.AreEqual(HitLocation.Head, receiver.LastPayload.Location);
        Assert.AreEqual(50f, receiver.LastPayload.Amount, 0.001f);
    }

    [Test]
    public void HitscanUtility_ApplyConeSpread_WorksEvenWhenAimingStraightUp()
    {
        Vector3 spreadDir = HitscanUtility.ApplyConeSpread(Vector3.up, 10f, 1f, 0f);
        float angle = Vector3.Angle(Vector3.up, spreadDir);
        Assert.AreEqual(10f, angle, 0.05f);
        Assert.AreEqual(1f, spreadDir.magnitude, 0.001f);
    }

    [Test]
    public void WeaponStatResolver_AppliesSilencerMod_RejectsDuplicateSlot_AndMatchesPreviewParity()
    {
        var extMag = CreateTestMod("mod_ext_mag", WeaponAttachmentSlot.Magazine, magAdd: 12f);
        var silencer = CreateTestMod("mod_silencer", WeaponAttachmentSlot.Muzzle, dmgPct: -0.10f,
            spreadMult: 0.9f, recoilMult: 0.85f, adsSpeedMult: 0.95f, noiseMult: 0.23f, suppressed: true, suppressFlash: true);
        var brake = CreateTestMod("mod_brake", WeaponAttachmentSlot.Muzzle, dmgPct: 0.08f, recoilMult: 0.8f);

        var pistol = CreateTestWeapon("weap_pistol_test", WeaponCategory.Pistol, damage: 28, magSize: 15, noiseRadius: 35f,
            extMag, silencer, brake);

        // Resolve by IDs (runtime path) and by direct definitions (editor preview path) must match identically.
        var byIds = WeaponStatResolver.Resolve(pistol, new[] { "mod_silencer", "mod_ext_mag" }, out var canonicalIds);
        var byDefs = WeaponStatResolver.Resolve(pistol, new[] { silencer, extMag }, out var defIds);

        Assert.AreEqual(canonicalIds, defIds);
        Assert.AreEqual(byIds.Damage, byDefs.Damage);
        Assert.AreEqual(byIds.MagazineSize, byDefs.MagazineSize);
        Assert.AreEqual(byIds.NoiseRadius, byDefs.NoiseRadius, 0.001f);
        Assert.AreEqual(byIds.IsSuppressed, byDefs.IsSuppressed);

        Assert.AreEqual(25, byIds.Damage); // Round(28 * 0.9) = 25
        Assert.AreEqual(27, byIds.MagazineSize); // 15 + 12
        Assert.AreEqual(35f * 0.23f, byIds.NoiseRadius, 0.05f);
        Assert.IsTrue(byIds.IsSuppressed);
        Assert.IsTrue(byIds.SuppressMuzzleFlash);
        Assert.AreEqual(0.9f, byIds.SpreadMultiplier, 0.001f);
        Assert.AreEqual(0.85f, byIds.RecoilMultiplier, 0.001f);
        Assert.AreEqual(0.95f, byIds.AdsSpeedMultiplier, 0.001f);

        // Slot conflict: strict mode throws when two Muzzle mods are requested.
        Assert.Throws<ArgumentException>(() =>
            WeaponStatResolver.Resolve(pistol, new[] { "mod_silencer", "mod_brake" }, out _, strictValidation: true));

        // Non-strict mode keeps first Muzzle mod and ignores second.
        var nonStrict = WeaponStatResolver.Resolve(pistol, new[] { silencer, brake }, out var keptIds, strictValidation: false);
        Assert.AreEqual(1, keptIds.Length);
        Assert.AreEqual("mod_silencer", keptIds[0]);
        Assert.IsTrue(nonStrict.IsSuppressed);
    }
}
}
