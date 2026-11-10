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
            if (!TryTarget(out var reference, out var position, out var rotation)
                || Drive424PairClient.Now < contactUntil || Front == null || Rear == null) { Front?.Reset(); Rear?.Reset(); return; }
            // All ordinary reconciliation uses bounded forces. Never teleport through another car.
            Correct(Front, new Vector3(0, body.centerOfMass.y, 0), position, rotation, reference);
            Correct(Rear, new Vector3(0, body.centerOfMass.y, -3), position, rotation, reference);
        }
        bool TryTarget(out Drive424PairProtocol.State reference, out Vector3 position, out Quaternion rotation)
        {
            reference = default; position = default; rotation = Quaternion.identity;
            if (!Fresh) return false;
            if (body == null) body = GetComponent<Rigidbody>();
            if (body == null) return false;
            float age = (float)(Drive424PairClient.Now - Client.ReceivedAt);
            if (age < 0 || age > .15f) return false;
            reference = Client.Latest;
            position = reference.position + reference.velocity * age;
            float angle = reference.angularVelocity.magnitude * age * Mathf.Rad2Deg;
            rotation = reference.angularVelocity.sqrMagnitude > .000001f
                ? Quaternion.AngleAxis(angle, reference.angularVelocity.normalized) * reference.rotation : reference.rotation;
            return true;
        }
        // Same target, scale, Rigidbody pose and planar projection as CorrectPlanarAtPoint.
        public float PredictionError {
            get {
                if (!TryTarget(out var reference, out var position, out var rotation)) return float.PositiveInfinity;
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
        void Correct(PositionCorrector corrector, Vector3 point, Vector3 position, Quaternion rotation, Drive424PairProtocol.State reference)
        {
            Vector3 offset = rotation * Vector3.Scale(point, transform.lossyScale);
            corrector.CorrectPlanarAtPoint(position + offset, reference.velocity + Vector3.Cross(reference.angularVelocity, offset), point);
        }
        void OnCollisionEnter(Collision collision) { Contact(collision); }
        void OnCollisionStay(Collision collision) { Contact(collision); }
        void Contact(Collision collision)
        {
            if (Owner != null && collision.collider.GetComponentInParent<Perrinn424CarController>() == Owner) {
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
