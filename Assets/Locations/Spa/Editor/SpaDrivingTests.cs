using System.Collections;
using System.Linq;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

public sealed class SpaDrivingTests
{
    [UnityTearDown] public IEnumerator LeavePlayMode() { if (EditorApplication.isPlaying) yield return new ExitPlayMode(); }

    [Test] public void TimingPlanesSpawnAndAllTenGridPlacesFollowTheAuthoredRoad()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var timer = Object.FindObjectOfType<LapTimer>();
        var layout = JsonUtility.FromJson<SpaTimingAuthoring.Layout>(System.IO.File.ReadAllText(SetupSpaScene.Root + "circuit-layout.json"));
        Assert.That(layout.gates.Select(g => g.chainage), Is.EqualTo(new[] { 0f, 2254f, 5074f }));
        var road = GameObject.Find("Spa Physics").GetComponentsInChildren<MeshCollider>().Where(c => c.name.StartsWith("1ROAD_")).ToArray();
        Physics.SyncTransforms();
        foreach (var gate in layout.gates) {
            var mark = timer.GetComponentsInChildren<LapSectorMark>().Single(m => m.sector == gate.sector);
            var box = mark.GetComponent<BoxCollider>();
            var plane = mark.transform.TransformPoint(box.center - Vector3.forward * box.size.z * .5f);
            Assert.That(Mathf.Abs(Vector3.Dot(plane - gate.position, gate.forward)), Is.LessThan(.01f));
            Assert.That(Vector3.Dot(mark.transform.forward, gate.forward), Is.GreaterThan(.999f));
            Assert.That(IsRoad(gate.position, road), Is.True, gate.name);
        }
        Assert.That(Vector3.Distance(car.transform.position, layout.spawn.position), Is.LessThan(.15f));
        Assert.That(Vector3.Distance(car.transform.position, layout.gates[0].position), Is.GreaterThan(400), "Normal staging is before the final chicane, separate from the start grid.");
        var positions = new Vector3[10];
        for (int rank = 1; rank <= 10; rank++) {
            Assert.That(Drive424RaceGrid.TryPose(car, rank, out var position, out var rotation), Is.True, "Grid place " + rank);
            positions[rank - 1] = position;
            foreach (float side in new[] { -1.05f, 1.05f }) foreach (float end in new[] { -2.8f, 2.8f })
                Assert.That(IsRoad(position + rotation * new Vector3(side, 0, end), road), Is.True, "Full car footprint at grid place " + rank);
            for (int other = 0; other < rank - 1; other++) Assert.That(Vector3.Distance(position, positions[other]), Is.GreaterThan(13.9f));
        }
        Assert.That(Drive424RaceGrid.TryPose(car, 11, out _, out _), Is.False);
    }

    static bool IsRoad(Vector3 point, MeshCollider[] road) => road.Any(c => c.Raycast(new Ray(point + Vector3.up * 3, Vector3.down), out _, 6));

    [UnityTest, Timeout(60000)] public IEnumerator SharedTrackLimitsDetectTheEdgeAndServePenaltyAfterReturning()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        DisableHardware();
        yield return new EnterPlayMode();
        yield return ExerciseTrackLimits();
        yield return new ExitPlayMode();
    }

    static IEnumerator ExerciseTrackLimits()
    {
        AudioListener.volume = 0;
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>(); body.constraints = RigidbodyConstraints.FreezeAll;
        var penalty = car.GetComponent<Perrinn424CollisionPenalty>(); penalty.bodyCollider.enabled = false;
        var serialized = new SerializedObject(penalty);
        var root = (Transform)serialized.FindProperty("trackLimitsSurface").objectReferenceValue;
        var probes = new[] { (Transform)serialized.FindProperty("leftTrackProbe").objectReferenceValue, (Transform)serialized.FindProperty("rightTrackProbe").objectReferenceValue };
        var roads = root.GetComponentsInChildren<MeshCollider>().Where(c => c.name.StartsWith("1ROAD_")).ToArray();
        var initial = car.transform.position; var rotation = car.transform.rotation; var across = rotation * Vector3.right;
        Vector3? inside = null, edge = null, outside = null;
        for (int i = 0; i <= 200 && outside == null; i++) {
            var point = initial + across * (i * .1f); car.transform.SetPositionAndRotation(point, rotation); Physics.SyncTransforms();
            int hits = probes.Count(p => roads.Any(c => c.Raycast(new Ray(p.position + Vector3.up * 1.5f, Vector3.down), out _, 4)));
            if (hits == 2) inside = point;
            if (hits == 1 && inside.HasValue) edge = point;
            if (hits == 0 && edge.HasValue) outside = point;
        }
        Assert.That(outside.HasValue, Is.True, "The spawn cross-section must expose a legal road edge.");
        void Place(Vector3 point) { body.position = point; body.rotation = rotation; car.transform.SetPositionAndRotation(point, rotation); Physics.SyncTransforms(); }
        IEnumerator Wait(float seconds) { double until = Time.fixedTimeAsDouble + seconds; while (Time.fixedTimeAsDouble < until) yield return null; }
        Place(inside.Value); yield return Wait(.06f); Assert.That(penalty.TorqueFraction, Is.EqualTo(1));
        Place(edge.Value - across * .3f); yield return Wait(.06f); Assert.That(penalty.TorqueFraction, Is.EqualTo(1), "One front probe on legal road is sufficient.");
        Place(outside.Value + across * .3f); yield return Wait(.25f);
        Assert.That(penalty.TorqueFraction, Is.LessThan(1)); Assert.That(penalty.PenaltyLabel, Is.EqualTo("TRACK LIMITS"));
        yield return Wait(.25f); Assert.That(penalty.RemainingSeconds, Is.GreaterThanOrEqualTo(Perrinn424CollisionPenalty.MinimumTrackPenaltySeconds));
        Place(inside.Value); yield return Wait(2.8f); Assert.That(penalty.TorqueFraction, Is.EqualTo(1));
        Place(outside.Value + across * .3f); yield return Wait(.06f); Assert.That(penalty.TorqueFraction, Is.LessThan(1), "Returning must re-arm detection.");
    }

    [UnityTest, Timeout(60000)] public IEnumerator SharedTimerRequiresOrderedSectorsBeforeCompletingTheLap()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath); DisableHardware(); yield return new EnterPlayMode();
        yield return null;
        ExerciseTimer();
        yield return new ExitPlayMode();
    }

    static void ExerciseTimer()
    {
        var car = Object.FindObjectOfType<Perrinn424CarController>(); var timer = Object.FindObjectOfType<LapTimer>();
        car.GetComponent<Rigidbody>().constraints = RigidbodyConstraints.FreezeAll;
        int laps = 0; float[] splits = null;
        timer.onLap += (seconds, valid, sectors, sectorValid) => { laps++; splits = sectors.ToArray(); };
        timer.OnTimerHit(car, 0, 10, 0); timer.OnTimerHit(car, 0, 100, 0);
        Assert.That(laps, Is.Zero, "Repeated control-line hits cannot complete a lap.");
        timer.OnTimerHit(car, 1, 145, 0); timer.OnTimerHit(car, 2, 195, 0); timer.OnTimerHit(car, 0, 230, 0);
        Assert.That(laps, Is.EqualTo(1)); Assert.That(splits, Is.EqualTo(new[] { 45f, 50f, 35f }));
    }

    static void DisableHardware()
    {
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true)) {
            if (!b) continue; string name = b.GetType().Name;
            if (name == "MotionSystemsPlatform" || name.Contains("Streaming") || name.Contains("TelemetryLapWriter") || name.Contains("Dynisma") || name.Contains("LiveLink")) b.enabled = false;
        }
    }
}
