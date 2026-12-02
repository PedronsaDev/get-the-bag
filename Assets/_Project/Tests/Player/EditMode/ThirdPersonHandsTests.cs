using NUnit.Framework;
using Project.Combat.Weapons;
using Project.Definitions.Items;
using Project.Definitions.Weapons;
using Project.Player.Animation;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
// The third-person hands on the real player body and world pistol: hold, reload, fire, downed and bag carry.
public sealed class ThirdPersonHandsTests
{
    private const string PlayerPrefabPath = "Assets/_Project/Prefabs/Player/CHAR_PF_Player.prefab";
    private const string WorldPistolPath = "Assets/_Project/Prefabs/Weapons/Pistols/WEAP_PF_Pistol_A.prefab";
    private const string ItemControllerPath = "Assets/_Project/Animations/Characters/Hands/Controllers/Item_World.controller";
    private const string PistolSetPath = "Assets/_Project/Data/Items/AnimationSets/ANIMSET_Pistol_A.asset";
    private const string PresentationPath = "Assets/_Project/Data/Weapons/Visuals/Weapon/WEAPPRES_Pistol_A.asset";

    private const float Frame = 1f / 60f;
    private const float ReloadSeconds = 1.6f;

    private GameObject _player;
    private CharacterRigBinding _rig;
    private Animator _body;
    private WeaponInstance _gun;
    private Animator _gunAnimator;
    private ItemAnimationSet _pistol;
    private HandsActionClock _clock;
    private ThirdPersonHands _hands;

