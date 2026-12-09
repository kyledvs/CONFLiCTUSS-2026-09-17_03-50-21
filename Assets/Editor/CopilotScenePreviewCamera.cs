using UnityEditor;
using UnityEngine;

namespace Conflictuss.EditorTools
{
    [InitializeOnLoad]
    internal static class CopilotScenePreviewCamera
    {
        private const string CameraName = "__CopilotScenePreviewCamera";
        private static Camera _camera;

        static CopilotScenePreviewCamera()
        {
            EditorApplication.update -= SynchronizeActiveSceneView;
            EditorApplication.update += SynchronizeActiveSceneView;
            EditorApplication.delayCall += InitializeCamera;
        }

        private static void InitializeCamera()
        {
            EnsureCamera();
        }

        private static void SynchronizeActiveSceneView()
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
                return;

            var camera = EnsureCamera();
            if (camera == null)
                return;

            var source = sceneView.camera;
            if (!NeedsSynchronization(camera, source))
                return;

            camera.CopyFrom(source);
            camera.enabled = false;
            camera.targetTexture = null;
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            camera.worldToCameraMatrix = source.worldToCameraMatrix;
            camera.projectionMatrix = source.projectionMatrix;
            camera.cullingMatrix = source.cullingMatrix;
        }

        private static bool NeedsSynchronization(Camera camera, Camera source)
        {
            return (camera.transform.position - source.transform.position).sqrMagnitude > 0.0000001f
                || Quaternion.Angle(camera.transform.rotation, source.transform.rotation) > 0.001f
                || camera.orthographic != source.orthographic
                || Mathf.Abs(camera.orthographicSize - source.orthographicSize) > 0.001f
                || Mathf.Abs(camera.fieldOfView - source.fieldOfView) > 0.001f
                || Mathf.Abs(camera.aspect - source.aspect) > 0.001f
                || camera.nearClipPlane != source.nearClipPlane
                || camera.farClipPlane != source.farClipPlane
                || camera.cullingMask != source.cullingMask
                || camera.worldToCameraMatrix != source.worldToCameraMatrix
                || camera.projectionMatrix != source.projectionMatrix
                || camera.cullingMatrix != source.cullingMatrix;
        }

        private static Camera EnsureCamera()
        {
            if (_camera != null)
                return _camera;

            foreach (var candidate in Resources.FindObjectsOfTypeAll<Camera>())
            {
                if (candidate != null && candidate.name == CameraName)
                {
                    _camera = candidate;
                    break;
                }
            }

            if (_camera == null)
            {
                var cameraObject = new GameObject(CameraName)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                _camera = cameraObject.AddComponent<Camera>();
            }

            _camera.hideFlags = HideFlags.HideAndDontSave;
            _camera.gameObject.hideFlags = HideFlags.HideAndDontSave;
            _camera.enabled = false;
            return _camera;
        }
    }
}
