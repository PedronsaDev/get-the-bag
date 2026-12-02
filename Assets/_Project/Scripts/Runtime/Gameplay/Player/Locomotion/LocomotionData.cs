using System;
using UnityEngine;

namespace Project.Player.Locomotion
{
public enum JumpStatus
{
    None,
    Requested,
    Executed
}

public enum LocomotionPhase
{
    Grounded,
    Airborne,
    Vaulting,
    Noclip
}

public enum VaultKind
{
    None,
    Hurdle,
    LedgeClimb
}

public struct LocomotionState
{
    public float JumpBufferTimer;
    public float TimeSinceJumpRequested;
    public float TimeSinceLastAbleToJump;
    public float TimeSinceLastJump;
    public JumpStatus CurrentJumpStatus;
    public bool HasJumped;
    public bool CoyoteJumpQueued;
    public float LandingTime;
    public LocomotionPhase Phase;
    public Vector2 MoveInput;
    public float MoveInputMagnitude;
    public bool IsSprinting;
    public bool IsCrouching;
    public bool WasCrouchingLastFrame;
    public bool IsSliding;
    public Vector3 SlideDirection;
    public float SlideTimer;
    public bool IsDowned;
    public float TargetHeight;
    public VaultKind VaultKind;
    public Vector3 VaultStartPosition;
    public Vector3 VaultApexPosition;
    public Vector3 VaultTargetPosition;
    public float VaultTimer;
    public float VaultDuration;
    public float VaultEntrySpeed;
    public Vector3 VaultInward;
    public Vector3 VaultExpectedPosition;
    public bool IsNoclipEnabled;
}

public struct VaultEvaluation
{
    public bool CanVault;
    public VaultKind Kind;
    public bool HasWallHit;
    public bool HasLedgeHit;
    public bool IsLedgeSurfaceWalkable;
    public bool IsLandingClear;
    public bool IsWallVertical;
    public RaycastHit WallHit;
    public RaycastHit LedgeHit;
    public Vector3 ApexPos;
    public Vector3 TargetFootPos;
    public Vector3 InwardDirection;
    public float LedgeHeight;
    public string FailureReason;
}
}
