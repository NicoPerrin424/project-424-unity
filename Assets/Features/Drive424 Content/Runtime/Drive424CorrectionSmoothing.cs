using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Analytic critical damping of trajectory corrections, not a follower of world position.
    // One preceding prediction and four offset vectors; no history buffer or physics actors.
    public sealed class Drive424CorrectionSmoothing
    {
        public const float DefaultMilliseconds = 100, MinimumMilliseconds = 5, MaximumMilliseconds = 200;
        public struct Frame {
            public Drive424TrackingTarget Target;
            public Vector3 Acceleration;
            public Vector3 AngularAcceleration; // radians / simulation second squared
            public uint ReferenceSequence, PoseSequence, Epoch;
            public double MotionTime, RenderTime;
            public float SourceRateRatio; // Source simulation seconds / local simulation second
        }
        Frame previous;
        bool initialized;
        float response=DefaultMilliseconds;
        Vector3 offset, offsetVelocity, rotationOffset, rotationVelocity;
        public void Reset()
        {
            initialized = false; previous = default;
            offset = offsetVelocity = rotationOffset = rotationVelocity = Vector3.zero;
        }
        public static float Response(float milliseconds) => float.IsNaN(milliseconds) || float.IsInfinity(milliseconds)
            ? DefaultMilliseconds : Mathf.Clamp(milliseconds, MinimumMilliseconds, MaximumMilliseconds);

        public Drive424TrackingTarget Apply(Frame frame, bool enabled, float milliseconds)
        {
            if (!enabled) { Reset(); return frame.Target; }
            response=Response(milliseconds);
            double elapsed = frame.RenderTime - previous.RenderTime;
            double sourceStep = (frame.MotionTime - previous.MotionTime) * previous.SourceRateRatio;
            if (!initialized || frame.Epoch != previous.Epoch || elapsed < 0 || elapsed > .25
                || sourceStep < 0 || double.IsNaN(sourceStep) || double.IsInfinity(sourceStep)
                || frame.SourceRateRatio <= 0 || Mathf.Abs(frame.SourceRateRatio - previous.SourceRateRatio) > .0001f) return Start(frame);
            float step = (float)Math.Max(0, sourceStep);
            // Advance using the local render-motion clock, independent of packet age/clock re-anchoring.
            // Re-anchoring errors must become correction offsets, not apparent ordinary motion or resets.
            Vector3 oldPosition = previous.Target.position + previous.Target.velocity * step
                + .5f * previous.Acceleration * step * step;
            Vector3 angularAcceleration = previous.AngularAcceleration;
            Vector3 turn = previous.Target.angularVelocity * step + .5f * angularAcceleration * step * step;
            Quaternion oldRotation = Rotation(turn) * previous.Target.rotation;
            bool changed = frame.ReferenceSequence != previous.ReferenceSequence || frame.PoseSequence != previous.PoseSequence;
            if (changed && (Vector3.Distance(oldPosition, frame.Target.position) > 2.5f
                || Quaternion.Angle(oldRotation, frame.Target.rotation) > 45)) return Start(frame);
            float omega = 2 / (Response(milliseconds) * .001f);
            // Offsets and their velocities are in source simulation units. Wall time
            // above only detects interrupted presentation; it must not drive the spring.
            Decay(ref offset, ref offsetVelocity, omega, step);
            Decay(ref rotationOffset, ref rotationVelocity, omega, step);
            if (changed) {
                offset += oldPosition - frame.Target.position;
                offsetVelocity += previous.Target.velocity + previous.Acceleration * step - frame.Target.velocity;
                Quaternion displayed = Rotation(rotationOffset) * oldRotation;
                rotationOffset = Log(displayed * Quaternion.Inverse(frame.Target.rotation));
                rotationVelocity += previous.Target.angularVelocity
                    + angularAcceleration * step - frame.Target.angularVelocity;
            }
            previous = frame;
            var result = frame.Target;
            result.position += offset;
            var correction=Rotation(rotationOffset);
            result.rotation = correction * frame.Target.rotation;
            // Physics must advance along the displayed trajectory between correction ticks.
            result.velocity += offsetVelocity;
            result.angularVelocity = correction * frame.Target.angularVelocity + RotationVelocity(rotationOffset,rotationVelocity);
            return result;
        }
        // Evaluate the same displayed trajectory on existing native physics steps.
        // Sampling never accepts a packet or changes the correction state/cadence.
        public bool TrySample(double motionTime,out Drive424TrackingTarget result)
        {
            result=default;
            double elapsed=motionTime-previous.MotionTime;
            if(!initialized || double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed<0 || elapsed>.15)return false;
            float step=(float)(elapsed*previous.SourceRateRatio);
            result=previous.Target;
            result.position+=result.velocity*step+.5f*previous.Acceleration*step*step;
            result.velocity+=previous.Acceleration*step;
            var turn=result.angularVelocity*step+.5f*previous.AngularAcceleration*step*step;
            result.rotation=Rotation(turn)*result.rotation;
            result.angularVelocity=RotationVelocity(turn,result.angularVelocity+previous.AngularAcceleration*step);
            var positionOffset=offset;var positionVelocity=offsetVelocity;
            var rotationError=rotationOffset;var angularVelocity=rotationVelocity;
            float omega=2/(response*.001f);
            Decay(ref positionOffset,ref positionVelocity,omega,step);
            Decay(ref rotationError,ref angularVelocity,omega,step);
            result.position+=positionOffset;result.velocity+=positionVelocity;
            var correction=Rotation(rotationError);
            result.rotation=correction*result.rotation;
            result.angularVelocity=correction*result.angularVelocity+RotationVelocity(rotationError,angularVelocity);
            return true;
        }

        Drive424TrackingTarget Start(Frame frame)
        {
            Reset(); initialized = true; previous = frame; return frame.Target;
        }
        static void Decay(ref Vector3 error, ref Vector3 velocity, float omega, float step)
        {
            float exponential = Mathf.Exp(-omega * step);
            Vector3 joint = (velocity + omega * error) * step;
            error = (error + joint) * exponential;
            velocity = (velocity - omega * joint) * exponential;
        }
        static Vector3 RotationVelocity(Vector3 rotation,Vector3 velocity)
        {
            // Spatial angular velocity of Exp(rotation), including changes of rotation axis.
            float squared=rotation.sqrMagnitude;
            float a,b;
            if(squared<.0001f){a=.5f-squared/24;b=1f/6-squared/120;}
            else {float angle=Mathf.Sqrt(squared);a=(1-Mathf.Cos(angle))/squared;b=(angle-Mathf.Sin(angle))/(squared*angle);}
            var cross=Vector3.Cross(rotation,velocity);
            return velocity+a*cross+b*Vector3.Cross(rotation,cross);
        }
        static Quaternion Rotation(Vector3 radians)
        {
            float angle = radians.magnitude;
            return angle < .0000001f ? Quaternion.identity : Quaternion.AngleAxis(angle * Mathf.Rad2Deg, radians / angle);
        }
        static Vector3 Log(Quaternion value)
        {
            value = value.normalized;
            if (value.w < 0) value = new Quaternion(-value.x, -value.y, -value.z, -value.w);
            value.ToAngleAxis(out float angle, out Vector3 axis);
            return angle < .00001f ? Vector3.zero : axis * (Mathf.DeltaAngle(0, angle) * Mathf.Deg2Rad);
        }
    }
}
