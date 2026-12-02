using NUnit.Framework;
using Project.Combat.Weapons;
using Project.Definitions.Items;
using Project.Definitions.Weapons;
using Project.Player.Animation;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
// The server-timed swap (holster, then equip) and how the hands clock plays it.
public sealed class WeaponSwapTests
{
    private const string PistolSetPath = "Assets/_Project/Data/Items/AnimationSets/ANIMSET_Pistol_A.asset";
    private const string PistolDefinitionPath = "Assets/_Project/Data/Weapons/Definitions/Pistols/WEAP_Pistol_A.asset";

    private const WeaponSlot Main = WeaponSlot.Main;
    private const WeaponSlot Secondary = WeaponSlot.Secondary;
    private const WeaponSlot None = WeaponSlot.None;

    [TestCase(WeaponActionState.Idle, Main, None, Secondary, WeaponSwap.Decision.StartHolster)]
    [TestCase(WeaponActionState.Idle, Main, None, Main, WeaponSwap.Decision.Ignore)]
    [TestCase(WeaponActionState.Reloading, Main, None, Secondary, WeaponSwap.Decision.StartHolster)]
    [TestCase(WeaponActionState.Equipping, Secondary, None, Main, WeaponSwap.Decision.StartHolster)]
    [TestCase(WeaponActionState.Equipping, Secondary, None, Secondary, WeaponSwap.Decision.Ignore)]
    [TestCase(WeaponActionState.Holstering, Main, Secondary, Secondary, WeaponSwap.Decision.Ignore)]
    [TestCase(WeaponActionState.Holstering, Main, Secondary, Main, WeaponSwap.Decision.RaiseActive)]
    public void RequestDecision(WeaponActionState action, WeaponSlot active, WeaponSlot pending, WeaponSlot requested,
        WeaponSwap.Decision expected)
    {
        Assert.AreEqual(expected, WeaponSwap.OnRequest(action, active, pending, requested));
    }

    [Test]
    public void WeaponsHaveDefaultSwapTimes()
    {
        var pistol = Load<WeaponDefinition>(PistolDefinitionPath);

        Assert.AreEqual(0.25f, pistol.HolsterDuration, 0.001f);
        Assert.AreEqual(0.35f, pistol.EquipDuration, 0.001f);
    }

    [TestCase(WeaponActionState.Idle, ReloadVariant.Normal, null)]
    [TestCase(WeaponActionState.Reloading, ReloadVariant.Empty, ItemActionNames.ReloadEmpty)]
    [TestCase(WeaponActionState.Holstering, ReloadVariant.Normal, ItemActionNames.Holster)]
    [TestCase(WeaponActionState.Equipping, ReloadVariant.Normal, ItemActionNames.Equip)]
    public void ReplicatedActionNames(WeaponActionState action, ReloadVariant variant, string expected)
    {
        Assert.AreEqual(expected, HandsActionClock.NameFor(action, variant));
    }

    [Test]
    public void AFinishedHolsterHoldsUntilTheSwapArrives()
    {
        var pistol = Load<ItemAnimationSet>(PistolSetPath);
        var clock = new HandsActionClock();

        clock.StartServerAction(ItemActionNames.Holster, 4, 10.0, 0.25f);
        var pose = clock.BuildPose(pistol, 11.0, false, false, 1f);

        Assert.AreEqual(ItemActionNames.Holster, pose.ActionName);
        Assert.AreEqual(1f, pose.ActionProgress);
    }

    [Test]
    public void AFinishedEquipEnds()
    {
        var pistol = Load<ItemAnimationSet>(PistolSetPath);
        var clock = new HandsActionClock();

        clock.StartServerAction(ItemActionNames.Equip, 5, 10.0, 0.35f);

        Assert.IsNull(clock.BuildPose(pistol, 11.0, false, false, 1f).ActionName);
    }

    [Test]
    public void FireCannotInterruptASwap()
    {
        var pistol = Load<ItemAnimationSet>(PistolSetPath);
        var clock = new HandsActionClock();
        clock.StartServerAction(ItemActionNames.Equip, 5, 10.0, 0.35f);

        clock.StartFire(pistol, 10.1);

        Assert.AreEqual(ItemActionNames.Equip, clock.ActionName);
    }

    [Test]
    public void ANewServerActionReplacesTheOldOneButARepeatDoesNot()
    {
        var pistol = Load<ItemAnimationSet>(PistolSetPath);
        var clock = new HandsActionClock();
        clock.StartServerAction(ItemActionNames.Holster, 4, 10.0, 0.25f);
        var first = clock.BuildPose(pistol, 10.1, false, false, 1f).ActionSequence;

        clock.StartServerAction(ItemActionNames.Holster, 4, 10.05, 0.25f);
        Assert.AreEqual(first, clock.BuildPose(pistol, 10.1, false, false, 1f).ActionSequence, "Same server action, no restart.");

        clock.StartServerAction(ItemActionNames.Equip, 5, 10.1, 0.35f);
        Assert.AreEqual(ItemActionNames.Equip, clock.ActionName);
    }

    private static T Load<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.IsNotNull(asset, path);
        return asset;
    }
}
}
