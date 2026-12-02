namespace Project.Combat.Weapons
{
// What the server does when the owner asks for a weapon slot. A swap is two timed actions: holster the active
// weapon, then (when that ends) switch slots and equip the new one. Kept apart from networking so it can be tested.
public static class WeaponSwap
{
    public enum Decision
    {
        // Already there, or already on the way there.
        Ignore,
        // Start putting the active weapon away (also cancels a reload or an equip in progress).
        StartHolster,
        // Keep holstering, but switch to the newly requested slot when it ends.
        RetargetHolster,
        // Changed their mind mid-holster: bring the active weapon back up.
        RaiseActive
    }

    public static Decision OnRequest(WeaponActionState action, WeaponSlot active, WeaponSlot pending, WeaponSlot requested)
    {
        if (action == WeaponActionState.Holstering)
        {
            if (requested == active) return Decision.RaiseActive;
            return requested == pending ? Decision.Ignore : Decision.RetargetHolster;
        }

        return requested == active ? Decision.Ignore : Decision.StartHolster;
    }
}
}
