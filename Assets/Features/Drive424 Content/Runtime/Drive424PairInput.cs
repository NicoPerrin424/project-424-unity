using UnityEngine;
using VehiclePhysics;
using Perrinn424.AutopilotSystem;

namespace Perrinn.Drive424
{
    // Remote inputs only. Local contact impulses are left to the physics solver.
    public sealed class Drive424PairInput : VehicleBehaviour
    {
        public Drive424PairClient Client;
        public Perrinn424CarController Owner;
        public PositionCorrector Front, Rear;
        public Drive424PairTrackingMode TrackingMode = Drive424PairTrackingMode.CloneTracking;
        public Drive424PairClockMode ClockMode = Drive424PairClockMode.PhysicsStepTime;
        public Drive424PairControlRate ControlRate { get; private set; } = Drive424PairControlRate.Hz50;
        readonly Drive424PairControlCadence cadence = new Drive424PairControlCadence();
        Drive424TrackingTarget cachedTarget;
        bool hasTarget;
        float cachedAge, lastControlError = float.PositiveInfinity;
        double predictionValidUntil;
        Drive424PairPredictionFailure lastPredictionFailure = Drive424PairPredictionFailure.ControllerReset;
        public Drive424PairPredictionFailure PredictionFailure => !Fresh ? Drive424PairPredictionFailure.NoFreshSnapshot
            : hasTarget && Drive424PairClient.Now > predictionValidUntil ? Drive424PairPredictionFailure.CachedTargetExpired : lastPredictionFailure;
        public int ExpiryRefreshes { get; private set; }
        public int ExpiryFailures { get; private set; }
        public uint TargetSequence { get; private set; }
        uint attemptedTrackingSequence, attemptedPeerSequence;
        bool attemptedTarget;
        public int FreshReferenceRetries { get; private set; }
        public int FreshReferenceRecoveries { get; private set; }
        public int ControlUpdates { get; private set; }
        public float ControlStep { get; private set; }
        public bool SetControlRate(Drive424PairControlRate rate)
        {
            Drive424PairControlCadence.Hertz(rate);
            if (rate == ControlRate) return false;
            ControlRate = rate; ResetTrackingControl(); return true;
        }
        void ResetTrackingControl(bool preserveCollisionConfidence = false)
        {
            recovery.Reset(); recoverySequence = 0; RecoveryPending = false; CorrectionActive = false;
            cadence.Reset(); hasTarget = false; lastControlError = float.PositiveInfinity; lastPredictionFailure = Drive424PairPredictionFailure.ControllerReset;
            Front?.Reset(); Rear?.Reset(); if (!preserveCollisionConfidence) Collisions?.SuspendForRecovery();
        }
        public bool SetTrackingOptions(Drive424PairTrackingMode mode, Drive424PairClockMode clock)
        {
            if (!System.Enum.IsDefined(typeof(Drive424PairTrackingMode), mode)
                || !System.Enum.IsDefined(typeof(Drive424PairClockMode), clock)) throw new System.ArgumentOutOfRangeException();
            if (TrackingMode == mode && ClockMode == clock) return false;
            TrackingMode = mode; ClockMode = clock;
            ResetTrackingControl(); return true;
        }
        Rigidbody body;
        double contactUntil;
        readonly Drive424TrackingRecovery recovery = new Drive424TrackingRecovery();
        uint recoverySequence;
        public int PositionResetCount { get; private set; }
        public bool RecoveryPending { get; private set; }
        public Drive424PairCollisions Collisions { get; set; }
        public int ContactCount { get; private set; }
        public int CollisionCount { get; private set; }
        public Vector3 LastCollisionImpulse { get; private set; }
        public bool ContactPauseEnabled { get; private set; } = true;
        public bool ContactPaused => Drive424PairClient.Now < contactUntil;
        public void SetContactPauseEnabled(bool enabled)
        {
            ContactPauseEnabled = enabled;
            if (!enabled) contactUntil = 0;
        }
        public bool CorrectionActive { get; private set; }
        public bool Fresh => Client != null && Client.Running && Client.HasSnapshot && Drive424PairClient.Now - Client.ReceivedAt <= .25;
        public override void OnEnableVehicle()
        {
            body = vehicle.GetComponent<Rigidbody>(); Front?.Init(body); Rear?.Init(body);
            vehicle.onBeforeUpdateBlocks += BeforeBlocks;
        }
        public override void OnDisableVehicle() { vehicle.onBeforeUpdateBlocks -= BeforeBlocks; Front?.Reset(); Rear?.Reset(); }
        public override void ApplyVehicleInput() { Apply((Perrinn424CarController)vehicle, Fresh, Client == null ? default : Client.Latest); }
        void BeforeBlocks()
        {
            ApplyVehicleInput();
            StepTracking(Drive424PairClient.Now, Time.fixedTimeAsDouble, Time.fixedDeltaTime);
        }
        void StepTracking(double now, double simulationTime, float physicsStep)
        {
            if (!Fresh) {
                ResetTrackingControl(); lastPredictionFailure = Drive424PairPredictionFailure.NoFreshSnapshot;
                Collisions?.Evaluate(false, now, float.PositiveInfinity); return;
            }
            bool expired = hasTarget && now > predictionValidUntil;
            bool latestNeeded = Drive424PairTracking.UsesOriginalPrediction(TrackingMode) || Drive424PairTracking.UsesFullAttitude(TrackingMode);
            bool newReference = Client.TrackingState.sequence != attemptedTrackingSequence
                || (latestNeeded && Client.Latest.sequence != attemptedPeerSequence);
            bool earlyRetry = !hasTarget && attemptedTarget && lastPredictionFailure != Drive424PairPredictionFailure.ControllerReset && newReference;
            Drive424TrackingTarget target = default; bool valid = false;
            if (expired) {
                // Refresh from the current accepted reference before declaring the held target invalid.
                valid = ComputeTrackingTarget(now, out target, out cachedAge);
                if (!valid) {
                    ExpiryFailures++; var failure = lastPredictionFailure;
                    ResetTrackingControl(failure == Drive424PairPredictionFailure.AgeTooOld); lastPredictionFailure = failure;
                    Collisions?.Evaluate(true, now, float.PositiveInfinity, failure); return;
                }
                ExpiryRefreshes++; // An exceptional early control tick, with actual elapsed PID time.
            }
            if (!cadence.Tick(ControlRate, simulationTime, physicsStep, out float controlStep, expired || earlyRetry)) {
                if (ContactPaused) { CorrectionActive = false; Front?.Reset(); Rear?.Reset(); return; }
                if (CorrectionActive && Front != null && Rear != null) Drive424AxleTracking.Hold(body, Front, Rear);
                return;
            }
            ControlUpdates++; ControlStep = controlStep;
            if (earlyRetry) FreshReferenceRetries++;
            if (!expired) valid = ComputeTrackingTarget(now, out target, out cachedAge);
            if (earlyRetry && valid) FreshReferenceRecoveries++;
            cachedTarget = target; hasTarget = valid;
            lastControlError = valid ? PlanarPredictionError(body.position, body.rotation, body.centerOfMass.y,
                transform.lossyScale, target.position, target.rotation) : float.PositiveInfinity;
            Collisions?.Evaluate(Fresh, now, lastControlError);
            uint sequence = Client == null ? 0 : Client.Tracking.Reference.sequence;
            bool newRecoveryReference = valid && sequence != recoverySequence;
            if (newRecoveryReference) recoverySequence = sequence;
            bool recovering = RecoverPosition(valid && !ContactPaused, newRecoveryReference,
                Client == null ? 0 : Client.Tracking.SimulationTime, target);
            if (!valid || recovering || ContactPaused || Front == null || Rear == null) {
                CorrectionActive = false; Front?.Reset(); Rear?.Reset(); return;
            }
            CorrectionActive = true;
            Drive424AxleTracking.Apply(body, transform.lossyScale, Front, Rear, target, controlStep);
        }
        // Returns true while force tracking must wait, including the reset step.
        public bool RecoverPosition(bool valid, bool newReference, double simulationTime, Drive424TrackingTarget target)
        {
            if (body == null) body = GetComponent<Rigidbody>();
            float error = body == null ? float.PositiveInfinity : Vector3.Distance(body.position, target.position);
            bool reset = recovery.ShouldReset(valid, newReference, simulationTime, error);
            RecoveryPending = valid && !float.IsNaN(error) && !float.IsInfinity(error)
                && error > Drive424TrackingRecovery.PositionResetDistance;
            if (!RecoveryPending) return false;
            // Disable before changing pose, independent of FixedUpdate ordering.
            Collisions?.SuspendForRecovery();
            CorrectionActive = false; Front?.Reset(); Rear?.Reset();
            if (!reset) return true;
            Quaternion rotation = Drive424AxleTracking.HeadingRotation(body.rotation, target.rotation.eulerAngles.y);
            Vector3 velocity = body.velocity, angularVelocity = body.angularVelocity;
            if (vehicle != null) vehicle.Reposition(target.position, rotation);
            body.position = target.position; body.rotation = rotation;
            body.velocity = velocity; body.angularVelocity = angularVelocity;
            Front?.Reset(); Rear?.Reset(); PositionResetCount++; RecoveryPending = false;
            return true;
        }
        bool TryTarget(out Vector3 position, out Quaternion rotation, out Vector3 velocity, out Vector3 omega)
        {
            bool valid = TryTrackingTarget(Drive424PairClient.Now, out var target, out _);
            position = target.position; rotation = target.rotation; velocity = target.velocity; omega = target.angularVelocity;
            return valid;
        }
        public bool TryTrackingTarget(double now, out Drive424TrackingTarget target, out float seconds)
        {
            target = cachedTarget; seconds = cachedAge;
            return hasTarget && Fresh && now <= predictionValidUntil;
        }
        bool ComputeTrackingTarget(double now, out Drive424TrackingTarget target, out float seconds)
        {
            target = default; seconds = 0;
            attemptedTarget = true; attemptedTrackingSequence = Client == null ? 0 : Client.TrackingState.sequence;
            attemptedPeerSequence = Client == null ? 0 : Client.Latest.sequence;
            lastPredictionFailure = Drive424PairPredictionFailure.None;
            if (!Fresh) { lastPredictionFailure = Drive424PairPredictionFailure.NoFreshSnapshot; return false; }
            if (body == null) body = GetComponent<Rigidbody>();
            if (body == null) { lastPredictionFailure = Drive424PairPredictionFailure.NoBody; return false; }
            bool originalPrediction = Drive424PairTracking.UsesOriginalPrediction(TrackingMode);
            bool fullAttitude = Drive424PairTracking.UsesFullAttitude(TrackingMode);
            float cloneSeconds = 0, originalSeconds = 0;
            if (!originalPrediction) {
                if (!Client.Tracking.HasVelocity) { lastPredictionFailure = Drive424PairPredictionFailure.NoVelocity; return false; }
                if (now - Client.TrackingReceivedAt > .25) { lastPredictionFailure = Drive424PairPredictionFailure.AcceptedReferenceStale; return false; }
                if (!Drive424PairPredictionTime.TryAge(ClockMode, Client.Clock, Client.TrackingState, now, Time.fixedTimeAsDouble,
                    Client.TrackingTimeAnchor, out cloneSeconds, out lastPredictionFailure)) return false;
            }
            if ((originalPrediction || fullAttitude) && !Drive424PairPredictionTime.TryAge(ClockMode, Client.Clock, Client.Latest,
                now, Time.fixedTimeAsDouble, Client.LatestTimeAnchor, out originalSeconds, out lastPredictionFailure)) return false;
            TargetSequence = originalPrediction ? Client.Latest.sequence : Client.TrackingState.sequence;
            seconds = originalPrediction ? originalSeconds : cloneSeconds;
            double wallAge = originalPrediction ? originalSeconds / Client.Latest.simulationRate : cloneSeconds / Client.TrackingState.simulationRate;
            if (fullAttitude) wallAge = System.Math.Max(wallAge, originalSeconds / Client.Latest.simulationRate);
            predictionValidUntil = now + System.Math.Max(0, .15 - wallAge);
            target = Drive424PairTracking.Predict(TrackingMode, Client.Tracking, Client.Prediction, cloneSeconds, originalSeconds, body.rotation);
            return true;
        }
        // Same target, scale, Rigidbody pose and planar projection as CorrectPlanarAtPoint.
        public float PredictionError {
            get {
                return hasTarget && Fresh && Drive424PairClient.Now <= predictionValidUntil
                    ? lastControlError : float.PositiveInfinity;
            }
        }
        public static float PlanarPredictionError(Vector3 current, Quaternion currentRotation, float height, Vector3 scale, Vector3 target, Quaternion targetRotation)
        {
            Vector3 up = currentRotation * Vector3.up;
            Vector3 front = Vector3.Scale(new Vector3(0, height, 0), scale);
            Vector3 rear = Vector3.Scale(new Vector3(0, height, -3), scale);
            Vector3 frontError = target + targetRotation * front - current - currentRotation * front;
            Vector3 rearError = target + targetRotation * rear - current - currentRotation * rear;
            return Mathf.Max(Vector3.ProjectOnPlane(frontError, up).magnitude, Vector3.ProjectOnPlane(rearError, up).magnitude);
        }
        void OnCollisionEnter(Collision collision) { Contact(collision); }
        void OnCollisionStay(Collision collision) { Contact(collision); }
        void Contact(Collision collision)
        {
            CollisionCount++; LastCollisionImpulse = collision.impulse;
            if (Owner != null && collision.collider.GetComponentInParent<Perrinn424CarController>() == Owner) {
                ContactCount++;
                if (!ContactPauseEnabled) return;
                contactUntil = Drive424PairClient.Now + .35;
                Front?.Reset(); Rear?.Reset();
            }
        }
        public static void Apply(Perrinn424CarController car, bool fresh, Drive424PairProtocol.State state)
        {
            var input = car.data.Get(Channel.Input); var custom = car.data.Get(Channel.Custom);
            input[InputData.Steer] = fresh ? state.steer : 0;
            input[InputData.Throttle] = fresh ? state.throttle : 0;
            input[InputData.Brake] = fresh ? state.brake : 10000;
            input[InputData.AutomaticGear] = fresh ? (int)Gearbox.AutomaticGear.R + state.gear : (int)Gearbox.AutomaticGear.N;
            input[InputData.Retarder] = fresh && state.lift ? 1 : 0;
            custom[Perrinn424Data.EnableProcessedInput] = 1;
            custom[Perrinn424Data.InputSteerAngle] = fresh ? Mathf.RoundToInt(state.steer * car.steering.steeringWheelRange * .5f) : 0;
            custom[Perrinn424Data.InputThrottlePosition] = input[InputData.Throttle];
            custom[Perrinn424Data.InputBrakePosition] = input[InputData.Brake];
            custom[Perrinn424Data.InputGear] = fresh ? state.gear - 1 : 0;
            custom[Perrinn424Data.InputLiftAndCoast] = input[InputData.Retarder];
        }
    }
}
