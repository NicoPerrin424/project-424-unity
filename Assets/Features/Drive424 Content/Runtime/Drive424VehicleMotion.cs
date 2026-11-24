using System;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Move every actor together, retaining suspension motion and tyre-contact history.
    public sealed class Drive424VehicleMotion
    {
        readonly VehicleBase car;
        readonly Rigidbody body;
        struct ActorMotion {
            public Rigidbody Body;
            public Vector3 Position, Velocity, Omega, Center;
            public Quaternion Rotation;
        }
        readonly ActorMotion[] actors;
        public Drive424VehicleMotion(Rigidbody body, VehicleBase car)
        {
            this.car = car; this.body = body;
            var bodies = body.GetComponentsInChildren<Rigidbody>(true);
            if (bodies.Length > 64) throw new InvalidOperationException("Vehicle actor budget exceeded.");
            actors = new ActorMotion[bodies.Length];
            for (int i = 0; i < bodies.Length; i++) actors[i].Body = bodies[i];
        }
        public void Pin(Vector3 anchor, Quaternion heading)
        {
            var position = anchor; position.y = body.position.y;
            var rotation = Drive424ClonePose.HeadingRotation(body.rotation, heading.eulerAngles.y);
            var velocity = body.GetPointVelocity(body.position); velocity.x = velocity.z = 0;
            var omega = body.angularVelocity; omega.y = 0;
            Apply(position, rotation, velocity, omega);
        }
        public void Apply(Vector3 position, Quaternion rotation, Vector3 rootVelocity, Vector3 omega)
        {
            var oldPosition = body.position; var oldRotation = body.rotation;
            var oldVelocity = body.GetPointVelocity(oldPosition); var oldOmega = body.angularVelocity;
            var turn = rotation * Quaternion.Inverse(oldRotation);
            for (int i = 0; i < actors.Length; i++) {
                var actor = actors[i].Body; if (!actor) continue;
                actors[i].Position = actor.position; actors[i].Rotation = actor.rotation;
                actors[i].Velocity = actor.velocity; actors[i].Omega = actor.angularVelocity;
                actors[i].Center = actor.worldCenterOfMass;
            }
            for (int i = 0; i < actors.Length; i++) {
                var old = actors[i]; var actor = old.Body; if (!actor) continue;
                var relativeVelocity = old.Velocity - oldVelocity - Vector3.Cross(oldOmega, old.Center - oldPosition);
                var centerOffset = turn * (old.Center - oldPosition);
                actor.MovePosition(position + turn * (old.Position - oldPosition));
                actor.MoveRotation(turn * old.Rotation);
                if (actor.isKinematic) continue;
                actor.angularVelocity = omega + turn * (old.Omega - oldOmega);
                actor.velocity = rootVelocity + Vector3.Cross(omega, centerOffset) + turn * relativeVelocity;
            }
            if (car == null || car.wheelState == null) return;
            foreach (var wheel in car.wheelState) {
                if (!(wheel.wheelCol?.api is KinematicWheelCollider api)) continue;
                var correction = position - oldPosition;
                if (wheel.grounded) {
                    Vector3 point = wheel.wheelContact.point;
                    correction = position + turn * (point - oldPosition) - point;
                }
                api.Reposition(correction);
            }
        }
    }
}
