using System;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Hold every actor, including generated unsprung bodies, without locking inertia axes.
    public sealed class Drive424GridHold
    {
        Rigidbody[] bodies;
        bool[] kinematic;
        public void Place(Perrinn424CarController car, Vector3 position, Quaternion rotation)
        {
            Release();
            var actors = car.GetComponentsInChildren<Rigidbody>(true);
            if (actors.Length > 64) throw new InvalidOperationException("Grid actor budget exceeded.");
            Zero(actors);
            // HardReposition resets asynchronously; keep the same solver and actor ownership.
            car.Reposition(position, rotation);
            car.SetWheelStateVars(new VehicleBase.WheelStateVars[car.wheelState.Length]);
            foreach (var wheel in car.wheelState) wheel.wheelCol.api.ResetMomentum();
            Zero(actors);
            bodies = actors;
            kinematic = new bool[bodies.Length];
            for (int i = 0; i < bodies.Length; i++) {
                kinematic[i] = bodies[i].isKinematic;
                // FreezeAll exposes zero inertia to the running vehicle solver.
                bodies[i].isKinematic = true;
            }
            var state = car.GetVehicleStateVars();
            state.lastVelocity = state.lastAngularVelocity = Vector3.zero;
            car.SetVehicleStateVars(state);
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
            for (int i = 0; i < bodies.Length; i++) if (bodies[i])
                bodies[i].isKinematic = kinematic[i];
            Zero(bodies);
            foreach (var actor in bodies) if (actor && !actor.isKinematic) actor.WakeUp();
            bodies = null; kinematic = null;
        }
    }
}
