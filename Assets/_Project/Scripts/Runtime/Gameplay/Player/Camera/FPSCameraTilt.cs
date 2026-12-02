using Project.Player.Locomotion;
using UnityEngine;

namespace Project.Player.FPSCamera
{
public class FPSCameraTilt : MonoBehaviour
{
    [Header("Procedural Tilt")]
    [SerializeField] private float _strafeTilt = 1.5f;
    [SerializeField] private float _slideTilt = 4.5f;
    [SerializeField] private float _tiltSmoothness = 8f;

    [Header("References")]
    [SerializeField] private Transform _tiltPivot;
    [SerializeField] private LocomotionController _locomotionController;

    private float _currentTilt;

    private void Awake()
    {
        if (!_locomotionController)
            _locomotionController = GetComponent<LocomotionController>() ??
                                    GetComponentInParent<LocomotionController>() ??
                                    GetComponentInChildren<LocomotionController>();
    }

    public void OnUpdate(float dt)
    {
        HandleTilt(dt);
        ApplyTransforms();
    }

    private void HandleTilt(float dt)
    {
        if (!_locomotionController) return;

        var state = _locomotionController.State;
        float targetRoll = 0f;

        if (state.IsSliding)
        {
            float directionSign = Mathf.Abs(state.MoveInput.x) > 0.1f ? -Mathf.Sign(state.MoveInput.x) : 1f;
            float speedScale = _locomotionController.Motor
                ? Mathf.Clamp01(_locomotionController.Motor.BaseVelocity.magnitude / 6f)
                : 1f;
            targetRoll = _slideTilt * directionSign * Mathf.Lerp(0.4f, 1f, speedScale);
        }
        else if (state.Phase == LocomotionPhase.Grounded)
        {
            targetRoll = -state.MoveInput.x * _strafeTilt;
        }

        _currentTilt = Mathf.Lerp(_currentTilt, targetRoll, 1f - Mathf.Exp(-_tiltSmoothness * dt));
    }

    private void ApplyTransforms()
    {
        if (_tiltPivot)
            _tiltPivot.localRotation = Quaternion.Euler(0f, 0f, _currentTilt);
    }
}
}
