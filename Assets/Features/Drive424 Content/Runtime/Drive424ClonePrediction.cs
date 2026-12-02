using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // One accepted-motion forecast for near pose constraints and every clone detail level.
    // All history is updated on receipt, including while a clone is hidden.
    public sealed class Drive424ClonePrediction
    {
        readonly Drive424PairPrediction motion = new Drive424PairPrediction();
        readonly Drive424PlanarPrediction planar = new Drive424PlanarPrediction();
        readonly Drive424MotionHistory history=new Drive424MotionHistory();
        readonly Drive424RoadHeight road = new Drive424RoadHeight();
        public Vector3 Acceleration { get; private set; }
        public Vector3 AngularAcceleration { get; private set; }
        public void Push(Drive424PairProtocol.State state, uint epoch)
        {
            motion.Push(state); planar.Push(state, epoch);history.Push(state,epoch);
        }
        public bool OfferFuture(Drive424PairProtocol.State state,uint epoch)=>history.OfferFuture(state,epoch);
        public void Reset() { motion.Reset(); planar.Reset(); road.Reset();history.Reset(); }
        public bool TryPredict(Drive424PairClient client, Drive424PairClockMode clock, double now,
            double simulationTime, float delay, out Drive424TrackingTarget target, out float seconds,
            out double validUntil, out uint sequence, out Drive424PairPredictionFailure failure)
        {
            target = default; seconds = 0; validUntil = 0; sequence = 0;
            failure = Drive424PairPredictionFailure.None;
            if (!client.Tracking.HasVelocity) { failure = Drive424PairPredictionFailure.NoVelocity; return false; }
            if (!client.UsesRecordingClock && now-client.TrackingReceivedAt>.25) { failure = Drive424PairPredictionFailure.AcceptedReferenceStale; return false; }
            var state = client.TrackingState;
            if (!Drive424PairPredictionTime.TryAge(clock,client.Clock,state,now,simulationTime,
                client.TrackingTimeAnchor,out seconds,out failure)) {
                // A packet polled after a long frame may be newer than its physics time.
                // Stage its influence through validated history, never negative extrapolation.
                // Capture must have validated the live clock at receipt; all other failures stay closed.
                var anchor=client.TrackingTimeAnchor;
                if(clock!=Drive424PairClockMode.PhysicsStepTime || !anchor.valid
                    || failure!=Drive424PairPredictionFailure.AgeNegative) return false;
                double age=anchor.wallAge+(simulationTime-anchor.fixedTime)/anchor.localRate;
                if(age < -Drive424PairPredictionTime.MaximumAgeSeconds
                    || !history.TrySample(state.sourceTime+age*state.simulationRate-delay,
                        out target,out var acceleration,out var angularAcceleration)) return false;
                Acceleration=acceleration;AngularAcceleration=angularAcceleration;
                seconds=0;sequence=state.sequence;
                validUntil=now+Math.Max(0,Drive424PairPredictionTime.MaximumAgeSeconds-(now-client.TrackingReceivedAt));
                failure=Drive424PairPredictionFailure.None;return true;
            }
            validUntil = now + Math.Max(0,Drive424PairPredictionTime.MaximumAgeSeconds-seconds/state.simulationRate);
            float requested=seconds-delay;
            if(clock==Drive424PairClockMode.PhysicsStepTime) {
                // A freshly received pose can be less than one native tick ahead of
                // this physics sample. Accepted history can represent that instant;
                // clamping to the newest pose would inject a small forward jump.
                var anchor=client.TrackingTimeAnchor;
                requested=(float)((anchor.wallAge+(simulationTime-anchor.fixedTime)/anchor.localRate)*state.simulationRate)-delay;
            }
            seconds=Mathf.Max(0,requested);sequence=state.sequence;
            if(history.TrySample(state.sourceTime+requested,out target,out var interpolationAcceleration,out var interpolationAngularAcceleration)) {
                Acceleration=interpolationAcceleration;AngularAcceleration=interpolationAngularAcceleration;return true;
            }
            motion.Predict(seconds,out target.position,out target.rotation,out target.velocity,out target.angularVelocity);
            Acceleration=motion.Acceleration;AngularAcceleration=motion.AngularAcceleration;
            if ((state.rotation*Vector3.up).y>.5f && new Vector2(state.angularVelocity.x,state.angularVelocity.z).sqrMagnitude<4
                && planar.TryPredict(state,client.ReferenceEpoch,seconds,target,Acceleration,out target,out var planarAcceleration)) {
                Acceleration=planarAcceleration;AngularAcceleration=new Vector3(AngularAcceleration.x,0,AngularAcceleration.z);
                // The turn arc and heading use the same received yaw rate, not a noisy yaw acceleration.
                float heading = state.rotation.eulerAngles.y + state.angularVelocity.y*seconds*Mathf.Rad2Deg;
                target.rotation = Drive424ClonePose.HeadingRotation(target.rotation,heading);
                target.angularVelocity.y = state.angularVelocity.y;
            }
            Vector3 supported=default;bool roadSupported=false;
#if UNITY_EDITOR
            using(Drive424CloneProfile.Road.Measure())
#endif
            roadSupported=road.TryAdjust(state,client.ReferenceEpoch,now,target.position,out supported);
            if (roadSupported) {
                target.position = supported;
                var normal = road.TargetNormal;
                target.velocity.y = -(normal.x*target.velocity.x+normal.z*target.velocity.z)/normal.y;
                Acceleration=new Vector3(Acceleration.x,-(normal.x*Acceleration.x+normal.z*Acceleration.z)/normal.y,Acceleration.z);
                Drive424AttitudePrediction.TryPredict(state,seconds,target,AngularAcceleration,out target,out var angularAcceleration);
                AngularAcceleration=angularAcceleration;
            }
            return true;
        }
    }
}
