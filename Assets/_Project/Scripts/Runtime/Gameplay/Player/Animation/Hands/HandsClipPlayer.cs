using Project.Logging;
using UnityEngine;

namespace Project.Player.Animation
{
// Plays item clips on a hands controller laid out as: Pose (loop) plus Move_A / Move_B (one-shots).
// The controller only holds placeholder clips; real clips are swapped in through an override controller.
// Moves alternate between A and B so a new move never replaces the clip of the state that is fading out.
public sealed class HandsClipPlayer
{
    public const string PoseSlotClipName = "SLOT_Pose";
    public const string MoveASlotClipName = "SLOT_Move_A";
    public const string MoveBSlotClipName = "SLOT_Move_B";

    private static readonly int PoseState = Animator.StringToHash("Pose");
    private static readonly int MoveAState = Animator.StringToHash("Move_A");
    private static readonly int MoveBState = Animator.StringToHash("Move_B");
    private static readonly int MoveASpeed = Animator.StringToHash("MoveSpeed_A");
    private static readonly int MoveBSpeed = Animator.StringToHash("MoveSpeed_B");

    private readonly Animator _animator;
    private readonly int _layer;
    private readonly AnimatorOverrideController _overrides;
    private readonly AnimationClip _poseSlot;
    private readonly AnimationClip _moveASlot;
    private readonly AnimationClip _moveBSlot;

    private bool _nextMoveIsA = true;

    public bool IsValid { get; }
    public bool IsMoving { get; private set; }

    public HandsClipPlayer(Animator animator, int layer = 0)
    {
        _animator = animator;
        _layer = layer;

        if (!animator || !animator.runtimeAnimatorController)
        {
            AppLog.LogError(LogChannel.Animation, "Hands clip player needs an Animator with a hands controller.", animator);
            return;
        }

        var controller = animator.runtimeAnimatorController;
        _poseSlot = FindSlotClip(controller, PoseSlotClipName);
        _moveASlot = FindSlotClip(controller, MoveASlotClipName);
        _moveBSlot = FindSlotClip(controller, MoveBSlotClipName);

        if (!_poseSlot || !_moveASlot || !_moveBSlot)
        {
            AppLog.LogError(LogChannel.Animation,
                $"Hands controller '{controller.name}' must use the placeholder clips {PoseSlotClipName}, {MoveASlotClipName} and {MoveBSlotClipName}.",
                animator);
            return;
        }

        // The body Animator already runs an override controller for its other layers; the slots share it.
        if (controller is AnimatorOverrideController existing)
        {
            _overrides = existing;
        }
        else
        {
            _overrides = new AnimatorOverrideController(controller);
            animator.runtimeAnimatorController = _overrides;
        }

        IsValid = true;
    }

    public void SetPose(AnimationClip clip)
    {
        if (!IsValid || !clip) return;
        if (_overrides[_poseSlot] == clip) return;

        _overrides[_poseSlot] = clip;
    }

    // progress: 0..1 through the gameplay action; duration: gameplay length in seconds.
    // The clip is stretched to the gameplay duration and starts at the matching point.
    public void PlayMove(AnimationClip clip, float progress, float duration, float fadeSeconds)
    {
        if (!IsValid || !clip || clip.length <= 0f || duration <= 0f) return;

        var useA = _nextMoveIsA;
        _nextMoveIsA = !_nextMoveIsA;

        _overrides[useA ? _moveASlot : _moveBSlot] = clip;
        _animator.SetFloat(useA ? MoveASpeed : MoveBSpeed, clip.length / duration);

        var state = useA ? MoveAState : MoveBState;
        var startProgress = Mathf.Clamp01(progress);
        // The fixed-time offset is measured on the speed-adjusted state, so it is gameplay seconds, not clip seconds.
        if (fadeSeconds <= 0f)
            _animator.Play(state, _layer, startProgress);
        else
            _animator.CrossFadeInFixedTime(state, fadeSeconds, _layer, startProgress * duration);

        IsMoving = true;
    }

    public void StopMove(float fadeSeconds)
    {
        if (!IsValid || !IsMoving) return;

        IsMoving = false;
        if (fadeSeconds <= 0f)
            _animator.Play(PoseState, _layer, 0f);
        else
            _animator.CrossFadeInFixedTime(PoseState, fadeSeconds, _layer);
    }

    private static AnimationClip FindSlotClip(RuntimeAnimatorController controller, string clipName)
    {
        foreach (var clip in controller.animationClips)
        {
            if (clip && clip.name == clipName)
                return clip;
        }

        return null;
    }
}
}
