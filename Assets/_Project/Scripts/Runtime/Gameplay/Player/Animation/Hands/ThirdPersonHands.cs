using Project.Combat.Weapons;
using Project.Definitions.Items;
using Project.Logging;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Project.Player.Animation
{
// Everyone's third-person view of the hands, for items with third-person rows in their ItemAnimationSet:
// the body's Hands layer (pose and moves), the held item's own Animator, the spine aim rig and the left-hand grip IK.
// It has no Update of its own; PlayerWeaponPresenter calls Apply once per frame on every peer, from the same
// replicated state, so nothing here is sent over the network.
public sealed class ThirdPersonHands
{
    public const string HandsLayerName = "Hands";
    // The old per-weapon upper-body layer. It stays for weapons without a set and is muted while these hands play.
    public const string LegacyLayerName = "Upper_Body_Layer";

    private readonly Animator _body;
    private readonly int _handsLayer;
    private readonly int _legacyLayer;
    private readonly HandsClipPlayer _bodyClips;
    private readonly Rig _aimRig;
    private readonly Rig _leftHandRig;
    private readonly RuntimeAnimatorController _itemController;

    private ItemAnimationSet _item;
    private HandsClipPlayer _itemClips;
    private bool _magazineEmpty;
    private bool _poseNeedsApply;
    private ItemAction _pose;

    private uint _seenSequence;
    private bool _moveNeedsRestart;
    private ItemAction _move;
    private float _moveSecondsLeft;

    // itemController: the item Animator's slot layout (Pose, Move_A, Move_B), shared by every item model.
    public ThirdPersonHands(Animator body, Rig aimRig, Rig leftHandRig, RuntimeAnimatorController itemController)
    {
        _body = body;
        _aimRig = aimRig;
        _leftHandRig = leftHandRig;
        _itemController = itemController;

        _handsLayer = body ? body.GetLayerIndex(HandsLayerName) : -1;
        _legacyLayer = body ? body.GetLayerIndex(LegacyLayerName) : -1;
        if (_handsLayer < 0)
        {
            AppLog.LogError(LogChannel.Animation, $"Third-person hands need a '{HandsLayerName}' layer on the body controller.", body);
            return;
        }

        _bodyClips = new HandsClipPlayer(body, _handsLayer);
        IsValid = _bodyClips.IsValid;
    }

    public bool IsValid { get; }
    public bool IsEquipped => _item;
    public ItemAction CurrentMove => _move;

    // The item model's WeaponAnimator is switched off: its Animator now plays the set's item clips.
    public void Equip(ItemAnimationSet item, WeaponInstance itemModel)
    {
        if (!IsValid) return;

        _item = item;
        _pose = null;
        _move = null;
        _poseNeedsApply = true;
        _moveNeedsRestart = true;
        _itemClips = BindItemAnimator(itemModel);
    }

    public void Unequip()
    {
        if (!_item) return;

        StopMove(0f);
        _item = null;
        _itemClips = null;
        _pose = null;
        // The body can already be gone when the player is torn down.
        if (_body) SetLayerWeight(_handsLayer, 0f);
    }

    // leftHandAvailability: 0 while the left hand is busy with something else (a carried bag), else 1.
    public void Apply(in HandsPose pose, bool downed, float leftHandAvailability, float deltaTime)
    {
        if (!_item) return;

        SetLayerWeight(_handsLayer, downed ? 0f : 1f);
        if (_legacyLayer >= 0) SetLayerWeight(_legacyLayer, 0f);

        ApplyPose(pose.MagazineEmpty);
        ApplyMove(pose, deltaTime);
        ApplyRigs(pose.ActionProgress, downed, leftHandAvailability);
    }

    private HandsClipPlayer BindItemAnimator(WeaponInstance itemModel)
    {
        if (!itemModel || !_itemController) return null;

        var legacyAnimator = itemModel.GetComponent<WeaponAnimator>();
        if (legacyAnimator) legacyAnimator.enabled = false;

        var animator = itemModel.GetComponentInChildren<Animator>(true);
        if (!animator) return null;

        animator.runtimeAnimatorController = _itemController;
        animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        var clips = new HandsClipPlayer(animator);
        return clips.IsValid ? clips : null;
    }

    private void ApplyPose(bool magazineEmpty)
    {
        if (!_poseNeedsApply && magazineEmpty == _magazineEmpty) return;

        _poseNeedsApply = false;
        _magazineEmpty = magazineEmpty;
        _pose = _item.Find(magazineEmpty ? ItemActionNames.IdleEmpty : ItemActionNames.Idle);
        if (_pose == null) return;

        _bodyClips.SetPose(_pose.ThirdPersonBody);
        _itemClips?.SetPose(_pose.ThirdPersonItem);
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
            // A restart after re-equipping continues the same action without fading in again.
            StartMove(pose, fadeIn: !restart);
            return;
        }

        if (_move == null) return;

        _moveSecondsLeft -= deltaTime;
        if (_moveSecondsLeft <= 0f && !ItemActionNames.HoldsLastFrame(_move.Name))
            StopMove(_move.FadeOut);
    }

    private void StartMove(in HandsPose pose, bool fadeIn)
    {
        var action = _item.Find(pose.ActionName);
        if (pose.ActionProgress >= 1f || action == null || action.Kind != ItemActionKind.Move || !action.HasThirdPerson)
        {
            // Nothing to show in third person for this action: the body keeps its hold.
            StopMove(_move != null ? _move.FadeOut : 0f);
            return;
        }

        var duration = pose.ActionDuration > 0f ? pose.ActionDuration : action.ThirdPersonDuration;
        var progress = Mathf.Clamp01(pose.ActionProgress);
        var fade = fadeIn ? action.FadeIn : 0f;

        // A move without a body clip (e.g. only the slide moving) leaves the body in its hold.
        if (action.ThirdPersonBody) _bodyClips.PlayMove(action.ThirdPersonBody, progress, duration, fade);
        else _bodyClips.StopMove(fade);

        if (_itemClips != null)
        {
            if (action.ThirdPersonItem) _itemClips.PlayMove(action.ThirdPersonItem, progress, duration, fade);
            else _itemClips.StopMove(fade);
        }

        _move = action;
        _moveSecondsLeft = (1f - progress) * duration;
    }

    private void StopMove(float fadeSeconds)
    {
        if (_move == null) return;

        _move = null;
        _bodyClips.StopMove(fadeSeconds);
        _itemClips?.StopMove(fadeSeconds);
    }

    // The aim rig bends the spine toward the aim target; a body move animates the spine itself, so aim steps aside.
    private void ApplyRigs(float actionProgress, bool downed, float leftHandAvailability)
    {
        var bodyMovePlaying = _move != null && _move.ThirdPersonBody;
        if (_aimRig) _aimRig.weight = downed || bodyMovePlaying ? 0f : 1f;

        if (!_leftHandRig) return;
        var source = _move ?? _pose;
        var grip = source != null ? source.LeftHandWeightAt(_move != null ? actionProgress : 0f) : 0f;
        _leftHandRig.weight = downed ? 0f : grip * Mathf.Clamp01(leftHandAvailability);
    }

    private void SetLayerWeight(int layer, float weight)
    {
        if (!Mathf.Approximately(_body.GetLayerWeight(layer), weight))
            _body.SetLayerWeight(layer, weight);
    }
}
}
