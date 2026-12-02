using Project.Core;
using UnityEngine;

namespace Project.UI.Core
{
public class BillboardUI : MonoBehaviour
{
    private Transform _cameraTransform;

    private void LateUpdate()
    {
        if (!_cameraTransform)
        {
            var cam = CameraRig.Instance && CameraRig.Instance.Camera
                ? CameraRig.Instance.Camera
                : Camera.main;
            if (!cam)
                return;

            _cameraTransform = cam.transform;
        }

        transform.rotation = _cameraTransform.rotation;
    }
}
}
