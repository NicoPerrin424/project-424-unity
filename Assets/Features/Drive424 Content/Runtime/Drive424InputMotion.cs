#if UNITY_EDITOR
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    public static class Drive424InputMotion
    {
        public static Drive424InputProtocol.State Controls(Drive424PairProtocol.State motion) => new Drive424InputProtocol.State {
            position = motion.position, heading = Mathf.DeltaAngle(0, motion.rotation.eulerAngles.y),
            steer = motion.steer, throttle = motion.throttle, brake = motion.brake,
            gear = (Drive424InputProtocol.Gear)motion.gear, lift = motion.lift, hasHorizontalVelocity = true,
            horizontalVelocity = Vector2.ClampMagnitude(new Vector2(motion.velocity.x, motion.velocity.z), 150)
        };
        public static bool Valid(Drive424PairProtocol.State motion)
        {
            float norm = Quaternion.Dot(motion.rotation, motion.rotation);
            return Finite(motion.position) && Finite(motion.velocity) && Finite(motion.angularVelocity)
                && motion.position.sqrMagnitude <= 1e12f && motion.velocity.sqrMagnitude <= 22500
                && motion.angularVelocity.sqrMagnitude <= 900 && !float.IsNaN(norm) && Mathf.Abs(norm - 1) <= .01f
                && motion.steer >= -10000 && motion.steer <= 10000 && motion.throttle <= 10000 && motion.brake <= 10000
                && motion.gear >= 0 && motion.gear <= 2;
        }
        static bool Finite(Vector3 value) => !float.IsNaN(value.x) && !float.IsInfinity(value.x)
            && !float.IsNaN(value.y) && !float.IsInfinity(value.y) && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        public static bool Matches(Drive424InputProtocol.State controls, Drive424PairProtocol.State motion)
        {
            var expected = Controls(motion);
            return Valid(motion) && controls.position.Equals(expected.position) && controls.heading == expected.heading
                && controls.steer == expected.steer && controls.throttle == expected.throttle
                && controls.brake == expected.brake && controls.gear == expected.gear && controls.lift == expected.lift
                && (!controls.hasHorizontalVelocity || controls.horizontalVelocity.Equals(expected.horizontalVelocity));
        }
    }
}
#endif
