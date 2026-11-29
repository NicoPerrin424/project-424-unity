using System.Linq;
using Cinemachine;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class SpaTvCameraTests
{
    static SilverstoneBroadcastDirector Open()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        return Object.FindObjectOfType<SilverstoneBroadcastDirector>();
    }

    [Test] public void SavedRigHasEighteenBoundCamerasAndLeavesDrivingReferencesEmpty()
    {
        var director = Open(); var controller = Object.FindObjectOfType<CameraController>();
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        Assert.That(director, Is.Not.Null);
        Assert.That(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(director), Is.EqualTo(SpaTvCameraTools.PrefabPath));
        Assert.That(director.shots.Length, Is.EqualTo(18));
        Assert.That(director.target, Is.SameAs(car.transform.Find("CoM") ?? car.transform));
        Assert.That(director.output, Is.SameAs(controller.tvCameraSystem.GetComponent<CinemachineBrain>()));
        Assert.That(director.transform.IsChildOf(controller.tvCameraSystem), Is.False, "The moving output must not move fixed cameras.");
        Assert.That(car.GetComponentInChildren<Autopilot>(true).HasReference, Is.False);
        Assert.That(director.reference.lapTime, Is.Zero, "This is a TV position path, never a performance recording.");
        Assert.That(director.reference.samples.All(s => s.speed == 0 && s.throttle == 0 && s.brake == 0), Is.True);
        Assert.That(GameObject.Find("Spa preview TV camera"), Is.Null);
        foreach (var shot in director.shots)
        {
            Assert.That(shot.camera.LookAt, Is.SameAs(director.target));
            Assert.That(shot.camera.Follow, Is.Null);
            Assert.That(shot.camera.m_Lens.FieldOfView, Is.EqualTo(18));
            Assert.That(shot.camera.GetCinemachineComponent<CinemachineHardLookAt>(), Is.Not.Null);
        }
    }

    [Test] public void EverySectorSelectsItsAuthoredCameraAndFullLapKeepsBoundedStableCuts()
    {
        var director = Open(); var points = director.reference.samples.Select(s => s.position).ToArray();
        var manager = director.GetComponent<CinemachineClearShot>();
        director.Evaluate(points[0], 0, true); float length = director.TrackLength;
        for (int i = 0; i < director.shots.Length; i++)
        {
            float end = i + 1 < director.shots.Length ? SpaTvCameraTools.Starts[i + 1] : length;
            director.Evaluate(SpaTvCameraTools.At(points, (SpaTvCameraTools.Starts[i] + end) * .5f, length), i * 5, true);
            foreach (var shot in director.shots) shot.camera.InternalUpdateCameraState(Vector3.up, -1);
            manager.InternalUpdateCameraState(Vector3.up, -1);
            Assert.That(director.ActiveShotIndex, Is.EqualTo(i));
            Assert.That(manager.LiveChild, Is.SameAs(director.shots[i].camera));
            Assert.That(director.LastSearchComparisons, Is.LessThanOrEqualTo(800));
        }
        director.ResetTracking(); var visited = new System.Collections.Generic.HashSet<int>();
        float previousCut = -100; int previous = -1;
        // Two continuous 50 m/s diagnostic laps, including the control-line wrap.
        for (int n = 0; n < points.Length * 2; n++)
        {
            float time = n * .1f;
            director.Evaluate(points[n % points.Length], time);
            visited.Add(director.ActiveShotIndex);
            Assert.That(director.LastSearchComparisons, Is.LessThanOrEqualTo(800));
            if (previous >= 0 && previous != director.ActiveShotIndex)
            {
                Assert.That(time - previousCut, Is.GreaterThanOrEqualTo(3.99f)); previousCut = time;
            }
            else if (previous < 0) previousCut = time;
            previous = director.ActiveShotIndex;
        }
        Assert.That(visited.Count, Is.EqualTo(18));
        Assert.That(director.CutCount, Is.InRange(35, 36));
    }

    [UnityEngine.TestTools.UnityTest, Timeout(60000)]
    public System.Collections.IEnumerator DesktopTvModeUsesTheSavedRigAndRestoresTheCockpit()
    {
        var director = Open();
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (!b) continue;
            string name = b.GetType().Name;
            if (name == "MotionSystemsPlatform" || name.Contains("Streaming") || name.Contains("TelemetryLapWriter") || name.Contains("Dynisma") || name.Contains("LiveLink")) b.enabled = false;
        }
        yield return new UnityEngine.TestTools.EnterPlayMode();
        AudioListener.volume = 0;
        var controller = Object.FindObjectOfType<CameraController>();
        director = Object.FindObjectOfType<SilverstoneBroadcastDirector>();
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        car.GetComponent<Rigidbody>().constraints = RigidbodyConstraints.FreezeAll;
        var positions = director.shots.Select(s => s.camera.transform.position).ToArray();
        controller.SetMode(CameraController.Mode.Tv);
        for (int i = 0; i < 5; i++) yield return null;
        Assert.That(director.output.enabled, Is.True);
        Assert.That(director.ActiveShotIndex, Is.EqualTo(16), "The staging position is on the Bus Stop approach.");
        Assert.That(director.output.ActiveVirtualCamera, Is.SameAs(director.GetComponent<CinemachineClearShot>()));
        controller.SetMode(CameraController.Mode.Driver);
        yield return null;
        Assert.That(director.output.enabled, Is.False);
        controller.SetMode(CameraController.Mode.Tv);
        yield return null;
        Assert.That(director.shots.Select(s => s.camera.transform.position), Is.EqualTo(positions));
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }

    [UnityEngine.TestTools.UnityTearDown]
    public System.Collections.IEnumerator ExitPlayModeAfterFailure()
    {
        if (EditorApplication.isPlaying) yield return new UnityEngine.TestTools.ExitPlayMode();
    }

    [Test] public void CamerasHaveLocalGroundClearanceAndRemainFixedWhenOutputMoves()
    {
        var director = Open(); var controller = Object.FindObjectOfType<CameraController>();
        var root = GameObject.Find("Spa Physics").transform;
        var probes = SpaTvCameraTools.AddVisibilityProbes();
        try
        {
            Physics.SyncTransforms();
            foreach (var shot in director.shots)
            {
                var camera = shot.camera.transform; var initial = camera.position;
                var ground = Physics.RaycastAll(initial, Vector3.down, 30, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .Where(SpaTvCameraTools.IsGround).OrderBy(h => h.distance).ToArray();
                Assert.That(ground.Length, Is.GreaterThan(0), shot.title);
                Assert.That(ground[0].distance, Is.InRange(3.99f, 20.01f), shot.title);
                Assert.That(ground[0].collider.name.StartsWith("1ROAD_"), Is.False, shot.title);
                controller.tvCameraSystem.position += new Vector3(100, 25, -50);
                Assert.That(camera.position, Is.EqualTo(initial), shot.title);
            }
        }
        finally { foreach (var probe in probes) Object.DestroyImmediate(probe); }
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
    }
}
