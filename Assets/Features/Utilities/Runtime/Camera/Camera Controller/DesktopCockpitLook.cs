using System;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.UI;

namespace Perrinn424.CameraSystem
{
    // One camera-owned input reader; no physics, network or vehicle-pose changes.
    internal sealed class DesktopCockpitLook : IDisposable
    {
        internal const float Angle = 55f;
        internal const float TurnSeconds = .12f;
        Perrinn424Input input;
        Transform target;
        readonly CockpitLookState state = new CockpitLookState();
        Camera renderedCamera;
        Quaternion originalRotation;
        int frame = -1, revision = -1;

        public void BeforeRender(Camera camera, Transform viewedTarget, bool cockpit)
        {
            Restore();
            var nextInput = viewedTarget ? viewedTarget.GetComponentInParent<VehicleBase>()?.GetComponentInChildren<Perrinn424Input>(true) : null;
            string name = nextInput ? nextInput.inputUserName : null;
            if (viewedTarget != target || nextInput != input)
            {
                target = viewedTarget;
                input = nextInput;
                state.Reset();
                frame = -1;
            }
            if (frame != Time.frameCount)
            {
                frame = Time.frameCount;
                bool blocked = !cockpit || !Application.isFocused || !input || !input.isActiveAndEnabled
                    || VRCamera.IsVRActive() || InputSetupDialog.IsConfiguringControls(name)
                    || Perrinn.Drive424.Drive424InputBindings.Editing || Perrinn.Drive424.Drive424InputBindings.Capturing;
                int nextRevision = InputSetupDialog.ConfigurationRevision;
                if (revision != nextRevision) { state.Reset(); revision = nextRevision; }
                state.Step(input && input.CockpitLookLeftHeld, input && input.CockpitLookRightHeld,
                    blocked, Time.unscaledDeltaTime);
            }
            if (!camera || !viewedTarget || state.Yaw == 0) return;
            renderedCamera = camera;
            originalRotation = camera.transform.rotation;
            camera.transform.rotation = Quaternion.AngleAxis(state.Yaw, viewedTarget.up) * originalRotation;
        }

        public void AfterRender(Camera camera)
        {
            if (camera == renderedCamera) Restore();
        }

        void Restore()
        {
            if (renderedCamera) renderedCamera.transform.rotation = originalRotation;
            renderedCamera = null;
        }

        public void Cancel() { Restore(); state.Reset(); frame = -1; }

        public void Dispose()
        {
            Restore();
            target = null;
            input = null;
            state.Reset();
        }
    }

    internal sealed class CockpitLookState
    {
        public float Yaw { get; private set; }
        bool waitingForRelease = true;

        public void Reset() { Yaw = 0; waitingForRelease = true; }

        public void Step(bool left, bool right, bool blocked, float seconds)
        {
            if (blocked) { Reset(); return; }
            if (waitingForRelease)
            {
                waitingForRelease = left || right;
                return;
            }
            float desired = left == right ? 0 : left ? -DesktopCockpitLook.Angle : DesktopCockpitLook.Angle;
            Yaw = Mathf.MoveTowards(Yaw, desired, DesktopCockpitLook.Angle / DesktopCockpitLook.TurnSeconds * Mathf.Max(0, seconds));
        }
    }
}
