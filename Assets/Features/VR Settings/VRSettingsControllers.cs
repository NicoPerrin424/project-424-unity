using System;
using UnityEngine;
using UnityEngine.XR;

namespace VehiclePhysics.UI
{
    // Uses the XR providers already installed for the driving camera. Controller
    // poses share its recentered tracking space, including a moving car/rig.
    internal sealed class VRSettingsControllers : IDisposable
    {
        static readonly InputFeatureUsage<Vector3> AimPosition = new InputFeatureUsage<Vector3>("PointerPosition");
        static readonly InputFeatureUsage<Quaternion> AimRotation = new InputFeatureUsage<Quaternion>("PointerRotation");
        readonly Hand left = new Hand(), right = new Hand();
        Hand active;
        LineRenderer line;
        Material material;
        public bool Changed { get; private set; }
        internal bool RayVisible => line != null && line.gameObject.activeInHierarchy && line.enabled;

        internal sealed class Hand
        {
            public bool tracked, held, down, up;
            public Ray ray;

            public void Step(bool tracking, bool trigger, Ray pose)
            {
                // A held trigger on reconnect/focus recovery must be released
                // before it can click. Tracking loss never releases a click.
                down = tracking && tracked && trigger && !held;
                up = tracking && tracked && !trigger && held;
                held = trigger;
                tracked = tracking;
                ray = pose;
            }

            public void Reset() { tracked = held = down = up = false; }
        }

        public bool Poll(Camera camera, out Ray ray, out bool down, out bool up)
        {
            Read(left, XRNode.LeftHand, camera);
            Read(right, XRNode.RightHand, camera);
            return Select(out ray, out down, out up);
        }

        internal bool Select(out Ray ray, out bool down, out bool up)
        {
            Hand next = active;
            if (right.down) next = right;
            else if (left.down) next = left;
            else if (next == null || !next.tracked) next = right.tracked ? right : left.tracked ? left : null;
            // Do not transfer a press to the other hand's release.
            bool switched = active != next;
            Changed = switched;
            active = next;
            ray = next != null ? next.ray : default;
            down = next != null && next.down;
            up = next != null && !switched && next.up;
            return next != null;
        }

        static void Read(Hand hand, XRNode node, Camera camera)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            bool tracked = device.isValid
                && device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracking) && tracking;
            Quaternion rotation = Quaternion.identity;
            bool pose = device.TryGetFeatureValue(AimPosition, out Vector3 position)
                && device.TryGetFeatureValue(AimRotation, out rotation);
            if (!pose)
            {
                pose = device.TryGetFeatureValue(CommonUsages.devicePosition, out position);
                pose &= device.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation);
            }
            bool hasTrigger = device.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed);
            bool trigger = hasTrigger && pressed;
            if (!hasTrigger)
                trigger = device.TryGetFeatureValue(CommonUsages.trigger, out float value) && value >= .75f;
            hand.Step(tracked && pose, trigger, TrackingRay(camera,
                InputTracking.GetLocalPosition(XRNode.CenterEye), InputTracking.GetLocalRotation(XRNode.CenterEye), position, rotation));
        }

        internal static Ray TrackingRay(Camera camera, Vector3 headPosition, Quaternion headRotation,
            Vector3 position, Quaternion rotation)
        {
            Quaternion trackingRotation = camera.transform.rotation * Quaternion.Inverse(headRotation);
            return new Ray(camera.transform.position + trackingRotation * (position - headPosition),
                trackingRotation * rotation * Vector3.forward);
        }

        public void ShowRay(bool visible, Ray ray, Vector3 endpoint)
        {
            if (visible && line == null)
            {
                var owner = new GameObject("VR Controller Pointer");
                line = owner.AddComponent<LineRenderer>();
                material = new Material(Resources.Load<Shader>("VRRecenterGuide"));
                line.sharedMaterial = material;
                line.positionCount = 2;
                line.startWidth = line.endWidth = .0015f;
                line.startColor = line.endColor = new Color32(0, 235, 235, 255);
                line.useWorldSpace = true;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
            }
            if (line == null) return;
            line.enabled = visible;
            if (!visible) return;
            line.SetPosition(0, ray.origin);
            line.SetPosition(1, endpoint);
        }

        public void Reset()
        {
            left.Reset();
            right.Reset();
            active = null;
            if (line != null) line.enabled = false;
        }

        public void Dispose()
        {
            Reset();
            if (line != null) UnityEngine.Object.Destroy(line.gameObject);
            if (material != null) UnityEngine.Object.Destroy(material);
            line = null;
            material = null;
        }
    }
}
