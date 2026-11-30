using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VehiclePhysics;

public class Perrinn424PenaltyPowerTests
{
    static readonly Type Type = typeof(Perrinn424CarController).Assembly.GetType("Perrinn424.Perrinn424PenaltyPower", true);

    [TestCase(800f)]
    [TestCase(100f)]
    public void DriveIsBoundedPerCarAndRestoresWithoutMutatingTheSetup(float setupPower)
    {
        var map = new DualMguTorqueMap();
        map.settings.packPowerMax = setupPower;
        string original = JsonUtility.ToJson(map.settings);
        object penalty = Activator.CreateInstance(Type, map);
        object otherCar = Activator.CreateInstance(Type, map);
        Type.GetProperty("Active").SetValue(penalty, true);
        foreach (float rpm in new[] { 20f, 200f, 1000f, 2000f, 2750f })
        foreach (float offset in new[] { -.2f, 0f, .2f })
        {
            var front = Provider(penalty, "Front").MguTorque(rpm, .96f, 1f, 0f, 1f, offset, 1f);
            var rear = Provider(penalty, "Rear").MguTorque(rpm, .96f, 1f, 0f, 1f, offset, 1f);
            Assert.That(front.Item2 + rear.Item2, Is.LessThanOrEqualTo(Mathf.Min(200f, setupPower) * 1000f + 1f));
            float frontTorque = map.settings.unrestrictedPowerFront * .25f * 1000f / (map.settings.maxRpmFront * Mathf.PI / 30f);
            float rearTorque = map.settings.unrestrictedPowerRear * .25f * 1000f / (map.settings.maxRpmRear * Mathf.PI / 30f);
            Assert.That(front.Item1, Is.InRange(0f, frontTorque + .01f));
            Assert.That(rear.Item1, Is.InRange(0f, rearTorque + .01f));
            Assert.That(Provider(otherCar, "Front").MguTorque(rpm, .96f, 1f, 0f, 1f, offset, 1f),
                Is.EqualTo(map.TorqueProviderFront().MguTorque(rpm, .96f, 1f, 0f, 1f, offset, 1f)), "Other cars keep their normal map.");
        }
        Type.GetProperty("Active").SetValue(penalty, false);
        Assert.That(Provider(penalty, "Front").MguTorque(1000f, .96f, 1f, 0f, 1f, 0f, 1f),
            Is.EqualTo(map.TorqueProviderFront().MguTorque(1000f, .96f, 1f, 0f, 1f, 0f, 1f)));
        Assert.That(JsonUtility.ToJson(map.settings), Is.EqualTo(original), "Saved/current setup is never overwritten.");
    }

    [Test]
    public void LiftRegenAndHydraulicBrakingKeepTheirNormalMapsDuringPenalty()
    {
        var map = new DualMguTorqueMap();
        object penalty = Activator.CreateInstance(Type, map);
        Type.GetProperty("Active").SetValue(penalty, true);
        foreach (float rpm in new[] { 20f, 200f, 1000f, 2000f })
        foreach (float brake in new[] { 0f, .3f, 1f })
        foreach (string axle in new[] { "Front", "Rear" })
        {
            var normal = axle == "Front" ? map.TorqueProviderFront() : map.TorqueProviderRear();
            var limited = Provider(penalty, axle);
            Assert.That(limited.MguTorque(rpm, .96f, 0f, brake, 1f, .1f, 1f),
                Is.EqualTo(normal.MguTorque(rpm, .96f, 0f, brake, 1f, .1f, 1f)), "Electric braking remains normal.");
            Assert.That(limited.HydraulicTorque, Is.SameAs(normal.HydraulicTorque));
        }
    }

    static MguTorqueProvider Provider(object penalty, string axle) => (MguTorqueProvider)Type.GetProperty(axle).GetValue(penalty);
}
