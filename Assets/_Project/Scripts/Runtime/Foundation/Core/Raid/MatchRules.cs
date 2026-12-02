using System;
using UnityEngine;

namespace Project.Core.Raid
{
/// <summary>
/// Server-authoritative match gameplay toggles (default friendly fire OFF).
/// </summary>
public static class MatchRules
{
    public static event Action<bool> OnFriendlyFireChanged;

    public static bool FriendlyFireEnabled { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        FriendlyFireEnabled = false;
        OnFriendlyFireChanged = null;
    }

    public static void SetFriendlyFire(bool enabled)
    {
        if (FriendlyFireEnabled == enabled)
            return;

        FriendlyFireEnabled = enabled;
        OnFriendlyFireChanged?.Invoke(enabled);
    }
}
}
