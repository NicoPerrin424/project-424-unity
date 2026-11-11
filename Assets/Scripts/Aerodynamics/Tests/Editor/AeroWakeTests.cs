using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn.Drive424;
using Perrinn.Drive424.Editor;

namespace Perrinn424.AerodynamicsSystem.Editor.Tests
{
    public class AeroWakeTests
    {
        static float Wake(float gap, float side = 0, float height = 0, float speed = 50)
        {
            return AeroWake.Strength(new Vector3(side, height, -5 - gap), Vector3.forward, Vector3.forward * 50,
                Vector3.zero, Quaternion.identity, Vector3.forward * speed);
        }

        [Test] public void WakeDecaysWithAgeAndReachesFurtherAtHigherSpeed()
        {
            Assert.That(Wake(0), Is.EqualTo(1).Within(.00001));
            Assert.That(Wake(10), Is.GreaterThan(Wake(30)));
            Assert.That(Wake(37.5f), Is.EqualTo(.367879f).Within(.00001));
            Assert.That(Wake(62.5f, speed: 300f / 3.6f), Is.EqualTo(Wake(37.5f)).Within(.00001));
            Assert.That(Wake(30, speed: 300f / 3.6f), Is.GreaterThan(Wake(30)));
            Assert.That(Wake(250, speed: 300f / 3.6f), Is.EqualTo(.0183156f).Within(.00001));
            Assert.That(Wake(-1), Is.Zero, "Overlapping chassis are outside this model");
            Assert.That(Wake(-20), Is.Zero, "A car ahead receives no trailing wake");
        }

        [Test] public void VeryOldWakeTapersSmoothlyToZero()
        {
            Assert.That(Wake(200), Is.EqualTo(.00482795f).Within(.00001));
            Assert.That(Wake(212.5f), Is.EqualTo(.001729f).Within(.00001));
            Assert.That(Wake(224), Is.GreaterThan(0));
            Assert.That(Wake(225), Is.Zero);
            Assert.That(Wake(1000), Is.Zero);
        }

        [Test] public void WakeFadesSymmetricallySidewaysAndRejectsAnotherLevel()
        {
            Assert.That(Wake(10, .8f), Is.LessThan(Wake(10)));
            Assert.That(Wake(10, -.8f), Is.EqualTo(Wake(10, .8f)).Within(.00001));
            Assert.That(Wake(10, 1.7f), Is.Zero.Within(.00001));
            Assert.That(Wake(10, 0, 1), Is.LessThan(Wake(10)));
            Assert.That(Wake(10, 0, 2), Is.Zero);
            Assert.That(Wake(10, 0, -2), Is.Zero);
        }

        [Test] public void StationarySlowReversingAndOpposingCarsProduceNoUsefulTow()
        {
            Assert.That(Wake(10, speed: 0), Is.Zero);
            Assert.That(Wake(10, speed: 10), Is.Zero);
            Assert.That(Wake(0, speed: 17.5f), Is.EqualTo(.5f).Within(.00001));
            Assert.That(Wake(10, speed: -50), Is.Zero);
            Assert.That(AeroWake.Strength(Vector3.back * 15, Vector3.back, Vector3.back * 50,
                Vector3.zero, Quaternion.identity, Vector3.forward * 50), Is.Zero);
        }

        [Test] public void GeometryIsIndependentOfWorldHeadingAndTranslation()
        {
            Quaternion rotation = Quaternion.Euler(8, 110, 12);
            Vector3 origin = new Vector3(100, 200, 300);
            float rotated = AeroWake.Strength(origin + rotation * new Vector3(.6f, .2f, -15),
                rotation * Vector3.forward, rotation * Vector3.forward * 50,
                origin, rotation, rotation * Vector3.forward * 50);
            Assert.That(rotated, Is.EqualTo(Wake(10, .6f, .2f)).Within(.0001));
        }

        [Test] public void MultipleWakesHaveDiminishingReturnsAndNeverExceedTheCap()
        {
            float strength = 0;
            foreach (float expected in new[] { .5f, .75f, .875f }) {
                strength = AeroWake.Combine(strength, .5f);
                Assert.That(strength, Is.EqualTo(expected));
            }
            Assert.That(AeroWake.Combine(.2f, .7f), Is.EqualTo(AeroWake.Combine(.7f, .2f)));
            for (int i = 0; i < AeroWake.MaximumCars; i++) strength = AeroWake.Combine(strength, .9f);
            Assert.That(strength, Is.InRange(0f, 1f));
            Assert.That(1 - AeroWake.DragReduction * strength, Is.GreaterThanOrEqualTo(.8f));
        }

        [Test] public void SmoothingHasTheSameResponseAt250And500HzAndFadesOut()
        {
            float fine = 0, coarse = 0;
            for (int i = 0; i < 500; i++) fine = AeroWake.Smooth(fine, 1, .002f);
            for (int i = 0; i < 250; i++) coarse = AeroWake.Smooth(coarse, 1, .004f);
            Assert.That(fine, Is.EqualTo(coarse).Within(.00001));
            Assert.That(fine, Is.EqualTo(1 - Mathf.Exp(-5)).Within(.00001));
            for (int i = 0; i < 1000; i++) fine = AeroWake.Smooth(fine, 0, .002f);
            Assert.That(fine, Is.LessThan(.0001));
        }

