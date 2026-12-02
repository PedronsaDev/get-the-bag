using NUnit.Framework;
using Project.Definitions.Items;
using Project.Player.Animation;
using UnityEditor;
using UnityEngine;

namespace Project.Player.Tests
{
public sealed class FirstPersonHandsTests
{
    private const string HandsPrefabPath = "Assets/_Project/Prefabs/Player/CHAR_FP_Hands.prefab";
    private const string PistolSetPath = "Assets/_Project/Data/Items/AnimationSets/ANIMSET_Pistol_A.asset";
    private const string CombinedModelPath = "Assets/_Project/Animations/Weapons/Pistol_A/Idle/FP_Pistol_A_Idle.fbx";
    private const string CombinedReloadPath = "Assets/_Project/Animations/Weapons/Pistol_A/Reload/Normal/FP_Pistol_A_Reload_Normal.fbx";
    private const string CombinedReloadEmptyPath = "Assets/_Project/Animations/Weapons/Pistol_A/Reload/Empty/FP_Pistol_A_Reload_Empty.fbx";

    private const string Magazine = "Weap_Rig/weap_root/weap_mag";
    private const string LeftHand = "Arms_Rig/root/upper_arm_L/lower_arm_L/hand_L";
    private const float ReloadSeconds = 1.6f;
    private const float PositionTolerance = 0.0005f;

    private GameObject _handsObject;
    private GameObject _combinedObject;
    private FirstPersonHands _hands;
    private ItemAnimationSet _pistol;
    private uint _sequence;

    [SetUp]
    public void SetUp()
    {
        _handsObject = Object.Instantiate(Load<GameObject>(HandsPrefabPath));
        _hands = _handsObject.GetComponent<FirstPersonHands>();
        _combinedObject = Object.Instantiate(Load<GameObject>(CombinedModelPath));
        _pistol = Load<ItemAnimationSet>(PistolSetPath);
        _sequence = 0;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_handsObject);
        Object.DestroyImmediate(_combinedObject);
    }

    [Test]
    public void EquippingAnItemAttachesItsModelAndRemovingItClearsIt()
    {
        _hands.Apply(Idle(_pistol), 0f);
        Assert.IsNotNull(_hands.Arms.Item, "Equipping the pistol should attach its model.");

        _hands.Apply(Idle(null), 0f);
        Assert.IsNull(_hands.Arms.Item, "Empty hands should detach the model.");
        Assert.IsNull(_hands.CurrentMove);
    }

    [Test]
    public void ReloadStartedMidwaySeeksToTheGameplayProgress()
    {
        _hands.Apply(Idle(_pistol), 0f);
        var pose = StartAction(ItemActionNames.Reload, 0.5f, ReloadSeconds);

        // The crossfade only blends; once it is over, the clip must be where gameplay time says it is.
        // Unity starts a queued crossfade on the next Animator update without adding that update's delta,
        // so the frame the action is applied on is stepped with zero time, as it would be in game.
        const float settleSeconds = 0.25f;
        _hands.Apply(pose, 0f);
        _hands.Arms.Animator.Update(0f);
        _hands.Arms.Animator.Update(settleSeconds);

        var clip = LoadFbxClip(CombinedReloadPath);
        var expectedTime = 0.5f * clip.length + settleSeconds * clip.length / ReloadSeconds;
        clip.SampleAnimation(_combinedObject, expectedTime);
        AssertSamePosition(FirstPersonArms.ItemObjectName + "/" + Magazine, Magazine);
        AssertSamePosition(LeftHand, LeftHand);
    }

    [Test]
    public void EmptyReloadPlaysItsOwnClip()
    {
        _hands.Apply(Idle(_pistol, magazineEmpty: true), 0f);
        _hands.Apply(StartAction(ItemActionNames.ReloadEmpty, 0.3f, ReloadSeconds), 0f);

        Assert.AreEqual(ItemActionNames.ReloadEmpty, _hands.CurrentMove.Name);
        Assert.AreSame(_pistol.Find(ItemActionNames.ReloadEmpty).FirstPerson, _hands.CurrentMove.FirstPerson);
        Assert.IsNotNull(LoadFbxClip(CombinedReloadEmptyPath));
    }

