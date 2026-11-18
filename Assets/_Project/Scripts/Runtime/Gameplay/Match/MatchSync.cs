namespace Project.Match
{
internal static class MatchSync
{
    // Countdowns change every frame but are shown in whole seconds, so a few updates a second is enough.
    // PurrNet still sends the latest value once the interval passes. Applied in code because existing
    // scenes and prefabs already serialize the SyncVar interval as 0.
    public const float CountdownSendInterval = 0.25f;
}
}
