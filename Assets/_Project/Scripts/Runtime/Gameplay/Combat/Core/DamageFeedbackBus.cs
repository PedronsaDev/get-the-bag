using System;
using UnityEngine;

namespace Project.Combat.Core
{
/// <summary>
/// Client-side broadcast of every damage result as each observer receives it, so presentation such as hit
/// markers can react without holding a reference to every health component.
/// </summary>
public static class DamageFeedbackBus
{
    public static event Action<DamageResult> OnDamageConfirmed;

    public static void Raise(in DamageResult result)
    {
        OnDamageConfirmed?.Invoke(result);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        OnDamageConfirmed = null;
    }
}
}
