using Project.Definitions.Items;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Project.Weapons.Editor
{
// Computes an item's first-person ADS pose: the hands offset that puts its Sight marker on the camera axis,
// SightDistance metres ahead, looking straight forward. Measured on the item's Idle clip at time 0.
// The hands roots above the arms rest at identity, so the result is in the space the aim root moves in.
public static class ItemAimCalibration
{
    public static bool TryCalculate(ItemAnimationSet set, out Vector3 position, out Vector3 eulerAngles, out string error)
    {
        position = default;
        eulerAngles = default;

        if (!set.FirstPersonModel)
        {
            error = "Assign a First Person Model first.";
            return false;
        }

        var idle = set.Find(ItemActionNames.Idle);
        if (idle == null || !idle.FirstPerson)
        {
            error = $"Add an \"{ItemActionNames.Idle}\" action with a first-person clip; the sight is measured on it.";
            return false;
        }

        var scene = EditorSceneManager.NewPreviewScene();
        var root = new GameObject("ADS Calibration");
        try
        {
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            var item = Object.Instantiate(set.FirstPersonModel, root.transform, false);
            item.name = "Item";

            var sight = FindByName(item.transform, ItemMarkers.Sight);
            if (!sight)
            {
                error = $"The model has no transform named \"{ItemMarkers.Sight}\". Add one pointing down the sight line (+Z forward).";
                return false;
            }

            idle.FirstPerson.SampleAnimation(root, 0f);

            var sightOffset = root.transform.InverseTransformPoint(sight.position);
            var sightRotation = Quaternion.Inverse(root.transform.rotation) * sight.rotation;
            var aimRotation = Quaternion.Inverse(sightRotation);

            position = new Vector3(0f, 0f, set.SightDistance) - aimRotation * sightOffset;
            eulerAngles = aimRotation.eulerAngles;
            error = null;
            return true;
        }
        finally
        {
            Object.DestroyImmediate(root);
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    private static Transform FindByName(Transform root, string markerName)
    {
        foreach (var child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == markerName)
                return child;
        }

        return null;
    }
}
}
