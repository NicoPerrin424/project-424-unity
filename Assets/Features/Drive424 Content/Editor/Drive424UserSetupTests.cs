using System;
using NUnit.Framework;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424UserSetupTests
    {
        static Drive424UserSetupData Data() => new Drive424UserSetupData { schemaVersion = 1, modelRevision = 1,
            flap = 3, brake = 63, drive = 45, regen = 61, throttle = 1.9f, pedal = 1.2f,
            overrunTorque = -400, overrunBalance = 20, hydraulicGain = 110 };
        [Test] public void InvalidVersionsAndRangesFailBeforeApplication()
        {
            foreach (var mutate in new Action<Drive424UserSetupData>[] { d => d.schemaVersion = 2, d => d.modelRevision = 2,
                d => d.throttle = .9f, d => d.pedal = 2.1f, d => d.brake = -1, d => d.regen = 101,
                d => d.flap = float.NaN, d => d.drive = float.PositiveInfinity, d => d.overrunTorque = 1,
                d => d.overrunBalance = 101, d => d.hydraulicGain = 201 }) {
                var data = Data(); mutate(data); Assert.Throws<System.IO.InvalidDataException>(() => data.Validate());
            }
        }
        [Test] public void PrivateMapAppliesPercentageConversionsAndRestoresAuthoredValues()
        {
            var root = new GameObject("Setup test"); root.SetActive(false);
            var original = AssetDatabase.LoadAssetAtPath<DualMguTorqueMapAsset>("Assets/424 Setups/MGU/PERRINN 424 Dual-MGU Torque Maps.asset");
            Assert.That(original, Is.Not.Null);
            string before = JsonUtility.ToJson(original);
            try {
                var car = root.AddComponent<Perrinn424CarController>(); car.enabled = false;
                car.centerOfMass = new GameObject("CoM").transform; car.centerOfMass.SetParent(root.transform);
                car.torqueMap = original;
                var aero = root.AddComponent<Perrinn424Aerodynamics>(); aero.frontFlapStaticAngle = 2.5f;
                var data = Data(); var applied = Drive424UserSetup.Apply(root, data);
                Assert.That(car.torqueMap, Is.Not.SameAs(original));
                var observed = new Perrinn424RuntimeSetup.Setup();
                Assert.That(Perrinn424RuntimeSetup.CaptureSetup(car, aero, observed), Is.True);
                Assert.That(data.Matches(observed), Is.True);
                Assert.That(observed.hydraulicBrakeBalance, Is.EqualTo(.63f));
                Assert.That(observed.powerBalanceOverrun, Is.EqualTo(.2f));
                Assert.That(JsonUtility.ToJson(original), Is.EqualTo(before));
                applied.Dispose();
                Assert.That(car.torqueMap, Is.SameAs(original)); Assert.That(car.enabled, Is.False);
                Assert.That(aero.frontFlapStaticAngle, Is.EqualTo(2.5f));
                Assert.That(JsonUtility.ToJson(original), Is.EqualTo(before));
            } finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
