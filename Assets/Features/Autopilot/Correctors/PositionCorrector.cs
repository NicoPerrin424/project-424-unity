using System;
using UnityEngine;

namespace Perrinn424.AutopilotSystem
{
    [Serializable]
    public class PositionCorrector : Corrector
    {
        public Vector3 correctionAxis = Vector3.right;
        public float maxForceP;
        public float maxForceD;



        public Vector3 localApplicationPosition;
        public Vector3 ApplicationPosition { get; private set; }

        public override float MaxForceP => maxForceP;

        public override float MaxForceD => maxForceD;

        private float previousUnsignedError;
        private Vector3 localForce;

        public void Correct(Vector3 targetPosition)
        {

            ApplicationPosition = rb.transform.TransformPoint(localApplicationPosition);

            Vector3 dir = targetPosition - ApplicationPosition;
            dir = Vector3.ProjectOnPlane(dir, rb.transform.up);
            Vector3 localDir = rb.transform.InverseTransformDirection(dir);
            Vector3 errorVector = Vector3.Project(localDir, correctionAxis);
            float sign = Mathf.Sign(Vector3.Dot(errorVector, correctionAxis));
            float unsignedError = errorVector.magnitude;
            Error = sign*unsignedError;

            UpdatePID(unsignedError);

            PIDController.input = Error;
            PIDController.Compute();
            localForce = -correctionAxis * PIDController.output;

            Force = rb.transform.TransformVector(localForce);

            rb.AddForceAtPosition(Force, ApplicationPosition);

            previousUnsignedError = unsignedError;
        }

        // Planar force limits remain the default for existing callers; car two opts out.
        public bool PlanarForceLimitsEnabled { get; set; } = true;
        // Actual term contributions, before the optional final sum limit.
        public Vector3 PlanarP { get; private set; }
        public Vector3 PlanarI { get; private set; }
        public Vector3 PlanarD { get; private set; }
        // Signed diagnostics only: positive acts along the planar error toward the target.
        public Vector3 PlanarErrorDirection { get; private set; }
        public Vector4 PlanarSignedForces => new Vector4(
            Vector3.Dot(PlanarP, PlanarErrorDirection), Vector3.Dot(PlanarI, PlanarErrorDirection),
            Vector3.Dot(PlanarD, PlanarErrorDirection), Vector3.Dot(Force, PlanarErrorDirection));
        private Vector3 measurementProportional;
        private bool hasIntegralLimit;
        private float integralLimit;
        // Runtime-only tuning: existing serialized autopilot settings stay unchanged.
        public float PlanarIntegralLimit
        {
            get => hasIntegralLimit ? integralLimit : Mathf.Max(0, max);
            set {
                integralLimit = float.IsNaN(value) || float.IsInfinity(value) ? 0 : Mathf.Max(0, value);
                hasIntegralLimit = true;
            }
        }
        public void ClearPlanarIntegral()
        {
            planarIntegral = mode == default(EdyCommonTools.PIDController.ProportionalMode)
                ? Vector3.zero : measurementProportional;
            PlanarI = Vector3.zero;
        }
        private Vector3 previousPlanarTarget;
        private Vector3 planarIntegral;
        private bool hasPlanarHistory;
        private EdyCommonTools.PIDController.ProportionalMode planarMode;

        // One vector PID, one gain set, one force. Keep history in world coordinates
        // so turning the car cannot rotate old longitudinal error into lateral error.
        public void CorrectPlanar(Vector3 targetPosition)
        {
            float dt = Time.fixedDeltaTime;
            Vector3 targetVelocity = hasPlanarHistory && dt > 0
                ? (targetPosition - previousPlanarTarget) / dt : rb.velocity;
            CorrectPlanar(targetPosition, targetVelocity);
        }

        // Sampled references supply their measured velocity separately: a held
        // network position must not imply that the reference car has stopped.
        public void CorrectPlanar(Vector3 targetPosition, Vector3 targetVelocity)
        {
            ApplicationPosition = rb.transform.TransformPoint(localApplicationPosition);
            CorrectPlanarError(targetPosition - rb.position, targetVelocity - rb.velocity, targetPosition);
        }

        // Axle correction measures and applies at the same physical point, including
        // angular velocity in D. Each corrector owns independent integral/PID history.
        public void CorrectPlanarAtPoint(Vector3 targetPosition, Vector3 targetVelocity, Vector3 localPoint)
            => CorrectPlanarAtPoint(targetPosition, targetVelocity, localPoint, Time.fixedDeltaTime);

