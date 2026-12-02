using System.Collections.Generic;
using UnityEngine;

namespace Project.Definitions.Items
{
// Every clip an item uses, in one place: one row per action, one column per view.
[CreateAssetMenu(fileName = "ANIMSET_", menuName = "Items/Item Animation Set")]
public sealed class ItemAnimationSet : ScriptableObject
{
    [Tooltip("Model attached to the first-person arms as a child named \"Item\".")]
    [SerializeField] private GameObject _firstPersonModel;

    [Header("First Person Aim")]
    [SerializeField] private bool _canAim;
    [Tooltip("Hands offset that puts the Sight marker on the camera axis. Use \"Calibrate ADS\" instead of typing it.")]
    [SerializeField] private Vector3 _aimPosition;
    [SerializeField] private Vector3 _aimEulerAngles;
    [SerializeField, Range(20f, 120f)] private float _aimFov = 60f;
    [Tooltip("How far in front of the camera the Sight marker sits while aiming, in metres.")]
    [SerializeField, Min(0.01f)] private float _sightDistance = 0.2f;

    [Header("Actions")]
    [SerializeField] private List<ItemAction> _actions = new();

    public GameObject FirstPersonModel => _firstPersonModel;
    public bool CanAim => _canAim;
    public Vector3 AimPosition => _aimPosition;
    public Vector3 AimEulerAngles => _aimEulerAngles;
    public float AimFov => _aimFov;
    public float SightDistance => _sightDistance;
    public IReadOnlyList<ItemAction> Actions => _actions;

    // Items without third-person rows keep the old body controller until they get some.
    public bool HasThirdPerson
    {
        get
        {
            foreach (var action in _actions)
                if (action.HasThirdPerson) return true;
            return false;
        }
    }

    // "Reload.Empty" falls back to "Reload" when the item has no dedicated row. Returns null when neither exists.
    public ItemAction Find(string actionName)
    {
        if (string.IsNullOrEmpty(actionName)) return null;

        var exact = FindByPrefix(actionName, actionName.Length);
        if (exact != null) return exact;

        var variantSeparator = actionName.LastIndexOf('.');
        return variantSeparator > 0 ? FindByPrefix(actionName, variantSeparator) : null;
    }

    // Compares the first `length` characters in place, so variant fallback allocates no substring.
    private ItemAction FindByPrefix(string actionName, int length)
    {
        foreach (var action in _actions)
        {
            var name = action.Name;
            if (name != null && name.Length == length && string.CompareOrdinal(name, 0, actionName, 0, length) == 0)
                return action;
        }

        return null;
    }
}
}
