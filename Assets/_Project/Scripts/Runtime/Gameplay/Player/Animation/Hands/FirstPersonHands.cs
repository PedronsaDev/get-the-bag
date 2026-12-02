using Project.Combat.Weapons;
using Project.Definitions.Items;
using UnityEngine;

namespace Project.Player.Animation
{
// The local player's first-person view of the hands: shared arms, the held item, and procedural motion on top
// (ADS, look sway, movement sway, recoil). It has no Update of its own; whoever owns the frame calls Apply,
// then ApplyProcedural after the camera moved.
[DisallowMultipleComponent]
public sealed class FirstPersonHands : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private FirstPersonArms _arms;
    [SerializeField] private WeaponAimPose _aimPose;
    [SerializeField] private WeaponLookSway _lookSway;
    [SerializeField] private WeaponMovementSway _movementSway;
    [SerializeField] private WeaponRecoil _recoil;

    [Header("Swap Without Clips")]
    [Tooltip("For items with no Equip or Holster clip: where the hands sit when fully put away, from their rest pose.")]
    [SerializeField] private Vector3 _holsteredOffset = new(0f, -0.3f, -0.05f);
    [SerializeField] private Vector3 _holsteredEuler = new(40f, 0f, 0f);

    private ItemAnimationSet _item;
    private bool _magazineEmpty;
    private bool _poseNeedsApply = true;
    private bool _aimRequested;
    private float _aimSpeed = 1f;

    private uint _seenSequence;
    private bool _moveNeedsRestart;
    private ItemAction _move;
    private float _moveSecondsLeft;

    public ItemAnimationSet Item => _item;
    public ItemAction CurrentMove => _move;
    public FirstPersonArms Arms => _arms;

    // 0..1 how far the hands are put away by the swap fallback (no Equip/Holster clip).
    public float Holstered { get; private set; }

    // 0..1 how far into ADS the hands are, and the FOV the camera should reach at full ADS.
    public float AimProgress => _aimPose ? _aimPose.Progress : 0f;
    public float AimFov => _aimPose ? _aimPose.AimFov : 0f;

    public void Apply(in HandsPose pose, float deltaTime)
    {
        var itemChanged = pose.Item != _item;
        if (itemChanged)
            BindItem(pose.Item);

        _aimRequested = pose.Aiming && _item && _item.CanAim;
        _aimSpeed = pose.AimSpeed > 0f ? pose.AimSpeed : 1f;
        ApplyHolstered(pose);
        if (!_item) return;

        ApplyPose(pose.MagazineEmpty);

        // A rebound Animator has not evaluated yet: its first update only initializes. Evaluate the pose now
        // so a move starting this frame fades in from the idle, not from the bind pose.
        if (itemChanged)
            _arms.Animator.Update(0f);

        ApplyMove(pose, deltaTime);
    }

    public void ApplyProcedural(Vector2 lookDelta, Vector2 moveInput, float deltaTime)
    {
        var calm = _move != null && _move.CalmsSway;

        if (_aimPose) _aimPose.Tick(_aimRequested, deltaTime * _aimSpeed);
        var aimWeight = _aimPose ? _aimPose.EvaluatedWeight : 0f;

        if (_recoil) _recoil.Tick(calm, deltaTime);
        if (_lookSway) _lookSway.Tick(lookDelta, aimWeight, calm, deltaTime);
        if (_movementSway) _movementSway.Tick(moveInput, aimWeight, calm, deltaTime);
    }

    public void ResetPose()
    {
        StopMove(0f);
        _aimRequested = false;
        if (_aimPose) _aimPose.ResetPose();
        if (_recoil) _recoil.ResetPose();
        if (_lookSway) _lookSway.ResetPose();
        if (_movementSway) _movementSway.ResetPose();
    }

    // Attaching rebinds the Animator, which drops whatever was playing, so pose and move are applied again.
    private void BindItem(ItemAnimationSet item)
    {
        _item = item;
        _move = null;
        _poseNeedsApply = true;
        _moveNeedsRestart = true;

        if (item && item.FirstPersonModel) _arms.AttachItem(item.FirstPersonModel);
        else _arms.DetachItem();

        if (!_aimPose) return;

        _aimPose.ResetPose();
        if (item && item.CanAim)
            _aimPose.SetAimTarget(item.AimPosition, item.AimEulerAngles, item.AimFov);
    }

    private void ApplyPose(bool magazineEmpty)
    {
        if (!_poseNeedsApply && magazineEmpty == _magazineEmpty) return;

        _poseNeedsApply = false;
        _magazineEmpty = magazineEmpty;

        var pose = _item.Find(magazineEmpty ? ItemActionNames.IdleEmpty : ItemActionNames.Idle);
        if (pose != null) _arms.Clips.SetPose(pose.FirstPerson);
    }

    private void ApplyMove(in HandsPose pose, float deltaTime)
    {
        var hasAction = !string.IsNullOrEmpty(pose.ActionName);
        var isNewAction = pose.ActionSequence != _seenSequence;
        var restart = _moveNeedsRestart;
        _seenSequence = pose.ActionSequence;
        _moveNeedsRestart = false;

        if (!hasAction)
        {
            StopMove(_move != null ? _move.FadeOut : 0f);
            return;
        }

        if (isNewAction || restart)
        {
            // A restart after re-equipping continues the same action: no fade, no second recoil kick.
            StartMove(pose, fadeIn: !restart, kick: isNewAction);
            return;
        }

        if (_move == null) return;

        _moveSecondsLeft -= deltaTime;
        if (_moveSecondsLeft <= 0f && !ItemActionNames.HoldsLastFrame(_move.Name))
            StopMove(_move.FadeOut);
    }

    // Items without Equip/Holster clips still show the swap: the hands drop out of view and come back up.
    private void ApplyHolstered(in HandsPose pose)
    {
        Holstered = _item ? HolsteredAmount(pose) : 0f;
        transform.SetLocalPositionAndRotation(_holsteredOffset * Holstered,
            Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(_holsteredEuler), Holstered));
    }

    private float HolsteredAmount(in HandsPose pose)
    {
        var isHolster = pose.ActionName == ItemActionNames.Holster;
        if (!isHolster && pose.ActionName != ItemActionNames.Equip) return 0f;

        var action = _item.Find(pose.ActionName);
        if (action != null && action.FirstPerson) return 0f;

        var eased = Mathf.SmoothStep(0f, 1f, pose.ActionProgress);
        return isHolster ? eased : 1f - eased;
    }

    private void StartMove(in HandsPose pose, bool fadeIn, bool kick)
    {
        if (pose.ActionProgress >= 1f)
        {
            StopMove(0f);
            return;
        }

        var action = _item.Find(pose.ActionName);
        if (kick && action != null && _recoil)
            _recoil.Kick(action.RecoilKick);

        if (action == null || action.Kind != ItemActionKind.Move || !action.FirstPerson)
        {
            // Nothing to show in first person for this action: the hands keep their pose.
            StopMove(_move != null ? _move.FadeOut : 0f);
            return;
        }

        var clip = action.FirstPerson;
        var duration = pose.ActionDuration > 0f ? pose.ActionDuration : action.FirstPersonDuration;
        var progress = Mathf.Clamp01(pose.ActionProgress);

        _arms.Clips.PlayMove(clip, progress, duration, fadeIn ? action.FadeIn : 0f);
        _move = action;
        _moveSecondsLeft = (1f - progress) * duration;
    }

    private void StopMove(float fadeSeconds)
    {
        if (_move == null) return;

        _move = null;
        _arms.Clips.StopMove(fadeSeconds);
    }
}
}
