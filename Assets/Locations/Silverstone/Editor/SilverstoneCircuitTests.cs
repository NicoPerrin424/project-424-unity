using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cinemachine;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using Perrinn424.TrackMapSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

public class SilverstoneCircuitTests
{
    const string ScenePath = "Assets/Scenes/424 Silverstone Scene.unity";
    const string MapPath = "Assets/Features/Track Map/Scripts/Runtime/Silverstone TrackMap.asset";

    [Test]
    public void MapsPreserveNordschleifeAndSilverstoneCalibration()
    {
        var go = new GameObject("Map test", typeof(RectTransform));
        try
        {
            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(400, 600);
            rect.pivot = new Vector2(.5f, .5f);
            var nord = AssetDatabase.LoadAssetAtPath<TrackMapData>(
                "Assets/Features/Track Map/Scripts/Runtime/Nordschleife TrackMap.asset");
            var map = nord.CreateTrackMap();
            map.CalculateTRS(rect);
            Assert.That(Vector3.Distance(map.FromWorldPositionToLocalRectTransformPosition(Vector3.zero),
                new Vector3((.434f - .5f) * 400, (.434f - .5f) * 600, 0)), Is.LessThan(.001f));
            map = AssetDatabase.LoadAssetAtPath<TrackMapData>(MapPath).CreateTrackMap();
            map.CalculateTRS(rect);
            Assert.That(Vector3.Distance(map.FromWorldPositionToLocalRectTransformPosition(Vector3.zero),
                new Vector3((.6956f - .5f) * 400, (.612f - .5f) * 600, 0)), Is.LessThan(.001f));
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Test]
    public void SavedSceneUsesMasterCarAndSilverstoneBindings()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath);
        foreach (var root in scene.GetRootGameObjects())
        foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject),
                Is.Zero, transform.name);
        var car = Object.FindObjectOfType<VehicleBase>();
        Assert.That(car.name, Is.EqualTo("PERRINN 424 Silverstone"));
        Assert.That(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(car),
            Is.EqualTo("Assets/424 Setups/PERRINN 424 Nordschleife.prefab"));
        Assert.That(car.GetComponent<Rigidbody>().mass, Is.EqualTo(740));
        var benchmark = car.GetComponentInChildren<Perrinn424.PerformanceBenchmarkSystem.PerformanceBenchmarkController>(true);
        Assert.That(new SerializedObject(benchmark).FindProperty("porsche919Data").objectReferenceValue, Is.Not.Null,
            "Preserve the branch's benchmark data used by existing telemetry channels.");
        Assert.That(car.GetComponentInChildren<Perrinn424CadHatch>(true), Is.Not.Null);
        Assert.That(car.GetComponentInChildren<OnboardHudDisplay>(true), Is.Not.Null);
        var eye = car.GetComponentsInChildren<Transform>(true).Single(transform => transform.name == "First Person View");
        Assert.That(Vector3.Distance(Perrinn424CadDriverPose.CarPosition(car.transform, eye),
            Perrinn424CadDriverPose.NewEye), Is.LessThan(.00001f));
        var aero = car.GetComponentInChildren<Perrinn424Aerodynamics>(true);
        Assert.That(aero.noDRSSegment.Length, Is.EqualTo(2));
        Assert.That(aero.noDRSSegment[0].segmentStart, Is.EqualTo(450));
        Assert.That(aero.noDRSSegment[1].segmentEnd, Is.EqualTo(4000));
        Assert.That(new SerializedObject(car.GetComponentInChildren<Perrinn424SpeedLimiter>(true))
            .FindProperty("speedLimiterSegments").arraySize, Is.Zero);
        Assert.That(car.GetComponentInChildren<Perrinn424RegenPower>(true).regenPowerSegments.Length, Is.Zero);
        Assert.That(GameObject.Find("Nordschleife Physics"), Is.Null);
        var timer = Object.FindObjectOfType<LapTimer>();
        Assert.That(timer.sectors, Is.EqualTo(3));
        var autopilot = car.GetComponentInChildren<Autopilot>(true);
        Assert.That(autopilot.recordedLap.name, Does.Contain("01.29.190 ideal_autopilot"));
        Assert.That(new SerializedObject(autopilot).FindProperty("timer").objectReferenceValue, Is.EqualTo(timer));
        Assert.That(new SerializedObject(autopilot).FindProperty("autoStart").boolValue, Is.False);
        foreach (var map in Object.FindObjectsOfType<TrackMapUI>(true))
            Assert.That(new SerializedObject(map).FindProperty("data").objectReferenceValue,
                Is.EqualTo(AssetDatabase.LoadAssetAtPath<TrackMapData>(MapPath)), map.name);
        foreach (var table in Object.FindObjectsOfType<Perrinn424.UI.LapTimeTable>(true))
        {
            var serialized = new SerializedObject(table);
            Assert.That(serialized.FindProperty("sectorCount").intValue, Is.EqualTo(3), table.name);
            foreach (var field in new[] { "lapUIPrefab", "idealLapRow" })
            {
                var row = serialized.FindProperty(field).objectReferenceValue;
                Assert.That(row, Is.Not.Null, table.name + "." + field);
                Assert.That(new SerializedObject(row).FindProperty("timeCells").arraySize, Is.EqualTo(5));
            }
        }
        Assert.That(Object.FindObjectsOfType<UnityEngine.UI.Text>(true)
            .Any(text => text.text == "Roof hatch / headrest"), Is.True);
        var hud = car.GetComponentInChildren<OnboardHudDisplay>(true);
        Assert.That(hud.FindTimingSource(), Is.EqualTo(timer));
        var hudRoot = car.GetComponentsInChildren<Transform>(true).Single(transform => transform.name == "Onboard VR UI");
        var sharedHud = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Features/Onboard Displays/Onboard VR Display.prefab");
        Assert.That(hudRoot.GetComponentsInChildren<UnityEngine.UI.Text>(true).Select(text => text.name).OrderBy(name => name),
            Is.EqualTo(sharedHud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Select(text => text.name).OrderBy(name => name)),
            "The current HUD must not retain rows from the removed dashboard.");
        foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            var property = new SerializedObject(behaviour).GetIterator();
            while (property.Next(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference && property.type.Contains("LapTimer"))
                    Assert.That(property.objectReferenceValue, Is.EqualTo(timer), behaviour.name + "." + property.propertyPath);
        }
        var cameras = Object.FindObjectsOfType<CinemachineVirtualCamera>(true);
        Assert.That(cameras.Length, Is.EqualTo(18));
        foreach (var camera in cameras)
            Assert.That(camera.LookAt != null && camera.LookAt.IsChildOf(car.transform), Is.True, camera.name);
    }

    [Test]
    public void TvBroadcastUsesEighteenFourMetreFixedLensShotsAndTheSharedOutput()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var controller = Object.FindObjectOfType<Perrinn424.CameraSystem.CameraController>();
        var root = GameObject.Find("Silverstone TV Cameras").transform;
        Assert.That(root.parent, Is.EqualTo(controller.transform));
        Assert.That(root.IsChildOf(controller.tvCameraSystem), Is.False);
        var cameras = root.GetComponentsInChildren<CinemachineVirtualCamera>(true);
        Assert.That(cameras.Length, Is.EqualTo(18));
        var director = root.GetComponent<Perrinn424.CameraSystem.SilverstoneBroadcastDirector>();
        Assert.That(director, Is.Not.Null); Assert.That(director.shots.Length, Is.EqualTo(18));
        Assert.That(director.reference, Is.EqualTo(Object.FindObjectOfType<Autopilot>().recordedLap));
        Assert.That(director.target, Is.EqualTo(root.GetComponent<CinemachineClearShot>().LookAt));
        Assert.That(director.output, Is.EqualTo(controller.tvCameraSystem.GetComponent<CinemachineBrain>()));
        Assert.That(root.GetComponentsInChildren<CinemachineExtension>(true).Length, Is.Zero, "Closest/obstacle quality must not override held shots.");
        Physics.SyncTransforms();
        foreach (var camera in cameras) {
            Assert.That(camera.m_Lens.FieldOfView, Is.EqualTo(18));
            Assert.That(camera.name.Contains("-"), Is.True, "Fixed-lens cameras must bypass automatic zoom.");
            var ground = Physics.RaycastAll(camera.transform.position + Vector3.up * 20, Vector3.down, 40,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Where(hit => hit.normal.y > .8f && !hit.transform.IsChildOf(director.target.root))
                .OrderBy(hit => Mathf.Abs(hit.point.y - (camera.transform.position.y - 4))).FirstOrDefault();
            Assert.That(ground.collider, Is.Not.Null, camera.name + " needs local ground.");
            Assert.That(camera.transform.position.y - ground.point.y, Is.EqualTo(4).Within(.02f), camera.name);
        }
    }

    [Test]
    public void CollisionRoadCoversTheWholeReference()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Physics.SyncTransforms();
        var track = GameObject.Find("Silverstone Physics").transform;
        var lap = Object.FindObjectOfType<Autopilot>().recordedLap;
        Assert.That(lap.samples.Count, Is.GreaterThan(3000));
        for (int i = 0; i < lap.samples.Count; i += 25)
        {
            var position = lap.samples[i].position;
            Assert.That(Physics.RaycastAll(position + Vector3.up * 3, Vector3.down, 12,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Any(hit => hit.collider.transform.IsChildOf(track)), Is.True,
                "No track below reference sample " + i + ": " + position);
        }
    }

    [Test]
    public void NordschleifeKeepsItsCarReferenceAndFiveSectors()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
        var timer = Object.FindObjectOfType<LapTimer>();
        Assert.That(timer.sectors, Is.EqualTo(5));
        var car = Object.FindObjectOfType<VehicleBase>();
        Assert.That(car.GetComponent<Rigidbody>().mass, Is.EqualTo(740));
        var autopilot = car.GetComponentInChildren<Autopilot>(true);
        Assert.That(autopilot.recordedLap.name, Does.Not.Contain("01.29.190"));
        Assert.That(new SerializedObject(autopilot).FindProperty("timer").objectReferenceValue, Is.EqualTo(timer));
        Assert.That(EditorBuildSettings.scenes.First(s => s.enabled).path,
            Is.EqualTo("Assets/Scenes/424 Nordschleife Scene.unity"));
    }

    [UnityTest]
    [Timeout(240000)]
    public IEnumerator MasterCarCompletesAValidSilverstoneLap()
    {
        EditorSceneManager.OpenScene(ScenePath);
        IsolateTestOutputs();
        yield return new EnterPlayMode();
        yield return DriveLap();
        yield return new ExitPlayMode();
    }

    IEnumerator DriveLap()
    {
        var car = Object.FindObjectOfType<VehicleBase>();
        var autopilot = car.GetComponentInChildren<Autopilot>();
        var timer = Object.FindObjectOfType<LapTimer>();
        Assert.That(autopilot.IsOn, Is.False, "Manual driving is the default.");
        bool complete = false, valid = false;
        float lapTime = 0;
        var sectors = new List<int>();
        timer.onSector += (sector, time) => sectors.Add(sector);
        timer.onLap += (time, lapValid, splits, validSplits) =>
            { complete = true; valid = lapValid; lapTime = time; };
        var body = car.GetComponent<Rigidbody>();
        var spawn = body.position;
        float began = Time.time, wallBegan = Time.realtimeSinceStartup;
        Time.timeScale = 8;
        AudioListener.volume = 0;
        autopilot.ToggleStatus();
        Assert.That(autopilot.IsOn, Is.True);
        while (!complete && Time.time - began < 150 && Time.realtimeSinceStartup - wallBegan < 150)
        {
            yield return null;
            Assert.That(autopilot.IsOn, Is.True, "Disengaged at " + body.position);
            Assert.That(body.position.y, Is.GreaterThan(-10), "Car fell through the circuit.");
        }
        Assert.That(Vector3.Distance(spawn, body.position), Is.GreaterThan(20), "Car never launched.");
        Assert.That(complete, Is.True, "No timed lap at " + body.position + "; speed " + body.velocity.magnitude);
        Assert.That(valid, Is.True);
        Assert.That(lapTime, Is.InRange(75, 120));
        Assert.That(sectors, Does.Contain(1));
        Assert.That(sectors, Does.Contain(2));
        Debug.Log("[Silverstone] Master car valid timed autopilot lap: " + lapTime + " seconds.");
        autopilot.ToggleStatus();
        Assert.That(autopilot.IsOn, Is.False);
        Time.timeScale = 1;
    }

    [UnityTest]
    [Timeout(120000)]
    public IEnumerator NordschleifeStillDrivesWithItsOwnMapAndReference()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
        IsolateTestOutputs();
        yield return new EnterPlayMode();
        yield return DriveNordschleifeStart();
        yield return new ExitPlayMode();
    }

    IEnumerator DriveNordschleifeStart()
    {
        var car = Object.FindObjectOfType<VehicleBase>();
        var autopilot = car.GetComponentInChildren<Autopilot>();
        var body = car.GetComponent<Rigidbody>();
        Assert.That(autopilot.IsOn, Is.False);
        var spawn = body.position;
        Time.timeScale = 8;
        AudioListener.volume = 0;
        float began = Time.time, wallBegan = Time.realtimeSinceStartup;
        autopilot.ToggleStatus();
        while (Time.time - began < 10 && Time.realtimeSinceStartup - wallBegan < 30)
        {
            yield return null;
            Assert.That(autopilot.IsOn, Is.True);
        }
        Assert.That(Vector3.Distance(spawn, body.position), Is.GreaterThan(20));
        Assert.That(car.GetComponentInChildren<OnboardHudDisplay>(true).FindTimingSource().sectors, Is.EqualTo(5));
        foreach (var map in Object.FindObjectsOfType<TrackMapUI>(true))
            Assert.That(new SerializedObject(map).FindProperty("data").objectReferenceValue.name,
                Is.EqualTo("Nordschleife TrackMap"));
        autopilot.ToggleStatus();
        Time.timeScale = 1;
    }

    static void IsolateTestOutputs()
    {
        // Never stream hardware commands or write into the user's lap folder in tests.
        foreach (var platform in Object.FindObjectsOfType<MotionSystemsPlatform>(true))
            platform.enabled = false;
        foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))
            writer.enabled = false;
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying)
        {
            Time.timeScale = 1;
            yield return new ExitPlayMode();
        }
    }
}
