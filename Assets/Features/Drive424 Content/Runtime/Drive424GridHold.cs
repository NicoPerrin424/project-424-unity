using System.Collections;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Pin only planar motion: heave, tilt and every suspension actor remain physical.
    public sealed class Drive424GridHold
    {
        Perrinn424CarController car;
        Coroutine routine;
        Drive424TrackSettling settling;
        public bool SettlementComplete => settling == null || settling.Complete;
        public void Place(Perrinn424CarController owner, Vector3 position, Quaternion rotation)
        {
            Release(); car = owner; settling = new Drive424TrackSettling();
            var motion = new Drive424VehicleMotion(car.GetComponent<Rigidbody>(), car);
            car.Reposition(position, rotation);
            car.SetWheelStateVars(new VehicleBase.WheelStateVars[car.wheelState.Length]);
            foreach (var wheel in car.wheelState) wheel.wheelCol.api.ResetMomentum();
            foreach (var actor in car.GetComponentsInChildren<Rigidbody>(true)) if (!actor.isKinematic) {
                actor.velocity = Vector3.zero; actor.angularVelocity = Vector3.zero;
            }
            var state = car.GetVehicleStateVars();
            state.lastVelocity = state.lastAngularVelocity = Vector3.zero;
            car.SetVehicleStateVars(state);
            Physics.SyncTransforms();
            routine = car.StartCoroutine(Hold(motion, position, rotation));
        }
        IEnumerator Hold(Drive424VehicleMotion motion, Vector3 position, Quaternion rotation)
        {
            var afterPhysics = new WaitForFixedUpdate();
            while (car && car.isActiveAndEnabled) {
                yield return afterPhysics;
                if (!car) yield break;
                motion.Pin(position, rotation);
                settling.Step(car, Time.fixedDeltaTime);
            }
        }
        public void Release()
        {
            if (car && routine != null) car.StopCoroutine(routine);
            car = null; routine = null; settling = null;
        }
    }
}
