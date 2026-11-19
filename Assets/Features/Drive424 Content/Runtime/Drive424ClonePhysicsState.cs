using UnityEngine;

namespace Perrinn.Drive424
{
    // Freeze every owned actor, including VPP's generated unsprung bodies, without rebuilding the car.
    public sealed class Drive424ClonePhysicsState
    {
        struct Actor {
            public Rigidbody Body;
            public bool Kinematic, Detect;
            public RigidbodyInterpolation Interpolation;
            public CollisionDetectionMode CollisionMode;
        }
        readonly Perrinn424CarController car;
        readonly Drive424PairInput input;
        Actor[] actors;
        Collider[] colliders;
        bool[] colliderEnabled;
        bool suspended;
        public int ActorCount => actors == null ? 0 : actors.Length;
        public Drive424ClonePhysicsState(Perrinn424CarController car,Drive424PairInput input) {this.car=car;this.input=input;}
        public void Suspend()
        {
            if (suspended) return;
            input.SetPhysicsActive(false);
            if (input.Collisions) input.Collisions.enabled=false;
            car.paused=true;
            var bodies=car.GetComponentsInChildren<Rigidbody>(true);
            actors=new Actor[bodies.Length];
            for(int i=0;i<bodies.Length;i++) {
                var body=bodies[i];
                actors[i]=new Actor {Body=body,Kinematic=body.isKinematic,Detect=body.detectCollisions,
                    Interpolation=body.interpolation,CollisionMode=body.collisionDetectionMode};
                body.detectCollisions=false;
                body.collisionDetectionMode=CollisionDetectionMode.Discrete;
                body.isKinematic=true;body.interpolation=RigidbodyInterpolation.None;
            }
            colliders=car.GetComponentsInChildren<Collider>(true);colliderEnabled=new bool[colliders.Length];
            for(int i=0;i<colliders.Length;i++){colliderEnabled[i]=colliders[i].enabled;colliders[i].enabled=false;}
            suspended=true;
        }
        public void Resume(Drive424TrackingTarget target,bool resetSolver=false)
        {
            if (!suspended) return;
            if(resetSolver) {
                // VPP's post-physics coroutine only exits after observing uninitialized state.
                // Disable/enable in one Update would leave it alive and start a second one.
                car.StopAllCoroutines();
                car.enabled=false;
            }
            car.Reposition(target.position,target.rotation);
            var root=car.GetComponent<Rigidbody>();
            root.position=target.position;root.rotation=target.rotation;
            for(int i=0;i<actors.Length;i++) {
                var saved=actors[i];var body=saved.Body;if(!body)continue;
                body.isKinematic=saved.Kinematic;body.collisionDetectionMode=saved.CollisionMode;
                body.interpolation=saved.Interpolation;body.detectCollisions=saved.Detect;
                if(!body.isKinematic) {
                    body.velocity=target.velocity+Vector3.Cross(target.angularVelocity,body.worldCenterOfMass-target.position);
                    body.angularVelocity=target.angularVelocity;body.WakeUp();
                }
            }
            // Root velocity in the shared model is measured at the recorded root, not at the COM.
            if(!root.isKinematic)root.velocity=target.velocity+Vector3.Cross(target.angularVelocity,root.worldCenterOfMass-target.position);
            for(int i=0;i<colliders.Length;i++)if(colliders[i])colliders[i].enabled=colliderEnabled[i];
            Physics.SyncTransforms();
            if(resetSolver)car.enabled=true;
            input.SetPhysicsActive(true);
            if(input.Collisions){input.Collisions.enabled=true;input.Collisions.SuspendForRecovery(forceCollisionUpdate:true);}
            var state=car.GetVehicleStateVars();state.lastVelocity=root.velocity;car.SetVehicleStateVars(state);
            car.paused=false;suspended=false;
        }
    }
}
