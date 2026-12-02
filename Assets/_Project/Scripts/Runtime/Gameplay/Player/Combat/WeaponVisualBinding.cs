using System;
using Project.Combat.Weapons;
using Project.Definitions.Weapons;
using UnityEngine;

namespace Project.Player.Combat
{
public sealed class WeaponVisualBinding : IDisposable
{
    private WeaponInstance _weaponInstance;
    private bool _disposed;

    public WeaponInstance Instance => _weaponInstance;
    public bool IsLoaded => !_disposed && _weaponInstance;

    public static WeaponVisualBinding Create(GameObject prefab, WeaponDefinition definition,
        Transform socket, bool activateOnLoad = true)
    {
        if (!definition) throw new ArgumentNullException(nameof(definition));
        if (!socket) throw new ArgumentNullException(nameof(socket));
        if (!prefab) throw new ArgumentException($"Weapon '{definition.Id}' requires an assigned prefab.", nameof(prefab));
        if (!prefab.TryGetComponent<WeaponInstance>(out _))
            throw new InvalidOperationException($"Weapon '{definition.Id}' prefab requires WeaponInstance on its root.");

        var instance = UnityEngine.Object.Instantiate(prefab, socket, false);
        try
        {
            if (!activateOnLoad) instance.SetActive(false);
            var weapon = instance.GetComponent<WeaponInstance>();
            weapon.Initialize(definition);
            return new WeaponVisualBinding { _weaponInstance = weapon };
        }
        catch
        {
            if (instance)
            {
                instance.SetActive(false);
                UnityEngine.Object.Destroy(instance);
            }
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var weapon = _weaponInstance;
        _weaponInstance = null;

        if (weapon)
        {
            weapon.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(weapon.gameObject);
        }
    }
}
}
