using NUnit.Framework;
using Project.Combat.Weapons;
using Project.Definitions.Items;
using Project.Player.Animation;
using Project.Weapons.Editor;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
// ADS and recoil on the shared first-person arms.
public sealed class FirstPersonHandsProceduralTests
{
    private const string HandsPrefabPath = "Assets/_Project/Prefabs/Player/CHAR_FP_Hands.prefab";
    private const string PistolSetPath = "Assets/_Project/Data/Items/AnimationSets/ANIMSET_Pistol_A.asset";
    private const string OldViewmodelPath = "Assets/_Project/Prefabs/Weapons/Pistols/WEAP_FP_Pistol_A.prefab";
    private const string SightPath = "Item/Weap_Rig/weap_root/" + ItemMarkers.Sight;

    private const float Frame = 1f / 60f;

    private GameObject _handsObject;
    private FirstPersonHands _hands;
    private ItemAnimationSet _pistol;
    private ItemAnimationSet _setCopy;
    private uint _sequence;

    [SetUp]
    public void SetUp()
    {
        _handsObject = Object.Instantiate(Load<GameObject>(HandsPrefabPath));
        _hands = _handsObject.GetComponent<FirstPersonHands>();
        _pistol = Load<ItemAnimationSet>(PistolSetPath);
        _sequence = 0;

        // Awake does not run on objects created in Edit Mode, so the procedural roots' rest poses are cached here.
        _handsObject.GetComponent<WeaponRecoil>().CachePositionsAndRotations();
        _handsObject.GetComponent<WeaponAimPose>().CachePositionsAndRotations();
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_handsObject);
        if (_setCopy) Object.DestroyImmediate(_setCopy);
    }

    [Test]
    public void CalibrationOnTheSharedRigReproducesTheOldViewmodelAds()
    {
        Assert.IsTrue(ItemAimCalibration.TryCalculate(_pistol, out var position, out var euler, out var error), error);

        var old = new SerializedObject(Load<GameObject>(OldViewmodelPath).GetComponent<WeaponAimPose>());
        var oldPosition = old.FindProperty("_aimLocalPosition").vector3Value;
        var oldEuler = old.FindProperty("_aimLocalEulerAngles").vector3Value;

        Assert.Less(Vector3.Distance(position, oldPosition), 0.0001f);
        Assert.Less(Quaternion.Angle(Quaternion.Euler(euler), Quaternion.Euler(oldEuler)), 0.01f);
        Assert.Less(Vector3.Distance(position, _pistol.AimPosition), 0.0001f, "The saved set should hold the calibrated pose.");
    }

    [Test]
    public void FullAdsPutsTheSightOnTheCameraAxis()
    {
        _hands.Apply(Pose(_pistol, aiming: true), 0f);
        Tick(seconds: 0.5f);
        _hands.Arms.Animator.Update(0f);

        Assert.AreEqual(1f, _hands.AimProgress, 0.0001f);
        Assert.AreEqual(_pistol.AimFov, _hands.AimFov);

        var root = _handsObject.transform;
        var sight = root.Find("AimRoot/SwayRoot/MoveRoot/RecoilRoot").GetComponentInChildren<FirstPersonArms>().transform.Find(SightPath);
        Assert.IsNotNull(sight, SightPath);

        var sightInCamera = root.InverseTransformPoint(sight.position);
        Assert.Less(Vector3.Distance(sightInCamera, new Vector3(0f, 0f, _pistol.SightDistance)), 0.001f,
            $"Sight should sit {_pistol.SightDistance} m straight ahead, was {sightInCamera:F4}");
        Assert.Less(Vector3.Angle(root.InverseTransformDirection(sight.forward), Vector3.forward), 0.1f);
    }

    [Test]
    public void ReleasingAimReturnsToHip()
    {
        _hands.Apply(Pose(_pistol, aiming: true), 0f);
        Tick(seconds: 0.5f);

        _hands.Apply(Pose(_pistol, aiming: false), 0f);
        Tick(seconds: 0.5f);

        Assert.AreEqual(0f, _hands.AimProgress, 0.0001f);
        var aimRoot = _handsObject.transform.Find("AimRoot");
        Assert.Less(aimRoot.localPosition.magnitude, 0.0001f);
    }

    [Test]
    public void ItemThatCannotAimIgnoresTheAimRequest()
    {
        _setCopy = CopyOfPistol();
        SetField(_setCopy, "_canAim", false);

        _hands.Apply(Pose(_setCopy, aiming: true), 0f);
        Tick(seconds: 0.5f);

        Assert.AreEqual(0f, _hands.AimProgress);
    }

    [Test]
    public void FireKicksTheRecoilRoot()
    {
        _hands.Apply(Pose(_pistol), 0f);
        var recoilRoot = _handsObject.transform.Find("AimRoot/SwayRoot/MoveRoot/RecoilRoot");

        _hands.Apply(Action(_pistol, ItemActionNames.Fire, 0f, 0.45f), Frame);
        _hands.ApplyProcedural(Vector2.zero, Vector2.zero, Frame);

        Assert.Greater(recoilRoot.localPosition.magnitude, 0.0001f, "A shot should push the recoil root.");
    }

    [Test]
    public void ReequippingMidActionDoesNotKickAgain()
    {
        _setCopy = CopyOfPistol();
        SetActionKick(_setCopy, ItemActionNames.Reload, 1f);
        var recoilRoot = _handsObject.transform.Find("AimRoot/SwayRoot/MoveRoot/RecoilRoot");

        _hands.Apply(Pose(_setCopy), 0f);
        var reload = Action(_setCopy, ItemActionNames.Reload, 0f, 1.6f);
        _hands.Apply(reload, Frame);
        _hands.ApplyProcedural(Vector2.zero, Vector2.zero, Frame);
        Assert.Greater(recoilRoot.localPosition.magnitude, 0.0001f, "Starting the reload should kick once.");

        Tick(seconds: 0.8f, reload);
        Assert.Less(recoilRoot.localPosition.magnitude, 0.0001f, "The kick should have settled.");

        var emptyHands = reload;
        emptyHands.Item = null;
        _hands.Apply(emptyHands, Frame);
        reload.ActionProgress = 0.6f;
        _hands.Apply(reload, Frame);
        _hands.ApplyProcedural(Vector2.zero, Vector2.zero, Frame);

        Assert.IsNotNull(_hands.CurrentMove, "The reload resumes on the re-attached model.");
        Assert.Less(recoilRoot.localPosition.magnitude, 0.0001f, "Resuming must not kick a second time.");
    }

    private void Tick(float seconds, HandsPose? pose = null)
    {
        for (var elapsed = 0f; elapsed < seconds; elapsed += Frame)
        {
            if (pose.HasValue) _hands.Apply(pose.Value, Frame);
            _hands.ApplyProcedural(Vector2.zero, Vector2.zero, Frame);
        }
    }

    private HandsPose Pose(ItemAnimationSet item, bool aiming = false) =>
        new() { Item = item, Aiming = aiming, ActionSequence = _sequence };

    private HandsPose Action(ItemAnimationSet item, string actionName, float progress, float duration)
    {
        _sequence++;
        return new HandsPose
        {
            Item = item,
            ActionName = actionName,
            ActionSequence = _sequence,
            ActionProgress = progress,
            ActionDuration = duration
        };
    }

    private ItemAnimationSet CopyOfPistol() => Object.Instantiate(_pistol);

    private static void SetField(ItemAnimationSet set, string field, bool value)
    {
        var serialized = new SerializedObject(set);
        serialized.FindProperty(field).boolValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetActionKick(ItemAnimationSet set, string actionName, float kick)
    {
        var serialized = new SerializedObject(set);
        var actions = serialized.FindProperty("_actions");
        for (var i = 0; i < actions.arraySize; i++)
        {
            var row = actions.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("_name").stringValue == actionName)
                row.FindPropertyRelative("_recoilKick").floatValue = kick;
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static T Load<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.IsNotNull(asset, path);
        return asset;
    }
}
}
