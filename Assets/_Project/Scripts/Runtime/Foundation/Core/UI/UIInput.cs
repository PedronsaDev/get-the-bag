using System;
using UnityEngine;

namespace Project.Core.UI
{
public static class UIInput
{
    public static event Action OnCancel;

    public static bool CancelPressed { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        OnCancel = null;
        CancelPressed = false;
    }

    public static void TriggerCancel() => OnCancel?.Invoke();
}
}
