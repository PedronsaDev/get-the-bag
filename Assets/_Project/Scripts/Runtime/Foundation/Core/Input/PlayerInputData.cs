using UnityEngine;

namespace Project.Core.Input
{
public struct PlayerInputData
{
    public Vector2 MoveVector;
    public Vector2 LookVector;

    public bool JumpPressed;
    public bool JumpHeld;
    public bool SprintHeld;
    public bool CrouchHeld;

    public bool PrimaryFirePressed;
    public bool PrimaryFireHeld;

    public bool AimPressed;
    public bool AimHeld;

    public bool ReloadPressed;

    public bool InteractPressed;
    public bool InteractHeld;

    public bool DropBagHeld;
    public bool DropBagReleased;

    /// <summary>
    /// 0 = None, 1 = Primary slot, 2 = Secondary slot
    /// </summary>
    public int WeaponSlotPressed;

    public static PlayerInputData Empty => default;
}
}
