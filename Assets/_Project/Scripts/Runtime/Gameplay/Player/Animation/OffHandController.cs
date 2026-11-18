using Project.Player.Locomotion;
using Project.Player.Loot;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Project.Player.Animation
{
// World-body left hand while carrying the hand-slot bag, plus the motion of both carried bags.
// The first-person arms are handled by FirstPersonOffHand.
[DisallowMultipleComponent]
public class OffHandController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private CharacterRigBinding _rigBinding;
    [SerializeField] private Rig _offHandRig;
    [SerializeField] private Transform _ikTarget;
    [SerializeField] private PlayerDuffleBagController _bags;
    [SerializeField] private LocomotionController _locomotion;

    [Header("Carry Pose")]
    [Tooltip("Hand position while carrying a bag, relative to the moving body.")]
    [SerializeField] private Vector3 _carryOffset = new(-0.28f, 0.8f, 0.05f);
    [SerializeField] private float _carryBlendSpeed = 6f;
    [Tooltip("How far the carried bag hangs below the hand.")]
    [SerializeField] private float _bagHangDistance = 0.22f;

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
    [SerializeField] private BagSwaySettings _handBagSway = new();
    [SerializeField] private BagSwaySettings _backBagSway = BagSwaySettings.BackBag();
    [Tooltip("Height above the worn bag's center that it swings from.")]
    [SerializeField] private float _backBagPivotHeight = 0.15f;
    [Tooltip("Share of the bag's swing that tilts the carrying hand.")]
    [SerializeField, Range(0f, 1f)] private float _handTiltWithSwing = 0.5f;

    private readonly BagSway _handSway = new();
    private readonly BagSway _backSway = new();
    private Transform _handBag;
    private Quaternion _handBagRotationInBody = Quaternion.identity;
    private Transform _backBag;
    private Vector3 _backBagLocalPosition;
    private Quaternion _backBagLocalRotation;
    private HandGripPose _grip;
    private bool _gripResolved;
    private float _carryWeight;

    public float SupportHandAvailability => 1f - _carryWeight;
    public Quaternion HandBagRotationInBody => _handBagRotationInBody;

    private bool IsCarryingHandBag => _bags && _bags.HasHandBag;
    private Transform Body => _locomotion ? _locomotion.transform : transform;

    private float HandBagWeight01 =>
        _bags && _bags.MaxCapacityKg > 0.01f ? _bags.HandBagWeight / _bags.MaxCapacityKg : 0f;

    private void Awake()
    {
        if (!_rigBinding) _rigBinding = GetComponent<CharacterRigBinding>();
        if (!_bags) _bags = GetComponent<PlayerDuffleBagController>();
        if (!_locomotion) _locomotion = GetComponentInChildren<LocomotionController>(true);
        if (_offHandRig) _offHandRig.weight = 0f;

        DetachHandBagFromBones();
        CaptureBackBagRestPose();
    }

    // Left as a child of the hand bone, the bag tilts with the upper-body aim when the player looks up or down.
    private void DetachHandBagFromBones()
    {
        _handBag = _bags && _bags.HandBagVisual ? _bags.HandBagVisual.transform : null;
        if (!_handBag) return;

        _handBagRotationInBody = Quaternion.Inverse(Body.rotation) * _handBag.rotation;
        _handBag.SetParent(Body, true);
    }

    private void CaptureBackBagRestPose()
    {
        _backBag = _bags && _bags.WornBagVisual ? _bags.WornBagVisual.transform : null;
        if (!_backBag) return;

        _backBagLocalPosition = _backBag.localPosition;
        _backBagLocalRotation = _backBag.localRotation;
    }

    private void OnDisable()
    {
        if (_offHandRig) _offHandRig.weight = 0f;
        _carryWeight = 0f;
    }

    private void Update()
    {
        if (!_offHandRig || !_ikTarget) return;

        TickBagMotion(Time.deltaTime);

        _carryWeight = Mathf.MoveTowards(_carryWeight, IsCarryingHandBag ? 1f : 0f, _carryBlendSpeed * Time.deltaTime);
        _offHandRig.weight = _carryWeight;
        if (_carryWeight > 0f)
            _ikTarget.SetPositionAndRotation(Body.TransformPoint(_carryOffset) + _handSway.HandOffset, Body.rotation);
    }

    private void TickBagMotion(float deltaTime)
    {
        if (IsCarryingHandBag)
            _handSway.Tick(Body, HandBagWeight01, _bagHangDistance, _handBagSway, deltaTime);
        else
            _handSway.Reset();

        if (_bags && _bags.HasBag)
            _backSway.Tick(Body, _bags.EncumbranceRatio, _backBagPivotHeight, _backBagSway, deltaTime);
        else
            _backSway.Reset();
    }

    // After the rig has posed the arm this frame.
    private void LateUpdate()
    {
        if (!_rigBinding || !_rigBinding.LeftHandBone) return;

        if (_carryWeight > 0f && ResolveGrip())
        {
            Quaternion handTilt = Quaternion.Slerp(Quaternion.identity, _handSway.Swing, _handTiltWithSwing);
            _grip.Apply(handTilt * Body.TransformDirection(_fingerDirection), handTilt * Body.TransformDirection(_knuckleDirection),
                _fingerCurl, _thumbCurl, _flipPalm, _carryWeight);
        }
        else
        {
            _grip?.Release();
        }

        PlaceHandBag();
        PlaceBackBag();
    }

    private bool ResolveGrip()
    {
        if (_gripResolved) return _grip != null;
        _gripResolved = true;

        var animator = _rigBinding.BodyAnimator;
        if (!animator || !animator.isHuman) return false;

        _grip = HandGripPose.Create(
            animator.GetBoneTransform(HumanBodyBones.LeftHand),
            animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftRingProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal));
        return _grip != null;
    }

    private void PlaceHandBag()
    {
        if (!_handBag || !_handBag.gameObject.activeSelf) return;

        Vector3 pivot = _rigBinding.LeftHandBone.position;
        _handBag.SetPositionAndRotation(
            pivot + _handSway.Swing * Vector3.down * _bagHangDistance + _handSway.Bounce,
            _handSway.Swing * Body.rotation * _handBagRotationInBody);
    }

    private void PlaceBackBag()
    {
        if (!_backBag || !_backBag.gameObject.activeSelf || !_backBag.parent) return;

        Transform parent = _backBag.parent;
        Vector3 rest = parent.TransformPoint(_backBagLocalPosition);
        Quaternion restRotation = parent.rotation * _backBagLocalRotation;
        Vector3 pivot = rest + Vector3.up * _backBagPivotHeight;

        _backBag.SetPositionAndRotation(
            pivot + _backSway.Swing * (rest - pivot) + _backSway.Bounce,
            _backSway.Swing * restRotation);
    }
}
}
