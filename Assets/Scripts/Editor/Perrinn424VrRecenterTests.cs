using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VehiclePhysics;

public class Perrinn424VrRecenterTests
{
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void InitialCenterWaitsForTrackingAndNeverRepeatsForMovementOrRecovery()
    {
        var go = new GameObject("Initial seat calibration");
        go.SetActive(false);
        var camera = go.AddComponent<VRCamera>();
        try
        {
            var center = typeof(VRCamera).GetMethod("CenterInitialPose", PrivateInstance);
            var offset = typeof(VRCamera).GetField("m_positionOffset", PrivateInstance);
            var rotation = typeof(VRCamera).GetField("m_rotationOffset", PrivateInstance);
            // A previous session's offset must be replaced only by valid tracking.
            offset.SetValue(camera, Vector3.one * 5);
            var head = new Vector3(.4f, 1.7f, -.3f);
            var heading = Quaternion.Euler(0, 65, 0);
            center.Invoke(camera, new object[] { false, head, heading });
            Assert.That((Vector3)offset.GetValue(camera), Is.EqualTo(Vector3.one * 5));
            center.Invoke(camera, new object[] { true, head, heading });
            var seatRotation = (Quaternion)rotation.GetValue(camera);
            Assert.That((Vector3)offset.GetValue(camera), Is.EqualTo(-head));
            Assert.That(Quaternion.Angle(seatRotation * heading, Quaternion.identity), Is.LessThan(.01f));
            var moved = head + Vector3.right * .2f;
            center.Invoke(camera, new object[] { false, Vector3.zero, Quaternion.identity });
            center.Invoke(camera, new object[] { true, moved, Quaternion.Euler(0, 100, 0) });
            Assert.That((Vector3)offset.GetValue(camera), Is.EqualTo(-head));
            Assert.That(Quaternion.Angle((Quaternion)rotation.GetValue(camera), seatRotation), Is.LessThan(.01f));
            Assert.That((seatRotation * (moved + (Vector3)offset.GetValue(camera))).magnitude, Is.EqualTo(.2f).Within(.0001f));
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase(10, 65, 0)]
    [TestCase(-20, -120, 15)]
    [TestCase(30, 137, -25)]
    public void ComfortableTiltDoesNotAffectCenteredHeadingOrWorldUp(float pitch, float yaw, float roll)
    {
        var go = new GameObject("Comfortable seat calibration");
        go.SetActive(false);
        var camera = go.AddComponent<VRCamera>();
        try
        {
            var head = Quaternion.Euler(pitch, yaw, roll);
            typeof(VRCamera).GetMethod("CenterInitialPose", PrivateInstance)
                .Invoke(camera, new object[] { true, Vector3.one, head });
            var offset = (Quaternion)typeof(VRCamera).GetField("m_rotationOffset", PrivateInstance).GetValue(camera);
            var centeredForward = offset * head * Vector3.forward;
            Assert.That(centeredForward.x, Is.EqualTo(0).Within(.0001f), "Heading must center even with combined pitch and roll.");
            Assert.That(centeredForward.z, Is.GreaterThan(0));
            Assert.That(centeredForward.y, Is.EqualTo((head * Vector3.forward).y).Within(.0001f), "Natural head pitch is preserved.");
            Assert.That(Vector3.Angle(offset * Vector3.up, Vector3.up), Is.LessThan(.01f), "Recenter must not tilt the world.");
        }
        finally { Object.DestroyImmediate(go); }
    }

}
