using System;
using System.Collections.Generic;
using Perrinn424.UI;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using UnityEngine.EventSystems;
using VehiclePhysics;
using VersionCompatibility;

namespace Perrinn424.CameraSystem
{
    // VPP retains camera selection, cockpit/headset attachment and visual ownership.
    // Desktop Follow/Physics get a single, shared desired pose from SharedOrbitState.
    [Serializable]
    public sealed class SharedOrbitCameraMode : CameraAttachTo
    {
        public readonly CameraAttachTo Original;
        public SharedOrbitState Orbit { get; } = new SharedOrbitState();
        readonly SharedOrbitPoseFilter poseFilter = new SharedOrbitPoseFilter();
        readonly DroneCameraState drone = new DroneCameraState();
        readonly int droneEnvironmentMask = Physics.DefaultRaycastLayers & ~LayerMask.GetMask("Vehicles", "OnboardUI", "UI");
        readonly CameraController controller;
        readonly CameraOrbit buttons;
        VPCameraTarget config;
        Transform pivot;
        VehicleBase viewedVehicle;
        Perrinn424CarController trackSource;
        Perrinn424Aerodynamics aero;
        Autopilot trajectorySource;
        bool initialized, hasPointer, pointerPressed, pointerBlocked;
        readonly List<RaycastResult> pointerHits = new List<RaycastResult>();
        PointerEventData pointerEvent;EventSystem pointerSystem;
        Vector2 previousPointer;
        Gesture gesture;
        enum Gesture { None, Rotate, Pan }

        public SharedOrbitCameraMode(CameraAttachTo original, CameraOrbit buttons, CameraController controller)
        {
            Original = original;
            this.buttons = buttons;
            this.controller = controller;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(original), this);
        }

        public override void SetTargetConfig(VPCameraTarget target)
        {
            base.SetTargetConfig(target);
            var nextPivot = target.lookAtPoint ? target.lookAtPoint : target.transform;
            var nextVehicle = target.vehicle ? target.vehicle : target.GetComponentInParent<VehicleBase>(true);
            if (config == target && pivot == nextPivot && viewedVehicle == nextVehicle) return;
            bool changedConfiguration = config != target;
            config = target;
            pivot = nextPivot;
            ResolveVehicle();
            // A replay keeps its authored configuration while reparenting it to another car.
            // Reset motion smoothing for that car, retaining the user's shared orbit inputs.
            if (changedConfiguration) initialized = false;
            poseFilter.Reset();
            drone.Reset();
            ClearInput();
        }

        void ResolveVehicle()
        {
            // VPCameraTarget caches its vehicle in Awake; configuration may be
            // assigned before that callback, so resolve the parent as well.
            viewedVehicle = config.vehicle ? config.vehicle : config.GetComponentInParent<VehicleBase>(true);
            trackSource = viewedVehicle as Perrinn424CarController;
            trajectorySource = viewedVehicle ? viewedVehicle.GetComponentInChildren<Autopilot>(true) : null;
            aero = viewedVehicle ? viewedVehicle.GetComponentInChildren<Perrinn424Aerodynamics>(true) : null;
        }

        public override void OnDisable(Transform camera)
        {
            poseFilter.Reset();
            drone.Reset();
            ClearInput();
            base.OnDisable(camera);
        }

        public override void Reset(Transform camera, Transform target)
        {
            // Snap the filter after a reset/teleport while retaining shared orbit inputs.
            poseFilter.Reset();
            drone.Reset();
            ClearInput();
            base.Reset(camera, target);
        }

        void ClearInput()
        {
            hasPointer = pointerPressed = pointerBlocked = false;
            gesture = Gesture.None;
        }

