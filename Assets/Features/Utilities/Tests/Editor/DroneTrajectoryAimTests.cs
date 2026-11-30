using System.Collections.Generic;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEngine;

public class DroneTrajectoryAimTests
{
    [TestCase(40f)] [TestCase(-40f)]
    public void TinySteeringChangesDoNotShortenThePredictedLookDistance(float distance)
    {
        Vector3 previous = default;
        for (int i = 0; i <= 40; i++)
        {
            var trajectory = new DroneTrajectoryAim();
            trajectory.Reset(Vector3.zero, Vector3.forward);
            var velocity = Quaternion.Euler(0f, i * .002f, 0f) * Vector3.forward * 60f;
            trajectory.Observe(Vector3.zero, velocity, .1f);
            var point = trajectory.Point(distance, default);
            Assert.That(point.magnitude, Is.InRange(39.99f, 40.01f));
            if (i > 0) Assert.That(Vector3.Distance(point, previous), Is.LessThan(.01f));
            previous = point;
        }
    }

    [Test]
    public void LoadedReferenceLooksForwardAndBackAlongTheRecordedCurve()
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try
        {
            lap.frequency = 1f; lap.lapTime = 9f; lap.samples = new List<Sample>();
            for (int i = 0; i < 10; i++)
                lap.samples.Add(new Sample { position = new Vector3(i * i * .2f, 0f, i * 10f), speed = 10f });
            var reference = new DroneReferenceSample { Lap = lap, Time = 2f, Speed = 10f, Position = lap[2].position };
            var target = lap[2].position + Vector3.up;
            Assert.That(DroneTrajectoryAim.TryReference(target, 20f, reference, out var ahead), Is.True);
            Assert.That(Vector3.Distance(ahead, lap[4].position + Vector3.up), Is.LessThan(.001f));
            Assert.That(DroneTrajectoryAim.TryReference(target, -10f, reference, out var behind), Is.True);
            Assert.That(Vector3.Distance(behind, lap[1].position + Vector3.up), Is.LessThan(.001f));
            Assert.That(DroneTrajectoryAim.TryReference(target, -40f, reference, out var start), Is.True);
            Assert.That(Vector3.Distance(start, lap[0].position + Vector3.up), Is.LessThan(.001f), "Open routes clamp at their start");
        }
        finally { Object.DestroyImmediate(lap); }
    }

    [Test]
    public void MeasuredReferenceTimesAndInvalidContextsAreHandledWithoutSearchingTheLap()
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try
        {
            lap.lapTime = 4f; lap.frequency = 1f;
            lap.sampleTimes = new List<float> { 0f, .3f, 1f, 2f, 4f };
            lap.samples = new List<Sample>();
            foreach (float time in lap.sampleTimes) lap.samples.Add(new Sample { position = Vector3.forward * time * 10f });
            var reference = new DroneReferenceSample { Lap = lap, Time = 1f, Speed = 10f, Position = lap[2].position };
            Assert.That(DroneTrajectoryAim.TryReference(lap[2].position, 10f, reference, out var ahead), Is.True);
            Assert.That(ahead.z, Is.EqualTo(20f).Within(.001f));
            Assert.That(DroneTrajectoryAim.TryReference(Vector3.right * 100f, 10f, reference, out _), Is.False);
            reference.Speed = float.NaN;
            Assert.That(DroneTrajectoryAim.TryReference(lap[2].position, 10f, reference, out _), Is.False);
        }
        finally { Object.DestroyImmediate(lap); }
    }

    [Test]
    public void NoReferenceUsesActualRecentHistoryBehindAndAPredictionAhead()
    {
        var trajectory = new DroneTrajectoryAim();
        trajectory.Reset(Vector3.zero, Vector3.forward);
        var previous = Vector3.zero;
        for (int i = 1; i <= 50; i++)
        {
            var position = new Vector3(i * i * .01f, 0f, i);
            trajectory.Observe(position, (position - previous) / .1f, .1f);
            previous = position;
        }
        var behind = trajectory.Point(-10f, default);
        var ahead = trajectory.Point(10f, default);
        Assert.That(behind.z, Is.LessThan(previous.z - 5f));
        Assert.That(behind.x, Is.LessThan(previous.x));
        Assert.That(ahead.z, Is.GreaterThan(previous.z));
        Assert.That(ahead.x, Is.GreaterThan(previous.x));
        trajectory.Reset(Vector3.one * 1000f, Vector3.forward);
        Assert.That(Vector3.Distance(trajectory.Point(-10f, default), Vector3.one * 1000f), Is.LessThan(11f), "Reset discards the old car's history");
    }
}
