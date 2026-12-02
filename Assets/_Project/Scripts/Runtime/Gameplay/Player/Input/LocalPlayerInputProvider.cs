using System;
using Project.Core.Input;
using Project.Core.UI;
using Project.Logging;
using PurrNet;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Project.Player.Input
{
// Runs before PlayerFacade (-100), Camera (0), and Locomotion (10) so gameplay systems read one cached frame snapshot.
[DefaultExecutionOrder(-200)]
public class LocalPlayerInputProvider : NetworkBehaviour, IPlayerInputProvider
{
    [Header("Settings")]
    [SerializeField] private float _lookSensitivity = 0.5f;
    [SerializeField] private bool _invertY;
    [SerializeField] private bool _enableCursorLock = true;

    public float SensitivityMultiplier { get; set; } = 1.0f;

    public float LookSensitivity
    {
        get => _lookSensitivity;
        set => _lookSensitivity = value;
    }

    public bool InvertY
    {
        get => _invertY;
        set => _invertY = value;
    }

    [Header("Input Action Asset")]
    [SerializeField] private InputActionAsset _inputActions;

    [Header("Action Map Configuration")]
    [SerializeField] private string _playerActionMapName = "Player";
    [SerializeField] private string _uiActionMapName = "UI";

    private InputActionMap _playerMap;
    private InputActionMap _uiMap;

    private InputAction _moveAction;
    private InputAction _lookAction;
    private InputAction _attackAction;
    private InputAction _aimAction;
    private InputAction _reloadAction;
    private InputAction _interactAction;
    private InputAction _crouchAction;
    private InputAction _jumpAction;
    private InputAction _sprintAction;
    private InputAction _slot1Action;
    private InputAction _slot2Action;
    private InputAction _dropBagAction;
    private InputAction _cancelAction;

    private PlayerInputData _cachedInput;
    private int _cachedFrame = -1;
    private InputControlPrompt _interactPrompt = InputControlPrompt.DefaultInteract;

    public InputControlPrompt InteractPrompt => _interactPrompt;
    public string InteractKeyDisplayName => _interactPrompt.DisplayName;
    public InputDeviceFamily ActiveDeviceFamily => _interactPrompt.DeviceFamily;
    public event Action<string> OnInteractKeyDisplayNameChanged;
    public event Action<InputControlPrompt> OnInteractPromptChanged;

    protected override void OnSpawned()
    {
        enabled = isOwner;
        if (!isOwner)
            return;

        UIBlockerSystem.CursorLockPolicy = ApplyCursorLockState;

        if (_enableCursorLock && !UIBlockerSystem.IsCursorUnlocked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        else
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        InitializeActions();
        _playerMap?.Enable();
        _uiMap?.Enable();
        InputSystem.onActionChange += HandleActionChange;
        RefreshInteractKeyDisplayName();
        _cachedFrame = -1;
        _cachedInput = PlayerInputData.Empty;
    }

    protected override void OnDespawned()
    {
        if (!isOwner)
            return;

        InputSystem.onActionChange -= HandleActionChange;

        if (UIBlockerSystem.CursorLockPolicy == ApplyCursorLockState)
            UIBlockerSystem.CursorLockPolicy = null;

        _playerMap?.Disable();
        _uiMap?.Disable();
        _cachedInput = PlayerInputData.Empty;
        _cachedFrame = -1;
    }

    protected override void OnDestroy()
    {
        InputSystem.onActionChange -= HandleActionChange;
        base.OnDestroy();
    }

    private void InitializeActions()
    {
        if (!_inputActions)
        {
            AppLog.LogWarning(LogChannel.Player,
                $"[{nameof(LocalPlayerInputProvider)}] No InputActionAsset assigned on {gameObject.name}.", this);
            return;
        }

        _playerMap = _inputActions.FindActionMap(_playerActionMapName);
        _uiMap = _inputActions.FindActionMap(_uiActionMapName);
        if (_playerMap == null)
        {
            AppLog.LogError(LogChannel.Player,
                $"[{nameof(LocalPlayerInputProvider)}] Action map '{_playerActionMapName}' not found in InputActionAsset!",
                this);
            return;
        }

        _moveAction = _playerMap.FindAction("Move");
        _lookAction = _playerMap.FindAction("Look");
        _attackAction = _playerMap.FindAction("Attack");
        _aimAction = _playerMap.FindAction("Aim");
        _reloadAction = _playerMap.FindAction("Reload");
        _interactAction = _playerMap.FindAction("Interact");
        _crouchAction = _playerMap.FindAction("Crouch");
        _jumpAction = _playerMap.FindAction("Jump");
        _sprintAction = _playerMap.FindAction("Sprint");
        _slot1Action = _playerMap.FindAction("WeaponSlot1");
        _slot2Action = _playerMap.FindAction("WeaponSlot2");
        _dropBagAction = _playerMap.FindAction("DropBag");

        if (_uiMap != null)
            _cancelAction = _uiMap.FindAction("Cancel");
    }

    private void Update()
    {
        if (!isOwner) return;

        RefreshActiveDeviceIfChanged();
        UpdateUIInputs();
        RefreshFrameInput();
    }

    private void UpdateUIInputs()
    {
        if (PedronsaDev.Console.Console.IsOpen)
        {
            UIInput.CancelPressed = false;
            return;
        }

        bool cancelPressed = _cancelAction != null && _cancelAction.WasPressedThisFrame();
        UIInput.CancelPressed = cancelPressed;

        if (!cancelPressed)
            return;

        // Close any open cancelable window first; only fire OnCancel (e.g. open Pause menu) if nothing closed.
        if (!UIBlockerSystem.TryCloseTopBlocker())
            UIInput.TriggerCancel();
    }

    public PlayerInputData GetCurrentInput()
    {
        if (!isOwner)
            return PlayerInputData.Empty;

        if (_cachedFrame != Time.frameCount)
            RefreshFrameInput();

        return _cachedInput;
    }

    private void RefreshFrameInput()
    {
        _cachedFrame = Time.frameCount;

        if (PedronsaDev.Console.Console.IsOpen)
        {
            _cachedInput = PlayerInputData.Empty;
            return;
        }

        bool movementBlocked = UIBlockerSystem.IsMovementBlocked;
        bool lookBlocked = UIBlockerSystem.IsLookBlocked;
        bool actionsBlocked = UIBlockerSystem.IsActionsBlocked;

        Vector2 rawLook = lookBlocked ? Vector2.zero : (_lookAction?.ReadValue<Vector2>() ?? Vector2.zero);
        float scaledLookSensitivity = _lookSensitivity * 0.1f * SensitivityMultiplier;
        Vector2 scaledLook = new Vector2(
            rawLook.x * scaledLookSensitivity,
            rawLook.y * scaledLookSensitivity * (_invertY ? -1f : 1f)
        );

        Vector2 moveVector = movementBlocked ? Vector2.zero : (_moveAction?.ReadValue<Vector2>() ?? Vector2.zero);

        _cachedInput = new PlayerInputData
        {
            MoveVector = moveVector,
            LookVector = scaledLook,

            JumpPressed = !actionsBlocked && _jumpAction != null && _jumpAction.WasPressedThisFrame(),
            JumpHeld = !actionsBlocked && _jumpAction != null && _jumpAction.IsPressed(),
            SprintHeld = !movementBlocked && _sprintAction != null && _sprintAction.IsPressed(),
            CrouchHeld = !movementBlocked && _crouchAction != null && _crouchAction.IsPressed(),

            PrimaryFirePressed = !actionsBlocked && _attackAction != null && _attackAction.WasPressedThisFrame(),
            PrimaryFireHeld = !actionsBlocked && _attackAction != null && _attackAction.IsPressed(),
            AimPressed = !actionsBlocked && _aimAction != null && _aimAction.WasPressedThisFrame(),
            AimHeld = !actionsBlocked && _aimAction != null && _aimAction.IsPressed(),

            ReloadPressed = !actionsBlocked && _reloadAction != null && _reloadAction.WasPressedThisFrame(),

            InteractPressed = !actionsBlocked && _interactAction != null && _interactAction.WasPressedThisFrame(),
            InteractHeld = !actionsBlocked && _interactAction != null && _interactAction.IsPressed(),

            DropBagHeld = !actionsBlocked && _dropBagAction != null && _dropBagAction.IsPressed(),
            DropBagReleased = !actionsBlocked && _dropBagAction != null && _dropBagAction.WasReleasedThisFrame(),

            WeaponSlotPressed = actionsBlocked ? 0 : GetWeaponSlotPressed(),
        };
    }

    private void ApplyCursorLockState()
    {
        if (_enableCursorLock)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        else
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    private int GetWeaponSlotPressed()
    {
        if (_slot1Action != null && _slot1Action.WasPressedThisFrame()) return 1;
        if (_slot2Action != null && _slot2Action.WasPressedThisFrame()) return 2;
        return 0;
    }

    public void RegisterUIBlocker(IInputBlocker blocker) => UIBlockerSystem.Register(blocker);

    public void UnregisterUIBlocker(IInputBlocker blocker) => UIBlockerSystem.Unregister(blocker);

    private void HandleActionChange(object obj, InputActionChange change)
    {
        if (change is InputActionChange.BoundControlsChanged or InputActionChange.ActionPerformed)
        {
            if (change == InputActionChange.ActionPerformed && obj is InputAction performed && performed != _interactAction)
                return;

            RefreshInteractKeyDisplayName();
        }
    }

    public InputControlPrompt ResolveActionPrompt(string actionName)
    {
        var action = _playerMap?.FindAction(actionName);
        return ResolveBindingPrompt(action, DetectActiveDeviceFamily());
    }

    private void RefreshActiveDeviceIfChanged()
    {
        var currentFamily = DetectActiveDeviceFamily();
        if (currentFamily != _interactPrompt.DeviceFamily)
            RefreshInteractKeyDisplayName();
    }

    public void RefreshInteractKeyDisplayName()
    {
        var resolved = ResolveBindingPrompt(_interactAction, DetectActiveDeviceFamily());
        if (_interactPrompt.Equals(resolved))
            return;

        bool labelChanged = !string.Equals(_interactPrompt.DisplayName, resolved.DisplayName, StringComparison.Ordinal);
        _interactPrompt = resolved;
        OnInteractPromptChanged?.Invoke(_interactPrompt);
        if (labelChanged)
            OnInteractKeyDisplayNameChanged?.Invoke(_interactPrompt.DisplayName);
    }

    public static InputDeviceFamily DetectActiveDeviceFamily()
    {
        var gamepad = Gamepad.current;
        if (gamepad == null)
            return InputDeviceFamily.KeyboardMouse;

        double kbmLastTime = Math.Max(
            Keyboard.current?.lastUpdateTime ?? -1d,
            Mouse.current?.lastUpdateTime ?? -1d);

        if (gamepad.lastUpdateTime <= kbmLastTime)
            return InputDeviceFamily.KeyboardMouse;

        return IsPlayStationGamepad(gamepad)
            ? InputDeviceFamily.PlayStation
            : InputDeviceFamily.Xbox;
    }

    private static bool IsPlayStationGamepad(Gamepad gamepad)
    {
        if (gamepad == null) return false;

        string layout = gamepad.layout ?? string.Empty;
        string manufacturer = gamepad.description.manufacturer ?? string.Empty;
        string product = gamepad.description.product ?? string.Empty;

        return layout.IndexOf("DualShock", StringComparison.OrdinalIgnoreCase) >= 0 ||
               layout.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0 ||
               manufacturer.IndexOf("Sony", StringComparison.OrdinalIgnoreCase) >= 0 ||
               product.IndexOf("PlayStation", StringComparison.OrdinalIgnoreCase) >= 0 ||
               product.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0 ||
               product.IndexOf("DualShock", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static InputControlPrompt ResolveBindingPrompt(InputAction action, InputDeviceFamily family)
    {
        if (action == null)
            return InputControlPrompt.DefaultInteract;

        const InputBinding.DisplayStringOptions options = InputBinding.DisplayStringOptions.DontIncludeInteractions;
        string targetGroup = family == InputDeviceFamily.KeyboardMouse ? "Keyboard&Mouse" : "Gamepad";

        string controlPath = FindEffectiveBindingPath(action, targetGroup);
        string display = action.GetBindingDisplayString(options, group: targetGroup);

        if (string.IsNullOrEmpty(display))
            display = action.GetBindingDisplayString(options);

        if (string.IsNullOrEmpty(display))
            display = "F";

        int separator = display.IndexOf('|');
        if (separator > 0)
            display = display.Substring(0, separator);

        display = display.Trim();
        if (display.Length == 1)
            display = display.ToUpperInvariant();

        return new InputControlPrompt(display, controlPath, family);
    }

    private static string FindEffectiveBindingPath(InputAction action, string targetGroup)
    {
        var bindings = action.bindings;
        string fallback = string.Empty;

        for (int i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            if (binding.isComposite || binding.isPartOfComposite)
                continue;

            string path = binding.effectivePath;
            if (string.IsNullOrEmpty(path))
                continue;

            if (string.IsNullOrEmpty(fallback))
                fallback = path;

            if (!string.IsNullOrEmpty(binding.groups) &&
                binding.groups.IndexOf(targetGroup, StringComparison.OrdinalIgnoreCase) >= 0)
                return path;
        }

        return fallback;
    }
}
}