        public override void Update(Transform camera, Transform target, float deltaTime)
        {
            if (controller && controller.CurrentMode == CameraController.Mode.Drone && pivot && controller.mainCamera)
            {
                poseFilter.Reset();
                ClearInput();
                var trajectoryReference = default(DroneReferenceSample);
                if (trajectorySource && trajectorySource.isActiveAndEnabled && trajectorySource.HasReference)
                {
                    var lap = trajectorySource.recordedLap;
                    trajectoryReference = new DroneReferenceSample {
                        Lap = lap.timingBenchmark && lap.controlRecording ? lap.controlRecording : lap,
                        Time = trajectorySource.PlayingTime, Speed = trajectorySource.ReferenceSample.speed,
                        Position = trajectorySource.ReferenceSample.position
                    };
                }
                var dronePose = drone.Update(pivot.position, config.transform.forward, Time.deltaTime, controller.droneControls, trajectoryReference, controller.mainCamera.aspect);
                // One bounded environment cast per rendered frame; exclude cars,
                // UI and triggers. Ease both obstruction entry and recovery.
                var origin = pivot.position + Vector3.up * 2f;
                var ray = dronePose.position - origin;
                float available = ray.magnitude;
                if (Physics.SphereCast(origin, .5f, ray.normalized, out var hit, ray.magnitude, droneEnvironmentMask, QueryTriggerInteraction.Ignore))
                    available = Mathf.Max(0f, hit.distance - .5f);
                dronePose = drone.ApplyClearance(dronePose, origin, available, Time.deltaTime);
                camera.SetPositionAndRotation(dronePose.position, dronePose.rotation);
                controller.mainCamera.fieldOfView = controller.droneControls.fieldOfView;
                return;
            }
            bool sharedView = controller && (controller.CurrentMode == CameraController.Mode.SmoothFollow
                || controller.CurrentMode == CameraController.Mode.PhysicsRear);
            if (!sharedView || VRCamera.IsVRActive() || !pivot || !controller.mainCamera)
            {
                poseFilter.Reset();
                ClearInput();
                base.Update(camera, target, deltaTime);
                return;
            }
            if (!initialized)
            {
                Orbit.Initialize(config.viewDistance, config.viewHeight, MinDistance, MaxDistance);
                initialized = true;
            }
            var point = pivot.position;
            if (!viewedVehicle) ResolveVehicle();
            var trackUp = Vector3.zero;
            if (trackSource && trackSource.TryGetTrackUpInCar(out var normal)) trackUp = normal;
            var carRotation = viewedVehicle ? viewedVehicle.transform.rotation : config.transform.rotation;
            float yaw = aero && aero.isActiveAndEnabled ? aero.yawAngle
                : viewedVehicle && viewedVehicle.speed > 1f ? viewedVehicle.speedAngle : 0f;
            Orbit.FollowCar(yaw, carRotation, trackUp);
            // Smooth only car motion, using simulation time regardless of VPP's
            // camera/input clock. User offsets bypass this filter entirely.
            var reference = poseFilter.Apply(new Pose(point, Orbit.Heading), Time.deltaTime, Orbit.SurfaceUp);
            ReadPointer(reference);
            var pose = Orbit.DesiredPose(reference);
            camera.SetPositionAndRotation(pose.position, pose.rotation);
        }

        void ReadPointer(Pose reference)
        {
            var output = controller.mainCamera;
            var pointer = UnityInput.mousePosition;
            bool available = Application.isFocused && UnityInput.mousePresent && output.pixelRect.Contains(pointer)
                && !Drive424InputBindings.Capturing && !UnityInput.keyDownSuppressed;
            bool pan = buttons.enablePanning && (Held(buttons.panningKey) || Held(buttons.panningAlternateKey));
            bool rotate = !buttons.requireKeyPressed || Held(buttons.requiredKey) || Held(buttons.alternateKey);
            ApplyPointer(reference, pointer, available, PointerOverControls(pointer), pan, rotate, UnityInput.mouseScrollDelta);
        }

        bool PointerOverControls(Vector2 position)
        {
            var system = EventSystem.current;
            if (!system) return false;
            if (pointerSystem != system) { pointerSystem = system; pointerEvent = new PointerEventData(system); }
            pointerEvent.Reset();pointerEvent.position = position;
            pointerHits.Clear();system.RaycastAll(pointerEvent, pointerHits);
            // The transparent outside-click target owns dismissal, not camera movement.
            return pointerHits.Count > 0 && !pointerHits[0].gameObject.GetComponentInParent<DrivingMenuBackdrop>();
        }

        void ApplyPointer(Pose reference, Vector2 pointer, bool available, bool overControls, bool pan, bool rotate, float scroll)
        {
            var output = controller.mainCamera;var settings = controller.orbitControls;
            bool pressed = pan || (rotate && buttons.requireKeyPressed);
            if (!pressed) pointerBlocked = false;
            else if (!pointerPressed || !available) pointerBlocked = overControls || !available;
            pointerPressed = pressed;
            bool ownsGesture = available && (pressed ? !pointerBlocked : !overControls);
            var requested = !ownsGesture ? Gesture.None : pan ? Gesture.Pan : rotate ? Gesture.Rotate : Gesture.None;
            var delta = hasPointer && gesture == requested ? pointer - previousPointer : Vector2.zero;
            previousPointer = pointer;hasPointer = ownsGesture;gesture = requested;
            if (gesture == Gesture.Pan)
            {
                var displacement = SharedOrbitState.PanDisplacement(delta, Orbit.DesiredPose(reference).rotation,
                    Orbit.Distance, output.fieldOfView, output.pixelHeight);
                Orbit.PanBy(Quaternion.Inverse(reference.rotation) * displacement, buttons.panningBounds);
            }
            else if (gesture == Gesture.Rotate)
                Orbit.Rotate(new Vector2(delta.x, -delta.y) * settings.rotationDegreesPerPixel, MinPitch, MaxPitch);
            if (available && !overControls) Orbit.Zoom(scroll * 0.2048f, settings.zoomPerScrollStep, MinDistance, MaxDistance);
            Orbit.Rotate(Vector2.zero, MinPitch, MaxPitch);
        }

        float MinDistance => Mathf.Clamp(buttons.minDistance, 0.05f, 0.5f);
        public void ResetDrone() => drone.Reset();
        float MaxDistance => Mathf.Max(MinDistance, buttons.maxDistance);
        float PitchLimit => Mathf.Clamp(controller.orbitControls.pitchLimit, 1f, 89f);
        float MinPitch => Mathf.Clamp(config.viewMinAngle, -PitchLimit, PitchLimit);
        float MaxPitch => Mathf.Clamp(buttons.maxVerticalAngle, MinPitch, PitchLimit);
        static bool Held(UnityKey key) => key != UnityKey.None && UnityInput.GetKey(key);
    }
}
