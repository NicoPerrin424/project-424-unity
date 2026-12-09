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
        // TV uses Cinemachine; Drone reuses the external VPP camera metadata.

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
            Tv,
            Drone
        }

        private static readonly System.Collections.ObjectModel.ReadOnlyCollection<Mode> selectableModes =
            System.Array.AsReadOnly(new[] { Mode.Driver, Mode.SmoothFollow, Mode.PhysicsRear, Mode.Tv, Mode.Drone });

        public static System.Collections.Generic.IReadOnlyList<Mode> SelectableModes => selectableModes;
        public static bool IsModeAvailable(Mode mode) => selectableModes.Contains(mode);
        public Mode CurrentMode => m_modeIterator != null ? m_modeIterator.Current : Mode.Driver;

        public Transform tvCameraSystem;
        public Camera mainCamera;
        public GameObject physicsCameraFront;
        public GameObject physicsCameraRear;

        [Header("Desktop orbit movement")]
        public OrbitCameraSettings orbitControls = new OrbitCameraSettings();

        [Header("Drone camera movement")]
        public DroneCameraSettings droneControls = new DroneCameraSettings();
        // Session-owned, camera-only reference; normal driving uses its Autopilot.
        public System.Func<Vector3, DroneReferenceSample> DroneReferenceProvider { get; set; }

        private SharedOrbitCameraMode m_sharedOrbit;
        private VPCameraController m_vppController;
        private CinemachineBrain m_cmController;
        private CameraFovController m_fovController;
        private CircularIterator<Mode> m_modeIterator;
        private float m_savedCameraFov;
        private bool m_droneActive;
        private DesktopCockpitLook m_cockpitLook;
        private Transform m_helmetTarget;
        private Renderer[] m_helmetRenderers = new Renderer[0];
        private bool[] m_helmetSuppressed = new bool[0];
        private Camera m_helmetHiddenFor;



        private void OnEnable()
        {
            m_cockpitLook = new DesktopCockpitLook();
            m_modeIterator = new CircularIterator<Mode>(selectableModes);
            m_vppController = tvCameraSystem.GetComponent<VPCameraController>();
            m_cmController = tvCameraSystem.GetComponent<CinemachineBrain>();
            m_fovController = mainCamera.GetComponent<CameraFovController>();
            InstallOrbitControls();
            m_savedCameraFov = mainCamera.fieldOfView;
            UpdateMode();
            Camera.onPreCull += BeforeCameraRender;
            Camera.onPostRender += AfterCameraRender;
        }

        private void OnDisable()
        {
            m_cockpitLook?.Dispose();
            m_cockpitLook = null;
            Camera.onPreCull -= BeforeCameraRender;
            Camera.onPostRender -= AfterCameraRender;
            RestoreHelmet();
            SetPhysicsCamera(false);
            if (m_droneActive) mainCamera.fieldOfView = m_savedCameraFov;
            m_droneActive = false;
            RestoreOrbitControls();
        }

        private void InstallOrbitControls()
        {
            if (m_sharedOrbit != null && m_vppController.driver == m_sharedOrbit) return;
            m_sharedOrbit = new SharedOrbitCameraMode(m_vppController.driver, m_vppController.orbit, this);
            m_vppController.driver = m_sharedOrbit;
            RefreshCameraModes();
        }

        private void RestoreOrbitControls()
        {
            if (m_vppController && m_sharedOrbit != null && m_vppController.driver == m_sharedOrbit)
            {
                m_vppController.driver = m_sharedOrbit.Original;
                RefreshCameraModes();
            }
            m_sharedOrbit = null;
        }

        private void RefreshCameraModes()
        {
            // VPP rebuilds its mode references in OnEnable. Keep target selection,
            // custom-camera metadata and output ownership in the existing rig.
            if (!m_vppController.enabled) return;
            m_vppController.enabled = false;
            m_vppController.enabled = true;
        }

        private void BeforeCameraRender(Camera camera)
        {
            if (camera != mainCamera) return;
            m_cockpitLook?.BeforeRender(camera, m_vppController ? m_vppController.target : null, CurrentMode == Mode.Driver);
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
            m_cockpitLook?.AfterRender(camera);
            if (camera == m_helmetHiddenFor) RestoreHelmet();
        }

        private void RestoreHelmet()
        {
            if (!m_helmetHiddenFor) return;
            for (int i = 0; i < m_helmetRenderers.Length; i++)
                if (m_helmetRenderers[i]) m_helmetRenderers[i].forceRenderingOff = m_helmetSuppressed[i];
            m_helmetHiddenFor = null;
        }

        private void OnApplicationFocus(bool focused) { if (!focused) m_cockpitLook?.Cancel(); }
        private void OnApplicationPause(bool paused) { if (paused) m_cockpitLook?.Cancel(); }

        public void SetMode(Mode mode)
        {
            m_cockpitLook?.Cancel();
            // Keep serialized enum values and legacy requests compatible after
            // retiring the front physics and separate world-orbit selections.
            if (mode == Mode.PhysicsFront) mode = Mode.PhysicsRear;
            if (mode == Mode.Orbit || mode == Mode.OrbitFixed) mode = Mode.SmoothFollow;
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
            if (m_droneActive) mainCamera.fieldOfView = m_savedCameraFov;
            m_droneActive = m_modeIterator.Current == Mode.Drone;
            m_sharedOrbit?.ResetDrone();
            switch (m_modeIterator.Current)
            {
                case Mode.Driver:
                case Mode.LookAt:
                case Mode.Free:
                    SetPhysicsCamera(false);
                    SetVPCamera((int)m_modeIterator.Current);
                    break;

                case Mode.SmoothFollow:
                case Mode.PhysicsRear:
                    bool physics = m_modeIterator.Current == Mode.PhysicsRear;
                    SetPhysicsCamera(physics, true);
                    // VPP keeps the external-view metadata; the shared orbit mode
                    // reads its own car pivot, independent of this rear reference.
                    SetVPCamera((int)Mode.PhysicsRear);
                    break;

                case Mode.Tv:
                    SetPhysicsCamera(false);
                    SetTVMode();
                    break;

                case Mode.Drone:
                    SetPhysicsCamera(false, true);
                    SetVPCamera((int)Mode.PhysicsRear);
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

        private void SetPhysicsCamera(bool enabled, bool keepReferenceActive = false)
        {
            if (physicsCameraFront != null) physicsCameraFront.SetActive(false);
            if (physicsCameraRear == null) return;
            var visuals = physicsCameraRear.GetComponent<PhysicsCameraMode>();
            if (visuals) visuals.RenderCamera = mainCamera;
            if (!enabled && !keepReferenceActive)
            {
                physicsCameraRear.SetActive(false);
                if (visuals) visuals.enabled = true;
                return;
            }
            // Keep the visual owner alive for both views. Its legacy physics
            // reference is not an input to the shared desktop orbit calculation.
            if (visuals) visuals.enabled = enabled;
            physicsCameraRear.SetActive(true);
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
