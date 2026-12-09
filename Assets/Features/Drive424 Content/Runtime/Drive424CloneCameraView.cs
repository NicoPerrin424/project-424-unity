using System;
using System.Collections.Generic;
using Cinemachine;
using Perrinn424.CameraSystem;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using VehiclePhysics;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424
{
    // Retarget the existing output rig to camera-only anchors. No cameras, vehicle
    // actors, controls or hardware handlers are cloned. Everything is session-owned.
    public sealed class Drive424CloneCameraView : IDisposable
    {
        struct Director { public SilverstoneBroadcastDirector Value;public Transform Target;public Func<float> Clock; }
        struct Shot { public CinemachineVirtualCameraBase Camera; public Transform LookAt, Follow; }
        readonly CameraController controller;
        readonly Func<Vector3, DroneReferenceSample> originalDroneReference, replayDroneReference;
        readonly VPCameraController rig;
        readonly Transform owner, originalTarget;
        readonly VPCameraTarget originalConfig;
        readonly CameraController.Mode originalMode;
        readonly GameObject originalFront, originalRear;
        readonly float originalFov;
        readonly bool originalFollowVelocity;
        readonly int originalIndex;
        readonly List<Director> directors=new List<Director>();
        readonly List<Shot> shots = new List<Shot>();
        readonly Dictionary<Transform, Transform> anchors = new Dictionary<Transform, Transform>();
        Drive424EditorCameraOwner cameraOwner;
        GameObject proxy;
        Transform followed;
        PhysicsCameraMode replayPhysics;
        Drive424ReplayCameraOutput replayOutput;
        bool bound, disposed;
        public bool Active => bound && !disposed;
        public CameraController.Mode Mode => controller ? controller.CurrentMode : CameraController.Mode.Driver;

        public static Drive424CloneCameraView Create(Transform owner)
        {
            if (!owner) throw new ArgumentException("Driving car unavailable.");
            if (VehiclePhysics.VRCamera.IsVRActive()) throw new InvalidOperationException("Clone viewing is available in the desktop Game view.");
            var controllers = Object.FindObjectsOfType<CameraController>();
            if (controllers.Length > 16) throw new InvalidOperationException("Camera controller budget exceeded.");
            CameraController selected = null;
            foreach (var candidate in controllers) {
                if (!candidate.isActiveAndEnabled || candidate.gameObject.scene != owner.gameObject.scene
                    || !candidate.mainCamera || candidate.mainCamera.targetTexture || !candidate.tvCameraSystem) continue;
                var vp = candidate.tvCameraSystem.GetComponent<VPCameraController>();
                if (!vp || !vp.target || !vp.target.IsChildOf(owner)) continue;
                if (selected) throw new InvalidOperationException("Choose a scene with one driving camera rig.");
                selected = candidate;
            }
            if (!selected) throw new InvalidOperationException("The driving camera rig is unavailable.");
            return new Drive424CloneCameraView(selected, owner);
        }
        public Drive424CloneCameraView(CameraController controller, Transform owner)
        {
            this.controller = controller; this.owner = owner;
            if (!controller || !controller.mainCamera || !controller.tvCameraSystem || !owner)
                throw new ArgumentException("Driving camera rig unavailable.");
            rig = controller.tvCameraSystem.GetComponent<VPCameraController>();
            if (!rig || !rig.target) throw new ArgumentException("Driving camera target unavailable.");
            originalDroneReference = controller.DroneReferenceProvider;
            var pilot = owner.GetComponentInChildren<Autopilot>(true);
            var reference = new Drive424DroneReference(() => pilot ? pilot.recordedLap : null);
            replayDroneReference = reference.Sample;
            originalTarget = rig.target;
            originalConfig = originalTarget.GetComponentInParent<VPCameraTarget>();
            if (!originalConfig || !originalConfig.transform.IsChildOf(owner)) {
                // Driving scenes target the vehicle root; the authored camera setup is
                // on its Cameras child. Never search other cars or pick an ambiguous setup.
                var configs = owner.GetComponentsInChildren<VPCameraTarget>(true);
                if (configs.Length != 1) throw new ArgumentException("Driving camera configuration is missing or ambiguous.");
                originalConfig = configs[0];
            }
            originalMode = controller.CurrentMode; originalFront = controller.physicsCameraFront; originalRear = controller.physicsCameraRear;
            originalFov = controller.mainCamera.fieldOfView; originalFollowVelocity = rig.smoothFollow.followVelocity; originalIndex = rig.customCameraIndex;
            try {
                proxy = new GameObject("Remote car camera anchors"); proxy.SetActive(false);
                proxy.transform.SetPositionAndRotation(owner.position, owner.rotation);
                proxy.transform.localScale = owner.lossyScale;
                var configObject = Anchor(originalConfig.transform).gameObject;
                var config = configObject.AddComponent<VPCameraTarget>();
                config.lookAtPoint = Anchor(originalConfig.lookAtPoint); config.attachToPoint = Anchor(originalConfig.attachToPoint);
                config.driverCameraIsInterior = originalConfig.driverCameraIsInterior;
                config.viewDistance = originalConfig.viewDistance; config.viewHeight = originalConfig.viewHeight;
                config.viewDamping = originalConfig.viewDamping; config.viewMinDistance = originalConfig.viewMinDistance;
                config.viewMinAngle = originalConfig.viewMinAngle; config.targetRadius = originalConfig.targetRadius;
                config.useCustomCameras = originalConfig.useCustomCameras; config.currentCustomCamera = originalConfig.currentCustomCamera;
                var source = originalConfig.customCameras ?? new VPCameraTarget.CustomCamera[0];
                if (source.Length > 16) throw new InvalidOperationException("Custom camera budget exceeded.");
                config.customCameras = new VPCameraTarget.CustomCamera[source.Length];
                for (int i = 0; i < source.Length; i++) {
                    var camera = source[i];
                    config.customCameras[i] = new VPCameraTarget.CustomCamera { mode = camera.mode, reference = Anchor(camera.reference),
                        enabled = camera.enabled, isInteriorCamera = camera.isInteriorCamera, isDriverCamera = camera.isDriverCamera,
                        onEnableMessage = "", key = VersionCompatibility.UnityKey.None };
                }
                var all = Object.FindObjectsOfType<CinemachineVirtualCameraBase>(true);
                if (all.Length > 256) throw new InvalidOperationException("TV camera budget exceeded.");
                foreach (var camera in all) {
                    if (camera.gameObject.scene != owner.gameObject.scene) continue;
                    if ((camera.LookAt && camera.LookAt.IsChildOf(owner)) || (camera.Follow && camera.Follow.IsChildOf(owner)))
                        shots.Add(new Shot { Camera = camera, LookAt = camera.LookAt, Follow = camera.Follow });
                }
                // Resolve every anchor before changing the live rig, so a budget/configuration
                // failure leaves all original camera targets untouched.
                foreach (var shot in shots) {
                    if (shot.LookAt && shot.LookAt.IsChildOf(owner)) Anchor(shot.LookAt);
                    if (shot.Follow && shot.Follow.IsChildOf(owner)) Anchor(shot.Follow);
                }
                var broadcast=Object.FindObjectsOfType<SilverstoneBroadcastDirector>(true);
                if(broadcast.Length>16)throw new InvalidOperationException("Broadcast director budget exceeded.");
                foreach(var director in broadcast) {
                    if(director.gameObject.scene!=owner.gameObject.scene || !director.target || !director.target.IsChildOf(owner))continue;
                    directors.Add(new Director {Value=director,Target=director.target,Clock=director.EvaluationClock});
                    Anchor(director.target);
                }
                var front = originalFront ? Anchor(originalFront.transform).gameObject : null;
                var rear = originalRear ? Anchor(originalRear.transform).gameObject : null;
                if (front) front.SetActive(false); if (rear) rear.SetActive(false);
                if (controller.mainCamera.GetComponent<Drive424EditorCameraOwner>())
                    throw new InvalidOperationException("The camera already has a view owner.");
                cameraOwner = controller.mainCamera.gameObject.AddComponent<Drive424EditorCameraOwner>();
                cameraOwner.Owner = owner.GetComponent<VehicleBase>();
                bound = true;
                controller.SetMode(CameraController.Mode.Driver);
                controller.physicsCameraFront = front; controller.physicsCameraRear = rear;
                rig.target = config.transform; rig.SetTargetConfig(config);
                rig.smoothFollow.followVelocity = false; // Graphics have no Rigidbody; follow their heading.
                foreach (var shot in shots) {
                    if (!shot.Camera) continue;
                    if (shot.LookAt && shot.LookAt.IsChildOf(owner)) shot.Camera.LookAt = anchors[shot.LookAt];
                    if (shot.Follow && shot.Follow.IsChildOf(owner)) shot.Camera.Follow = anchors[shot.Follow];
                }
                foreach(var director in directors) {
                    director.Value.target=anchors[director.Target];director.Value.ResetTracking();
                }
                proxy.SetActive(true);
                controller.SetMode(originalMode); rig.ResetCamera();
            } catch { Dispose(); throw; }
        }
        Transform Anchor(Transform source)
        {
            if (!source) return null;
            if (anchors.TryGetValue(source, out var found)) return found;
            if (!source.IsChildOf(owner)) throw new ArgumentException("Camera anchor is outside the driving car.");
            if (anchors.Count >= 64) throw new InvalidOperationException("Camera anchor budget exceeded.");
            var copy = new GameObject(source.name).transform; copy.SetParent(proxy.transform, false);
            copy.localPosition = owner.InverseTransformPoint(source.position);
            copy.localRotation = Quaternion.Inverse(owner.rotation) * source.rotation;
            anchors.Add(source, copy); return copy;
        }
        // Replay keeps the selected simulated car as the parent of the camera
        // anchors so orbit/physics views resolve that car's suspension and aero.
        public bool FollowVehicle(Transform target)
        {
            if (!Active || !target) return false;
            Drive424CarVisibility.PrepareView(owner, target);
            controller.DroneReferenceProvider = replayDroneReference;
            if (!replayOutput) { replayOutput=controller.mainCamera.gameObject.AddComponent<Drive424ReplayCameraOutput>();replayOutput.Bind(controller,owner); }
            replayOutput.Followed=target;
            foreach(var director in directors)if(director.Value)director.Value.EvaluationClock=()=>Time.unscaledTime;
            if (followed != target) {
                foreach(var director in directors)if(director.Value)director.Value.ResetTracking();
                var mode = controller.CurrentMode;
                controller.SetMode(CameraController.Mode.Driver);
                if (replayPhysics) Object.DestroyImmediate(replayPhysics);
                proxy.transform.SetParent(target, true);
                if (controller.physicsCameraRear) {
                    var anchor = controller.physicsCameraRear;
                    anchor.SetActive(false);
                    replayPhysics = anchor.AddComponent<PhysicsCameraMode>();
                    replayPhysics.wheelsToShowGizmos = target.GetComponentsInChildren<VPKinematicWheelCollider>(true);
                    var authored = originalRear ? originalRear.GetComponent<PhysicsCameraMode>() : null;
                    var hidden = new List<GameObject>();
                    if (authored) foreach (var item in authored.disableGameObjects) {
                        var mapped = item ? Counterpart(item.transform, target) : null;
                        if (mapped) hidden.Add(mapped.gameObject);
                    }
                    replayPhysics.disableGameObjects = hidden.ToArray();
                }
                rig.SetTargetConfig(proxy.GetComponentInChildren<VPCameraTarget>(true));
                foreach (var shot in shots) if (shot.Camera) shot.Camera.PreviousStateIsValid = false;
                controller.SetMode(mode);
            }
            return Follow(target);
        }
        public void ReleaseVehicle()
        {
            if (controller && controller.DroneReferenceProvider == replayDroneReference)
                controller.DroneReferenceProvider = originalDroneReference;
            Drive424CarVisibility.ReleaseView(owner);
            if (replayPhysics) { replayPhysics.enabled = false; Object.DestroyImmediate(replayPhysics); }
            if (proxy) proxy.transform.SetParent(null, true);
            if (replayOutput) replayOutput.Followed=null;
            followed = null;
        }
        Transform Counterpart(Transform original, Transform target)
        {
            if (original == owner) return target;
            if (!original || !original.IsChildOf(owner)) return null;
            string path = original.name;
            while (original.parent != owner) { original = original.parent; path = original.name + "/" + path; }
            return target.Find(path);
        }
        public bool Follow(Transform target) => target && FollowPose(target,target.position,target.rotation);
        public bool FollowPose(Transform target,Vector3 position,Quaternion rotation)
        {
            if (!Active || !target || !target.gameObject.activeInHierarchy || !proxy || !controller || !rig) return false;
            Drive424CarVisibility.PrepareView(owner, target);
            proxy.transform.SetPositionAndRotation(position,rotation);
            proxy.transform.localScale = target.lossyScale;
            if (followed != target) { followed = target; rig.ResetCamera(); }
            return true;
        }
        public void NextMode() { if (Active && controller) controller.NextMode(); }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            if (controller && controller.DroneReferenceProvider == replayDroneReference)
                controller.DroneReferenceProvider = originalDroneReference;
            Drive424CarVisibility.ReleaseView(owner);
            if (bound) {
                if (controller) controller.SetMode(CameraController.Mode.Driver);
                foreach (var shot in shots) if (shot.Camera) { shot.Camera.LookAt = shot.LookAt; shot.Camera.Follow = shot.Follow; }
                foreach(var director in directors)if(director.Value) {
                    director.Value.target=director.Target;director.Value.EvaluationClock=director.Clock;director.Value.ResetTracking();
                }
                if (controller) { controller.physicsCameraFront = originalFront; controller.physicsCameraRear = originalRear; }
                if (rig) {
                    rig.target = originalTarget;
                    if (originalConfig) rig.SetTargetConfig(originalConfig);
                    rig.smoothFollow.followVelocity = originalFollowVelocity;
                }
                if (controller) controller.SetMode(originalMode);
                if (rig) { rig.customCameraIndex = originalIndex; rig.ResetCamera(); }
                if (controller && controller.mainCamera) controller.mainCamera.fieldOfView = originalFov;
            }
            if (replayPhysics) Object.DestroyImmediate(replayPhysics);
            if (replayOutput) Object.DestroyImmediate(replayOutput);
            bound = false;
            if (cameraOwner) Object.DestroyImmediate(cameraOwner); cameraOwner = null;
            if (proxy) Object.DestroyImmediate(proxy); proxy = null;
            anchors.Clear(); shots.Clear();directors.Clear();
        }
    }
}
