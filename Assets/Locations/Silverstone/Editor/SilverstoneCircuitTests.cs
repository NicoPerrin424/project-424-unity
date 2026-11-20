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
    public void MaggottsBarrierBlocksTheCutAndClearsTheReferenceLine()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var barrier = GameObject.Find("Maggotts Cut Barrier");
        Assert.That(barrier, Is.Not.Null);
        var blocks = barrier.GetComponentsInChildren<BoxCollider>();
        Assert.That(blocks.Length, Is.EqualTo(12));
        Physics.SyncTransforms();
        var bounds = blocks[0].bounds;
        foreach (var block in blocks)
        {
            Assert.That(block.enabled && !block.isTrigger, Is.True);
            Assert.That(block.attachedRigidbody, Is.Null);
            Assert.That(block.bounds.size.y, Is.EqualTo(.45f).Within(.001f));
            Assert.That(block.bounds.size.z, Is.EqualTo(.5f).Within(.001f));
            Assert.That(block.sharedMaterial.bounciness, Is.Zero);
            bounds.Encapsulate(block.bounds);
        }
        Assert.That(bounds.min.x, Is.EqualTo(-852.3108f).Within(.001f));
        Assert.That(bounds.max.x, Is.EqualTo(-825).Within(.001f));
        Assert.That(bounds.center.z, Is.EqualTo(-493.5f).Within(.001f));
        // Halve the former -849 endpoint's gap to the actual apex road boundary.
        float roadEdge = -860, grassEdge = -840;
        for (int i = 0; i < 20; i++)
        {
            float x = (roadEdge + grassEdge) / 2;
            bool road = Physics.RaycastAll(new Vector3(x, 89, bounds.center.z), Vector3.down, 160,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Any(hit => hit.collider.name.StartsWith("PH_TRACK_", System.StringComparison.Ordinal));
            if (road) roadEdge = x; else grassEdge = x;
        }
        Assert.That(bounds.min.x - roadEdge, Is.EqualTo((-849 - roadEdge) / 2).Within(.001f),
            "The remaining apex clearance must be half the previous gap.");
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var hull = car.GetComponent<Perrinn424CollisionPenalty>().bodyCollider;
        var reference = car.GetComponentInChildren<Autopilot>().recordedLap;
        // Cover the approach, both Maggotts bends, and the following left.
        for (int i = 2700; i <= 2940; i += 5)
        {
            car.transform.SetPositionAndRotation(reference[i].position, reference[i].rotation);
            foreach (var block in blocks)
                Assert.That(Physics.ComputePenetration(hull, hull.transform.position, hull.transform.rotation,
                    block, block.transform.position, block.transform.rotation, out _, out _), Is.False,
                    "Barrier obstructs the legal reference at sample " + i);
        }
        car.transform.SetPositionAndRotation(new Vector3(-837, reference[2810].position.y, -493.5f), Quaternion.identity);
        Assert.That(blocks.Any(block => Physics.ComputePenetration(hull, hull.transform.position, hull.transform.rotation,
            block, block.transform.position, block.transform.rotation, out _, out _)), Is.True,
            "The real body collider must meet the barrier on the confirmed cut.");
    }

    [UnityTest]
    [Timeout(60000)]
    public IEnumerator MaggottsBarrierContactUsesTheExistingCollisionPenalty()
    {
        EditorSceneManager.OpenScene(ScenePath);
        IsolateTestOutputs();
        yield return new EnterPlayMode();
        yield return null; // Let the vehicle's startup placement finish before positioning the cut.
        yield return ExerciseMaggottsBarrierContact();
        yield return new ExitPlayMode();
    }

    static IEnumerator ExerciseMaggottsBarrierContact()
    {
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
        foreach (var autopilot in car.GetComponentsInChildren<BaseAutopilot>()) autopilot.enabled = false;
        var barrier = GameObject.Find("Maggotts Cut Barrier").transform;
        var middleBlock = barrier.GetComponentsInChildren<BoxCollider>()
            .OrderBy(block => Mathf.Abs(block.bounds.center.x + 837)).First();
        var start = new Vector3(-837, middleBlock.bounds.min.y + .05f, -503.5f);
        body.transform.SetPositionAndRotation(start, Quaternion.identity);
        body.position = start;
        body.rotation = Quaternion.identity;
        // Hold local grass clearance to isolate contact from suspension motion.
        body.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionY;
        body.useGravity = false;
        body.velocity = Vector3.forward * 30;
        body.WakeUp();
        Physics.SyncTransforms();
        bool hitBarrier = false;
        System.Action contact = () => {
            var collision = VehicleBase.currentCollision;
            if (collision != null && collision.collider.transform.IsChildOf(barrier)) hitBarrier = true;
        };
        System.Action inputs = () => {
            car.data.Set(VehiclePhysics.Channel.Custom, Perrinn424Data.EnableProcessedInput, 1);
            car.data.Set(VehiclePhysics.Channel.Custom, Perrinn424Data.InputThrottlePosition, 0);
            car.data.Set(VehiclePhysics.Channel.Custom, Perrinn424Data.InputBrakePosition, 0);
            car.data.Set(VehiclePhysics.Channel.Custom, Perrinn424Data.InputGear, 1);
            if (!hitBarrier) body.velocity = Vector3.forward * 30;
        };
        car.onRawCollision += contact;
        car.onBeforeUpdateBlocks += inputs;
        float until = Time.time + 2;
        try
        {
            while (!hitBarrier && Time.time < until) yield return null;
            Assert.That(hitBarrier, Is.True, "The cut must cause solid contact with the saved barrier; position "
                + body.position + ", velocity " + body.velocity + ", body contact active " + penalty.IsDetectingBodyContact);
            Assert.That(penalty.RemainingSeconds, Is.GreaterThan(3));
            Assert.That(penalty.Limiter, Is.EqualTo(.4f));
            Assert.That(body.position.z, Is.LessThan(-493.5f), "The car must not pass through the barrier.");
        }
        finally { car.onRawCollision -= contact; car.onBeforeUpdateBlocks -= inputs; }
    }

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
        var overlay = GameObject.Find("Driving Overlay");
        Assert.That(overlay, Is.Not.Null);
        Assert.That(overlay.GetComponentsInChildren<TrackMapUI>(true), Is.Empty);
        Assert.That(overlay.GetComponentsInChildren<Perrinn424.UI.LapTimeTable>(true), Is.Empty);
        Assert.That(GameObject.Find("Main User Interface Full Screen"), Is.Null);
        var telemetry = overlay.GetComponentInChildren<Perrinn424.UI.TelemetryUIIntegration>();
        Assert.That(telemetry, Is.Not.Null);
        Assert.That(telemetry.telemetryDisplay, Is.Not.Null);
        Assert.That(telemetry.telemetryTools, Is.Not.Null);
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

    static readonly string[] TrackLimitScenes =
    {
        "Assets/Scenes/424 Goodwood Scene.unity",
        "Assets/Scenes/424 Le Mans Scene.unity",
        "Assets/Scenes/424 Nordschleife Scene.unity",
        ScenePath
    };

    [TestCase("Assets/Scenes/424 Goodwood Scene.unity", "GunnarRoad", "")]
    [TestCase("Assets/Scenes/424 Le Mans Scene.unity", "Road", "")]
    [TestCase("Assets/Scenes/424 Nordschleife Scene.unity", "Nordschleife Physics", "ROAD_PHYSICS_MAIN")]
    [TestCase(ScenePath, "Silverstone Physics", "PH_TRACK_")]
    [TestCase("Assets/Hardware Integrations/Dynisma/Scenes/03 424 Dynisma Cave Nordschleife Standalone.unity",
        "Nordschleife Physics", "ROAD_PHYSICS_MAIN")]
    public void TrackLimitsUseTheCircuitsRoadColliders(string scene, string rootName, string prefix)
    {
        EditorSceneManager.OpenScene(scene);
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var penalty = new SerializedObject(car.GetComponent<Perrinn424CollisionPenalty>());
        var surface = penalty.FindProperty("trackLimitsSurface").objectReferenceValue as Transform;
        Assert.That(surface, Is.Not.Null);
        Assert.That(surface.name, Is.EqualTo(rootName));
        Assert.That(penalty.FindProperty("trackLimitsColliderPrefix").stringValue, Is.EqualTo(prefix));
        Assert.That(surface.GetComponentsInChildren<MeshCollider>().Any(collider =>
            collider.enabled && !collider.isTrigger && collider.sharedMesh != null &&
            collider.name.StartsWith(prefix, System.StringComparison.Ordinal)), Is.True);
    }

    [UnityTest]
    [Timeout(60000)]
    public IEnumerator FrontTrackProbesTriggerOnceAndRearm([ValueSource(nameof(TrackLimitScenes))] string scene)
    {
        EditorSceneManager.OpenScene(scene);
        IsolateTestOutputs();
        foreach (var run in Object.FindObjectsOfType<GoodwoodRun>(true)) run.enabled = false;
        yield return new EnterPlayMode();
        yield return ExerciseFrontTrackProbes();
        yield return new ExitPlayMode();
    }

    [UnityTest]
    [Timeout(60000)]
    public IEnumerator NordschleifeSecondCarouselKeepsTheLimiterOff()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
        IsolateTestOutputs();
        yield return new EnterPlayMode();

        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
        body.constraints = RigidbodyConstraints.FreezeAll;
        penalty.bodyCollider.enabled = false;

        // Recorded poses on the asphalt approach, banked concrete, and asphalt exit.
        var poses = new[]
        {
            (new Vector3(-1720.8060f, 70.0905f, 219.1406f), new Quaternion(.048675f, .147879f, -.113315f, -.981286f)),
            (new Vector3(-1723.6520f, 70.5464f, 226.5217f), new Quaternion(.042145f, .217119f, -.078334f, -.972084f)),
            (new Vector3(-1728.3210f, 70.8528f, 236.3051f), new Quaternion(.017358f, .264173f, -.038926f, -.963533f))
        };

        foreach (var (position, rotation) in poses)
        {
            body.position = position;
            body.rotation = rotation;
            body.transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
            body.WakeUp();
            double until = Time.fixedTimeAsDouble + .06;
            while (Time.fixedTimeAsDouble < until)
                yield return null;
            Assert.That(penalty.Limiter, Is.EqualTo(1), $"Unexpected track limits penalty at {position}.");
        }
        yield return new ExitPlayMode();
    }

    static IEnumerator ExerciseFrontTrackProbes()
    {
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        body.constraints = RigidbodyConstraints.FreezeAll;
        var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
        penalty.bodyCollider.enabled = false; // The speed restriction must come from the probes.
        var serialized = new SerializedObject(penalty);
        var surface = (Transform)serialized.FindProperty("trackLimitsSurface").objectReferenceValue;
        var prefix = serialized.FindProperty("trackLimitsColliderPrefix").stringValue;
        var probes = new[]
        {
            (Transform)serialized.FindProperty("leftTrackProbe").objectReferenceValue,
            (Transform)serialized.FindProperty("rightTrackProbe").objectReferenceValue
        };
        Assert.That(penalty.Limiter, Is.EqualTo(1), "Spawning must not count as leaving the circuit.");

        var reference = car.GetComponentInChildren<Autopilot>(true).recordedLap;
        Assert.That(reference, Is.Not.Null);
        Vector3? inside = null, straddling = null, outside = null;
        Quaternion rotation = Quaternion.identity;
        Vector3 across = Vector3.zero;
        // Find a cross-section where the road ends and both probes can reach runoff.
        for (int index = 100; index < Mathf.Min(reference.samples.Count, 1350) && outside == null; index += 250)
        {
            var sample = reference.samples[index];
            rotation = sample.rotation;
            across = rotation * Vector3.right;
            inside = straddling = null;
            for (int i = 0; i <= 200 && outside == null; i++)
            {
                Vector3 position = sample.position + across * (i * .1f);
                body.transform.SetPositionAndRotation(position, rotation);
                int hits = probes.Count(probe => Physics.RaycastAll(probe.position + Vector3.up * 1.5f,
                    Vector3.down, 4, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(hit =>
                        hit.collider is MeshCollider && hit.collider.transform.IsChildOf(surface) &&
                        hit.collider.name.StartsWith(prefix, System.StringComparison.Ordinal)));
                if (hits == 2) inside = position;
                if (hits == 1 && inside.HasValue) straddling = position;
                if (hits == 0 && straddling.HasValue) outside = position;
            }
        }
        Assert.That(outside.HasValue, Is.True, "The scan should find each pose at the same track edge.");

        void Place(Vector3 position)
        {
            body.position = position;
            body.rotation = rotation;
            body.transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
            body.WakeUp();
        }

        IEnumerator WaitForPhysics(float seconds)
        {
            double until = Time.fixedTimeAsDouble + seconds;
            while (Time.fixedTimeAsDouble < until)
                yield return null;
        }

        Place(inside.Value);
        yield return WaitForPhysics(.06f);
        Assert.That(penalty.Limiter, Is.EqualTo(1));
        Place(straddling.Value - across * .4f);
        yield return WaitForPhysics(.06f);
        Assert.That(penalty.Limiter, Is.EqualTo(1), "One probe on track is enough.");
        Place(outside.Value + across * .4f);
        yield return WaitForPhysics(.06f);
        Assert.That(penalty.Limiter, Is.EqualTo(.4f));
        yield return WaitForPhysics(Perrinn424CollisionPenalty.DurationSeconds);
        Assert.That(penalty.Limiter, Is.EqualTo(1), "An excursion triggers the timer once.");
        Place(straddling.Value - across * .4f);
        yield return WaitForPhysics(.06f);
        Assert.That(penalty.Limiter, Is.EqualTo(1));
        Place(outside.Value + across * .4f);
        yield return WaitForPhysics(.06f);
        Assert.That(penalty.Limiter, Is.EqualTo(.4f), "One probe returning re-arms the detector.");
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
