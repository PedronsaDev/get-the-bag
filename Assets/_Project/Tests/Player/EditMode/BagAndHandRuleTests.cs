using NUnit.Framework;
using Project.Core.UI;
using Project.Definitions.Weapons;
using Project.Player.Combat;
using Project.Player.Loot;

namespace Project.Player.Tests
{
public class BagAndHandRuleTests
{
    private sealed class StubBlocker : IInputBlocker
    {
        public string BlockerId { get; set; }
        public bool BlocksMovement => true;
        public bool BlocksLook => true;
        public bool BlocksActions => true;
        public bool UnlocksCursor => true;
        public bool ClosesOnCancel { get; set; }
        public bool ClosesOnInventoryToggle => false;
        public bool Closed { get; private set; }

        public void Close()
        {
            Closed = true;
            UIBlockerSystem.Unregister(this);
        }
    }

    [TearDown]
    public void TearDown()
    {
        UIBlockerSystem.ClearAll();
    }

    [Test]
    public void AllowsWeaponWithHandBag_OnlyAllowsPistols()
    {
        Assert.That(PlayerWeaponController.AllowsWeaponWithHandBag(WeaponCategory.Pistol), Is.True);
        Assert.That(PlayerWeaponController.AllowsWeaponWithHandBag(WeaponCategory.Rifle), Is.False);
        Assert.That(PlayerWeaponController.AllowsWeaponWithHandBag(WeaponCategory.Shotgun), Is.False);
        Assert.That(PlayerWeaponController.AllowsWeaponWithHandBag(WeaponCategory.Sniper), Is.False);
        Assert.That(PlayerWeaponController.AllowsWeaponWithHandBag(WeaponCategory.Melee), Is.False);
    }

    [Test]
    public void ComputeThrowSpeed_ScalesWithThrownBagWeightAndCharge()
    {
        float lightFullCharge = PlayerDuffleBagController.ComputeThrowSpeed(1f, 4f, 10f, thrownBagEncumbrance: 0f);
        float heavyFullCharge = PlayerDuffleBagController.ComputeThrowSpeed(1f, 4f, 10f, thrownBagEncumbrance: 1f);
        float lightMinCharge = PlayerDuffleBagController.ComputeThrowSpeed(0f, 4f, 10f, thrownBagEncumbrance: 0f);

        Assert.That(lightFullCharge, Is.EqualTo(10f).Within(0.001f));
        Assert.That(heavyFullCharge, Is.EqualTo(6.5f).Within(0.001f));
        Assert.That(lightMinCharge, Is.EqualTo(4f).Within(0.001f));
        Assert.That(lightFullCharge, Is.GreaterThan(heavyFullCharge));
    }

    [Test]
    public void EscOrdering_CancelableBlockerClosesWithoutTriggeringPauseReopen()
    {
        var routeModal = new StubBlocker { BlockerId = "RouteSelection", ClosesOnCancel = true };
        UIBlockerSystem.Register(routeModal);

        bool closed = UIBlockerSystem.TryCloseTopBlocker();
        Assert.That(closed, Is.True);
        Assert.That(routeModal.Closed, Is.True);
        Assert.That(UIBlockerSystem.HasActiveBlocker, Is.False);
    }

    [Test]
    public void EscOrdering_NonCancelableBlockerStaysActiveAndBlocksCancelAction()
    {
        var introBlocker = new StubBlocker { BlockerId = "IntroScreen", ClosesOnCancel = false };
        UIBlockerSystem.Register(introBlocker);

        bool closed = UIBlockerSystem.TryCloseTopBlocker();
        Assert.That(closed, Is.False);
        Assert.That(introBlocker.Closed, Is.False);
        Assert.That(UIBlockerSystem.HasActiveBlocker, Is.True);
    }
}
}