        sealed class Cars : IDisposable
        {
            public readonly GameObject staging = new GameObject("Inactive wake test cars");
            readonly List<Drive424PhysicsClone> clones = new List<Drive424PhysicsClone>();
            readonly List<Perrinn424Aerodynamics> aeros = new List<Perrinn424Aerodynamics>();
            readonly Perrinn424CarController source;
            public Cars()
            {
                staging.SetActive(false);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
                source = UnityEngine.Object.Instantiate(prefab, staging.transform).GetComponent<Perrinn424CarController>();
            }
            public Perrinn424Aerodynamics Add(float z, float speed = 50)
            {
                var clone = new Drive424PhysicsClone(source, null); clones.Add(clone);
                clone.Root.transform.SetParent(null, true);
                var body = clone.Car.GetComponent<Rigidbody>();
                body.position = new Vector3(0, 100, z); body.rotation = Quaternion.identity;
                body.velocity = Vector3.forward * speed;
                var aero = clone.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true);
                Assert.That(aero.WakeAvailable, Is.Not.Null);
                Assert.That(aero.WakeAvailable(), Is.False, "Unconnected Editor clones must not create wakes");
                aero.WakeAvailable = null;
                typeof(VehicleBehaviour).GetProperty("vehicle").SetValue(aero, clone.Car);
                aero.frontFlapDeflectionStiffness = 0;
                aero.OnEnableVehicle(); aeros.Add(aero);
                return aero;
            }
            public void Dispose()
            {
                foreach (var aero in aeros) aero.OnDisableVehicle();
                foreach (var clone in clones) clone.Dispose();
                UnityEngine.Object.DestroyImmediate(staging);
            }
        }

        static void Settle(Perrinn424Aerodynamics aero)
        {
            for (int i = 0; i < 1500; i++) aero.FixedUpdateVehicle();
        }