        public void CorrectPlanarAtPoint(Vector3 targetPosition, Vector3 targetVelocity, Vector3 localPoint, float controlStep)
        {
            // Use the physics pose, never an interpolated/stale visual transform.
            ApplicationPosition = rb.position + rb.rotation * Vector3.Scale(localPoint, rb.transform.lossyScale);
            CorrectPlanarError(targetPosition - ApplicationPosition,
                targetVelocity - rb.GetPointVelocity(ApplicationPosition), targetPosition, controlStep);
        }

        // Reapply the held world-space force at the current axle point each physics step.
        public void HoldPlanarAtPoint(Vector3 localPoint)
        {
            if (!enabled || rb == null) return;
            ApplicationPosition = rb.position + rb.rotation * Vector3.Scale(localPoint, rb.transform.lossyScale);
            rb.AddForceAtPosition(Force, ApplicationPosition);
        }

        private void CorrectPlanarError(Vector3 displacement, Vector3 relativeVelocity, Vector3 targetPosition, float controlStep = -1)
        {
            Vector3 up = rb.rotation * Vector3.up;
            Vector3 error = Vector3.ProjectOnPlane(displacement, up);
            Error = error.magnitude;
            float dt = controlStep < 0 ? Time.fixedDeltaTime : controlStep;
            if (!enabled || dt <= 0) {
                ResetPlanarHistory();
                Force = Vector3.zero;
                return;
            }
            if (hasPlanarHistory && planarMode != mode) ResetPlanarHistory();
            // Hold the last valid direction below 0.1 mm rather than normalize noise.
            if (error.sqrMagnitude > .00000001f) PlanarErrorDirection = error.normalized;

            // D is relative velocity. Keep the sampled target's velocity between
            // packets instead of differentiating position holds and packet jumps.
            Vector3 change = hasPlanarHistory
                ? Vector3.ProjectOnPlane(relativeVelocity, up) * dt
                : Vector3.zero;
            float limit = Mathf.Max(0, max);
            float scheduledP = PlanarForceLimitsEnabled && Error > 0 ? Mathf.Min(kp, Mathf.Max(0, maxForceP) / Error) : kp;
            Vector3 proportional;
            planarIntegral = Vector3.ProjectOnPlane(planarIntegral, up);
            if (mode == default(EdyCommonTools.PIDController.ProportionalMode)) {
                // SDK default: proportional on error, with an optional integral limit.
                proportional = scheduledP * error;
                planarIntegral = LimitPlanarForce(planarIntegral + ki * error * dt, PlanarIntegralLimit);
                PlanarP = proportional;
                PlanarI = planarIntegral;
            }
            else {
                // SDK proportional-on-measurement mode accumulates P and I together.
                proportional = Vector3.zero;
                Vector3 previousP = Vector3.ProjectOnPlane(measurementProportional, up);
                Vector3 nextP = LimitPlanarForce(previousP + scheduledP * change, Mathf.Max(0, maxForceP));
                Vector3 nextI = LimitPlanarForce(planarIntegral - previousP + ki * error * dt, PlanarIntegralLimit);
                Vector3 rawPi = nextP + nextI;
                float contributionScale = PlanarForceLimitsEnabled && rawPi.magnitude > limit ? limit / rawPi.magnitude : 1;
                measurementProportional = nextP * contributionScale;
                planarIntegral = LimitPlanarForce(rawPi, limit);
                PlanarP = measurementProportional;
                PlanarI = planarIntegral - measurementProportional;
            }
            Vector3 derivative = LimitPlanarForce(kd * change / dt, Mathf.Max(0, maxForceD));
            PlanarD = derivative;
            Force = LimitPlanarForce(
                Vector3.ProjectOnPlane(proportional + planarIntegral + derivative, up), limit);
            rb.AddForceAtPosition(Force, ApplicationPosition);
            previousPlanarTarget = targetPosition;
            planarMode = mode;
            hasPlanarHistory = true;
        }

        private Vector3 LimitPlanarForce(Vector3 force, float limit)
            => PlanarForceLimitsEnabled ? Vector3.ClampMagnitude(force, limit) : force;

        private void ResetPlanarHistory()
        {
            previousPlanarTarget = PlanarErrorDirection = Vector3.zero;
            PlanarP = PlanarI = PlanarD = measurementProportional = Vector3.zero;
            planarIntegral = Vector3.zero;
            hasPlanarHistory = false;
        }

        public void Reset()
        {
            Init(rb);
            ResetPlanarHistory();
            previousUnsignedError = 0;
            Error = 0;
            Force = Vector3.zero;
            localForce = Vector3.zero;
        }

        private void UpdatePID(float unsignedError)
        {
            float kpTemp = Error == 0 ? kp : Mathf.Min(kp, maxForceP / unsignedError);
            float kdTemp = Mathf.Min(kd, maxForceD * Time.deltaTime / Mathf.Abs(unsignedError - previousUnsignedError));

            UpdatePIDSettings(kpTemp, ki, kdTemp);
        }
    } 
}
