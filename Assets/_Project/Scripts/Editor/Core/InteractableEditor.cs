using System.Collections.Generic;
using System.Text;
using Project.Core.Interaction;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project.Core.Editor
{
[CustomEditor(typeof(InteractableBehaviour), editorForChildClasses: true)]
[CanEditMultipleObjects]
internal class InteractableBehaviourEditor : UnityEditor.Editor
{
    public override VisualElement CreateInspectorGUI() =>
        InteractableInspectorHelper.BuildInspector(this, serializedObject, target as MonoBehaviour, target as IInteractable, targets.Length > 1);
}

[CustomEditor(typeof(NetworkedInteractableBehaviour), editorForChildClasses: true)]
[CanEditMultipleObjects]
internal class NetworkedInteractableBehaviourEditor : UnityEditor.Editor
{
    public override VisualElement CreateInspectorGUI() =>
        InteractableInspectorHelper.BuildInspector(this, serializedObject, target as MonoBehaviour, target as IInteractable, targets.Length > 1);
}

internal static class InteractableInspectorHelper
{
    public static VisualElement BuildInspector(
        UnityEditor.Editor editor,
        SerializedObject serializedObject,
        MonoBehaviour behaviour,
        IInteractable interactable,
        bool isMultiSelect)
    {
        var root = new VisualElement();

        if (!isMultiSelect && behaviour && interactable != null)
        {
            var statusCard = new VisualElement();
            statusCard.style.paddingLeft = 10;
            statusCard.style.paddingRight = 10;
            statusCard.style.paddingTop = 8;
            statusCard.style.paddingBottom = 8;
            statusCard.style.marginBottom = 8;
            statusCard.style.borderLeftWidth = 4;
            statusCard.style.borderTopRightRadius = 4;
            statusCard.style.borderBottomRightRadius = 4;

            var statusTitle = new Label();
            statusTitle.style.fontSize = 12;
            statusTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            statusCard.Add(statusTitle);

            var statusBody = new Label();
            statusBody.style.fontSize = 11;
            statusBody.style.marginTop = 2;
            statusBody.style.whiteSpace = WhiteSpace.Normal;
            statusCard.Add(statusBody);

            Button fixLayerBtn = null;
            Label previewDetails = null;

            fixLayerBtn = new Button
            {
                text = "Set 'Interactable' Layer"
            };
            fixLayerBtn.style.marginTop = 6;
            fixLayerBtn.style.height = 22;
            statusCard.Add(fixLayerBtn);

            root.Add(statusCard);

            var previewBox = new VisualElement();
            previewBox.style.paddingLeft = 8;
            previewBox.style.paddingRight = 8;
            previewBox.style.paddingTop = 6;
            previewBox.style.paddingBottom = 6;
            previewBox.style.marginBottom = 8;
            previewBox.style.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 0.45f);
            previewBox.style.borderTopLeftRadius = 4;
            previewBox.style.borderTopRightRadius = 4;
            previewBox.style.borderBottomLeftRadius = 4;
            previewBox.style.borderBottomRightRadius = 4;

            var previewHeader = new Label("Interaction Preview");
            previewHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            previewHeader.style.fontSize = 11;
            previewBox.Add(previewHeader);

            previewDetails = new Label();
            previewDetails.style.fontSize = 11;
            previewDetails.style.marginTop = 2;
            previewDetails.style.whiteSpace = WhiteSpace.Normal;
            previewDetails.style.color = new Color(0.82f, 0.86f, 0.92f);
            previewBox.Add(previewDetails);

            root.Add(previewBox);

            void Refresh()
            {
                if (!behaviour) return;

                var issues = new List<string>();
                var warnings = new List<string>();
                bool needsLayerFix = false;

                var colliders = behaviour.GetComponentsInChildren<Collider>(true);
                if (colliders.Length == 0)
                    issues.Add("No Collider found on this object or its children.");

                int interactableLayer = LayerMask.NameToLayer(InteractableHelpers.InteractableLayerName);
                if (interactableLayer >= 0)
                {
                    bool anyOnLayer = behaviour.gameObject.layer == interactableLayer;
                    for (int i = 0; i < colliders.Length; i++)
                    {
                        if (colliders[i] && colliders[i].gameObject.layer == interactableLayer)
                            anyOnLayer = true;
                    }

                    if (!anyOnLayer)
                    {
                        warnings.Add($"Not on '{InteractableHelpers.InteractableLayerName}' layer (PlayerInteractor scans that layer).");
                        needsLayerFix = true;
                    }
                }

                if (behaviour is SimpleInteractable simple)
                    ValidateSimpleActions(simple, issues, warnings);

                fixLayerBtn.style.display = needsLayerFix ? DisplayStyle.Flex : DisplayStyle.None;

                if (issues.Count > 0)
                {
                    ApplyCardStyle(statusCard, statusTitle, statusBody,
                        new Color(0.35f, 0.08f, 0.08f, 0.40f),
                        new Color(0.94f, 0.27f, 0.27f),
                        new Color(0.98f, 0.45f, 0.45f),
                        "INTERACTABLE ISSUE",
                        string.Join("\n", issues));
                }
                else if (warnings.Count > 0)
                {
                    ApplyCardStyle(statusCard, statusTitle, statusBody,
                        new Color(0.35f, 0.22f, 0.05f, 0.40f),
                        new Color(0.96f, 0.62f, 0.07f),
                        new Color(0.98f, 0.75f, 0.25f),
                        "INTERACTABLE WARNING",
                        string.Join("\n", warnings));
                }
                else
                {
                    ApplyCardStyle(statusCard, statusTitle, statusBody,
                        new Color(0.06f, 0.28f, 0.16f, 0.35f),
                        new Color(0.13f, 0.77f, 0.36f),
                        new Color(0.34f, 0.92f, 0.52f),
                        "INTERACTABLE READY",
                        "Collider and Interactable layer are configured.");
                }

                previewDetails.text = BuildPreviewSummary(behaviour, interactable);
            }

            fixLayerBtn.clicked += () =>
            {
                FixInteractableLayers(behaviour);
                Refresh();
            };

            root.TrackSerializedObjectValue(serializedObject, _ => Refresh());
            Refresh();
        }

        InspectorElement.FillDefaultInspector(root, serializedObject, editor);
        return root;
    }

    private static void ValidateSimpleActions(SimpleInteractable simple, List<string> issues, List<string> warnings)
    {
        var actions = simple.Actions;
        if (actions == null || actions.Count == 0)
        {
            warnings.Add("No interaction actions configured.");
            return;
        }

        int pressCount = 0;
        int holdCount = 0;
        for (int i = 0; i < actions.Count; i++)
        {
            var action = actions[i];
            if (action == null) continue;

            if (action.Trigger == InteractionTrigger.Press)
                pressCount++;
            else
            {
                holdCount++;
                if (action.HoldDuration <= 0.01f)
                    issues.Add($"Hold action '{action.Id}' must have HoldDuration > 0.");
            }
        }

        if (pressCount > 1)
            warnings.Add($"Multiple Press actions ({pressCount}) share [F]; only the first visible Press action executes.");
        if (holdCount > 1)
            warnings.Add($"Multiple Hold actions ({holdCount}) share [Hold F]; only the first visible Hold action executes.");
    }

    private static string BuildPreviewSummary(MonoBehaviour behaviour, IInteractable interactable)
    {
        var sb = new StringBuilder();
        string title = string.IsNullOrEmpty(interactable.TargetName) ? behaviour.gameObject.name : interactable.TargetName;
        string reach = interactable.MaxRange > 0f ? $"{interactable.MaxRange:F1}m (override)" : "Default (3.5m)";
        sb.AppendLine($"Target: {title}   |   Priority: {interactable.Priority}   |   Reach: {reach}");

        if (behaviour is SimpleInteractable simple && simple.Actions != null)
        {
            for (int i = 0; i < simple.Actions.Count; i++)
            {
                var action = simple.Actions[i];
                if (action == null) continue;
                string prefix = action.Trigger == InteractionTrigger.Hold
                    ? $"[Hold F  {action.HoldDuration:F1}s]"
                    : "[F]";
                string policy = action.Trigger == InteractionTrigger.Hold && action.HoldPolicy.AllowLookAround
                    ? " (Look-Around)"
                    : string.Empty;
                sb.AppendLine($"  {prefix} {InteractableHelpers.StripLegacyKeyPrefix(action.Label)}{policy}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static void FixInteractableLayers(MonoBehaviour behaviour)
    {
        int layer = LayerMask.NameToLayer(InteractableHelpers.InteractableLayerName);
        if (layer < 0) return;

        Undo.RecordObject(behaviour.gameObject, "Set Interactable Layer");
        behaviour.gameObject.layer = layer;
        EditorUtility.SetDirty(behaviour.gameObject);

        foreach (var col in behaviour.GetComponentsInChildren<Collider>(true))
        {
            if (!col) continue;
            Undo.RecordObject(col.gameObject, "Set Interactable Layer");
            col.gameObject.layer = layer;
            EditorUtility.SetDirty(col.gameObject);
        }
    }

    private static void ApplyCardStyle(
        VisualElement card,
        Label titleLabel,
        Label bodyLabel,
        Color bg,
        Color border,
        Color titleColor,
        string title,
        string body)
    {
        card.style.backgroundColor = bg;
        card.style.borderLeftColor = border;
        titleLabel.style.color = titleColor;
        titleLabel.text = title;
        bodyLabel.style.color = new Color(0.92f, 0.94f, 0.96f);
        bodyLabel.text = body;
    }
}
}
