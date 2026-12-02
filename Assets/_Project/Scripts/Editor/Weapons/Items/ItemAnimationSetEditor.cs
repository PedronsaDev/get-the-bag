using Project.Definitions.Items;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Project.Weapons.Editor
{
[CustomEditor(typeof(ItemAnimationSet))]
public sealed class ItemAnimationSetEditor : UnityEditor.Editor
{
    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);

        var status = new HelpBox("Calibrate ADS measures the model's Sight marker on the Idle clip and stores the aim pose.",
            HelpBoxMessageType.Info);
        var calibrate = new Button(() => Calibrate(status)) { text = "Calibrate ADS" };
        root.Add(calibrate);
        root.Add(status);
        return root;
    }

    private void Calibrate(HelpBox status)
    {
        serializedObject.ApplyModifiedProperties();
        var set = (ItemAnimationSet)target;

        if (!ItemAimCalibration.TryCalculate(set, out var position, out var eulerAngles, out var error))
        {
            status.text = error;
            status.messageType = HelpBoxMessageType.Error;
            return;
        }

        Undo.RecordObject(set, "Calibrate ADS");
        serializedObject.Update();
        serializedObject.FindProperty("_aimPosition").vector3Value = position;
        serializedObject.FindProperty("_aimEulerAngles").vector3Value = eulerAngles;
        serializedObject.FindProperty("_canAim").boolValue = true;
        serializedObject.ApplyModifiedProperties();

        status.text = "ADS calibrated. Test aiming in Play Mode.";
        status.messageType = HelpBoxMessageType.Info;
    }
}
}
