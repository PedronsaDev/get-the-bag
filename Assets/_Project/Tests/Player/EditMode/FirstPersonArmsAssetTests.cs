using NUnit.Framework;
using Project.Player.Animation;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
// Proves the shared first-person arms idea: one arms rig, an item model attached at runtime as "Item",
// and one clip animating both. The pose must match the original combined arms + pistol export exactly.
public sealed class FirstPersonArmsAssetTests
{
    private const string ArmsPrefabPath = "Assets/_Project/Prefabs/Player/CHAR_FP_Arms.prefab";
    private const string ItemPrefabPath = "Assets/_Project/Prefabs/Weapons/Pistols/WEAP_FPItem_Pistol_A.prefab";
    private const string SharedReloadPath = "Assets/_Project/Animations/Weapons/Pistol_A/Hands/FP_Pistol_A_Reload_Normal.anim";
    private const string SharedIdlePath = "Assets/_Project/Animations/Weapons/Pistol_A/Hands/FP_Pistol_A_Idle.anim";
    private const string CombinedModelPath = "Assets/_Project/Animations/Weapons/Pistol_A/Idle/FP_Pistol_A_Idle.fbx";
    private const string CombinedReloadPath = "Assets/_Project/Animations/Weapons/Pistol_A/Reload/Normal/FP_Pistol_A_Reload_Normal.fbx";
    private const string CombinedIdlePath = "Assets/_Project/Animations/Weapons/Pistol_A/Idle/FP_Pistol_A_Idle.fbx";

    private const string LeftHand = "Arms_Rig/root/upper_arm_L/lower_arm_L/hand_L";
    private const string RightHand = "Arms_Rig/root/upper_arm_R/lower_arm_R/hand_R";
    private const string Magazine = "Weap_Rig/weap_root/weap_mag";
    private const string Slide = "Weap_Rig/weap_root/weap_slide";
    private const string ItemPrefix = FirstPersonArms.ItemObjectName + "/";

    private const float GameplayReloadSeconds = 1.6f;
    private const float PositionTolerance = 0.0005f;
    private const float AngleToleranceDegrees = 0.1f;

    private GameObject _armsObject;
    private GameObject _combinedObject;
    private FirstPersonArms _arms;
    private GameObject _itemPrefab;

    [SetUp]
    public void SetUp()
    {
        _armsObject = Object.Instantiate(Load<GameObject>(ArmsPrefabPath));
        _arms = _armsObject.GetComponent<FirstPersonArms>();
        _combinedObject = Object.Instantiate(Load<GameObject>(CombinedModelPath));
        _itemPrefab = Load<GameObject>(ItemPrefabPath);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_armsObject);
        Object.DestroyImmediate(_combinedObject);
    }

    [TestCase(0.1f)]
    [TestCase(0.35f)]
    [TestCase(0.6f)]
    [TestCase(0.9f)]
    public void AttachedItemAndArmsMatchTheCombinedReload(float progress)
    {
        _arms.AttachItem(_itemPrefab);
        PlayReload(progress);

        var combinedReload = LoadClip(CombinedReloadPath);
        combinedReload.SampleAnimation(_combinedObject, progress * combinedReload.length);

        AssertSamePose(LeftHand, LeftHand);
        AssertSamePose(RightHand, RightHand);
        AssertSamePose(ItemPrefix + Magazine, Magazine);
        AssertSamePose(ItemPrefix + Slide, Slide);
    }

    [Test]
    public void ItemPartsMoveDuringTheReload()
    {
        _arms.AttachItem(_itemPrefab);

        PlayReload(0.05f);
        var magazineAtStart = PointInArms(ItemPrefix + Magazine);
        PlayReload(0.45f);
        var magazineMidway = PointInArms(ItemPrefix + Magazine);

        Assert.Greater(Vector3.Distance(magazineAtStart, magazineMidway), 0.01f,
            "The reload clip should drive the attached item's magazine.");
    }

    [Test]
    public void ReattachingAnItemBindsTheNewInstance()
    {
        _arms.AttachItem(_itemPrefab);
        var secondItem = _arms.AttachItem(_itemPrefab);

        Assert.AreEqual(1, CountChildrenNamed(_armsObject.transform, FirstPersonArms.ItemObjectName));
        Assert.AreSame(secondItem.transform, _armsObject.transform.Find(FirstPersonArms.ItemObjectName));

        PlayReload(0.45f);
        var combinedReload = LoadClip(CombinedReloadPath);
        combinedReload.SampleAnimation(_combinedObject, 0.45f * combinedReload.length);
        AssertSamePose(ItemPrefix + Magazine, Magazine);
    }

    [Test]
    public void PoseSlotPlaysTheIdle()
    {
        _arms.AttachItem(_itemPrefab);
        _arms.Clips.SetPose(Load<AnimationClip>(SharedIdlePath));
        _arms.Animator.Update(0f);

        LoadClip(CombinedIdlePath).SampleAnimation(_combinedObject, 0f);
        AssertSamePose(LeftHand, LeftHand);
        AssertSamePose(ItemPrefix + Slide, Slide);
    }

    private void PlayReload(float progress)
    {
        _arms.Clips.PlayMove(Load<AnimationClip>(SharedReloadPath), progress, GameplayReloadSeconds, 0f);
        _arms.Animator.Update(0f);
    }

    private void AssertSamePose(string armsPath, string combinedPath)
    {
        var shared = _armsObject.transform.Find(armsPath);
        var combined = _combinedObject.transform.Find(combinedPath);
        Assert.IsNotNull(shared, armsPath);
        Assert.IsNotNull(combined, combinedPath);

        var sharedPosition = _armsObject.transform.InverseTransformPoint(shared.position);
        var combinedPosition = _combinedObject.transform.InverseTransformPoint(combined.position);
        Assert.Less(Vector3.Distance(sharedPosition, combinedPosition), PositionTolerance, $"{armsPath} position");

        var sharedRotation = Quaternion.Inverse(_armsObject.transform.rotation) * shared.rotation;
        var combinedRotation = Quaternion.Inverse(_combinedObject.transform.rotation) * combined.rotation;
        Assert.Less(Quaternion.Angle(sharedRotation, combinedRotation), AngleToleranceDegrees, $"{armsPath} rotation");
    }

    private Vector3 PointInArms(string path) =>
        _armsObject.transform.InverseTransformPoint(_armsObject.transform.Find(path).position);

    private static int CountChildrenNamed(Transform parent, string childName)
    {
        var count = 0;
        foreach (Transform child in parent)
        {
            if (child.name == childName)
                count++;
        }

        return count;
    }

    private static AnimationClip LoadClip(string fbxPath)
    {
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            if (asset is AnimationClip clip && !clip.name.StartsWith("__"))
                return clip;
        }

        Assert.Fail($"No clip in {fbxPath}");
        return null;
    }

    private static T Load<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.IsNotNull(asset, path);
        return asset;
    }
}
}