    [SetUp]
    public void SetUp()
    {
        _player = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(PlayerPrefabPath));
        _rig = _player.GetComponentInChildren<CharacterRigBinding>(true);
        _body = _rig.BodyAnimator;
        _gun = Object.Instantiate(Load<GameObject>(WorldPistolPath), _rig.WorldWeaponSocket, false).GetComponent<WeaponInstance>();
        _gunAnimator = _gun.GetComponentInChildren<Animator>(true);
        _pistol = Load<ItemAnimationSet>(PistolSetPath);
        _clock = new HandsActionClock();
        _hands = new ThirdPersonHands(_body, _rig.UpperBodyRig, _rig.SupportHandRig, Load<RuntimeAnimatorController>(ItemControllerPath));
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_player);

    [Test]
    public void PistolSetHasThirdPersonRowsCopiedFromTheOldPresentation()
    {
        var presentation = Load<WeaponPresentationDefinition>(PresentationPath);

        Assert.IsTrue(_pistol.HasThirdPerson);
        Assert.AreSame(presentation.BodyHoldClip, _pistol.Find(ItemActionNames.Idle).ThirdPersonBody);
        Assert.AreSame(presentation.ReloadNormal.BodyClip, _pistol.Find(ItemActionNames.Reload).ThirdPersonBody);
        Assert.AreSame(presentation.ReloadEmpty.WeaponClip, _pistol.Find(ItemActionNames.ReloadEmpty).ThirdPersonItem);
    }

    [Test]
    public void EquipMutesTheOldLayerAndShowsTheHold()
    {
        Assert.IsTrue(_hands.IsValid);
        Equip();

        Assert.AreEqual(1f, LayerWeight(ThirdPersonHands.HandsLayerName));
        Assert.AreEqual(0f, LayerWeight(ThirdPersonHands.LegacyLayerName));
        Assert.AreEqual(_pistol.Find(ItemActionNames.Idle).ThirdPersonBody.name, BodyClip());
        Assert.AreEqual(_pistol.Find(ItemActionNames.Idle).ThirdPersonItem.name, GunClip());
        Assert.IsFalse(_gun.GetComponent<WeaponAnimator>().enabled, "The old item animator would fight the item clips.");
        Assert.AreEqual(1f, _rig.UpperBodyRig.weight, "Aim rig on while holding.");
        Assert.AreEqual(1f, _rig.SupportHandRig.weight, "Left hand on the grip while holding.");
    }

    [Test]
    public void EmptyMagazineHoldsTheGunInItsEmptyPose()
    {
        Equip(magazineEmpty: true);

        Assert.AreEqual(_pistol.Find(ItemActionNames.IdleEmpty).ThirdPersonItem.name, GunClip());
    }

    [Test]
    public void ReloadPlaysTheBodyAndItemClipsAndHandsTheSpineToTheClip()
    {
        Equip();

        _clock.StartReload(3, ReloadVariant.Normal, Now - ReloadSeconds * 0.5f, ReloadSeconds);
        Apply();

        var reload = _pistol.Find(ItemActionNames.Reload);
        Assert.AreSame(reload, _hands.CurrentMove);
        Assert.AreEqual(reload.ThirdPersonBody.name, BodyClip());
        Assert.AreEqual(reload.ThirdPersonItem.name, GunClip());
        Assert.AreEqual(0f, _rig.UpperBodyRig.weight, "The reload clip animates the spine itself.");
        Assert.AreEqual(reload.LeftHandWeightAt(0.5f), _rig.SupportHandRig.weight, 0.02f);
        Assert.AreEqual(0f, _rig.SupportHandRig.weight, 0.02f, "Midway the left hand is off the gun, fetching the magazine.");
    }

    [Test]
    public void EmptyReloadPlaysTheEmptyClips()
    {
        Equip(magazineEmpty: true);

        _clock.StartReload(3, ReloadVariant.Empty, Now, ReloadSeconds);
        Apply(magazineEmpty: true);

        Assert.AreEqual(_pistol.Find(ItemActionNames.ReloadEmpty).ThirdPersonBody.name, BodyClip());
    }

    [Test]
    public void FireHasNoThirdPersonClipSoTheBodyKeepsItsHoldAndAim()
    {
        Equip();

        _clock.StartFire(_pistol, Now);
        Apply();

        Assert.IsNull(_hands.CurrentMove);
        Assert.AreEqual(_pistol.Find(ItemActionNames.Idle).ThirdPersonBody.name, BodyClip());
        Assert.AreEqual(1f, _rig.UpperBodyRig.weight);
    }

    [Test]
    public void DownedDropsTheHandsLayerAndBothRigs()
    {
        Equip();

        Apply(downed: true);

        Assert.AreEqual(0f, LayerWeight(ThirdPersonHands.HandsLayerName));
        Assert.AreEqual(0f, _rig.UpperBodyRig.weight);
        Assert.AreEqual(0f, _rig.SupportHandRig.weight);
    }

    [Test]
    public void CarryingABagTakesTheLeftHandOffTheGun()
    {
        Equip();

        Apply(leftHandAvailability: 0f);

        Assert.AreEqual(0f, _rig.SupportHandRig.weight);
        Assert.AreEqual(1f, _rig.UpperBodyRig.weight);
    }

    [Test]
    public void UnequipTurnsTheHandsLayerOff()
    {
        Equip();

        _hands.Unequip();

        Assert.IsFalse(_hands.IsEquipped);
        Assert.AreEqual(0f, LayerWeight(ThirdPersonHands.HandsLayerName));
    }

    private void Equip(bool magazineEmpty = false)
    {
        _hands.Equip(_pistol, _gun);
        Apply(magazineEmpty);
    }

    private void Apply(bool magazineEmpty = false, bool downed = false, float leftHandAvailability = 1f)
    {
        var pose = _clock.BuildPose(_pistol, Now, magazineEmpty, aiming: false, aimSpeed: 1f);
        _hands.Apply(pose, downed, leftHandAvailability, Frame);
        _body.Update(0f);
        _gunAnimator.Update(0f);
    }

    private float LayerWeight(string layer) => _body.GetLayerWeight(_body.GetLayerIndex(layer));

    private string BodyClip() => PlayingClip(_body, _body.GetLayerIndex(ThirdPersonHands.HandsLayerName));
    private string GunClip() => PlayingClip(_gunAnimator, 0);

    // The clip being faded to wins over the one fading out.
    private static string PlayingClip(Animator animator, int layer)
    {
        var next = animator.GetNextAnimatorClipInfo(layer);
        if (next.Length > 0) return next[0].clip.name;
        var current = animator.GetCurrentAnimatorClipInfo(layer);
        return current.Length > 0 ? current[0].clip.name : "-";
    }

    private static double Now => Time.unscaledTimeAsDouble;

    private static T Load<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.IsNotNull(asset, path);
        return asset;
    }
}
}
