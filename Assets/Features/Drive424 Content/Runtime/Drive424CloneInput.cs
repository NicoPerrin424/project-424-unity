#if UNITY_EDITOR
using UnityEngine;
using Perrinn424.AutopilotSystem;
using VehiclePhysics;

namespace Perrinn.Drive424.Editor
{
    // The clone receives resolved driving commands, never a local input device
    // or its own path follower. Steering aids/autopilot run only on car one.
    public sealed class Drive424CloneInput : VehicleBehaviour
    {
        public Drive424InputClient Client { get; set; }
        // The front corrector owns the common tuning exposed by the diagnosis window.
        public PositionCorrector positionCorrector;
        public PositionCorrector RearCorrector { get; } = new PositionCorrector { PlanarForceLimitsEnabled = false };
        public const float AxleSpacing = 3f;
        public Vector3 FrontLocalPoint => new Vector3(0, body.centerOfMass.y, 0);
        public Vector3 RearLocalPoint => new Vector3(0, body.centerOfMass.y, -AxleSpacing);
        public const float MaxPredictionTime = .15f;
        public const float PositionResetDistance = 2.5f;
        public bool predictTarget = true;
        public Vector3 EstimatedReferencePosition { get; private set; }
        public float EstimatedReferenceHeading { get; private set; }
        public Vector3 EstimatedReferenceVelocity { get; private set; }
        public float EstimatedReferenceYawRate { get; private set; }
        public Vector3 EstimatedReferenceFrontPoint => body == null ? Vector3.zero
            : EstimatedReferencePosition + ReferenceRotation(EstimatedReferenceHeading)
                * Vector3.Scale(FrontLocalPoint, transform.lossyScale);
        public float PredictionTime { get; private set; }
        public bool PredictionCapped { get; private set; }
        public bool HasEstimatedReference { get; private set; }
        public float EstimatedPositionError => body == null ? 0 : Vector3.Distance(body.position, EstimatedReferencePosition);
        Rigidbody body;
        bool correcting, rearInitialized;
        readonly Drive424ReferenceFilter references = new Drive424ReferenceFilter();
        readonly Drive424RecoveryGate recovery = new Drive424RecoveryGate();
        bool HasFreshSnapshot
        {
            get {
                if (Client == null || !Client.Running || !Client.HasSnapshot) return false;
                double age = Drive424InputClient.Now - Client.Latest.sentAt;
                return age >= 0 && age <= .25;
            }
        }
        public override void OnEnableVehicle()
        {
            body = vehicle.GetComponent<Rigidbody>();
            positionCorrector?.Init(body);
            RearCorrector.Init(body);
            rearInitialized = true;
            correcting = false;
            ResetReferenceVelocity();
            vehicle.onBeforeUpdateBlocks += UpdateBeforeBlocks;
        }
        public override void OnDisableVehicle()
        {
            vehicle.onBeforeUpdateBlocks -= UpdateBeforeBlocks;
            CorrectPosition(false, default);
        }
        void UpdateBeforeBlocks()
        {
            bool fresh = HasFreshSnapshot;
            var state = Client == null ? default : Client.Latest;
            // Match autopilot's timing: telemetry also writes custom slot 51
            // (rear-wheel torque), overwriting InputThrottlePosition between steps.
            // Restore the echoed controls immediately before the controller reads them.
            Apply((Perrinn424CarController)vehicle, fresh, state);
            bool newReference = fresh && references.Push(state, Client.LatestSimulationTime);
            bool poseFresh = fresh && references.HasReference
                && Drive424InputClient.Now - references.Reference.sentAt <= .25;
            HasEstimatedReference = poseFresh && references.HasVelocity;
            var reference = references.Reference;
            EstimatedReferencePosition = reference.position;
            EstimatedReferenceVelocity = references.Velocity;
            EstimatedReferenceHeading = reference.heading;
            EstimatedReferenceYawRate = references.YawRate;
            PredictionTime = 0;
            PredictionCapped = false;
            if (HasEstimatedReference) {
                double age = Time.fixedTimeAsDouble - references.SimulationTime;
                PredictionTime = PredictionSeconds(age);
                references.PredictMotion(PredictionTime, out Vector3 position, out Vector3 velocity,
                    out float predictedHeading, out float yawRate);
                EstimatedReferencePosition = position;
                EstimatedReferenceVelocity = velocity;
                EstimatedReferenceHeading = predictedHeading;
                EstimatedReferenceYawRate = yawRate;
                PredictionCapped = age > MaxPredictionTime;
            }
            // A capped estimate no longer represents the current source position.
            // Do not pull the clone backward toward a frozen target during a hitch.
            HasEstimatedReference = HasEstimatedReference && !PredictionCapped;
            // Recover excessive divergence using the best fresh pose, independently
            // of the force-target prediction toggle. Normal tracking remains physical.
            float heading = EstimatedReferenceHeading;
            float error = Vector3.Distance(body.position, EstimatedReferencePosition);
            if (recovery.ShouldReset(HasEstimatedReference, newReference, references.SimulationTime, error)
                && TryResetPosition(true, EstimatedReferencePosition, heading)) return;
            Vector3 target = predictTarget && HasEstimatedReference ? EstimatedReferencePosition : reference.position;
            if (!poseFresh) { CorrectPosition(false, target); return; }
            if (!HasEstimatedReference) { SuspendPositionCorrection(); return; }
            float targetHeading = predictTarget ? heading : reference.heading;
            CorrectAxles(target, predictTarget ? EstimatedReferenceVelocity : references.Velocity,
                targetHeading, predictTarget ? EstimatedReferenceYawRate : references.YawRate);
        }
        public void SuspendPositionCorrection()
        {
            if (correcting) ResetAxles();
            correcting = false;
            // Keep the accepted reference/velocity: the next valid packet can resume
            // directly, while integral/derivative force history starts cleanly.
        }
        static float PredictionSeconds(double elapsed) => double.IsNaN(elapsed) ? 0
            : (float)System.Math.Max(0, System.Math.Min(MaxPredictionTime, elapsed));
        public static Vector3 PredictReference(Vector3 position, Vector3 velocity, double elapsed, out float seconds)
        {
            seconds = PredictionSeconds(elapsed);
            return position + velocity * seconds;
        }
        public static float PredictHeading(float heading, float yawRate, double elapsed)
        {
            PredictReference(Vector3.zero, Vector3.zero, elapsed, out float seconds);
            return Mathf.DeltaAngle(0, heading + yawRate * seconds);
        }
        public bool TryResetPosition(bool fresh, Vector3 targetPosition, float targetHeading)
        {
            if (!fresh || !Finite(targetPosition.x) || !Finite(targetPosition.y)
                || !Finite(targetPosition.z) || !Finite(targetHeading)) return false;
            if (body == null) body = GetComponent<Rigidbody>();
            if (body == null || Vector3.Distance(body.position, targetPosition) <= PositionResetDistance) return false;
            // The wire contains yaw only. Keep the clone's slope attitude and momentum.
            Quaternion rotation = Quaternion.AngleAxis(
                Mathf.DeltaAngle(body.rotation.eulerAngles.y, targetHeading), Vector3.up) * body.rotation;
            Vector3 velocity = body.velocity, angularVelocity = body.angularVelocity;
            // Notify VPP so wheel/contact and visual reposition handlers follow the body.
            if (vehicle != null) vehicle.Reposition(targetPosition, rotation);
            body.position = targetPosition;
            body.rotation = rotation;
            body.velocity = velocity;
            body.angularVelocity = angularVelocity;
            ResetAxles();
            correcting = false;
            return true;
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        void ResetReferenceVelocity()
        {
            references.Reset(); recovery.Reset();
            HasEstimatedReference = PredictionCapped = false;
            EstimatedReferencePosition = Vector3.zero;
            EstimatedReferenceHeading = EstimatedReferenceYawRate = 0;
            EstimatedReferenceVelocity = Vector3.zero;
            PredictionTime = 0;
        }
        public void CorrectPosition(bool fresh, Vector3 targetPosition)
        {
            if (!fresh) ResetReferenceVelocity();
            if (positionCorrector == null) return;
            if (!fresh) {
                if (correcting) ResetAxles();
                correcting = false;
                return;
            }
            EnsureBody();
            CorrectAxles(targetPosition, body.velocity, body.rotation.eulerAngles.y, body.angularVelocity.y * Mathf.Rad2Deg);
        }
        public void CorrectPosition(bool fresh, Vector3 targetPosition, Vector3 targetVelocity)
        {
            if (!fresh) { CorrectPosition(false, targetPosition); return; }
            if (positionCorrector == null) return;
            EnsureBody();
            CorrectAxles(targetPosition, targetVelocity, body.rotation.eulerAngles.y, body.angularVelocity.y * Mathf.Rad2Deg);
        }
        void EnsureBody()
        {
            if (body == null) body = GetComponent<Rigidbody>();
            if (!rearInitialized) {
                RearCorrector.Init(body);
                rearInitialized = true;
            }
        }
        void ResetAxles()
        {
            positionCorrector?.Reset();
            if (body != null) RearCorrector.Reset();
        }
        public void ClearAxleIntegrals()
        {
            positionCorrector?.ClearPlanarIntegral();
            RearCorrector.ClearPlanarIntegral();
        }
        public void CorrectAxles(Vector3 targetPosition, Vector3 targetVelocity, float targetHeading, float yawRate)
        {
            if (positionCorrector == null) return;
            EnsureBody();
            // Share settings only, never controller state. No serialized settings change.
            RearCorrector.enabled = positionCorrector.enabled;
            RearCorrector.PlanarForceLimitsEnabled = positionCorrector.PlanarForceLimitsEnabled;
            RearCorrector.kp = positionCorrector.kp; RearCorrector.ki = positionCorrector.ki; RearCorrector.kd = positionCorrector.kd;
            RearCorrector.maxForceP = positionCorrector.maxForceP; RearCorrector.maxForceD = positionCorrector.maxForceD;
            RearCorrector.PlanarIntegralLimit = positionCorrector.PlanarIntegralLimit;
            RearCorrector.max = positionCorrector.max; RearCorrector.mode = positionCorrector.mode;
            // The wire supplies yaw only: retain the clone's current slope attitude.
            Quaternion targetRotation = ReferenceRotation(targetHeading);
            Vector3 omega = Vector3.up * (yawRate * Mathf.Deg2Rad);
            CorrectAxle(positionCorrector, FrontLocalPoint, targetPosition, targetVelocity, targetRotation, omega);
            CorrectAxle(RearCorrector, RearLocalPoint, targetPosition, targetVelocity, targetRotation, omega);
            correcting = true;
        }
        Quaternion ReferenceRotation(float heading) => Quaternion.AngleAxis(
            Mathf.DeltaAngle(body.rotation.eulerAngles.y, heading), Vector3.up) * body.rotation;
        void CorrectAxle(PositionCorrector corrector, Vector3 point, Vector3 position, Vector3 velocity,
            Quaternion rotation, Vector3 omega)
        {
            Vector3 offset = rotation * Vector3.Scale(point, transform.lossyScale);
            corrector.CorrectPlanarAtPoint(position + offset, velocity + Vector3.Cross(omega, offset), point);
        }
        public override void ApplyVehicleInput()
        {
            Apply((Perrinn424CarController)vehicle, HasFreshSnapshot, Client == null ? default : Client.Latest);
        }
        public static void Apply(Perrinn424CarController car, bool fresh, Drive424InputProtocol.State state)
        {
            var input = car.data.Get(Channel.Input);
            var custom = car.data.Get(Channel.Custom);
            input[InputData.Steer] = fresh ? state.steer : 0;
            input[InputData.Throttle] = fresh ? state.throttle : 0;
            input[InputData.Brake] = fresh ? state.brake : 10000;
            input[InputData.AutomaticGear] = fresh ? DecodeGear(state.gear) : (int)Gearbox.AutomaticGear.N;
            input[InputData.Retarder] = fresh && state.lift ? 1 : 0;
            custom[Perrinn424Data.EnableProcessedInput] = 1;
            custom[Perrinn424Data.InputSteerAngle] = fresh ? DecodeSteer(state.steer, car.steering.steeringWheelRange) : 0;
            custom[Perrinn424Data.InputThrottlePosition] = input[InputData.Throttle];
            custom[Perrinn424Data.InputBrakePosition] = input[InputData.Brake];
            custom[Perrinn424Data.InputGear] = fresh ? (int)state.gear - 1 : 0;
            custom[Perrinn424Data.InputLiftAndCoast] = input[InputData.Retarder];
        }
        public static Drive424InputProtocol.Gear EncodeGear(int value) => (Drive424InputProtocol.Gear)
            (Mathf.Clamp(value, (int)Gearbox.AutomaticGear.R, (int)Gearbox.AutomaticGear.D) - (int)Gearbox.AutomaticGear.R);
        public static int DecodeGear(Drive424InputProtocol.Gear value) => (int)Gearbox.AutomaticGear.R + (int)value;
        // Match Steering.DoUpdate's +/-1 rack travel clamp. At a 360-degree wheel
        // range each wire step is 0.018 degrees of steering-column angle.
        public static short EncodeSteer(float angle, float wheelRange) => (short)Mathf.RoundToInt(
            Mathf.Clamp(angle / (wheelRange * .5f), -1, 1) * 10000);
        public static int DecodeSteer(short value, float wheelRange) => Mathf.RoundToInt(value * wheelRange * .5f);
        public static Drive424InputProtocol.State Capture(Perrinn424CarController car)
        {
            var input = car.data.Get(Channel.Input);
            var body = car.GetComponent<Rigidbody>();
            Vector3 velocity = body.GetPointVelocity(body.position);
            return new Drive424InputProtocol.State {
                hasHorizontalVelocity = true,
                horizontalVelocity = Vector2.ClampMagnitude(new Vector2(velocity.x, velocity.z), 150),
                steer = EncodeSteer(car.steerAngle, car.steering.steeringWheelRange),
                throttle = (ushort)Mathf.RoundToInt(Mathf.Clamp01(car.throttlePosition) * 10000),
                brake = (ushort)Mathf.RoundToInt(Mathf.Clamp01(car.brakePosition) * 10000),
                gear = EncodeGear(car.gear + (int)Gearbox.AutomaticGear.N), lift = input[InputData.Retarder] != 0,
                position = body.position, heading = Mathf.DeltaAngle(0, body.rotation.eulerAngles.y)
            };
        }
    }
}
#endif
