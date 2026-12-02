using Project.Definitions.Items;
using Project.Player.Animation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Project.Development
{
// Stands in for gameplay so FirstPersonHands can be tried in a scene without the network or the player prefab.
// Keys: LMB or F fire, RMB aim, R reload, X cancel, 1/2/3 select item slot, mouse moves the camera.
public sealed class DEV_FirstPersonHandsDriver : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private FirstPersonHands _hands;
    [SerializeField] private Transform _camera;

    [Header("Fake Gameplay")]
    [Tooltip("Item per number key. An empty slot means empty hands.")]
    [SerializeField] private ItemAnimationSet[] _itemSlots = new ItemAnimationSet[2];
    [SerializeField, Min(1)] private int _magazineSize = 12;
    [SerializeField, Min(0.1f)] private float _reloadSeconds = 1.6f;
    [SerializeField, Min(0.05f)] private float _fireSeconds = 0.45f;
    [SerializeField, Min(0f)] private float _lookSensitivity = 0.1f;
    [SerializeField, Range(20f, 120f)] private float _hipFov = 75f;

    private int _slot;
    private bool _aimHeld;
    private Camera _cameraLens;
    private int _ammo;
    private uint _sequence;
    private string _actionName;
    private float _actionStartedAt;
    private float _actionDuration;
    private bool _reloading;
    private float _yaw;
    private float _pitch;

    public int Ammo => _ammo;
    public string ActionName => _actionName;

    // Lets a test or a console hold aim without a mouse.
    public bool ForceAim { get; set; }

    private void Start()
    {
        _ammo = _magazineSize;
        if (_camera)
        {
            _cameraLens = _camera.GetComponent<Camera>();
            var angles = _camera.eulerAngles;
            _yaw = angles.y;
            _pitch = angles.x;
        }
    }

    private void Update()
    {
        ReadActionKeys();
        FinishReloadWhenDone();

        var pose = BuildPose();
        _hands.Apply(pose, Time.deltaTime);
    }

    private void LateUpdate()
    {
        var look = ReadLook();
        RotateCamera(look);
        _hands.ApplyProcedural(look, ReadMove(), Time.deltaTime);
        ApplyAimFov();
    }

    private void ApplyAimFov()
    {
        if (!_cameraLens) return;

        var aimFov = _hands.AimFov > 0f ? _hands.AimFov : _hipFov;
        _cameraLens.fieldOfView = Mathf.Lerp(_hipFov, aimFov, Mathf.SmoothStep(0f, 1f, _hands.AimProgress));
    }

    public void Fire()
    {
        if (_reloading || _ammo <= 0 || !CurrentItem) return;

        _ammo--;
        StartAction(ItemActionNames.Fire, _fireSeconds);
    }

    public void Reload()
    {
        if (_reloading || _ammo == _magazineSize || !CurrentItem) return;

        _reloading = true;
        StartAction(_ammo == 0 ? ItemActionNames.ReloadEmpty : ItemActionNames.Reload, _reloadSeconds);
    }

    public void CancelAction()
    {
        _reloading = false;
        _actionName = null;
    }

    public void SelectSlot(int slot)
    {
        if (slot < 0 || slot >= _itemSlots.Length) return;

        _slot = slot;
        CancelAction();
    }

    private ItemAnimationSet CurrentItem => _itemSlots.Length > 0 ? _itemSlots[_slot] : null;

    private void StartAction(string actionName, float duration)
    {
        _sequence++;
        _actionName = actionName;
        _actionStartedAt = Time.time;
        _actionDuration = duration;
    }

    private void FinishReloadWhenDone()
    {
        if (!_reloading || Time.time - _actionStartedAt < _actionDuration) return;

        _reloading = false;
        _ammo = _magazineSize;
        _actionName = null;
    }

    private HandsPose BuildPose()
    {
        var elapsed = Time.time - _actionStartedAt;
        return new HandsPose
        {
            Item = CurrentItem,
            ActionName = _actionName,
            ActionSequence = _sequence,
            ActionProgress = _actionDuration > 0f ? Mathf.Clamp01(elapsed / _actionDuration) : 0f,
            ActionDuration = _actionDuration,
            MagazineEmpty = _ammo == 0,
            Aiming = (_aimHeld || ForceAim) && !_reloading
        };
    }

    private void ReadActionKeys()
    {
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;

        if ((keyboard != null && keyboard.fKey.wasPressedThisFrame) || (mouse != null && mouse.leftButton.wasPressedThisFrame))
            Fire();
        _aimHeld = mouse != null && mouse.rightButton.isPressed;
        if (keyboard == null) return;

        if (keyboard.rKey.wasPressedThisFrame) Reload();
        if (keyboard.xKey.wasPressedThisFrame) CancelAction();
        if (keyboard.digit1Key.wasPressedThisFrame) SelectSlot(0);
        if (keyboard.digit2Key.wasPressedThisFrame) SelectSlot(1);
        if (keyboard.digit3Key.wasPressedThisFrame) SelectSlot(2);
    }

    private Vector2 ReadLook()
    {
        var mouse = Mouse.current;
        return mouse != null ? mouse.delta.ReadValue() * _lookSensitivity : Vector2.zero;
    }

    private static Vector2 ReadMove()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null) return Vector2.zero;

        var x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
        var y = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        return new Vector2(x, y);
    }

    private void RotateCamera(Vector2 look)
    {
        if (!_camera) return;

        _yaw += look.x;
        _pitch = Mathf.Clamp(_pitch - look.y, -80f, 80f);
        _camera.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
    }
}
}
