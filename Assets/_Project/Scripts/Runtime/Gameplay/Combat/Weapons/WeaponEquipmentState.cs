using System;
using PurrNet.Packing;

namespace Project.Combat.Weapons
{
public enum WeaponSlot
{
    None = 0,
    Main = 1,
    Secondary = 2
}

// Every timed action blocks firing, reloading and aiming until it ends.
public enum WeaponActionState
{
    Idle = 0,
    Reloading = 2,
    // Putting the active weapon away before a swap; the active slot changes when it ends.
    Holstering = 3,
    // Bringing the newly active weapon up after a swap.
    Equipping = 4
}

public enum ReloadVariant
{
    Normal = 0,
    Empty = 1
}

[Serializable]
public struct WeaponItemState : IPackedAuto
{
    public string WeaponId;
    public string[] AttachmentIds;
    public int MagazineAmmo;
    public int ReserveAmmo;
}

/// <summary>
/// Lightweight active-slot ammo snapshot synced per shot without re-serializing loadout IDs or attachment arrays.
/// </summary>
[Serializable]
public struct WeaponAmmoState : IPackedAuto
{
    public WeaponSlot Slot;
    public int MagazineAmmo;
    public int ReserveAmmo;
}

[Serializable]
public struct WeaponEquipmentState : IPackedAuto
{
    public WeaponItemState Main;
    public WeaponItemState Secondary;
    public WeaponSlot ActiveSlot;
    public WeaponActionState Action;
    public ReloadVariant ReloadType;

    public uint ActionSequence;
    public double ActionStartedAt;
    public float ActionDuration;

    public uint EquipRevision;

    public WeaponItemState ActiveWeapon => ActiveSlot switch
    {
        WeaponSlot.Main => Main,
        WeaponSlot.Secondary => Secondary,
        _ => default
    };
}
}
