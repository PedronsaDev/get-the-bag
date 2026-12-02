namespace Project.Definitions.Items
{
// The action names gameplay asks for. Items may add their own; these are the ones code refers to.
public static class ItemActionNames
{
    public const string Idle = "Idle";
    public const string IdleEmpty = "Idle.Empty";
    public const string Fire = "Fire";
    public const string Reload = "Reload";
    public const string ReloadEmpty = "Reload.Empty";
    public const string Equip = "Equip";
    public const string Holster = "Holster";
    public const string Inspect = "Inspect";

    // A finished holster stays put away until the swap arrives, so the old item never pops back up.
    public static bool HoldsLastFrame(string actionName) => actionName == Holster;
}
}
