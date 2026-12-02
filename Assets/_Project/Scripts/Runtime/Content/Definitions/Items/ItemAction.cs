using System;
using UnityEngine;

namespace Project.Definitions.Items
{
public enum ItemActionKind
{
    // Loops while nothing else plays: Idle, Idle.Empty, Sprint, Carry.
    Pose,
    // Plays once, stretched to the gameplay duration: Fire, Reload, Equip, Inspect.
    Move
}

// One row of an ItemAnimationSet: everything every view needs to show one action of one item.
[Serializable]
public sealed class ItemAction
{
    [Tooltip("Action name gameplay asks for, e.g. \"Reload\" or \"Reload.Empty\". \"X.Y\" falls back to \"X\".")]
    [SerializeField] private string _name;
    [SerializeField] private ItemActionKind _kind;

    [Header("First Person")]
    [Tooltip("Arms and item together. Item parts are animated through \"Item/...\" paths.")]
    [SerializeField] private AnimationClip _firstPerson;

    [Header("Third Person")]
    [SerializeField] private AnimationClip _thirdPersonBody;
    [SerializeField] private AnimationClip _thirdPersonItem;
    [Tooltip("Left hand IK weight over the action (x = progress 0..1). Empty means 1 for poses and 0 for moves.")]
    [SerializeField] private AnimationCurve _leftHandWeight = new();

    [Header("Timing")]
    [Tooltip("Playback speed when gameplay gives no duration (e.g. Fire). Gameplay durations such as reload time win.")]
    [SerializeField, Min(0.01f)] private float _speed = 1f;

    [Header("Blending")]
    [SerializeField, Min(0f)] private float _fadeIn = 0.1f;
    [SerializeField, Min(0f)] private float _fadeOut = 0.15f;
    [Tooltip("Fade out procedural sway while this plays, for actions that need steady hands (reloads, inspects).")]
    [SerializeField] private bool _calmsSway;

    [Header("Procedural")]
    [Tooltip("First-person recoil kick when this action starts. 0 = none, 1 = one normal shot.")]
    [SerializeField, Min(0f)] private float _recoilKick;

    public string Name => _name;
    public ItemActionKind Kind => _kind;
    public AnimationClip FirstPerson => _firstPerson;
    public AnimationClip ThirdPersonBody => _thirdPersonBody;
    public AnimationClip ThirdPersonItem => _thirdPersonItem;
    public AnimationCurve LeftHandWeight => _leftHandWeight;
    public float Speed => _speed > 0f ? _speed : 1f;

    // How long the first-person clip lasts when gameplay does not set a duration.
    public float FirstPersonDuration => _firstPerson ? _firstPerson.length / Speed : 0f;

    // The same for third person: the body clip sets the length, or the item clip when there is no body clip.
    public float ThirdPersonDuration
    {
        get
        {
            var clip = _thirdPersonBody ? _thirdPersonBody : _thirdPersonItem;
            return clip ? clip.length / Speed : 0f;
        }
    }

    public bool HasThirdPerson => _thirdPersonBody || _thirdPersonItem;

    // Weight of the left hand on the item's grip at this point of the action.
    public float LeftHandWeightAt(float progress)
    {
        if (_leftHandWeight == null || _leftHandWeight.length == 0)
            return _kind == ItemActionKind.Pose ? 1f : 0f;
        return Mathf.Clamp01(_leftHandWeight.Evaluate(progress));
    }
    public float FadeIn => _fadeIn;
    public float FadeOut => _fadeOut;
    public bool CalmsSway => _calmsSway;
    public float RecoilKick => _recoilKick;
}
}
