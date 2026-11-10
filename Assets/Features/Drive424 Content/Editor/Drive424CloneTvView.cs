#if UNITY_EDITOR
using System;
using UnityEngine;
using Perrinn424.CameraSystem;

namespace Perrinn.Drive424.Editor
{
    // Hide only for the TV output render. Physics, other cameras and all camera
    // targets/lens settings remain untouched. Discovery happens once per clone.
    public sealed class Drive424CloneTvView : IDisposable
    {
        readonly Renderer[] renderers;
        readonly bool[] previousVisibility;
        readonly CameraController[] controllers;
        Camera hiddenFor;

        public Drive424CloneTvView(GameObject source)
        {
            renderers = source.GetComponentsInChildren<Renderer>(true);
            previousVisibility = new bool[renderers.Length];
            controllers = UnityEngine.Object.FindObjectsOfType<CameraController>(true);
            Camera.onPreCull += BeginCamera;
            Camera.onPostRender += EndCamera;
        }

        internal void BeginCamera(Camera camera)
        {
            RestoreVisibility();
            bool tv = false;
            foreach (var controller in controllers) {
                if (controller != null && controller.isActiveAndEnabled
                    && controller.mainCamera == camera && controller.CurrentMode == CameraController.Mode.Tv) {
                    tv = true;
                    break;
                }
            }
            if (!tv) return;
            hiddenFor = camera;
            for (int i = 0; i < renderers.Length; i++) {
                if (renderers[i] == null) continue;
                previousVisibility[i] = renderers[i].forceRenderingOff;
                renderers[i].forceRenderingOff = true;
            }
        }

        internal void EndCamera(Camera camera)
        {
            if (hiddenFor == camera) RestoreVisibility();
        }

        void RestoreVisibility()
        {
            if (ReferenceEquals(hiddenFor, null)) return;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) renderers[i].forceRenderingOff = previousVisibility[i];
            hiddenFor = null;
        }

        public void Dispose()
        {
            Camera.onPreCull -= BeginCamera;
            Camera.onPostRender -= EndCamera;
            RestoreVisibility();
        }
    }
}
#endif
