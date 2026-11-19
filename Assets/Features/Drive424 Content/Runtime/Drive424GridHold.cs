using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Preserve every actor's original constraints, including the generated unsprung bodies.
    public sealed class Drive424GridHold
    {
        Rigidbody[] bodies;
        RigidbodyConstraints[] constraints;
        public void Place(Perrinn424CarController car, Vector3 position, Quaternion rotation)
        {
            Release();
            var previous = car.GetComponentsInChildren<Rigidbody>(true);
            if (previous.Length > 64) throw new InvalidOperationException("Grid actor budget exceeded.");
            Zero(previous);
            car.HardReposition(position, rotation, true);
            bodies = car.GetComponentsInChildren<Rigidbody>(true);
            if (bodies.Length > 64) { bodies = null; throw new InvalidOperationException("Grid actor budget exceeded."); }
            Zero(bodies);
            constraints = new RigidbodyConstraints[bodies.Length];
            for (int i = 0; i < bodies.Length; i++) {
                constraints[i] = bodies[i].constraints;
                bodies[i].constraints = RigidbodyConstraints.FreezeAll;
            }
            var state = car.GetVehicleStateVars(); state.lastVelocity = Vector3.zero; car.SetVehicleStateVars(state);
            Physics.SyncTransforms();
        }
        static void Zero(Rigidbody[] actors)
        {
            foreach (var actor in actors) if (actor && !actor.isKinematic) {
                actor.velocity = Vector3.zero; actor.angularVelocity = Vector3.zero;
            }
        }
        public void Release()
        {
            if (bodies == null) return;
            Zero(bodies);
            for (int i = 0; i < bodies.Length; i++) if (bodies[i]) {
                bodies[i].constraints = constraints[i]; bodies[i].WakeUp();
            }
            bodies = null; constraints = null;
        }
    }
}
