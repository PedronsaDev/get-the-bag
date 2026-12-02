using Project.Loot;
using Project.Player.Combat;
using Project.Player.FPSCamera;
using Project.Player.Locomotion;
using Project.Player.Loot;
using UnityEngine;

namespace Project.Player.Animation
{
// Runs after PlayerWeaponPresenter's LateUpdate, which applies the procedural weapon motion the arms ride on.
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public class FirstPersonOffHand : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerWeaponPresenter _presenter;
    [SerializeField] private PlayerDuffleBagController _bags;
    [SerializeField] private FPSCameraController _camera;
    [SerializeField] private LocomotionController _locomotion;
    [SerializeField] private OffHandController _worldOffHand;

    [Header("First-Person Arm Bones")]
    [Tooltip("Bone names searched inside each first-person weapon view.")]
    [SerializeField] private string _upperArmBone = "upper_arm_L";
    [SerializeField] private string _lowerArmBone = "lower_arm_L";
    [SerializeField] private string _handBone = "hand_L";
    [SerializeField] private string _indexFingerBone = "index_finger_01_L";
    [SerializeField] private string _middleFingerBone = "middle_finger_01_L";
    [SerializeField] private string _ringFingerBone = "ring_finger_01_L";
    [SerializeField] private string _littleFingerBone = "little_finger_01_L";
    [SerializeField] private string _thumbBone = "thumb_01_L";

    [Header("Carry Pose")]
    [Tooltip("Hand position while carrying, relative to the camera with pitch removed.")]
    [SerializeField] private Vector3 _carryOffset = new(-0.3f, -0.6f, 0.2f);
    [Tooltip("Direction the elbow bends toward, relative to the camera with pitch removed.")]
    [SerializeField] private Vector3 _elbowHint = new(-1f, -0.4f, 0f);
    [SerializeField] private float _blendSpeed = 6f;
    [SerializeField] private float _bagHangDistance = 0.2f;

    [Header("Hand Grip")]
    [Tooltip("Where the fingers point while carrying, relative to the body.")]
    [SerializeField] private Vector3 _fingerDirection = new(0f, -1f, 0.15f);
    [Tooltip("Where the index-finger edge of the hand faces while carrying, relative to the body.")]
    [SerializeField] private Vector3 _knuckleDirection = new(0f, 0f, 1f);
    [Tooltip("Extra curl per finger joint on top of the animated pose, in degrees.")]
    [SerializeField] private float _fingerCurl = 35f;
    [SerializeField] private float _thumbCurl = 15f;
    [Tooltip("Turn on if the fingers bend backwards.")]
    [SerializeField] private bool _flipPalm;

    [Header("Bag Motion")]
    [SerializeField] private BagSwaySettings _bagSway = new();
    [Tooltip("Share of the bag's swing that tilts the carrying hand.")]
    [SerializeField, Range(0f, 1f)] private float _handTiltWithSwing = 0.5f;

    private Transform _boundView;
    private Transform _upperArm;
    private Transform _lowerArm;
    private Transform _hand;
    private HandGripPose _grip;
    private Transform _bag;
    private DuffleBagModel _bagModel;
    private Quaternion _bagRotationInBody = Quaternion.identity;
    private float _weight;
    private readonly BagSway _sway = new();

    private Transform Body => _locomotion ? _locomotion.transform : transform;

    private void Awake()
    {
        if (!_presenter) _presenter = GetComponentInChildren<PlayerWeaponPresenter>(true);
        if (!_bags) _bags = GetComponent<PlayerDuffleBagController>();
        if (!_camera) _camera = GetComponentInChildren<FPSCameraController>(true);
        if (!_locomotion) _locomotion = GetComponentInChildren<LocomotionController>(true);
        if (!_worldOffHand) _worldOffHand = GetComponent<OffHandController>();
    }

