using System;
using Project.Combat.Weapons;
using Project.Definitions.Items;
using Project.Definitions.Weapons;
using Project.Player.Animation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Project.Player.Combat
{
// The local player's first-person weapon on the shared arms, for weapons that have an ItemAnimationSet.
// PlayerWeaponPresenter decides when to equip and builds the HandsPose; this shows it.
public sealed class FirstPersonHandsView
{
    private readonly FirstPersonHands _hands;

    private ItemAnimationSet _item;
    private WeaponInstance _weapon;

    public FirstPersonHandsView(FirstPersonHands handsPrefab, Transform socket)
    {
        _hands = Object.Instantiate(handsPrefab, socket, false);
        _hands.Arms.Animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        _hands.gameObject.SetActive(false);
    }

    public bool IsEquipped => _item;
    public bool CanAim => _item && _item.CanAim;
    public float AimProgress => _hands.AimProgress;
    public float AimFov => _hands.AimFov;
    public GameObject Root => _hands.gameObject;
    public Transform ArmsRoot => _hands.Arms.transform;

    // The item model's WeaponInstance: fire point, muzzle flash and ammo, like the old first-person prefab.
    public WeaponInstance Weapon => _weapon;

    public WeaponInstance Equip(ItemAnimationSet item, WeaponDefinition definition)
    {
        if (!item) throw new ArgumentNullException(nameof(item));

        _hands.gameObject.SetActive(true);
        _item = item;
        _hands.Apply(new HandsPose { Item = item }, 0f);

        _weapon = _hands.Arms.Item ? _hands.Arms.Item.GetComponent<WeaponInstance>() : null;
        if (!_weapon)
            throw new InvalidOperationException($"Weapon '{definition.Id}' first-person item model needs WeaponInstance on its root.");

        _weapon.Initialize(definition);
        return _weapon;
    }

    public void Unequip()
    {
        _item = null;
        _weapon = null;
        // The hands are a child of the player, so they can already be gone when the player is torn down.
        if (!_hands) return;

        _hands.Apply(default, 0f);
        _hands.ResetPose();
        _hands.gameObject.SetActive(false);
    }

    public void Tick(in HandsPose pose, float deltaTime)
    {
        if (_item) _hands.Apply(pose, deltaTime);
    }

    public void TickProcedural(Vector2 lookDelta, Vector2 moveInput, float deltaTime)
    {
        if (_item) _hands.ApplyProcedural(lookDelta, moveInput, deltaTime);
    }

    public void Destroy()
    {
        if (_hands) Object.Destroy(_hands.gameObject);
    }
}
}
