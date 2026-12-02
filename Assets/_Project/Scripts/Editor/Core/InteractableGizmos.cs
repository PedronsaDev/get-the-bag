using Project.Core.Interaction;
using UnityEditor;
using UnityEngine;

namespace Project.Core.Editor
{
internal static class InteractableGizmos
{
    private const float DefaultPreviewRange = 3.5f;
    private static GUIStyle _labelStyle;

    [DrawGizmo(GizmoType.Selected)]
    private static void DrawLocal(InteractableBehaviour interactable, GizmoType type) =>
        DrawShared(interactable);

    [DrawGizmo(GizmoType.Selected)]
    private static void DrawNetworked(NetworkedInteractableBehaviour interactable, GizmoType type) =>
        DrawShared(interactable);

    private static void DrawShared(IInteractable interactable)
    {
        if (interactable == null || !interactable.FocusTransform)
            return;

        Vector3 center = interactable.FocusTransform.position;
        float range = interactable.MaxRange > 0f ? interactable.MaxRange : DefaultPreviewRange;
        Color color = PriorityColor(interactable.Priority);

        Handles.color = new Color(color.r, color.g, color.b, 0.55f);
        Handles.DrawWireDisc(center, Vector3.up, range);

        Gizmos.color = new Color(color.r, color.g, color.b, 0.12f);
        Gizmos.DrawWireSphere(center, range);

        _labelStyle ??= new GUIStyle
        {
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        _labelStyle.normal.textColor = color;

        string title = string.IsNullOrEmpty(interactable.TargetName) ? interactable.FocusTransform.name : interactable.TargetName;
        Handles.Label(center + Vector3.up * 0.45f, $"[{interactable.Priority}] {title} ({range:F1}m)", _labelStyle);
    }

    private static Color PriorityColor(InteractionPriority priority) => priority switch
    {
        InteractionPriority.Critical => new Color(0.98f, 0.32f, 0.32f, 1f),
        InteractionPriority.High => new Color(1f, 0.82f, 0.24f, 1f),
        InteractionPriority.Normal => new Color(0.32f, 0.85f, 1f, 1f),
        _ => new Color(0.7f, 0.74f, 0.8f, 1f)
    };
}
}
