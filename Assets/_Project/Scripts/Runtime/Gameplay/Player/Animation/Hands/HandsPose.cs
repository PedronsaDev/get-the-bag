using Project.Definitions.Items;

namespace Project.Player.Animation
{
// What the hands are doing this frame, built once from gameplay and read by every view.
public struct HandsPose
{
    // Null when the hands are empty.
    public ItemAnimationSet Item;

    // The one-shot action being played, e.g. "Reload.Empty", or null when only the pose shows.
    public string ActionName;

    // Changes every time gameplay starts an action, so the same action twice in a row restarts.
    // 0 means no action has started yet.
    public uint ActionSequence;

    // 0..1 through the action at this frame, from the shared network clock.
    public float ActionProgress;

    // Gameplay length in seconds. 0 plays the clip at the action's own speed (e.g. Fire).
    public float ActionDuration;

    public bool MagazineEmpty;

    // Gameplay already decided aiming is allowed (not reloading, not sprinting...). Ignored if the item cannot aim.
    public bool Aiming;

    // Multiplier on how fast ADS blends in and out (weapon mods). 0 means normal speed.
    public float AimSpeed;
}
}
