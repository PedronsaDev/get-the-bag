using NUnit.Framework;
using Project.Combat.Weapons;
using Project.Definitions.Items;
using Project.Definitions.Weapons;
using Project.Player.Animation;
using Project.Player.Combat;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
// How the shared action clock (fire, server reloads) shows up on the first-person hands.
public sealed class FirstPersonHandsViewTests
{
    private const string HandsPrefabPath = "Assets/_Project/Prefabs/Player/CHAR_FP_Hands.prefab";
    private const string PistolSetPath = "Assets/_Project/Data/Items/AnimationSets/ANIMSET_Pistol_A.asset";
    private const string PistolDefinitionPath = "Assets/_Project/Data/Weapons/Definitions/Pistols/WEAP_Pistol_A.asset";

    private const float Frame = 1f / 60f;
    private const float ReloadSeconds = 1.6f;

    private GameObject _socket;
    private FirstPersonHandsView _view;
    private HandsActionClock _clock;
    private FirstPersonHands _hands;
    private ItemAnimationSet _pistol;
    private WeaponDefinition _definition;

    [SetUp]
    public void SetUp()
    {
        _socket = new GameObject("ViewmodelSocket");
        _view = new FirstPersonHandsView(Load<FirstPersonHands>(HandsPrefabPath), _socket.transform);
        _clock = new HandsActionClock();
        _hands = _view.Root.GetComponent<FirstPersonHands>();
        _pistol = Load<ItemAnimationSet>(PistolSetPath);
        _definition = Load<WeaponDefinition>(PistolDefinitionPath);
    }

    // The hands are a child of the socket; Destroy is not allowed in Edit Mode.
    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_socket);

    [Test]
    public void PistolDefinitionOptsIntoTheHands()
    {
        Assert.AreSame(_pistol, _definition.FirstPersonAnimation);
    }

    [Test]
    public void HandsStartHiddenUntilAWeaponIsEquipped()
    {
        Assert.IsFalse(_view.Root.activeSelf);
        Assert.IsFalse(_view.IsEquipped);
    }

    [Test]
    public void EquipAttachesTheItemAndExposesItsWeaponInstance()
    {
        var weapon = _view.Equip(_pistol, _definition);

        Assert.IsTrue(_view.Root.activeSelf);
        Assert.IsNotNull(weapon);
        Assert.AreSame(_hands.Arms.Item, weapon.gameObject);
        Assert.AreSame(_definition, weapon.Definition);
        Assert.IsNotNull(weapon.FirePoint, "Tracers start at the item's fire point.");
        Assert.IsTrue(weapon.FirePoint.IsChildOf(weapon.transform));
    }

    [Test]
    public void FirePlaysTheFireMoveAtTheActionSpeed()
    {
        _view.Equip(_pistol, _definition);

        _clock.StartFire(_pistol, Now);
        Tick(magazineEmpty: false);

        Assert.AreEqual(ItemActionNames.Fire, _hands.CurrentMove?.Name);
        Assert.AreEqual(0.8f / 1.8f, _pistol.Find(ItemActionNames.Fire).FirstPersonDuration, 0.001f);
    }

    [Test]
    public void ReloadJoinedMidwayPlaysTheReloadMove()
    {
        _view.Equip(_pistol, _definition);

        _clock.StartReload(7, ReloadVariant.Normal, SecondsAgo(ReloadSeconds * 0.5f), ReloadSeconds);
        Tick(magazineEmpty: false);

        Assert.AreEqual(ItemActionNames.Reload, _hands.CurrentMove?.Name);
    }

    [Test]
    public void EmptyReloadPicksTheEmptyClip()
    {
        _view.Equip(_pistol, _definition);

        _clock.StartReload(7, ReloadVariant.Empty, SecondsAgo(0f), ReloadSeconds);
        Tick(magazineEmpty: true);

        Assert.AreEqual(ItemActionNames.ReloadEmpty, _hands.CurrentMove?.Name);
    }

    [Test]
    public void FireIsIgnoredWhileReloading()
    {
        _view.Equip(_pistol, _definition);
        _clock.StartReload(7, ReloadVariant.Normal, SecondsAgo(0f), ReloadSeconds);

        _clock.StartFire(_pistol, Now);
        Tick(magazineEmpty: false);

        Assert.AreEqual(ItemActionNames.Reload, _hands.CurrentMove?.Name);
    }

    [Test]
    public void AReloadThatAlreadyEndedShowsThePose()
    {
        _view.Equip(_pistol, _definition);

        _clock.StartReload(7, ReloadVariant.Normal, SecondsAgo(ReloadSeconds + 1f), ReloadSeconds);
        Tick(magazineEmpty: false);

        Assert.IsNull(_hands.CurrentMove);
    }

    [Test]
    public void StopReloadReturnsToThePose()
    {
        _view.Equip(_pistol, _definition);
        _clock.StartReload(7, ReloadVariant.Normal, SecondsAgo(0f), ReloadSeconds);
        Tick(magazineEmpty: false);

        _clock.StopReload();
        Tick(magazineEmpty: false);

        Assert.IsNull(_hands.CurrentMove);
    }

    [Test]
    public void HolsterWithoutAClipLowersTheHandsOutOfView()
    {
        _view.Equip(_pistol, _definition);
        Assert.IsNull(_pistol.Find(ItemActionNames.Holster), "The pistol has no holster clip yet, so the fallback shows it.");

        _clock.StartServerAction(ItemActionNames.Holster, 4, SecondsAgo(0.125f), 0.25f);
        Tick(magazineEmpty: false);
        Assert.AreEqual(0.5f, _hands.Holstered, 0.05f);

        // A holster that ended a while ago (e.g. the swap is still on its way from the server).
        _clock.StartServerAction(ItemActionNames.Holster, 5, SecondsAgo(1f), 0.25f);
        Tick(magazineEmpty: false);
        Assert.AreEqual(1f, _hands.Holstered, 0.001f, "Stays put away until the swap arrives.");
        Assert.Less(_view.Root.transform.localPosition.y, -0.1f);
    }

    [Test]
    public void EquipWithoutAClipRaisesTheHandsBackToRest()
    {
        _view.Equip(_pistol, _definition);

        _clock.StartServerAction(ItemActionNames.Equip, 5, SecondsAgo(0f), 0.35f);
        Tick(magazineEmpty: false);
        Assert.AreEqual(1f, _hands.Holstered, 0.05f, "Starts from put away.");

        _clock.StopServerAction();
        Tick(magazineEmpty: false);
        Assert.AreEqual(0f, _hands.Holstered);
        Assert.AreEqual(Vector3.zero, _view.Root.transform.localPosition);
    }

    [Test]
    public void UnequipDetachesTheItemAndHidesTheHands()
    {
        _view.Equip(_pistol, _definition);

        _view.Unequip();

        Assert.IsFalse(_view.IsEquipped);
        Assert.IsNull(_view.Weapon);
        Assert.IsFalse(_hands.Arms.Item);
        Assert.IsFalse(_view.Root.activeSelf);
    }

    private void Tick(bool magazineEmpty) =>
        _view.Tick(_clock.BuildPose(_pistol, Now, magazineEmpty, aiming: false, aimSpeed: 1f), Frame);

    private static double Now => Time.unscaledTimeAsDouble;
    private static double SecondsAgo(float seconds) => Now - seconds;

    private static T Load<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.IsNotNull(asset, path);
        return asset;
    }
}
}
