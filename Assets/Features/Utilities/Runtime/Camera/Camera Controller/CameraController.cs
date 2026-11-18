using Cinemachine;
using Perrinn424.Utilities;
using UnityEngine;
using UnityEngine.Assertions;
using VehiclePhysics;
using EdyCommonTools;


namespace Perrinn424.CameraSystem
{
    public class CameraController : MonoBehaviour
    {
        // This controller expects a CameraTarget component in the target with "Use Custom Cameras" enabled
        // and one custom camera per each entry, except for Tv.

        public enum Mode
        {
            Driver,
            SmoothFollow,
            Orbit,
            OrbitFixed,
            LookAt,
            Free,
            PhysicsFront,
            PhysicsRear,
            Tv
        }

        private static readonly System.Collections.ObjectModel.ReadOnlyCollection<Mode> selectableModes =
            System.Array.AsReadOnly(new[] { Mode.Driver, Mode.SmoothFollow, Mode.Orbit, Mode.OrbitFixed, Mode.Tv, Mode.PhysicsRear });

        public static System.Collections.Generic.IReadOnlyList<Mode> SelectableModes => selectableModes;
        public static bool IsModeAvailable(Mode mode) => selectableModes.Contains(mode);
        public Mode CurrentMode => m_modeIterator != null ? m_modeIterator.Current : Mode.Driver;

        public Transform tvCameraSystem;
        public Camera mainCamera;
        public GameObject physicsCameraFront;
        public GameObject physicsCameraRear;

        private VPCameraController m_vppController;
        private CinemachineBrain m_cmController;
        private CameraFovController m_fovController;
        private CircularIterator<Mode> m_modeIterator;
        private float m_savedCameraFov;
        private Transform m_helmetTarget;
        private Renderer[] m_helmetRenderers = new Renderer[0];
        private bool[] m_helmetSuppressed = new bool[0];
        private Camera m_helmetHiddenFor;



        private void OnEnable()
        {
            m_modeIterator = new CircularIterator<Mode>(selectableModes);
            m_vppController = tvCameraSystem.GetComponent<VPCameraController>();
            m_cmController = tvCameraSystem.GetComponent<CinemachineBrain>();
            m_fovController = mainCamera.GetComponent<CameraFovController>();
            m_savedCameraFov = mainCamera.fieldOfView;
            UpdateMode();
            Camera.onPreCull += BeforeCameraRender;
            Camera.onPostRender += AfterCameraRender;
        }

        private void OnDisable()
        {
            Camera.onPreCull -= BeforeCameraRender;
            Camera.onPostRender -= AfterCameraRender;
            RestoreHelmet();
        }

        private void BeforeCameraRender(Camera camera)
        {
            if (camera != mainCamera) return;
            SetHelmetVisibility(camera, VRCamera.IsVRActive() && CurrentMode == Mode.Driver);
        }

        // Hide only the viewed car's helmet for the cockpit render. Other cars,
        // desktop, rear-view feeds and external camera modes retain their visuals.
        private void SetHelmetVisibility(Camera camera, bool hide)
        {
            RestoreHelmet();
            if (!hide || camera != mainCamera || m_vppController == null) return;
            var target = m_vppController.target;
            if (target != m_helmetTarget)
            {
                m_helmetTarget = target;
                var car = target ? target.GetComponentInParent<VehicleBase>() : null;
                var helmet = car ? car.transform.Find("Meshes/424_Helmet") : null;
                m_helmetRenderers = helmet ? helmet.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                m_helmetSuppressed = new bool[m_helmetRenderers.Length];
            }
            for (int i = 0; i < m_helmetRenderers.Length; i++)
            {
                var renderer = m_helmetRenderers[i];
                if (!renderer) continue;
                m_helmetSuppressed[i] = renderer.forceRenderingOff;
                renderer.forceRenderingOff = true;
            }
            m_helmetHiddenFor = camera;
        }

        private void AfterCameraRender(Camera camera)
        {
            if (camera == m_helmetHiddenFor) RestoreHelmet();
        }

        private void RestoreHelmet()
        {
            if (!m_helmetHiddenFor) return;
            for (int i = 0; i < m_helmetRenderers.Length; i++)
                if (m_helmetRenderers[i]) m_helmetRenderers[i].forceRenderingOff = m_helmetSuppressed[i];
            m_helmetHiddenFor = null;
        }

        public void SetMode(Mode mode)
        {
            // Keep the serialized enum value and old shortcuts compatible without
            // exposing the retired front/roof physics view.
            if (mode == Mode.PhysicsFront) mode = Mode.PhysicsRear;
            if (isActiveAndEnabled && IsModeAvailable(mode) && mode != m_modeIterator.Current)
            {
                m_modeIterator.Current = mode;
                UpdateMode();
            }
        }

        public void NextMode()
        {
            if (isActiveAndEnabled)
            {
                m_modeIterator.MoveNext();
                UpdateMode();
            }
        }

        private void UpdateMode()
        {
            switch (m_modeIterator.Current)
            {
                case Mode.Driver:
                case Mode.SmoothFollow:
                case Mode.LookAt:
                case Mode.Free:
                    SetPhysicsCamera(false);
                    SetVPCamera((int)m_modeIterator.Current);
                    break;

                case Mode.PhysicsRear:
                    SetPhysicsCamera(true);
                    SetVPCamera((int)m_modeIterator.Current);
                    break;

                case Mode.Orbit:
                    m_vppController.orbit.targetRelative = false;
                    SetVPCamera((int)m_modeIterator.Current);
                    SetPhysicsCamera(false);
                    break;

                case Mode.OrbitFixed:
                    m_vppController.orbit.targetRelative = true;
                    SetVPCamera((int)m_modeIterator.Current);
                    SetPhysicsCamera(false);
                    break;

                case Mode.Tv:
                    SetPhysicsCamera(false);
                    SetTVMode();
                    break;
            }
        }

        private void SetVPCamera(int cameraIndex)
        {
            // TV mode may have changed the camera FoV. Restore it here.

            m_cmController.enabled = false;
            mainCamera.fieldOfView = m_savedCameraFov;

            m_vppController.enabled = true;
            m_vppController.customCameraIndex = cameraIndex;

            // Also disable the FoV controller if existing, so it can't
            // change the FoV before is disabled by the TV Camera Zoom Controller.

            if (m_fovController)
                m_fovController.enabled = false;
        }

        private void SetPhysicsCamera(bool enabled)
        {
            if (physicsCameraFront != null) physicsCameraFront.SetActive(false);
            if (physicsCameraRear != null) physicsCameraRear.SetActive(enabled);
        }

        private void SetTVMode()
        {
            // Save current camera FoV so TV mode may change it.

            m_vppController.enabled = false;
            m_savedCameraFov = mainCamera.fieldOfView;

            m_cmController.enabled = true;
        }
    }
}
