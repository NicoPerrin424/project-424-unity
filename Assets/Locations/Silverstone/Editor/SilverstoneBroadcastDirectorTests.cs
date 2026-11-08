using System;
using System.Collections.Generic;
using Cinemachine;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEngine;
using Object = UnityEngine.Object;

public class SilverstoneBroadcastDirectorTests
{
    [Test]
    public void AShotStaysForFourSimulationSecondsBeforeAnOrdinaryBoundaryCut()
    {
        using (var fixture = Fixture.Circle())
        {
            fixture.director.Evaluate(Point(.095f), 0);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(0));
            fixture.director.Evaluate(Point(.105f), 1);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(0), "Crossing a boundary must not cause an early cut.");
            fixture.director.Evaluate(Point(.105f), 3.9f);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(0));
            fixture.director.Evaluate(Point(.105f), 4.2f);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(1));
            Assert.That(fixture.director.CutCount, Is.EqualTo(1));
        }
    }

    [TestCase(.095f, .1f, 0, 1, 1)]
    [TestCase(.105f, .1f, 1, 0, -1)]
    [TestCase(.995f, 0f, 9, 0, 1)]
    [TestCase(.005f, 0f, 0, 9, -1)]
    public void BoundaryMarginPreventsFlickerInEitherDirectionAndAcrossTheLapLine(
        float initialProgress, float boundary, int initialShot, int nextShot, int direction)
    {
        using (var fixture = Fixture.Circle())
        {
            fixture.director.Evaluate(Point(initialProgress), 0);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(initialShot));
            float fourMetres = 4 / fixture.director.TrackLength;
            float twelveMetres = 12 / fixture.director.TrackLength;
            fixture.director.Evaluate(Point(boundary + direction * fourMetres), 4.2f);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(initialShot), "Remain with this shot inside the eight-metre margin.");
            fixture.director.Evaluate(Point(boundary + direction * twelveMetres), 4.4f);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(nextShot), "Pass the boundary margin before switching.");
            Assert.That(fixture.director.LastEvaluationRelocated, Is.False, "Normal movement through the boundary is not a teleport.");
        }
    }

    [Test]
    public void APositionTeleportReacquiresImmediatelyEvenDuringTheShotHold()
    {
        using (var fixture = Fixture.Circle())
        {
            fixture.director.Evaluate(Point(.15f), 10);
            fixture.director.Evaluate(Point(.55f), 10.2f);
            Assert.That(fixture.director.LastEvaluationRelocated, Is.True);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(5));
            Assert.That(fixture.director.LastCutTime, Is.EqualTo(10.2f).Within(.001f));
            Assert.That(fixture.director.LastSearchComparisons, Is.LessThanOrEqualTo(800));
        }
    }

    [Test]
    public void RewindingSimulationTimeReacquiresWithoutAnyPositionTeleport()
    {
        using (var fixture = Fixture.Circle())
        {
            fixture.director.Evaluate(Point(.095f), 10);
            fixture.director.Evaluate(Point(.105f), 11);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(0));
            fixture.director.Evaluate(Point(.105f), 1);
            Assert.That(fixture.director.LastEvaluationRelocated, Is.True);
            Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(1));
            Assert.That(fixture.director.LastCutTime, Is.EqualTo(1));
        }
    }

    [Test]
    public void OffTrackNearestBranchJitterCannotBypassTheShotHold()
    {
        using (var fixture = Fixture.Rectangle())
        {
            // These parallel straights are 120 m apart, but distant along the lap.
            // Small off-track movements switch the globally nearest branch.
            fixture.director.Evaluate(new Vector3(1000, 0, 59), 0);
            int initialShot = fixture.director.ActiveShotIndex;
            foreach (float time in new[] { 1.2f, 2.4f, 3.6f })
            {
                float z = time == 2.4f ? 59 : 61;
                fixture.director.Evaluate(new Vector3(1000, 0, z), time);
                Assert.That(fixture.director.LastEvaluationRelocated, Is.False, "The target remains off-track and moved only two metres.");
                Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(initialShot));
                Assert.That(fixture.director.CutCount, Is.Zero);
                Assert.That(fixture.director.LastSearchComparisons, Is.LessThanOrEqualTo(800));
            }
            fixture.director.Evaluate(new Vector3(1000, 0, 61), 4.8f);
            Assert.That(fixture.director.ActiveShotIndex, Is.Not.EqualTo(initialShot), "The recovered branch may be selected after the hold.");
            Assert.That(fixture.director.CutCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void MaximumReferenceSizeKeepsAllSearchesWithinBudgetAndRateLimitsGlobalFallback()
    {
        using (var fixture = Fixture.Circle(10000))
        {
            fixture.director.Evaluate(Point(0), 0);
            Assert.That(fixture.director.LastSearchComparisons, Is.InRange(1, 800));
            fixture.director.Evaluate(Point(.0001f), .2f);
            Assert.That(fixture.director.LastSearchComparisons, Is.InRange(1, 800));
            var offTrack = new Vector3(1060, 0, 0);
            fixture.director.Evaluate(offTrack, 1.5f);
            int globalWork = fixture.director.LastSearchComparisons;
            Assert.That(globalWork, Is.InRange(1, 800));
            fixture.director.Evaluate(offTrack, 1.7f);
            Assert.That(fixture.director.LastSearchComparisons, Is.LessThan(globalWork), "A stationary off-track car must not trigger global fallback every evaluation.");
        }
    }

    [TestCase(99)]
    [TestCase(10001)]
    public void UnsupportedReferenceSizesFailBeforeTracking(int count)
    {
        using (var fixture = Fixture.Circle(count))
            Assert.Throws<InvalidOperationException>(() => fixture.director.Evaluate(Point(0), 0));
    }

    [Test]
    public void ResetAndDisableReleaseTrackingStateAndReferenceCachesStayCircuitLocal()
    {
        using (var first = Fixture.Circle())
        using (var second = Fixture.Circle(1000, 2000))
        {
            first.director.Evaluate(Point(.15f), 0);
            first.director.Evaluate(Point(.55f), .2f);
            Assert.That(first.director.CutCount, Is.EqualTo(1));
            first.director.ResetTracking();
            Assert.That(first.director.ActiveShotIndex, Is.EqualTo(-1));
            Assert.That(first.director.CutCount, Is.Zero);
            first.director.Evaluate(Point(.75f), .25f);
            Assert.That(first.director.ActiveShotIndex, Is.EqualTo(7));
            second.director.Evaluate(Point(.25f, 2000), 0);
            Assert.That(second.director.TrackLength, Is.EqualTo(first.director.TrackLength * 2).Within(.1f), "One director must not reuse another circuit's reference cache.");
            first.director.reference = second.lap;
            first.director.Evaluate(Point(.25f, 2000), .5f);
            Assert.That(first.director.TrackLength, Is.EqualTo(second.director.TrackLength).Within(.1f));
            first.director.enabled = false;
            typeof(SilverstoneBroadcastDirector).GetMethod("OnDisable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(first.director, null);
            Assert.That(first.director.ActiveShotIndex, Is.EqualTo(-1));
            foreach (var camera in first.cameras) Assert.That(camera.Priority, Is.Zero);
            first.director.enabled = true;
            typeof(SilverstoneBroadcastDirector).GetMethod("OnEnable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(first.director, null);
            first.director.Evaluate(Point(.35f, 2000), .75f);
            Assert.That(first.director.ActiveShotIndex, Is.EqualTo(3));
            Assert.That(second.director.ActiveShotIndex, Is.EqualTo(2), "Another director's state must be unaffected.");
        }
    }

    [Test]
    public void ARealClearShotManagerUsesTheDirectorsSelectedChildAcrossCuts()
    {
        using (var fixture = Fixture.Circle())
        {
            Assert.That(fixture.manager.ChildCameras.Length, Is.EqualTo(10));
            fixture.director.Evaluate(Point(.05f), 0);
            UpdateCameras(fixture);
            Assert.That(fixture.manager.LiveChild, Is.SameAs(fixture.cameras[0]));
            fixture.director.Evaluate(Point(.35f), 5, true);
            UpdateCameras(fixture);
            Assert.That(fixture.manager.LiveChild, Is.SameAs(fixture.cameras[3]));
        }
    }

    [Test]
    public void AllEighteenMapShotsCanDriveTheClearShotOutput()
    {
        using (var fixture = Fixture.Circle(shotCount: 18))
        {
            for (int i = 0; i < 18; i++)
            {
                fixture.director.Evaluate(Point((i + .5f) / 18), i * 5, true);
                UpdateCameras(fixture);
                Assert.That(fixture.director.ActiveShotIndex, Is.EqualTo(i));
                Assert.That(fixture.manager.LiveChild, Is.SameAs(fixture.cameras[i]));
            }
        }
    }

    static void UpdateCameras(Fixture fixture)
    {
        foreach (var camera in fixture.cameras)
            if (camera.isActiveAndEnabled) camera.InternalUpdateCameraState(Vector3.up, -1);
        fixture.manager.InternalUpdateCameraState(Vector3.up, -1);
    }

    static Vector3 Point(float progress, float radius = 1000)
    {
        float angle = progress * 2 * Mathf.PI;
        return new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
    }

    sealed class Fixture : IDisposable
    {
        public readonly GameObject owner;
        public readonly RecordedLap lap;
        public readonly SilverstoneBroadcastDirector director;
        public readonly CinemachineClearShot manager;
        public readonly CinemachineVirtualCamera[] cameras;

        Fixture(List<Vector3> points, int shotCount = 10)
        {
            cameras = new CinemachineVirtualCamera[shotCount];
            owner = new GameObject("Owned broadcast test rig");
            manager = owner.AddComponent<CinemachineClearShot>();
            manager.m_MinDuration = 0; manager.m_ActivateAfter = 0; manager.m_RandomizeChoice = false;
            manager.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0);
            director = owner.AddComponent<SilverstoneBroadcastDirector>();
            lap = ScriptableObject.CreateInstance<RecordedLap>();
            lap.samples = new List<Sample>(points.Count);
            foreach (var point in points) lap.samples.Add(new Sample { position = point, rotation = Quaternion.identity });
            director.reference = lap;
            director.shots = new SilverstoneBroadcastDirector.Shot[shotCount];
            for (int i = 0; i < cameras.Length; i++)
            {
                var camera = new GameObject("Owned shot " + i); camera.transform.SetParent(owner.transform, false);
                camera.transform.position = new Vector3(i * 10, 5, -20);
                cameras[i] = camera.AddComponent<CinemachineVirtualCamera>();
                director.shots[i] = new SilverstoneBroadcastDirector.Shot { title = "Shot " + i, startProgress = i / (float)shotCount, camera = cameras[i] };
            }
            manager.OnTransformChildrenChanged();
        }

        public static Fixture Circle(int count = 1000, float radius = 1000, int shotCount = 10)
        {
            var points = new List<Vector3>(count);
            for (int i = 0; i < count; i++) points.Add(Point(i / (float)count, radius));
            return new Fixture(points, shotCount);
        }

        public static Fixture Rectangle()
        {
            var points = new List<Vector3>(1024);
            Segment(points, new Vector3(0, 0, 0), new Vector3(2000, 0, 0), 496);
            Segment(points, new Vector3(2000, 0, 0), new Vector3(2000, 0, 120), 16);
            Segment(points, new Vector3(2000, 0, 120), new Vector3(0, 0, 120), 496);
            Segment(points, new Vector3(0, 0, 120), new Vector3(0, 0, 0), 16);
            return new Fixture(points);
        }

        static void Segment(List<Vector3> points, Vector3 first, Vector3 last, int count)
        {
            for (int i = 0; i < count; i++) points.Add(Vector3.Lerp(first, last, i / (float)count));
        }

        public void Dispose()
        {
            Object.DestroyImmediate(owner);
            Object.DestroyImmediate(lap);
        }
    }
}