        [UnityTest] public IEnumerator ExistingAeroForcesAndBalanceRespondToWakeAndRecoverAfterRemoval()
        {
            yield return new EnterPlayMode();
            using (var cars = new Cars()) {
                var follower = cars.Add(0);
                float appliedTow = -1;
                follower.TowApplied += value => appliedTow = value;
                Settle(follower);
                Assert.That(appliedTow, Is.Zero);
                float drag = follower.dragForce, front = follower.downforceFront, rear = follower.downforceRear;
                Assert.That(drag, Is.GreaterThan(0)); Assert.That(front, Is.GreaterThan(0)); Assert.That(rear, Is.GreaterThan(0));
                float balance = follower.aeroBal;
                var distantLeader = cars.Add(125); Settle(follower);
                Assert.That(appliedTow, Is.GreaterThan(0).And.LessThan(.01f));
                distantLeader.OnDisableVehicle();
                var leader = cars.Add(15); Settle(follower);
                float strength = Wake(10);
                Assert.That(follower.WakeStrength, Is.EqualTo(strength).Within(.00001));
                Assert.That(follower.dragForce / drag, Is.EqualTo(1 - .2f * strength).Within(.0001));
                Assert.That(appliedTow, Is.EqualTo(1 - follower.dragForce / drag).Within(.0001));
                Assert.That(appliedTow, Is.GreaterThan(.01f));
                Assert.That(follower.downforceFront / front, Is.EqualTo(1 - .075f * strength).Within(.0001));
                Assert.That(follower.downforceRear / rear, Is.EqualTo(1 - .05f * strength).Within(.0001));
                Assert.That(follower.aeroBal, Is.LessThan(balance));
                Settle(leader); Assert.That(leader.WakeStrength, Is.Zero);
                leader.OnDisableVehicle(); Settle(follower);
                Assert.That(follower.dragForce, Is.EqualTo(drag).Within(.1));
                Assert.That(appliedTow, Is.LessThan(.01f));
                Assert.That(follower.WakeStrength, Is.LessThan(.00001));
                follower.OnDisableVehicle(); Assert.That(follower.WakeStrength, Is.Zero);
                follower.OnEnableVehicle(); Assert.That(follower.WakeStrength, Is.Zero);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest] public IEnumerator TwoPhysicsCarsMeasureTowAtSixLengthsAndThreeSeconds()
        {
            yield return new EnterPlayMode();
            const float speed = 300f / 3.6f;
            using (var cars = new Cars()) {
                var follower = cars.Add(0, speed);
                Settle(follower);
                float soloDrag = follower.dragForce;
                float soloFront = follower.downforceFront;
                float soloRear = follower.downforceRear;
                var leader = cars.Add(35, speed);
                Settle(follower);
                float closeReduction = 1 - follower.dragForce / soloDrag;
                Assert.That(closeReduction, Is.EqualTo(.123757f).Within(.0001));
                float frontLoss = 1 - follower.downforceFront / soloFront;
                float rearLoss = 1 - follower.downforceRear / soloRear;
                Assert.That(frontLoss, Is.EqualTo(.046409f).Within(.0001));
                Assert.That(rearLoss, Is.EqualTo(.030939f).Within(.0001));
                TestContext.WriteLine($"300 km/h downforce loss at 30 m: front {frontLoss:P2}, rear {rearLoss:P2}");

                var leaderBody = leader.vehicle.cachedRigidbody;
                leaderBody.position = new Vector3(0, 100, 255);
                Settle(follower);
                float distantReduction = 1 - follower.dragForce / soloDrag;
                Assert.That(distantReduction, Is.EqualTo(.003663f).Within(.0001));
                TestContext.WriteLine($"300 km/h drag reduction at 30 m: {closeReduction:P2}; at 250 m: {distantReduction:P2}");

                leaderBody.position += Vector3.right * 7f;
                Settle(follower);
                Assert.That(follower.WakeStrength, Is.LessThan(.00001));
                Assert.That(follower.dragForce / soloDrag, Is.EqualTo(1f).Within(.0001));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest] public IEnumerator ActualThreeCarTrainCombinesIndependentWakesAndStaleSourcesFadeOut()
        {
            yield return new EnterPlayMode();
            using (var cars = new Cars()) {
                var follower = cars.Add(0); var leader = cars.Add(15); var further = cars.Add(30);
                Settle(follower);
                float expected = AeroWake.Combine(Wake(10), Wake(25));
                Assert.That(follower.WakeStrength, Is.EqualTo(expected).Within(.00001));
                Assert.That(expected, Is.GreaterThan(Wake(10)));
                leader.WakeAvailable = () => false; Settle(follower);
                Assert.That(follower.WakeStrength, Is.EqualTo(Wake(25)).Within(.00001));
                further.WakeAvailable = () => false; Settle(follower);
                Assert.That(follower.WakeStrength, Is.LessThan(.00001));
                leader.WakeAvailable = null; Settle(follower);
                Assert.That(follower.WakeStrength, Is.GreaterThan(.1));
                follower.WakeAvailable = () => false; Settle(follower);
                Assert.That(follower.WakeStrength, Is.LessThan(.00001));
            }
            yield return new ExitPlayMode();
        }

        [UnityTest] public IEnumerator AppliedAeroForcesProduceTheReportedChassisAcceleration()
        {
            yield return new EnterPlayMode();
            bool automatic = Physics.autoSimulation; Physics.autoSimulation = false;
            try {
                using (var cars = new Cars()) {
                    var follower = cars.Add(0); cars.Add(15);
                    var car = follower.vehicle;
                    var body = car.GetComponent<Rigidbody>();
                    // Isolate this existing aero behaviour from tyres, suspension and gravity
                    // so PhysX's chassis impulse can be checked independently of telemetry.
                    foreach (var joint in car.GetComponentsInChildren<Joint>(true)) UnityEngine.Object.DestroyImmediate(joint);
                    foreach (var child in car.GetComponentsInChildren<Rigidbody>(true))
                        if (child != body) UnityEngine.Object.DestroyImmediate(child.gameObject);
                    body.useGravity = false; body.detectCollisions = false; body.drag = 0;
                    body.angularVelocity = Vector3.zero; body.velocity = Vector3.forward * 50;
                    typeof(VehicleBehaviour).GetProperty("vehicle").SetValue(follower, car);
                    follower.OnEnableVehicle();
                    follower.front = new Perrinn424Aerodynamics.AeroSettings { applicationPoint = car.transform };
                    follower.rear = new Perrinn424Aerodynamics.AeroSettings { applicationPoint = car.transform };
                    follower.drag = new Perrinn424Aerodynamics.AeroSettings { applicationPoint = car.transform };
                    Vector3 before = body.velocity;
                    follower.FixedUpdateVehicle();
                    Assert.That(follower.WakeStrength, Is.GreaterThan(0));
                    Vector3 force = -Vector3.up * (follower.downforceFront + follower.downforceRear)
                        - Vector3.forward * follower.dragForce;
                    float step = Time.fixedDeltaTime;
                    Physics.Simulate(step);
                    Assert.That(Vector3.Distance(body.velocity, before + force * step / body.mass), Is.LessThan(.0001f));
                }
            } finally { Physics.autoSimulation = automatic; }
            yield return new ExitPlayMode();
        }

        [Test] public void WakeMathBenchmarkReportsTwoAndThirtyTwoCarBudgets()
        {
            foreach (int cars in new[] { 2, 32 }) {
                float result = 0;
                var watch = Stopwatch.StartNew();
                for (int step = 0; step < 500; step++)
                    for (int follower = 0; follower < cars; follower++)
                        for (int leader = 0; leader < cars; leader++)
                            if (leader != follower) result = AeroWake.Combine(result,
                                AeroWake.Strength(Vector3.back * follower * 10, Vector3.forward, Vector3.forward * 50,
                                    Vector3.back * leader * 10, Quaternion.identity, Vector3.forward * 50));
                watch.Stop();
                TestContext.WriteLine(cars + " cars, 500 steps: " + watch.Elapsed.TotalMilliseconds.ToString("F2") + " ms (geometry/combine only)");
                Assert.That(result, Is.InRange(0f, 1f));
            }
        }
    }
}
