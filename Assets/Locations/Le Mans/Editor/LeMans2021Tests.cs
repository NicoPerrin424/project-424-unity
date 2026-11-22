using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cinemachine;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using Perrinn424.EditorTools;
using Perrinn424.LeMans;
using Perrinn424.TrackMapSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

public class LeMans2021Tests
{
    private const string ScenePath = "Assets/Scenes/424 Le Mans Scene.unity";

    [TestCase(ScenePath)]
    [TestCase("Assets/Locations/Le Mans/Le Mans Location Scene.unity")]
    public void SavedSceneryKeepsOriginalPropsWithoutAddedTrackLimitMarkers(string path)
    {
        var scene = EditorSceneManager.OpenScene(path);
        var transforms = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
        Assert.That(transforms.Any(item => item.name.Contains("Track Limit Marker")), Is.False);
        Assert.That(transforms.Count(item => item.GetComponent<LeMansTrackLimitMarker>() != null),
            Is.GreaterThan(0), "Keep the original imported circuit props.");
        Assert.That(transforms.Count(item => item.name.StartsWith("Pit Limiter Board (")), Is.EqualTo(3));
    }

    [Test]
    public void RebuiltSceneryDoesNotRestoreAddedTrackLimitMarkers()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var environment = SetupLeMansScene.BuildEnvironment();
        try
        {
            Assert.That(environment.GetComponentsInChildren<Transform>(true)
                .Any(item => item.name.Contains("Track Limit Marker")), Is.False);
            Assert.That(environment.GetComponentsInChildren<LeMansTrackLimitMarker>(true).Length,
                Is.GreaterThan(0));
        }
        finally { Object.DestroyImmediate(environment); }
    }

    [Test]
    public void GeometryManifestMatchesImportedMetadata()
    {
        var manifest = JsonUtility.FromJson<LeMansGeometry.Manifest>(
            File.ReadAllText("Tools/LeMansGeometry/manifest.json"));
        Assert.That(manifest.files.Length, Is.EqualTo(20));
        foreach (var entry in manifest.files)
        {
            Assert.That(AssetImporter.GetAtPath(entry.path), Is.InstanceOf<ModelImporter>(), entry.path);
            Assert.That(File.ReadAllText(entry.path + ".meta").Replace("\r\n", "\n"),
                Is.EqualTo(entry.metadata.Replace("\r\n", "\n")),
                entry.path + ": repack the manifest after changing importer metadata.");
        }
    }

    [Test]
    public void LegacyMapAndLeMansOffsetsBothRemainCorrect()
    {
        var go = new GameObject("Map test", typeof(RectTransform));
        try
        {
            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(400, 600);
            rect.pivot = new Vector2(.5f, .5f);
            var legacy = new TrackMap(.001f, 0, .6f);
            legacy.CalculateTRS(rect);
            Assert.That(Vector3.Distance(legacy.FromWorldPositionToLocalRectTransformPosition(Vector3.zero),
                new Vector3(40, 60, 0)), Is.LessThan(.001f));
            var data = AssetDatabase.LoadAssetAtPath<TrackMapData>(
                "Assets/Features/Track Map/Scripts/Runtime/Le Mans TrackMap.asset");
            var map = data.CreateTrackMap();
            map.CalculateTRS(rect);
            Assert.That(Vector3.Distance(map.FromWorldPositionToLocalRectTransformPosition(Vector3.zero),
                new Vector3((.330067f - .5f) * 400, (.555862f - .5f) * 600, 0)), Is.LessThan(.001f));
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Test]
    public void PitLimiterExcludesTheEntireRacingReference()
    {
        Assert.That(LeMansPitLimiter.IsInsidePitLane(new Vector3(-150, 5, 1200)), Is.True);
        Assert.That(LeMansPitLimiter.IsInsidePitLane(new Vector3(-185, 5, 1061)), Is.False);
        Assert.That(LeMansPitLimiter.IsInsidePitLane(new Vector3(-150, 5, 1454)), Is.False);
        var lap = AssetDatabase.LoadAssetAtPath<RecordedLap>(
            "Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
        Assert.That(lap.samples.Count, Is.GreaterThan(8000));
        foreach (var sample in lap.samples)
            Assert.That(LeMansPitLimiter.IsInsidePitLane(sample.position), Is.False,
                "The racing line must never enable the pit limiter: " + sample.position);
    }

    [Test]
    public void SavedSceneKeepsOfficialCarAndHasTrackBindings()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath);
        foreach (var root in scene.GetRootGameObjects())
        foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject),
                Is.Zero, transform.name);
        var car = GameObject.Find("PERRINN 424 Le Mans");
        Assert.That(car, Is.Not.Null);
        Assert.That(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(car),
            Is.EqualTo("Assets/424 Setups/PERRINN 424 Nordschleife.prefab"));
        Assert.That(GameObject.Find("Nordschleife Physics"), Is.Null);
        Assert.That(GameObject.Find("Nordschleife TV Cameras"), Is.Null);
        var timer = Object.FindObjectOfType<LapTimer>();
        Assert.That(timer.sectors, Is.EqualTo(3));
        Assert.That(timer.startCounting, Is.False);
        var autopilot = car.GetComponentInChildren<Autopilot>();
        Assert.That(new SerializedObject(autopilot).FindProperty("timer").objectReferenceValue, Is.EqualTo(timer));
        Assert.That(new SerializedObject(autopilot).FindProperty("autoStart").boolValue, Is.False);
        var reference = AssetDatabase.LoadAssetAtPath<RecordedLap>(
            "Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
        Assert.That(autopilot.recordedLap, Is.SameAs(reference));
        Assert.That(reference.lapTime, Is.EqualTo(176.225418f).Within(.0001f));
        Assert.That(reference.timestamp, Is.EqualTo(1794847921L));
        Assert.That(reference.frequency, Is.EqualTo(50));
        Assert.That(reference.Count, Is.EqualTo(8812));
        Assert.That(car.GetComponentInChildren<PathDrawer>().recordedLap, Is.SameAs(reference));
        Assert.That(car.GetComponent<LeMansAutopilotManager>().autoEngageFromPit, Is.False);
        foreach (var map in Object.FindObjectsOfType<TrackMapUI>(true))
        {
            var data = (TrackMapData)new SerializedObject(map).FindProperty("data").objectReferenceValue;
            Assert.That(data.name, Is.EqualTo("Le Mans TrackMap"));
            Assert.That(map.GetComponent<Image>().sprite, Is.EqualTo(data.map));
        }
        foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            var serialized = new SerializedObject(behaviour);
            var property = serialized.GetIterator();
            while (property.NextVisible(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference && property.type.Contains("LapTimer"))
                    Assert.That(property.objectReferenceValue, Is.EqualTo(timer), behaviour.name + "." + property.propertyPath);
        }
        var cameras = GameObject.Find("Le Mans TV Cameras").GetComponentsInChildren<CinemachineVirtualCamera>(true);
        Assert.That(cameras.Length, Is.EqualTo(38));
        var cameraController = Object.FindObjectOfType<Perrinn424.CameraSystem.CameraController>();
        var tracksideRoot = GameObject.Find("Le Mans TV Cameras").transform;
        Assert.That(tracksideRoot.parent, Is.EqualTo(cameraController.transform));
        Assert.That(tracksideRoot.IsChildOf(cameraController.tvCameraSystem), Is.False,
            "Fixed broadcast cameras must not inherit the moving output camera transform.");
        foreach (var camera in cameras)
            Assert.That(Vector3.Distance(camera.transform.position, camera.transform.localPosition), Is.LessThan(.001f), camera.name);
        var authoredCameras = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Locations/Le Mans/Prefabs/Le Mans TV Cameras.prefab").GetComponentsInChildren<CinemachineVirtualCamera>(true);
        foreach (var camera in cameras)
        {
            Assert.That(camera.LookAt.IsChildOf(car.transform), Is.True, camera.name);
            var authored = authoredCameras.Single(candidate =>
                Vector3.Distance(candidate.transform.localPosition, camera.transform.localPosition) < .001f);
            Assert.That(camera.name, Is.EqualTo(authored.name),
                "Preserve the sector identity independently of child iteration order.");
        }
        var clearance = car.transform.position + Vector3.up;
        Assert.That(Physics.RaycastAll(clearance, Vector3.down, 3).Any(hit =>
            hit.collider.transform.IsChildOf(GameObject.Find("Le Mans Track").transform)), Is.True);
    }

    [Test]
    public void CollisionRoadCoversTheRecordedLapAndSectorsCrossOnce()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Physics.SyncTransforms();
        var track = GameObject.Find("Le Mans Track").transform;
        var lap = Object.FindObjectOfType<Autopilot>().recordedLap;
        for (int i = 0; i < lap.samples.Count; i += 25)
        {
            var sample = lap.samples[i];
            Assert.That(Physics.RaycastAll(sample.position + Vector3.up * 3, Vector3.down, 12,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(hit =>
                    hit.collider.transform.IsChildOf(track) && hit.collider.name != "Safety Catch Floor"),
                Is.True, "Road missing below sample " + i + " at " + sample.position);
        }
        var marks = Object.FindObjectsOfType<LapSectorMark>();
        Assert.That(marks.Length, Is.EqualTo(3));
        foreach (var mark in marks)
        {
            var box = mark.GetComponent<BoxCollider>();
            Assert.That(box.size, Is.EqualTo(Vector3.one), "Unity 2021 must retain the authored trigger size: " + mark.name);
            var point = mark.transform.TransformPoint(box.center - Vector3.forward * box.size.z * .5f);
            var plane = new Plane(mark.transform.forward, point);
            int crossings = 0;
            for (int i = 1; i < lap.samples.Count; i++)
            {
                var a = lap.samples[i - 1].position; var b = lap.samples[i].position;
                if (plane.GetDistanceToPoint(a) > 0 || plane.GetDistanceToPoint(b) < 0) continue;
                float f = -plane.GetDistanceToPoint(a) / Vector3.Dot(b - a, plane.normal);
                var p = mark.transform.InverseTransformPoint(Vector3.Lerp(a, b, f));
                if (Mathf.Abs(p.x - box.center.x) < box.size.x * .5f &&
                    Mathf.Abs(p.y - box.center.y) < box.size.y * .5f) crossings++;
            }
            Assert.That(crossings, Is.EqualTo(1), mark.name);
        }
    }

    [UnityTest]
    [Timeout(300000)]
    public IEnumerator OfficialCarCompletesATimedAutopilotLap()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        yield return DriveTimedLap();
        yield return new ExitPlayMode();
    }

    [UnityTest]
    [Timeout(120000)]
    public IEnumerator SessionReferenceSurvivesManualDrivingAndAutopilotTransitions()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        yield return CheckSessionReference();
        yield return new ExitPlayMode();
    }

    private IEnumerator CheckSessionReference()
    {
        var car = GameObject.Find("PERRINN 424 Le Mans");
        var manager = car.GetComponent<LeMansAutopilotManager>();
        var autopilot = car.GetComponentInChildren<Autopilot>();
        var body = car.GetComponent<Rigidbody>();
        var bundled = manager.trackLap;
        var selected = Object.Instantiate(bundled);
        selected.lapTime = 177.029f;
        manager.SetSessionReference(selected);
        autopilot.SelectReference(selected);
        var start = selected.samples[100];
        car.transform.SetPositionAndRotation(start.position, start.rotation);
        body.position = start.position;
        body.rotation = start.rotation;
        body.velocity = Vector3.zero;
        Physics.SyncTransforms();
        for (int i = 0; i < 10; i++) { yield return null; manager.UpdateVehicle(); }
        Assert.That(autopilot.recordedLap, Is.SameAs(selected));
        Assert.That(autopilot.Duration, Is.EqualTo(177.029f));
        Assert.That(autopilot.IsOn, Is.False);
        autopilot.ToggleStatus();
        yield return null;
        Assert.That(autopilot.recordedLap, Is.SameAs(selected));
        Assert.That(autopilot.IsOn, Is.True);
        autopilot.ToggleStatus();

        car.transform.position = new Vector3(-150, 5, 1200);
        body.position = car.transform.position;
        body.velocity = Vector3.zero;
        Physics.SyncTransforms();
        yield return null;
        Assert.That(autopilot.recordedLap, Is.SameAs(selected), "Manual pit driving retains the selected delta reference.");
        manager.OnDisableVehicle();
        manager.OnEnableVehicle();
        Assert.That(autopilot.recordedLap, Is.SameAs(selected), "Re-enabling must not restore the bundled lap.");

        manager.SetSessionReference(null);
        autopilot.SelectReference(null);
        manager.TransitionToState(LeMansAutopilotManager.AutopilotState.PitExit);
        for (int i = 0; i < 10; i++) { yield return null; manager.UpdateVehicle(); }
        autopilot.ToggleStatus();
        Assert.That(autopilot.HasReference, Is.False);
        Assert.That(autopilot.IsOn, Is.False);
        Assert.That(float.IsNaN(autopilot.DeltaTime), Is.True);
        Assert.That(manager.trackLap, Is.Null);
        Object.Destroy(selected);
    }

    // Allocate callback closures after the EnterPlayMode domain reload.
    private IEnumerator DriveTimedLap()
    {
        var car = GameObject.Find("PERRINN 424 Le Mans");
        var autopilot = car.GetComponentInChildren<Autopilot>();
        var timer = Object.FindObjectOfType<LapTimer>();
        Assert.That(autopilot.IsOn, Is.False, "Manual driving must be the default.");
        bool complete = false; bool validLap = false; float lapTime = 0;
        var sectors = new List<int>();
        float lapBeganAt = -1;
        bool deltaChecked = false;
        timer.onBeginLap += () => lapBeganAt = Time.time;
        timer.onSector += (sector, time) => sectors.Add(sector);
        timer.onLap += (time, valid, splits, validSplits) => { complete = true; validLap = valid; lapTime = time; };
        Assert.That(timer, Is.Not.Null);
        var body = car.GetComponent<Rigidbody>();
        Vector3 spawn = body.position;
        float start = Time.time;
        float wallStart = Time.realtimeSinceStartup;
        Time.timeScale = 8;
        AudioListener.volume = 0;
        autopilot.ToggleStatus();
        Assert.That(autopilot.IsOn, Is.True);
        while (!complete && Time.time - start < 330 && Time.realtimeSinceStartup - wallStart < 240)
        {
            yield return null;
            if (!deltaChecked && lapBeganAt >= 0 && Time.time - lapBeganAt > .2f)
            {
                Assert.That(Mathf.Abs(autopilot.DeltaTime), Is.LessThan(.08f),
                    "The start-line delta must agree with the reference, not retain a trigger-size offset.");
                deltaChecked = true;
                Debug.Log("[LeMans2021] Start-line delta: " + autopilot.DeltaTime);
            }
            Assert.That(autopilot.IsOn, Is.True, "Autopilot disengaged at " + body.position);
            Assert.That(body.position.y, Is.GreaterThan(-4), "Car fell through the circuit.");
        }
        Assert.That(Vector3.Distance(spawn, body.position), Is.GreaterThan(100), "Car never launched.");
        Assert.That(deltaChecked, Is.True);
        Assert.That(complete, Is.True, "No lap completed at " + body.position + "; speed " + body.velocity.magnitude);
        Assert.That(validLap, Is.True);
        Assert.That(lapTime, Is.InRange(120, 260));
        Assert.That(sectors, Does.Contain(1));
        Assert.That(sectors, Does.Contain(2));
        Debug.Log("[LeMans2021] Valid timed autopilot lap: " + lapTime + " seconds.");
        autopilot.ToggleStatus();
        Assert.That(autopilot.IsOn, Is.False);
        Time.timeScale = 1;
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
