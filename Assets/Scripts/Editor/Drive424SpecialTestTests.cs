using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

public class Drive424SpecialTestTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Assembly Runtime = typeof(Perrinn424CarController).Assembly;

    [TestCase("finish")]
    [TestCase("cancel")]
    [TestCase("restart")]
    [TestCase("incomplete run")]
    [TestCase("dispose")]
    public void GripRunScalesEverySurfaceAndRestoresItsOwnBaseline(string exit)
    {
        var owner = new GameObject("Special test");
        owner.SetActive(false);
        try
        {
            var car = owner.AddComponent<Perrinn424CarController>();
            var timer = owner.AddComponent<LapTimer>();
            var manager = owner.AddComponent<VPGroundMaterialManager>();
            var asphalt = new GroundMaterial { grip = 1f };
            var kerb = new GroundMaterial { grip = .95f };
            var grass = new GroundMaterial { grip = .8f, drag = .1f };
            manager.fallback = new GroundMaterial { grip = .9f };
            manager.groundMaterials = new[] { asphalt, kerb, grass, asphalt };

            var grip = Create("Drive424TrackGrip", manager);
            var kind = Enum.Parse(Runtime.GetType("Perrinn424.Drive424TestKind"), "TrackGrip");
            var plan = Create("Drive424TestPlan", kind);
            Call(plan, "Set", 1, 1);
            Call(plan, "Set", 2, 8);
            Call(plan, "Remove", 3);

            using (var test = (IDisposable)Create("Drive424SpecialTest", car, timer, plan, false, grip))
            {
                void Cross(bool completedLap) => Call(test, "Crossed", car, completedLap);
                void AssertGrip(float multiplier)
                {
                    Assert.That(asphalt.grip, Is.EqualTo(multiplier).Within(1e-6));
                    Assert.That(kerb.grip, Is.EqualTo(.95f * multiplier).Within(1e-6));
                    Assert.That(grass.grip, Is.EqualTo(.8f * multiplier).Within(1e-6));
                    Assert.That(manager.fallback.grip, Is.EqualTo(.9f * multiplier).Within(1e-6));
                    Assert.That(grass.drag, Is.EqualTo(.1f));
                }

                AssertGrip(1f);
                Cross(false);
                AssertGrip(1f);
                Cross(true);
                AssertGrip(.975f);
                Assert.That(test.GetType().GetField("log", Instance).GetValue(test), Is.Null);
                Cross(true);
                AssertGrip(.8f);

                switch (exit)
                {
                    case "finish": Cross(true); break;
                    case "cancel": Call(test, "Stop", "Test cancelled"); break;
                    case "restart": Cross(false); break;
                    case "incomplete run": Call(test, "FinishedPointToPointRun", car, false); break;
                    case "dispose": test.Dispose(); break;
                }
                AssertGrip(1f);
                Assert.That(test.GetType().GetProperty("Active", Instance).GetValue(test), Is.False);
            }
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SteeringLoggingIsSelectedIndependentlyOfTheLapPlan(bool logging)
    {
        var owner = new GameObject("Special test");
        owner.SetActive(false);
        try
        {
            var car = owner.AddComponent<Perrinn424CarController>();
            var timer = owner.AddComponent<LapTimer>();
            var kind = Enum.Parse(Runtime.GetType("Perrinn424.Drive424TestKind"), "Steering");
            var plan = Create("Drive424TestPlan", kind);
            Call(plan, "Set", 0, 4);
            using (var test = (IDisposable)Create("Drive424SpecialTest", car, timer, plan, logging, null))
            {
                Assert.That(test.GetType().GetField("log", Instance).GetValue(test), Is.Null);
                Call(test, "Crossed", car, false);
                Assert.That(test.GetType().GetProperty("Model", Instance).GetValue(test).ToString(),
                    Is.EqualTo("DirectRack16"));
                Assert.That(test.GetType().GetField("log", Instance).GetValue(test) != null, Is.EqualTo(logging));
            }
        }
        finally { Object.DestroyImmediate(owner); }
    }

    static object Create(string name, params object[] arguments) =>
        Activator.CreateInstance(Runtime.GetType("Perrinn424." + name), Instance, null, arguments, null);

    static void Call(object instance, string method, params object[] arguments) =>
        instance.GetType().GetMethod(method, Instance).Invoke(instance, arguments);
}
