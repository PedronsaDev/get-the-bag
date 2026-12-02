using System.Collections.Generic;
using UnityEngine;

namespace Project.Core.Interaction
{
public interface IInteractable
{
    string TargetName { get; }
    string Subtext { get; }
    Color AccentColor { get; }
    InteractionPriority Priority { get; }

    /// <summary>Optional reach override in meters. Values &lt;= 0 use the interactor's default range.</summary>
    float MaxRange { get; }

    /// <summary>World point used for distance checks, look-around holds, and scene gizmos.</summary>
    Transform FocusTransform { get; }

    void PopulateOptions(in InteractionContext context, List<InteractionOption> options);
    void OnInteract(in InteractionContext context, in InteractionOption option);
    void OnHoldStart(in InteractionContext context, in InteractionOption option);
    void OnHoldCancel(in InteractionContext context, in InteractionOption option);
    void OnHoverEnter(in InteractionContext context);
    void OnHoverExit(in InteractionContext context);
}
}
