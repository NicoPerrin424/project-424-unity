using UnityEngine;

namespace Perrinn.Drive424
{
    // One root and one vehicle throughout all tiers. No replacement graphics model is created.
    public sealed class Drive424CloneDetail : System.IDisposable
    {
        readonly Perrinn424CarController car;
        readonly Drive424PairInput input;
        readonly Rigidbody body;
        readonly Drive424ClonePhysicsState physics;
        readonly Drive424PairAudio audio;
        Drive424CloneRendering rendering;
        readonly Drive424CarVisibility visibility;
        float overlapOpacity = 1;
        internal bool PresentationVisible => input.PresentationVisible;
        readonly Perrinn424Aerodynamics[] aerodynamics;
        readonly bool[] aeroEnabled;
        readonly Perrinn424CollisionWarningLights[] lights;
        readonly bool[] lightsEnabled;
        readonly ReflectionProbe[] probes;
        readonly bool[] probeEnabled;
        AudioSource[] sources;
        bool[] audioEnabled;
        readonly RigidbodyInterpolation presentationInterpolation;
        readonly Drive424CorrectionSmoothing smoothing=new Drive424CorrectionSmoothing();
        bool presentationValid;
        public Drive424CloneDetailSettings Settings = new Drive424CloneDetailSettings();
        public Drive424CloneDetailLevel Level { get; private set; } = Drive424CloneDetailLevel.Physics;
        public Drive424TrackingTarget Prediction { get; private set; }
        public bool PredictionValid { get; private set; }
        public bool Coasting { get; private set; }
        public float Distance { get; private set; }
        public bool CameraObserved;
        public bool RenderEnabled = true;
        public bool SmoothingEnabled => true;
        public float SmoothingMilliseconds => Drive424CorrectionSmoothing.DefaultMilliseconds;
        public float GapSeconds=float.NaN;
        public float TestGap=float.NaN;
        public int Transitions { get; private set; }
        public int SuspendedActorCount => physics.ActorCount;
        bool physicsAllowed = true;
        double nextHidden;
        float previousTestGap;
        bool previousTestEnabled;
        bool physicsRecoveryPending;
        bool hiddenBySilence;
        public Drive424CloneDetail(Perrinn424CarController car,Drive424PairInput input)
        {
            this.car=car;this.input=input;body=car.GetComponent<Rigidbody>();
            physics=new Drive424ClonePhysicsState(car,input);input.PhysicsRecovery=RecoverPhysics;
            audio=car.GetComponent<Drive424PairAudio>();rendering=new Drive424CloneRendering(car.gameObject);
            presentationInterpolation=body.interpolation;
            aerodynamics=car.GetComponentsInChildren<Perrinn424Aerodynamics>(true);aeroEnabled=new bool[aerodynamics.Length];
            lights=car.GetComponentsInChildren<Perrinn424CollisionWarningLights>(true);lightsEnabled=new bool[lights.Length];
            probes=car.GetComponentsInChildren<ReflectionProbe>(true);probeEnabled=new bool[probes.Length];
            for(int i=0;i<probes.Length;i++)probeEnabled[i]=probes[i].enabled;
            visibility = Drive424CarVisibility.Register(input.Owner, car, this);
        }
        bool RecoverPhysics(Drive424TrackingTarget target)
        {
            if(Level!=Drive424CloneDetailLevel.Physics || physicsRecoveryPending)return false;
            // Stop unstable actors immediately. Resume in Step/Update, the same phase as
            // a normal prediction-only -> physics transition, not reentrantly inside physics.
            physics.Suspend();physicsRecoveryPending=true;return true;
        }
        public void RefreshRendering() {rendering?.Dispose();rendering=new Drive424CloneRendering(car.gameObject);ApplyRendering();}
        public void SetRendering(bool enabled) {RenderEnabled=enabled;ApplyRendering();}
        void ApplyRendering()
        {
            input.PresentationVisible=RenderEnabled && Level!=Drive424CloneDetailLevel.Hidden
                && presentationValid;
            rendering.SetOpacity(overlapOpacity);
            rendering.SetEnabled(input.PresentationVisible);
            for (int i = 0; i < probes.Length; i++) if (probes[i]) {
                bool visible = probeEnabled[i] && input.PresentationVisible;
                if (probes[i].enabled != visible) probes[i].enabled = visible;
            }
        }
        internal void SetOverlapOpacity(float value)
        {
            overlapOpacity = value;
            rendering.SetOpacity(value);
        }
        void SuspendPresentation()
        {
            // These controllers can retain visible output or run Update independently of the paused solver.
            for(int i=0;i<lights.Length;i++)if(lights[i]){lightsEnabled[i]=lights[i].enabled;lights[i].enabled=false;}
            for(int i=0;i<aerodynamics.Length;i++)if(aerodynamics[i]) {
                var aero=aerodynamics[i];aeroEnabled[i]=aero.enabled;aero.enabled=false;
                if(aero.drsFlap)aero.drsFlap.localRotation=Quaternion.Euler(aero.drsClosedAngle,0,0);
            }
            if(audio){audio.SetFreshness(false);audio.enabled=false;}
            sources=car.GetComponentsInChildren<AudioSource>(true);audioEnabled=new bool[sources.Length];
            for(int i=0;i<sources.Length;i++){audioEnabled[i]=sources[i].enabled;sources[i].Stop();sources[i].enabled=false;}
        }
        void ResumePresentation()
        {
            for(int i=0;i<aerodynamics.Length;i++)if(aerodynamics[i])aerodynamics[i].enabled=aeroEnabled[i];
            for(int i=0;i<lights.Length;i++)if(lights[i])lights[i].enabled=lightsEnabled[i];
            if(audio)audio.enabled=true;
            if(sources!=null)for(int i=0;i<sources.Length;i++)if(sources[i])sources[i].enabled=audioEnabled[i];
        }
        // Called before promotion so outgoing actors are suspended before any incoming clone resumes.
        public void SetPhysicsAllowed(bool allowed)
        {
            physicsAllowed = allowed;
            if (allowed || Level != Drive424CloneDetailLevel.Physics) return;
            physics.Suspend(); SuspendPresentation();
            Level = Drive424CloneDetailLevel.Predicted; physicsRecoveryPending = false;
            Transitions++; smoothing.Reset(); ApplyRendering();
        }
        public float PhysicsCandidateDistance(Vector3 observer, double now)
        {
            var peer = input.Client;
            if (peer == null || !peer.Running || !peer.HasFreshSnapshot) return float.NaN;
            var motion = peer.Presentation.Resolve(peer, now, LocalDelay(), Time.timeAsDouble);
            // A brief age gap must not evict an already physical clone and
            // restart its solver/contact confidence. Continuation only ranks the
            // incumbent; strict prediction still gates promotion and contact.
            if (!motion.Predicted && !(Level == Drive424CloneDetailLevel.Physics && motion.Coasting))
                return float.NaN;
            float distance = Vector3.Distance(observer, motion.Target.position);
            bool test = !float.IsNaN(TestGap) && !float.IsInfinity(TestGap);
            return Settings.Select(distance, Level, test ? TestGap : GapSeconds, test) == Drive424CloneDetailLevel.Physics
                ? distance : float.NaN;
        }
        float LocalDelay() => presentationInterpolation==RigidbodyInterpolation.Interpolate?Time.fixedDeltaTime
            :presentationInterpolation==RigidbodyInterpolation.None?(float)System.Math.Max(0,Time.timeAsDouble-Time.fixedTimeAsDouble):0;
        public void Step(Vector3 observer,double now)
        {
            StepAt(observer,now,Time.timeAsDouble,Time.unscaledTimeAsDouble,LocalDelay());
        }
        void StepAt(Vector3 observer,double now,double simulationTime,double renderTime,float localDelay)
        {
#if UNITY_EDITOR
            using var measurement=Drive424CloneProfile.Detail.Measure();
#endif
            var peer=input.Client;
            if(peer==null || !peer.Running)return;
            bool test=!float.IsNaN(TestGap) && !float.IsInfinity(TestGap);
            bool hiddenPoseDue=Level!=Drive424CloneDetailLevel.Hidden || now>=nextHidden
                || (hiddenBySilence && peer.HasFreshSnapshot)
                || test!=previousTestEnabled || (test && previousTestGap!=TestGap);
            if(!hiddenPoseDue && !CameraObserved)return;
            previousTestEnabled=test;previousTestGap=TestGap;
            var motion=peer.Presentation.Resolve(peer,now,localDelay,simulationTime);
            bool valid=motion.Predicted;
            var target=motion.Target;
            uint sequence=motion.Sequence;
            PredictionValid=valid;Coasting=motion.Coasting;presentationValid=motion.Available;
            Distance=Vector3.Distance(observer,presentationValid?target.position:peer.Latest.position);
            var desired=Settings.Select(Distance,Level,test?TestGap:GapSeconds,test);
            if (!physicsAllowed && desired == Drive424CloneDetailLevel.Physics) desired = Drive424CloneDetailLevel.Predicted;
            hiddenBySilence=!peer.HasFreshSnapshot && !Coasting;
            if(!peer.HasFreshSnapshot)desired=Coasting && desired!=Drive424CloneDetailLevel.Hidden
                ?Drive424CloneDetailLevel.Predicted:Drive424CloneDetailLevel.Hidden;
            if(desired==Drive424CloneDetailLevel.Physics && (Level!=Drive424CloneDetailLevel.Physics || physicsRecoveryPending) && !valid)
                desired=Drive424CloneDetailLevel.Predicted;
            if(desired!=Level || (physicsRecoveryPending && desired==Drive424CloneDetailLevel.Physics)) {
                if(desired==Drive424CloneDetailLevel.Physics){
                    physics.Resume(target,physicsRecoveryPending);
                    if(Level!=Drive424CloneDetailLevel.Physics)ResumePresentation();
                }
                else if(Level==Drive424CloneDetailLevel.Physics){physics.Suspend();SuspendPresentation();}
                if(Level!=desired)Transitions++;
                Level=desired;physicsRecoveryPending=false;
                if(!Coasting)smoothing.Reset();
            }
            bool near=Level==Drive424CloneDetailLevel.Physics;
            if(audio)audio.SetFreshness(near && peer.HasFreshSnapshot);
            if(presentationValid) {
                // This timestamp is shared-model time. Rendering interpolation is a presentation concern.
                var pose=smoothing.Apply(new Drive424CorrectionSmoothing.Frame {
                    Target=target,Acceleration=Coasting?Vector3.zero:peer.ClonePrediction.Acceleration,
                    AngularAcceleration=Coasting?Vector3.zero:peer.ClonePrediction.AngularAcceleration,
                    ReferenceSequence=sequence,PoseSequence=sequence,Epoch=peer.ReferenceEpoch,
                    MotionTime=simulationTime-localDelay,RenderTime=renderTime,
                    SourceRateRatio=peer.TrackingTimeAnchor.localRate>0?peer.TrackingState.simulationRate/peer.TrackingTimeAnchor.localRate:1
                },SmoothingEnabled && (Level!=Drive424CloneDetailLevel.Hidden || CameraObserved),SmoothingMilliseconds);
                // Publish the selected presentation prediction, not an unfiltered second trace.
                Prediction=pose;
                if(!near && (Level!=Drive424CloneDetailLevel.Hidden || hiddenPoseDue)) {
                    body.position=pose.position;body.rotation=pose.rotation;
                    car.transform.SetPositionAndRotation(pose.position,pose.rotation);
                }
            }
            ApplyRendering();
            if(near)return;
            if(Level==Drive424CloneDetailLevel.Hidden && hiddenPoseDue)nextHidden=now+.2; // 5 Hz; accepted-motion history still updates at receipt.
        }
        public void Dispose() { if (visibility) visibility.Unregister(this); rendering.Dispose(); }
    }
}