    private void LateUpdate()
    {
        if (!_bags || !_bags.isOwner) return;

        bool carrying = _bags.HasHandBag;
        _weight = Mathf.MoveTowards(_weight, carrying ? 1f : 0f, _blendSpeed * Time.deltaTime);

        if (!BindToCurrentView() || _weight <= 0f)
        {
            _grip?.Release();
            _sway.Reset();
            SetBagVisible(false);
            return;
        }

        _sway.Tick(Body, HandBagWeight01, _bagHangDistance, _bagSway, Time.deltaTime);

        Quaternion flatView = Quaternion.Euler(0f, _camera.CameraRotation.eulerAngles.y, 0f);
        Vector3 origin = _camera.PitchPivot ? _camera.PitchPivot.position : Body.position + Vector3.up * 1.6f;
        Vector3 target = origin + flatView * _carryOffset + _sway.HandOffset;
        TwoBoneIK.Solve(_upperArm, _lowerArm, _hand, target, flatView * _elbowHint, _weight);

        Quaternion handTilt = Quaternion.Slerp(Quaternion.identity, _sway.Swing, _handTiltWithSwing);
        _grip?.Apply(handTilt * (flatView * _fingerDirection), handTilt * (flatView * _knuckleDirection),
            _fingerCurl, _thumbCurl, _flipPalm, _weight);

        PlaceBag(carrying);
    }

    private bool BindToCurrentView()
    {
        if (!_presenter || !_camera) return false;

        var view = _presenter.FirstPersonArmsRoot;
        if (view == _boundView) return _hand;

        _boundView = view;
        _upperArm = _lowerArm = _hand = null;
        _grip = null;
        if (!view) return false;

        Transform index = null, middle = null, ring = null, little = null, thumb = null;
        foreach (var bone in view.GetComponentsInChildren<Transform>(true))
        {
            string boneName = bone.name;
            if (boneName == _upperArmBone) _upperArm = bone;
            else if (boneName == _lowerArmBone) _lowerArm = bone;
            else if (boneName == _handBone) _hand = bone;
            else if (boneName == _indexFingerBone) index = bone;
            else if (boneName == _middleFingerBone) middle = bone;
            else if (boneName == _ringFingerBone) ring = bone;
            else if (boneName == _littleFingerBone) little = bone;
            else if (boneName == _thumbBone) thumb = bone;
        }

        if (!_upperArm || !_lowerArm || !_hand)
        {
            _upperArm = _lowerArm = _hand = null;
            return false;
        }

        _grip = HandGripPose.Create(_hand, index, middle, ring, little, thumb);
        if (_bag) SetLayerRecursively(_bag.gameObject, _hand.gameObject.layer);
        return true;
    }

    private void PlaceBag(bool carrying)
    {
        if (!EnsureBag()) return;

        SetBagVisible(carrying);
        if (_bagModel) _bagModel.SetEmpty(_bags.IsHandBagEmpty);
        _bag.SetPositionAndRotation(
            _hand.position + _sway.Swing * Vector3.down * _bagHangDistance + _sway.Bounce,
            _sway.Swing * Body.rotation * _bagRotationInBody);
    }

    private float HandBagWeight01 =>
        _bags && _bags.MaxCapacityKg > 0.01f ? _bags.HandBagWeight / _bags.MaxCapacityKg : 0f;

    // A first-person copy of the world hand bag, on the view layer so the first-person camera draws it.
    private bool EnsureBag()
    {
        if (_bag) return true;

        var worldBag = _bags ? _bags.HandBagVisual : null;
        if (!worldBag) return false;

        _bagRotationInBody = _worldOffHand
            ? _worldOffHand.HandBagRotationInBody
            : Quaternion.Inverse(Body.rotation) * worldBag.transform.rotation;
        var copy = Instantiate(worldBag, transform);
        copy.name = "Hand_Bag_FirstPerson";
        copy.transform.localScale = Vector3.Scale(worldBag.transform.lossyScale, InverseScale(transform.lossyScale));
        foreach (var renderer in copy.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        foreach (var collider in copy.GetComponentsInChildren<Collider>(true))
            Destroy(collider);

        SetLayerRecursively(copy, _hand.gameObject.layer);
        _bag = copy.transform;
        _bagModel = copy.GetComponentInChildren<DuffleBagModel>(true);
        return true;
    }

    private void SetBagVisible(bool visible)
    {
        if (_bag && _bag.gameObject.activeSelf != visible) _bag.gameObject.SetActive(visible);
    }

    private static Vector3 InverseScale(Vector3 scale) => new(1f / scale.x, 1f / scale.y, 1f / scale.z);

    private static void SetLayerRecursively(GameObject root, int layer)
    {
        foreach (var child in root.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = layer;
    }
}
}
