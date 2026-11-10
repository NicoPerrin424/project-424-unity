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
        Rigidbody body;
        double contactUntil;
        public int ContactCount { get; private set; }
        public int CollisionCount { get; private set; }
        public Vector3 LastCollisionImpulse { get; private set; }
        public bool ContactPaused => Drive424PairClient.Now < contactUntil;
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
            if (!TryTarget(out var position, out var rotation, out var velocity, out var omega)
                || Drive424PairClient.Now < contactUntil || Front == null || Rear == null) { CorrectionActive = false; Front?.Reset(); Rear?.Reset(); return; }
            CorrectionActive = true;
            // Match the experiment: uncapped planar correction with independent axle histories. Never teleport through another car.
            Correct(Front, new Vector3(0, body.centerOfMass.y, 0), position, rotation, velocity, omega);
            Correct(Rear, new Vector3(0, body.centerOfMass.y, -3), position, rotation, velocity, omega);
        }
        bool TryTarget(out Vector3 position, out Quaternion rotation, out Vector3 velocity, out Vector3 omega)
        {
            position = velocity = omega = default; rotation = Quaternion.identity;
            if (!Fresh) return false;
            if (body == null) body = GetComponent<Rigidbody>();
            if (body == null) return false;
            var reference = Client.Latest;
            if (!Client.Clock.TryAge(reference, Drive424PairClient.Now, out var predictionSeconds)) return false;
            Client.Prediction.Predict(predictionSeconds, out position, out rotation, out velocity, out omega);
            return true;
        }
        // Same target, scale, Rigidbody pose and planar projection as CorrectPlanarAtPoint.
        public float PredictionError {
            get {
                if (!TryTarget(out var position, out var rotation, out _, out _)) return float.PositiveInfinity;
                return PlanarPredictionError(body.position, body.rotation, body.centerOfMass.y, transform.lossyScale, position, rotation);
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
        void Correct(PositionCorrector corrector, Vector3 point, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 omega)
        {
            Vector3 offset = rotation * Vector3.Scale(point, transform.lossyScale);
            corrector.CorrectPlanarAtPoint(position + offset, velocity + Vector3.Cross(omega, offset), point);
        }
        void OnCollisionEnter(Collision collision) { Contact(collision); }
        void OnCollisionStay(Collision collision) { Contact(collision); }
        void Contact(Collision collision)
        {
            CollisionCount++; LastCollisionImpulse = collision.impulse;
            if (Owner != null && collision.collider.GetComponentInParent<Perrinn424CarController>() == Owner) {
                ContactCount++; contactUntil = Drive424PairClient.Now + .35;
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
