using System.Collections;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Shared planar correction after physics; height, tilt and suspension remain physical.
    public sealed class Drive424PairInput : VehicleBehaviour
    {
        public Drive424PairClient Client;
        public Perrinn424CarController Owner;
        public Drive424PairClockMode ClockMode => Drive424PairClockMode.PhysicsStepTime;
        public bool PhysicsActive {get;private set;}=true;
        public bool PresentationVisible {get;internal set;}=true;
        public event System.Action PhysicsStateChanged;
        public float CorrectionSmoothingMilliseconds => Drive424CorrectionSmoothing.DefaultMilliseconds;
        readonly Drive424CloneCadence cadence=new Drive424CloneCadence();
        readonly Drive424CorrectionSmoothing motionSmoothing=new Drive424CorrectionSmoothing();
        public int PositionUpdates {get;private set;}
        public int TransportUpdates {get;private set;}
        float targetRateRatio;
        float SourceRateRatio => Client!=null && Client.TrackingTimeAnchor.localRate>0
            ?Client.TrackingState.simulationRate/Client.TrackingTimeAnchor.localRate:1;
        public Drive424CloneRecoverySettings RecoverySettings=new Drive424CloneRecoverySettings();
        public int PhysicsRecoveryCount {get;private set;}
        public Drive424CloneRecoveryAxes LastPhysicsRecoveryAxes {get;private set;}
        public double LastPhysicsRecoveryAt {get;private set;}=double.NegativeInfinity;
        double nextPhysicsRecovery;
        double poseFailureSince=double.NaN,lastPoseEvaluation=double.NaN;
        public System.Func<Drive424TrackingTarget,bool> PhysicsRecovery;
        public float ControlStep {get;private set;}
        public uint TargetSequence {get;private set;}
        public Drive424PairCollisions Collisions {get;set;}
        public int ContactCount {get;private set;}
        public int CollisionCount {get;private set;}
        public Vector3 LastCollisionImpulse {get;private set;}
        public bool Fresh => Client!=null && Client.Running && Client.HasFreshSnapshot;
        public Drive424PairPredictionFailure PredictionFailure => !Fresh?Drive424PairPredictionFailure.NoFreshSnapshot
            :hasTarget && TargetExpired(Drive424PairClient.Now)?Drive424PairPredictionFailure.CachedTargetExpired:failure;
        public float PredictionError => hasTarget && Fresh && !TargetExpired(Drive424PairClient.Now)?lastError:float.PositiveInfinity;

        VehicleBase physicsVehicle;
        Rigidbody body;
        Drive424VehicleMotion motion;
        void CacheActors() => motion = new Drive424VehicleMotion(body, physicsVehicle);
        Coroutine positionRoutine;
        static readonly WaitForFixedUpdate AfterPhysics=new WaitForFixedUpdate();
        Drive424TrackingTarget target;
        bool hasTarget;
        float targetAge,lastError=float.PositiveInfinity;
        double validUntil,validUntilSimulation;
        bool TargetExpired(double now)=>now>validUntil || Time.fixedTimeAsDouble>validUntilSimulation;
        Drive424PairPredictionFailure failure=Drive424PairPredictionFailure.ControllerReset;
        void ResetPrediction(Drive424PairCollisions.Blocker blocker=Drive424PairCollisions.Blocker.ControllerReset)
        {
            motionSmoothing.Reset();cadence.Reset();poseFailureSince=lastPoseEvaluation=double.NaN;
            hasTarget=false;lastError=float.PositiveInfinity;failure=Drive424PairPredictionFailure.ControllerReset;
            Collisions?.SuspendForRecovery(blocker);
        }
        public void SetPhysicsActive(bool active)
        {
            if(PhysicsActive==active)return;
            PhysicsActive=active;ResetPrediction(Drive424PairCollisions.Blocker.DetailSuspended);RefreshPositionRoutine();PhysicsStateChanged?.Invoke();
        }
        public override void OnEnableVehicle()
        {
            physicsVehicle=vehicle;body=vehicle.GetComponent<Rigidbody>();CacheActors();vehicle.onBeforeUpdateBlocks+=BeforeBlocks;RefreshPositionRoutine();
        }
        public override void OnDisableVehicle(){motion=null;StopPositionRoutine();vehicle.onBeforeUpdateBlocks-=BeforeBlocks;}
        void StopPositionRoutine(){if(positionRoutine!=null)StopCoroutine(positionRoutine);positionRoutine=null;}
        void RefreshPositionRoutine()
        {
            if(!Application.isPlaying || !isActiveAndEnabled || !PhysicsActive){StopPositionRoutine();return;}
            if(positionRoutine==null)positionRoutine=StartCoroutine(PositionAfterPhysics());
        }
        IEnumerator PositionAfterPhysics()
        {
            while(true){yield return AfterPhysics;if(PhysicsActive)StepPositionPin(Drive424PairClient.Now,Time.fixedDeltaTime);}
        }
        public override void ApplyVehicleInput(){if(PhysicsActive)Apply((Perrinn424CarController)vehicle,Fresh,Client==null?default:Client.Latest);}
        void BeforeBlocks()
        {
            if(!PhysicsActive)return;
            ApplyVehicleInput();
            double now=Drive424PairClient.Now;
            if(!Fresh){hasTarget=false;lastError=float.PositiveInfinity;failure=Drive424PairPredictionFailure.NoFreshSnapshot;Collisions?.Evaluate(false,now,lastError,failure);}
            else if(hasTarget && TargetExpired(now)) {
                // Engine catch-up can exhaust a sample before its wall deadline.
                // Disable contact before this native solve; the correction tick refreshes once.
                lastError=float.PositiveInfinity;failure=Drive424PairPredictionFailure.CachedTargetExpired;
                Collisions?.Evaluate(true,now,lastError,failure);
            }
        }
        void StepPositionPin(double now,float physicsStep)
        {
            if(!cadence.Tick(Time.fixedTimeAsDouble,physicsStep,out physicsStep,
                hasTarget && (TargetExpired(now) || !Mathf.Approximately(targetRateRatio,SourceRateRatio))))return;
#if UNITY_EDITOR
            using(Drive424CloneProfile.Constraint.Measure()) {
#endif
            if(!body)body=GetComponent<Rigidbody>();
            uint sequence=0;
            bool valid=body && Drive424PairTargetPrediction.TryPredict(Client,ClockMode,now,Time.fixedTimeAsDouble,
                out target,out targetAge,out validUntil,out sequence,out failure);
            if(!body){failure=Drive424PairPredictionFailure.NoBody;sequence=0;}
            hasTarget=valid;
            if(!valid){lastError=float.PositiveInfinity;Collisions?.Evaluate(Fresh,now,lastError,failure);return;}
            validUntilSimulation=Time.fixedTimeAsDouble+System.Math.Max(0,
                Drive424PairPredictionTime.MaximumAgeSeconds-targetAge/Client.TrackingState.simulationRate)*Client.TrackingTimeAnchor.localRate;
            var collisionTarget=target;
            target=SmoothTarget(target,sequence);
            TargetSequence=sequence;PositionUpdates++;ControlStep=physicsStep;
            RecoverPhysics(now,target);
            if(!PhysicsActive)return;
            var pinned=target.position;pinned.y=body.position.y;
            var rotation=Drive424ClonePose.HeadingRotation(body.rotation,target.rotation.eulerAngles.y);
            if(PlanarPredictionError(body.position,body.rotation,body.centerOfMass.y,transform.lossyScale,pinned,rotation)
                >Drive424PairCollisions.MaximumPredictionError)Collisions?.SuspendForRecovery();
            targetRateRatio=SourceRateRatio;
            PinPosition(target);
            lastError=PlanarPredictionError(body.position,body.rotation,body.centerOfMass.y,transform.lossyScale,
                collisionTarget.position,Drive424ClonePose.HeadingRotation(body.rotation,collisionTarget.rotation.eulerAngles.y));
            Collisions?.Evaluate(Fresh,now,lastError,failure);
#if UNITY_EDITOR
            }
#endif
        }

        Drive424TrackingTarget SmoothTarget(Drive424TrackingTarget target,uint sequence)
        {
            var corrected=motionSmoothing.Apply(new Drive424CorrectionSmoothing.Frame {
                Target=target,Acceleration=Client.ClonePrediction.Acceleration,AngularAcceleration=Client.ClonePrediction.AngularAcceleration,
                ReferenceSequence=sequence,PoseSequence=sequence,Epoch=Client.ReferenceEpoch,
                MotionTime=Time.fixedTimeAsDouble,RenderTime=Time.fixedUnscaledTimeAsDouble,
                SourceRateRatio=SourceRateRatio
            },true,CorrectionSmoothingMilliseconds);
            // The pose correction is an external constraint, not extra source motion.
            // Keep its spring velocity out of the physical wheel/motor simulation.
            corrected.velocity=target.velocity;corrected.angularVelocity=target.angularVelocity;
            return corrected;
        }
        void RecoverPhysics(double now,Drive424TrackingTarget predicted)
        {
            float rate=Mathf.Max(.0001f,SourceRateRatio);
            var axes=Drive424CloneRecovery.Evaluate(body.position,body.rotation,
                body.GetPointVelocity(body.position)/rate,body.angularVelocity/rate,predicted,RecoverySettings);
            // Independent heave/tilt may disagree briefly with the source. Rebuild only
            // after continuous 250 ms divergence, or immediately for explosive motion.
            if(double.IsNaN(lastPoseEvaluation) || now<lastPoseEvaluation || now-lastPoseEvaluation>.05)poseFailureSince=double.NaN;
            lastPoseEvaluation=now;
            if(axes==Drive424CloneRecoveryAxes.None){poseFailureSince=double.NaN;return;}
            if((axes&Drive424CloneRecoveryAxes.Motion)==0) {
                if(double.IsNaN(poseFailureSince))poseFailureSince=now;
                if(now-poseFailureSince<.25)return;
            }
            if(now<nextPhysicsRecovery)return;
            if(PhysicsRecovery?.Invoke(predicted)!=true)return;
            // The existing LOD path resumes and restarts prediction/contact state in Update.
            PhysicsRecoveryCount++;LastPhysicsRecoveryAxes=axes;LastPhysicsRecoveryAt=now;poseFailureSince=double.NaN;
            nextPhysicsRecovery=now+.25; // One full recovery per window, including different failing axes.
        }
        void PinPosition(Drive424TrackingTarget predicted)
        {
            if(!body)body=GetComponent<Rigidbody>();
            var position=predicted.position;position.y=body.position.y;
            float yaw=predicted.rotation.eulerAngles.y;
            var rotation=Drive424ClonePose.HeadingRotation(body.rotation,yaw);
            var rootVelocity=body.GetPointVelocity(body.position);
            float ratio=SourceRateRatio;
            rootVelocity.x=predicted.velocity.x*ratio;rootVelocity.z=predicted.velocity.z*ratio;
            var heading=Quaternion.Euler(0,yaw,0);
            var rates=Quaternion.Inverse(Quaternion.Euler(0,body.rotation.eulerAngles.y,0))*body.angularVelocity;
            rates.y=(Quaternion.Inverse(heading)*predicted.angularVelocity).y*ratio;
            ApplyRigidMotion(position,rotation,rootVelocity,heading*rates);
        }

        void ApplyRigidMotion(Vector3 position,Quaternion rotation,Vector3 rootVelocity,Vector3 omega)
        {
#if UNITY_EDITOR
            using var measurement=Drive424CloneProfile.Transport.Measure();
#endif
            if(motion==null)CacheActors();
            motion.Apply(position,rotation,rootVelocity,omega);TransportUpdates++;
        }

        public bool TryTrackingTarget(double now,out Drive424TrackingTarget value,out float age)
        {
            value=target;age=targetAge;return hasTarget && Fresh && !TargetExpired(now);
        }
        // Bound the constrained chassis motion; heave and tilt belong to physics.
        public static float PlanarPredictionError(Vector3 current,Quaternion currentRotation,float height,Vector3 scale,Vector3 predicted,Quaternion predictedRotation)
        {
            Vector3 up=currentRotation*Vector3.up;
            Vector3 front=Vector3.Scale(new Vector3(0,height,0),scale),rear=Vector3.Scale(new Vector3(0,height,-3),scale);
            return Mathf.Max(Vector3.ProjectOnPlane(predicted+predictedRotation*front-current-currentRotation*front,up).magnitude,
                Vector3.ProjectOnPlane(predicted+predictedRotation*rear-current-currentRotation*rear,up).magnitude);
        }
        void OnCollisionEnter(Collision collision){Contact(collision);}
        void OnCollisionStay(Collision collision){Contact(collision);}
        void Contact(Collision collision)
        {
            CollisionCount++;LastCollisionImpulse=collision.impulse;
            if(Owner && collision.collider.GetComponentInParent<Perrinn424CarController>()==Owner)ContactCount++;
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