    [Test]
    public void MoveEndsAfterItsDurationEvenIfGameplayKeepsTheName()
    {
        _hands.Apply(Idle(_pistol), 0f);
        var pose = StartAction(ItemActionNames.Reload, 0f, ReloadSeconds);
        _hands.Apply(pose, 0f);

        _hands.Apply(pose, ReloadSeconds * 0.5f);
        Assert.IsNotNull(_hands.CurrentMove, "Halfway through, the reload is still playing.");

        _hands.Apply(pose, ReloadSeconds * 0.6f);
        Assert.IsNull(_hands.CurrentMove, "Past its duration, the reload returns to the pose.");
    }

    [Test]
    public void CancellingStopsTheMove()
    {
        _hands.Apply(Idle(_pistol), 0f);
        _hands.Apply(StartAction(ItemActionNames.Reload, 0.2f, ReloadSeconds), 0f);

        var cancelled = Idle(_pistol);
        cancelled.ActionSequence = _sequence;
        _hands.Apply(cancelled, 0.016f);

        Assert.IsNull(_hands.CurrentMove);
    }

    [Test]
    public void ReequippingMidReloadResumesAtTheCurrentProgress()
    {
        _hands.Apply(Idle(_pistol), 0f);
        var reload = StartAction(ItemActionNames.Reload, 0.2f, ReloadSeconds);
        _hands.Apply(reload, 0f);

        var emptyHands = reload;
        emptyHands.Item = null;
        _hands.Apply(emptyHands, 0.1f);

        reload.ActionProgress = 0.6f;
        _hands.Apply(reload, 0.1f);
        _hands.Arms.Animator.Update(0f);

        Assert.IsNotNull(_hands.CurrentMove, "The reload should restart on the re-attached model.");
        var clip = LoadFbxClip(CombinedReloadPath);
        clip.SampleAnimation(_combinedObject, 0.6f * clip.length);
        AssertSamePosition(FirstPersonArms.ItemObjectName + "/" + Magazine, Magazine);
    }

    [Test]
    public void ActionTheItemDoesNotHaveKeepsThePose()
    {
        _hands.Apply(Idle(_pistol), 0f);
        _hands.Apply(StartAction(ItemActionNames.Inspect, 0f, 2f), 0f);

        Assert.IsNull(_hands.CurrentMove);
    }

    [Test]
    public void FindFallsBackFromVariantToBaseAction()
    {
        var set = ScriptableObject.CreateInstance<ItemAnimationSet>();
        try
        {
            var serialized = new SerializedObject(set);
            var actions = serialized.FindProperty("_actions");
            actions.arraySize = 1;
            actions.GetArrayElementAtIndex(0).FindPropertyRelative("_name").stringValue = ItemActionNames.Reload;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Assert.AreEqual(ItemActionNames.Reload, set.Find(ItemActionNames.ReloadEmpty)?.Name);
            Assert.AreEqual(ItemActionNames.Reload, set.Find(ItemActionNames.Reload)?.Name);
            Assert.IsNull(set.Find("Rel"));
            Assert.IsNull(set.Find(ItemActionNames.Inspect));
            Assert.IsNull(set.Find(null));
        }
        finally
        {
            Object.DestroyImmediate(set);
        }
    }

    private HandsPose Idle(ItemAnimationSet item, bool magazineEmpty = false) =>
        new() { Item = item, MagazineEmpty = magazineEmpty, ActionSequence = _sequence };

    private HandsPose StartAction(string actionName, float progress, float duration)
    {
        _sequence++;
        return new HandsPose
        {
            Item = _pistol,
            ActionName = actionName,
            ActionSequence = _sequence,
            ActionProgress = progress,
            ActionDuration = duration
        };
    }

    private void AssertSamePosition(string handsPath, string combinedPath)
    {
        var arms = _hands.Arms.transform;
        var shared = arms.Find(handsPath);
        var combined = _combinedObject.transform.Find(combinedPath);
        Assert.IsNotNull(shared, handsPath);
        Assert.IsNotNull(combined, combinedPath);

        var sharedPosition = arms.InverseTransformPoint(shared.position);
        var combinedPosition = _combinedObject.transform.InverseTransformPoint(combined.position);
        Assert.Less(Vector3.Distance(sharedPosition, combinedPosition), PositionTolerance, handsPath);
    }

    private static AnimationClip LoadFbxClip(string fbxPath)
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
