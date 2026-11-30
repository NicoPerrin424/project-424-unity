using Perrinn.Drive424;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424.Editor;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;
using Path = System.IO.Path;

public class Perrinn424CollisionPenaltyTests
{
    // Contact the flat side between the axles, below the shoulder chamfer.
    static readonly Vector3 SideContact = new Vector3(.92f, .4f, -1.5f);
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string[] Scenes = new[] {
        "Assets/Scenes/424 Nordschleife Scene.unity",
        "Assets/Scenes/424 Silverstone Scene.unity",
        "Assets/Scenes/424 Le Mans Scene.unity"
    }.Where(File.Exists).ToArray();

    [TestCase(.02f, 2f)]
    [TestCase(.5f, 2f)]
    [TestCase(.51f, 2f)]
    [TestCase(.75f, 2f)]
    [TestCase(1f, 2f)]
    [TestCase(2f, 4f)]
    [TestCase(4f, 8f)]
    [TestCase(20f, 8f)]
    public void FalseStartLatchesMovementBuildsUntilGreenAndThenCountsDown(float early, float expected)
    {
        var root = new GameObject("False start penalty test");
        try {
            var penalty = root.AddComponent<Perrinn424CollisionPenalty>();
            float Remaining(float now) => (float)typeof(Perrinn424CollisionPenalty)
                .GetMethod("FalseStartRemainingSeconds", Private).Invoke(penalty, new object[] { now });
            penalty.UpdateFalseStart(false, false, 9);
            Assert.That(Remaining(10), Is.Zero, "Stationary cars are never penalized.");
            penalty.UpdateFalseStart(true, false, 10);
            Assert.That(Remaining(10), Is.EqualTo(2f));
            penalty.UpdateFalseStart(false, false, 10 + early);
            Assert.That(Remaining(10 + early), Is.EqualTo(expected).Within(.0001f), "Stopping cannot erase or shorten the assessment.");
            penalty.UpdateFalseStart(false, true, 10 + early);
            Assert.That(Remaining(10 + early + .5f), Is.EqualTo(expected - .5f).Within(.0001f));
            Assert.That(Remaining(10 + early + expected), Is.Zero);
            penalty.UpdateFalseStart(true, true, 30 + early);
            Assert.That(Remaining(30 + early), Is.Zero, "Movement at green is legal.");
        } finally { Object.DestroyImmediate(root); }
    }

    [Test] public void FalseStartSharesPowerRestrictionWithoutShorteningTrackTimeAndCancellationPreservesServedPenalties()
    {
        var root = new GameObject("Combined race and track penalty test");
        try {
            var penalty = root.AddComponent<Perrinn424CollisionPenalty>();
            float now = Time.time;
            typeof(Perrinn424CollisionPenalty).GetField("m_trackExpiresAt", Private).SetValue(penalty, now + 6);
            penalty.UpdateFalseStart(true, false, now - 2);
            Assert.That(penalty.RemainingSeconds, Is.EqualTo(6).Within(.001));
            penalty.CancelFalseStart();
            Assert.That(penalty.RemainingSeconds, Is.EqualTo(6).Within(.001));
            penalty.UpdateFalseStart(true, false, now - 4);
            penalty.UpdateFalseStart(false, true, now);
            Assert.That(penalty.RemainingSeconds, Is.EqualTo(8).Within(.001));
            Assert.That(penalty.PenaltyLabel, Is.EqualTo("FALSE START"));
            Assert.That(penalty.TorqueFraction, Is.EqualTo(.25f));
            penalty.CancelFalseStart();
            Assert.That(penalty.RemainingSeconds, Is.EqualTo(8).Within(.001), "Leaving after green preserves an assessed penalty.");
            penalty.OnDisableVehicle();
            Assert.That(penalty.RemainingSeconds, Is.Zero);
        } finally { Object.DestroyImmediate(root); }
    }

    [TestCase(.02f, 2f)]
    [TestCase(.2f, 2f)]
    [TestCase(.49f, 2f)]
    [TestCase(.5f, 2f)]
    [TestCase(.51f, 2f)]
    [TestCase(.74f, 2f)]
    [TestCase(.75f, 2f)]
    [TestCase(.76f, 2f)]
    [TestCase(.99f, 2f)]
    [TestCase(1f, 2f)]
    [TestCase(1.01f, 2.02f)]
    [TestCase(2f, 4f)]
    [TestCase(4f, 8f)]
    [TestCase(20f, 8f)]
    public void TrackPenaltyBuildsOffTrackAndCountsDownOnReturn(float offTrackSeconds, float expected)
    {
        var root = new GameObject("Track penalty test");
        try
        {
            var penalty = root.AddComponent<Perrinn424CollisionPenalty>();
            var type = typeof(Perrinn424CollisionPenalty);
            void Sample(bool onTrack, float now) => type.GetMethod("UpdateTrackLimits", Private)
                .Invoke(penalty, new object[] { onTrack, now });
            float Remaining(float now) => (float)type.GetMethod("TrackRemainingSeconds", Private)
                .Invoke(penalty, new object[] { now });

            Sample(false, 0);
            Assert.That(Remaining(10), Is.Zero, "An off-track spawn is not an excursion.");
            Sample(true, 10);
            Sample(false, 10);
            Assert.That(Remaining(10), Is.EqualTo(2f));
            Sample(false, 10 + offTrackSeconds);
            Assert.That(Remaining(10 + offTrackSeconds), Is.EqualTo(expected).Within(.0001));
            Sample(true, 10 + offTrackSeconds);
            Assert.That(Remaining(10 + offTrackSeconds + .5f), Is.EqualTo(expected - .5f).Within(.0001));
            Assert.That(Remaining(11 + offTrackSeconds + expected), Is.Zero);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void AnotherExcursionHoldsUnservedTime()
    {
        var root = new GameObject("Repeated track penalty test");
        try
        {
            var penalty = root.AddComponent<Perrinn424CollisionPenalty>();
            var type = typeof(Perrinn424CollisionPenalty);
            void Sample(bool onTrack, float now) => type.GetMethod("UpdateTrackLimits", Private)
                .Invoke(penalty, new object[] { onTrack, now });
            float Remaining(float now) => (float)type.GetMethod("TrackRemainingSeconds", Private)
                .Invoke(penalty, new object[] { now });
            float now = Time.time;
            Sample(true, now - 5);
            Sample(false, now - 5);
            Sample(true, now - 1); // Eight seconds, then one second served.
            Sample(false, now);
            Assert.That(Remaining(now + .2f), Is.EqualTo(7).Within(.0001));
            Assert.That(penalty.RemainingSeconds, Is.EqualTo(7).Within(.001));
            Assert.That(penalty.TorqueFraction, Is.EqualTo(.25f));
            Sample(true, now + .2f);
            Assert.That(Remaining(now + 1.2f), Is.EqualTo(6).Within(.0001));
            penalty.OnDisableVehicle();
            Assert.That(Remaining(now + 1.2f), Is.Zero, "Reset must clear held and remaining track time.");
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void RearLightsAreInheritedBrakeSteadilyAndPrioritizeTheTrackWarning()
    {
        foreach (string path in new[] { "Assets/424 Setups/PERRINN 424 base.prefab", "Assets/424 Setups/PERRINN 424 Nordschleife.prefab" })
        {
            var car = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var warning = car.GetComponent<Perrinn424CollisionWarningLights>();
                var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
                Assert.That(warning, Is.Not.Null);
                Assert.That(warning.lamps.Length, Is.EqualTo(3));
                var group = car.transform.Find("Collision warning lights");
                Assert.That(group.GetComponentsInChildren<Collider>(true), Is.Empty);
                foreach (var lamp in warning.lamps)
                {
                    Assert.That(lamp, Is.Not.Null);
                    Assert.That(lamp.transform.IsChildOf(group), Is.True);
                    Assert.That(lamp.gameObject.layer, Is.EqualTo(car.layer));
                    Assert.That(lamp.enabled, Is.False, "Saved prefab must start with lights off.");
                    Assert.That(lamp.sharedMaterial.shader.name, Is.EqualTo("PERRINN/Rear LED Glow"));
                    Assert.That(lamp.sharedMaterial.FindPass("GLOW"), Is.GreaterThanOrEqualTo(0));
                    if (lamp.name == "Centre crash-box LEDs") {
                        Assert.That(lamp.transform.localPosition.x, Is.Zero);
                        Assert.That(Quaternion.Angle(lamp.transform.localRotation, Quaternion.identity), Is.LessThan(.001f), "The centre lamp must face straight backwards without tilt.");
                        Assert.That(lamp.transform.localScale.x, Is.EqualTo(.15f).Within(.0001));
                        Assert.That(lamp.transform.localScale.y, Is.EqualTo(.05f).Within(.0001));
                        Assert.That(lamp.transform.localPosition.z, Is.InRange(-3.63f, -3.61f));
                    } else {
                        Assert.That(Mathf.Abs(lamp.transform.localPosition.x), Is.EqualTo(.946f).Within(.0001f));
                        Assert.That(lamp.transform.localPosition.z, Is.LessThan(-3.9699f));
                    }
                    Assert.That(lamp.GetComponentInParent<LODGroup>(), Is.Null, "Warning must remain visible beyond body LOD changes.");
                }
                var type = typeof(Perrinn424CollisionWarningLights);
                Action<string> lifecycle = name => type.GetMethod(name, Private).Invoke(warning, null);
                Action<double> refresh = time => type.GetMethod("Refresh", Private).Invoke(warning, new object[] { time });
                Action<bool> check = expected => {
                    foreach (var lamp in warning.lamps) Assert.That(lamp.enabled, Is.EqualTo(expected));
                };
                var expires = typeof(Perrinn424CollisionPenalty).GetField("m_trackExpiresAt", Private);
                lifecycle("OnEnable");
                refresh(10); check(false);
                expires.SetValue(penalty, Time.time + 4f);
                foreach (double elapsed in new[] { 0, .124, .125, .249, .25, .374, .375, .499, .5 })
                {
                    refresh(10 + elapsed);
                    check(elapsed % .25 < .125);
                }
                refresh(10.5); check(true); // Pausing keeps the same simulation-time phase.
                refresh(10.5); check(true);
                expires.SetValue(penalty, Time.time + 4f); // A renewed track restriction must not restart the cadence.
                refresh(10.625); check(false);
                expires.SetValue(penalty, 0f);
                refresh(11); check(false);
                expires.SetValue(penalty, Time.time + 4f);
                refresh(11); check(true);
                penalty.enabled = false;
                refresh(11.01); check(false);
                penalty.enabled = true;
                expires.SetValue(penalty, Time.time + 4f);
                refresh(12); check(true);
                lifecycle("OnDisable"); check(false);
                lifecycle("OnEnable");
                refresh(13); check(true);
                expires.SetValue(penalty, 0f);
                refresh(13.01); check(false);

                var controller = car.GetComponent<Perrinn424CarController>();
                var brakePosition = typeof(Perrinn424CarController).GetField("m_brakePosition", Private);
                brakePosition.SetValue(controller, controller.brakePressureThreshold);
                refresh(20); check(false);
                brakePosition.SetValue(controller, controller.brakePressureThreshold + .001f);
                refresh(20.01); check(true);
                refresh(20.125); check(true); // Ordinary braking stays steady across flash boundaries.
                brakePosition.SetValue(controller, 0f);
                refresh(20.25); check(false);
                brakePosition.SetValue(controller, .5f);
                expires.SetValue(penalty, Time.time + 4f);
                refresh(21); check(true);
                refresh(21.125); check(false); // Braking must not fill the collision warning's off phase.
                refresh(21.25); check(true);
                expires.SetValue(penalty, 0f);
                refresh(21.375); check(true); // Expiry restores steady brake lights without an off frame.
                expires.SetValue(penalty, Time.time + 4f);
                penalty.enabled = false;
                refresh(22); check(true); // Disabling the penalty leaves brake lights available.
                penalty.enabled = true;
                expires.SetValue(penalty, 0f);
                lifecycle("OnDisable"); check(false);
                lifecycle("OnEnable");
                refresh(23); check(true);
                brakePosition.SetValue(controller, 0f);
                refresh(23.01); check(false);
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }
        }
    }

    [Test]
    public void SharedPrefabsHaveTheApprovedPenaltyAndCompleteDashStates()
    {
        foreach (string path in new[] { "Assets/424 Setups/PERRINN 424 base.prefab", "Assets/424 Setups/PERRINN 424 Nordschleife.prefab" })
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var penalty = root.GetComponent<Perrinn424CollisionPenalty>();
                Assert.That(penalty, Is.Not.Null);
                var serialized = new SerializedObject(penalty);
                var probes = new[] {
                    (Transform)serialized.FindProperty("leftTrackProbe").objectReferenceValue,
                    (Transform)serialized.FindProperty("rightTrackProbe").objectReferenceValue
                };
                var parents = probes.Select(probe => probe.parent).ToArray();
                var positions = probes.Select(probe => root.transform.InverseTransformPoint(probe.position)).ToArray();
                penalty.OnEnableVehicle();
                penalty.OnDisableVehicle();
                // Re-enabling must not keep moving the wheel-mounted probes outward.
                penalty.OnEnableVehicle();
                penalty.OnDisableVehicle();
                for (int i = 0; i < probes.Length; i++)
                {
                    var position = root.transform.InverseTransformPoint(probes[i].position);
                    Assert.That(position.x, Is.EqualTo(i == 0 ? -1.5f : 1.5f).Within(.0001f));
                    Assert.That(position.y, Is.EqualTo(positions[i].y).Within(.0001f));
                    Assert.That(position.z, Is.EqualTo(positions[i].z).Within(.0001f));
                    Assert.That(probes[i].parent, Is.EqualTo(parents[i]));
                }
                var hull = root.transform.Find("Collider").GetComponent<MeshCollider>();
                Assert.That(hull, Is.Not.Null);
                Assert.That(penalty.bodyCollider, Is.EqualTo(hull));
                Assert.That(hull.convex, Is.True);
                Assert.That(hull.sharedMesh, Is.Not.Null);
                Assert.That(hull.sharedMesh.vertexCount, Is.EqualTo(18));
                Assert.That(Vector3.Distance(hull.sharedMesh.bounds.min, new Vector3(-.9f, .125f, -3.5f)), Is.LessThan(.00001f));
                Assert.That(Vector3.Distance(hull.sharedMesh.bounds.max, new Vector3(.9f, .95f, 1.15f)), Is.LessThan(.00001f));
                var dash = root.GetComponentInChildren<DashboardDisplay>(true);
                Assert.That(dash.normalDisplay.activeSelf, Is.True);
                Assert.That(dash.collisionDisplay.activeSelf, Is.False);
                Assert.That(dash.collisionBar.transform.IsChildOf(dash.collisionDisplay.transform), Is.True);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }

    [Test]
    public void HorizontalPenaltyBarAndCountdownUseTheSameRemainingTime()
    {
        var root = PrefabUtility.LoadPrefabContents("Assets/Features/Onboard Displays/Mini Dash Display.prefab");
        try
        {
            var dash = root.GetComponent<DashboardDisplay>();
            Assert.That(dash.collisionBar, Is.Not.Null);
            Assert.That(dash.collisionCountdown, Is.Not.Null);
            Assert.That(dash.collisionDisplay.transform.Find("Underline"), Is.Null);
            var update = typeof(DashboardDisplay).GetMethod("UpdatePenaltyBar", Private);
            foreach (float seconds in new[] { 8f, 4f, 1.5f, .1f, 0f, -1f, 9f })
            {
                update.Invoke(dash, new object[] { seconds });
                Assert.That(dash.collisionCountdown.text, Is.EqualTo(Mathf.Max(0, seconds).ToString("0.0")));
                var rect = dash.collisionBar.rectTransform;
                Assert.That(rect.anchorMin, Is.EqualTo(Vector2.zero));
                Assert.That(rect.anchorMax.x, Is.EqualTo(Mathf.Clamp01(seconds / 8f)).Within(.00001));
                Assert.That(rect.anchorMax.y, Is.EqualTo(1));
                Assert.That(rect.offsetMin, Is.EqualTo(Vector2.zero));
                Assert.That(rect.offsetMax, Is.EqualTo(Vector2.zero));
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    [Test]
    public void PenaltyReplacesOnlyTheDeltaAndPreservesDrivingReadouts()
    {
        var root = PrefabUtility.LoadPrefabContents("Assets/Features/Onboard Displays/Mini Dash Display.prefab");
        try
        {
            var dash = root.GetComponent<DashboardDisplay>();
            // Prefab canvases are authored at zero scale until camera setup.
            dash.GetComponentInChildren<Canvas>().transform.localScale = Vector3.one;
            Canvas.ForceUpdateCanvases();
            var show = typeof(DashboardDisplay).GetMethod("ShowCollision", Private);
            foreach (bool active in new[] { true, false, true, false })
            {
                show.Invoke(dash, new object[] { active });
                Assert.That(dash.collisionDisplay.activeSelf, Is.EqualTo(active));
                Assert.That(dash.timeDifference.gameObject.activeInHierarchy, Is.EqualTo(!active));
                Assert.That(dash.speedMps.isActiveAndEnabled, Is.True);
                Assert.That(dash.gear.isActiveAndEnabled, Is.True);
                Assert.That(dash.drsImage.isActiveAndEnabled, Is.True);
                var warning = (RectTransform)dash.collisionDisplay.transform;
                foreach (var readout in new RectTransform[] { dash.speedMps.rectTransform, dash.gear.rectTransform })
                {
                    var corners = new Vector3[4];
                    readout.GetWorldCorners(corners);
                    var min = (Vector2)warning.InverseTransformPoint(corners[0]);
                    var max = (Vector2)warning.InverseTransformPoint(corners[2]);
                    Assert.That(warning.rect.Overlaps(Rect.MinMaxRect(min.x, min.y, max.x, max.y)), Is.False,
                        readout.name + " must not overlap the penalty footprint.");
                }
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    [UnityTest]
    public IEnumerator BodyContactRecordsWithoutPenaltyAndTrackExitLimitsPower([ValueSource(nameof(Scenes))] string scene)
    {
        EditorSceneManager.OpenScene(scene);
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        {
            camera.autoInitializeVR = false;
            camera.forceDeviceTrackingMode = false;
        }
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        // Isolate contact tests from each circuit's spawn geometry before physics starts.
        var sourceCar = Object.FindObjectOfType<Perrinn424CarController>();
        sourceCar.transform.position += Vector3.up * 50;
        yield return new EnterPlayMode();
        yield return null;
        // Create captured test state after the Editor's domain reload. Compiler
        // generated closure objects cannot survive EnterPlayMode serialization.
        yield return ExerciseContact(scene);
        yield return new ExitPlayMode();
    }

    static IEnumerator ExerciseContact(string scene)
    {
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        Assert.That(car, Is.Not.Null, "Driving car must be active after entering Play Mode: " + scene);
        var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
        Assert.That(penalty, Is.Not.Null, "Driving car must inherit the shared penalty component.");
        var dash = car.GetComponentInChildren<DashboardDisplay>(true);
        Assert.That(dash, Is.Not.Null);
        var rigidbody = car.GetComponent<Rigidbody>();
        float oldTime = Time.timeScale;
        Assert.That(InputManager.instance, Is.Not.Null, "Scene input manager must initialize before driving.");
        bool oldFFB = InputManager.instance.runtime.disableForceFeedback;
        GameObject wall = null;
        GameObject marker = null;
        int solidContacts = 0;
        int recordedContacts = 0;
        Action countRecordedContacts = () => recordedContacts++;
        Action countSolidContacts = () => solidContacts++;
        float segmentLimiter = .8f;
        int requestedGear = 1;
        int retarder = 0;
        float contactSpeed = 0;
        Action inputs = () => {
            // Supply controlled pre-impact velocity and keep the contact
            // fixture alongside the moving car, clear of the wheels.
            rigidbody.velocity = car.transform.forward * contactSpeed;
            if (wall != null) wall.transform.SetPositionAndRotation(
                car.transform.TransformPoint(SideContact), car.transform.rotation);
            car.mguLimiter = segmentLimiter;
            car.data.Set(Channel.Custom, Perrinn424Data.EnableProcessedInput, 1);
            car.data.Set(Channel.Custom, Perrinn424Data.InputThrottlePosition, 8000);
            car.data.Set(Channel.Custom, Perrinn424Data.InputBrakePosition, 0);
            car.data.Set(Channel.Custom, Perrinn424Data.InputGear, requestedGear);
            car.data.Set(Channel.Custom, Perrinn424Data.InputLiftAndCoast, retarder);
        };
        try
        {
            InputManager.instance.runtime.disableForceFeedback = true;
            foreach (var autopilot in car.GetComponentsInChildren<BaseAutopilot>()) autopilot.enabled = false;
            rigidbody.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionY;
            rigidbody.useGravity = false;
            rigidbody.sleepThreshold = 0;
            rigidbody.WakeUp();
            car.onBeforeUpdateBlocks += inputs;
            Time.timeScale = 1;
            yield return NextPhysicsStep();
            Assert.That(penalty.RemainingSeconds, Is.Zero, "No collision means no penalty.");
            Assert.That(dash.normalDisplay.activeSelf, Is.True);
            CheckPowertrains(car, .8f);
            if (scene == Scenes[0] && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                Capture(dash, "mini-dash-normal");

            car.onRawCollision += countSolidContacts;
            penalty.BodyContact += countRecordedContacts;
            // Timing/sensor triggers remain unrelated to the penalty.
            wall = CreateWall(car);
            wall.GetComponent<BoxCollider>().isTrigger = true;
            yield return NextPhysicsStep();
            yield return NextPhysicsStep();
            Assert.That(penalty.RemainingSeconds, Is.Zero, "Unmarked triggers must not penalize the car.");
            Assert.That(recordedContacts, Is.Zero, "Unmarked triggers must not invalidate a lap.");
            Object.Destroy(wall);
            wall = null;
            yield return NextPhysicsStep();

            // Real solid contact still reaches the car at rest, without a penalty.
            wall = CreateWall(car);
            yield return NextPhysicsStep();
            yield return NextPhysicsStep();
            yield return null;
            Assert.That(solidContacts, Is.GreaterThan(0), "Low-speed physical collisions must remain active.");
            Assert.That(recordedContacts, Is.GreaterThan(0), "Low-speed body contact must invalidate a lap.");
            Assert.That(penalty.RemainingSeconds, Is.Zero);
            Assert.That(dash.collisionDisplay.activeSelf, Is.False);
            CheckPowertrains(car, .8f);
            Object.Destroy(wall);
            wall = null;
            yield return NextPhysicsStep();
            solidContacts = 0;

            foreach (var direction in new[] { Vector3.forward, Vector3.back, Vector3.right })
            foreach (float speedKph in new[] { 0f, 19.99f, 20f, 30f, 200f })
            {
                rigidbody.velocity = direction * (speedKph / 3.6f);
                penalty.FixedUpdateVehicle();
                int before = recordedContacts;
                penalty.RegisterBodyContact(penalty.bodyCollider);
                Assert.That(recordedContacts, Is.EqualTo(before + 1), "Contact must still invalidate the lap at every speed.");
                Assert.That(penalty.RemainingSeconds, Is.Zero, "Body contact must not start a power penalty at any speed or direction.");
            }
            contactSpeed = 30f / 3.6f;
            yield return NextPhysicsStep();

            if (scene == Scenes[0])
            {
                using (var opponent = Drive424SharedCloneFixture.Create(car))
                {
                    opponent.Input.Collisions.enabled = false;
                    var opponentPenalty = opponent.Car.GetComponent<Perrinn424CollisionPenalty>();
                    var opponentBody = opponent.Car.GetComponent<Rigidbody>();
                    // Isolate body-to-body contact from the tire solver's contact cache.
                    foreach (var collider in opponent.Root.GetComponentsInChildren<MeshCollider>())
                        if (collider != opponentPenalty.bodyCollider) collider.enabled = false;
                    opponentBody.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionY;
                    opponentBody.useGravity = false;
                    opponentBody.position = car.transform.TransformPoint(new Vector3(1.76f, 0, 0));
                    opponentBody.velocity = rigidbody.velocity;
                    opponentPenalty.FixedUpdateVehicle();
                    int opponentContacts = 0;
                    opponentPenalty.BodyContact += () => opponentContacts++;
                    recordedContacts = 0;
                    Physics.SyncTransforms();
                    Physics.IgnoreCollision(penalty.bodyCollider, opponentPenalty.bodyCollider, false);
                    for (int i = 0; i < 10 && (recordedContacts == 0 || opponentContacts == 0); i++)
                        yield return NextPhysicsStep();
                    Assert.That(recordedContacts, Is.GreaterThan(0), "Car contact must still invalidate the local lap.");
                    Assert.That(opponentContacts, Is.GreaterThan(0), "Both cars must detect the physical contact.");
                    Assert.That(penalty.RemainingSeconds, Is.Zero, "The local car must have no contact penalty.");
                    Assert.That(opponentPenalty.RemainingSeconds, Is.Zero, "The other car must have no contact penalty.");
                    // Let the tire solver clear its references before destroying the other car.
                    opponentBody.position += car.transform.right * 20f;
                    Physics.SyncTransforms();
                    yield return NextPhysicsStep();
                    yield return NextPhysicsStep();
                }
                solidContacts = 0;
            }

            // Exercise the existing marker trigger handler, without a solid collider.
            recordedContacts = 0;
            marker = new GameObject("Pass-through penalty marker");
            marker.transform.SetPositionAndRotation(car.transform.TransformPoint(SideContact), car.transform.rotation);
            var markerCollider = marker.AddComponent<BoxCollider>();
            markerCollider.size = new Vector3(.1f, 2, .3f);
            markerCollider.isTrigger = true;
            marker.AddComponent<Perrinn424.LeMans.LeMansTrackLimitMarker>();
            Physics.SyncTransforms();
            for (int i = 0; i < 10 && recordedContacts == 0; i++) yield return NextPhysicsStep();
            yield return null;
            Assert.That(penalty.RemainingSeconds, Is.Zero);
            Assert.That(markerCollider.enabled, Is.False, "The marker handler must process the real trigger contact.");
            Assert.That(solidContacts, Is.Zero, "A pass-through marker must not produce a solid contact/impulse.");
            Assert.That(recordedContacts, Is.GreaterThan(0), "Marker contact must invalidate a lap.");
            CheckPowertrains(car, .8f);
            Assert.That(dash.collisionDisplay.activeSelf, Is.False);
            Object.Destroy(marker);
            marker = null;
            penalty.enabled = false;
            penalty.enabled = true;
            yield return NextPhysicsStep();

            // Sustained solid contact records the lap without starting a restriction.
            recordedContacts = 0;
            wall = CreateWall(car);
            for (int i = 0; i < 10 && recordedContacts == 0; i++) yield return NextPhysicsStep();
            Assert.That(recordedContacts, Is.GreaterThan(0));
            yield return SimulatedSeconds(.3f);
            Assert.That(penalty.RemainingSeconds, Is.Zero);
            CheckPowertrains(car, .8f);
            Assert.That(dash.collisionDisplay.activeSelf, Is.False);

            // Isolate the track state machine from spawn geometry; circuit tests cover real probes.
            typeof(Perrinn424CollisionPenalty).GetField("m_trackColliders", Private).SetValue(penalty, null);
            void SampleTrack(bool onTrack, float now) => typeof(Perrinn424CollisionPenalty)
                .GetMethod("UpdateTrackLimits", Private).Invoke(penalty, new object[] { onTrack, now });
            SampleTrack(true, Time.time - 2);
            SampleTrack(false, Time.time - 2);
            SampleTrack(true, Time.time);
            yield return NextPhysicsStep();
            yield return null;
            CheckPowertrains(car, segmentLimiter);
            // Reapplying a setup during a live track penalty must neither bypass it nor overwrite the asset.
            if (scene == Scenes[0]) {
                var originalMap = car.torqueMap;
                var editedMap = Object.Instantiate((DualMguTorqueMapAsset)originalMap);
                try {
                    editedMap.settings.packPowerMax = 600f;
                    car.SetTorqueMap(editedMap);
                    yield return NextPhysicsStep();
                    CheckPowertrains(car, segmentLimiter);
                    Assert.That(editedMap.settings.packPowerMax, Is.EqualTo(600f));
                    Assert.That(editedMap.settings.unrestrictedPowerFront, Is.EqualTo(900f));
                } finally { car.SetTorqueMap(originalMap); Object.DestroyImmediate(editedMap); }
            }
            Assert.That(car.throttlePosition, Is.EqualTo(.8f).Within(.001f));
            Assert.That(dash.collisionDisplay.activeSelf, Is.True);
            Assert.That(dash.normalDisplay.activeSelf, Is.False);
            Assert.That(dash.collisionDisplay.GetComponentsInChildren<UnityEngine.UI.Text>().Select(label => label.text),
                Does.Contain("TRACK LIMITS"));
            // Exercise actual vehicle channels while the penalty is showing.
            // No physics step occurs between these writes and the display refresh.
            var vehicleData = car.data.Get(Channel.Vehicle);
            int savedSpeed = vehicleData[VehicleData.Speed];
            int savedGear = vehicleData[VehicleData.GearboxGear];
            int savedShifting = vehicleData[VehicleData.GearboxShifting];
            int savedDrs = car.data.Get(Channel.Custom, Perrinn424Data.DrsPosition);
            try
            {
                foreach (int gear in new[] { 1, 0, -1 })
                {
                    car.data.Set(Channel.Vehicle, VehicleData.Speed, 42000 + gear * 1000);
                    car.data.Set(Channel.Vehicle, VehicleData.GearboxGear, gear);
                    car.data.Set(Channel.Vehicle, VehicleData.GearboxShifting, gear == 0 ? 1 : 0);
                    car.data.Set(Channel.Custom, Perrinn424Data.DrsPosition, gear == -1 ? 0 : 1000);
                    typeof(DashboardDisplay).GetField("m_elapsed", Private).SetValue(dash, float.MaxValue);
                    dash.UpdateVehicle();
                    Assert.That(dash.speedMps.text, Is.EqualTo((42 + gear).ToString()));
                    Assert.That(dash.gear.text, Is.EqualTo(gear > 0 ? "D" : gear == 0 ? "N" : "R"));
                    Assert.That(dash.gear.isActiveAndEnabled, Is.True);
                    Assert.That(dash.drsImage.color.a, Is.EqualTo(gear == -1 ? 0 : 1));
                    Assert.That(dash.frontPowerCutImage.enabled, Is.False);
                    Assert.That(dash.rearPowerCutImage.enabled, Is.False);
                    if (scene == Scenes[0] && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                        Capture(dash, "mini-dash-penalty-" + dash.gear.text);
                }
            }
            finally
            {
                car.data.Set(Channel.Vehicle, VehicleData.Speed, savedSpeed);
                car.data.Set(Channel.Vehicle, VehicleData.GearboxGear, savedGear);
                car.data.Set(Channel.Vehicle, VehicleData.GearboxShifting, savedShifting);
                car.data.Set(Channel.Custom, Perrinn424Data.DrsPosition, savedDrs);
            }
            // Capture the initial warning once: headless EditMode does not repaint
            // Game View continuously. Countdown, pause and expiry are asserted below.
            if (scene == Scenes[0] && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                Capture(dash, "track-limits-4-seconds");

            penalty.UpdateFalseStart(true, false, Time.time - 4);
            yield return NextPhysicsStep();
            yield return null;
            CheckPowertrains(car, segmentLimiter);
            segmentLimiter = .05f;
            yield return NextPhysicsStep();
            CheckPowertrains(car, .05f);
            segmentLimiter = .8f;
            yield return NextPhysicsStep();
            CheckPowertrains(car, segmentLimiter);
            Assert.That(dash.collisionDisplay.GetComponentsInChildren<UnityEngine.UI.Text>().Select(label => label.text),
                Does.Contain("FALSE START"));
            if (scene == Scenes[0] && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                Capture(dash, "false-start-8-seconds");
            penalty.ClearFalseStart();
            yield return NextPhysicsStep();
            CheckPowertrains(car, segmentLimiter);

            // The penalty must preserve segment, reverse and lift-and-coast speed restrictions.
            segmentLimiter = .2f;
            yield return NextPhysicsStep();
            CheckPowertrains(car, segmentLimiter);
            segmentLimiter = .8f;
            requestedGear = -1;
            yield return NextPhysicsStep();
            CheckPowertrains(car, car.reverseGearLimiter);
            requestedGear = 1;
            retarder = 1;
            yield return NextPhysicsStep();
            CheckPowertrains(car, 0);
            retarder = 0;

            // Body contact at every speed leaves the track countdown running unchanged.
            contactSpeed = 19f / 3.6f;
            yield return SimulatedSeconds(.3f);
            contactSpeed = 30f / 3.6f;
            float beforeContact = penalty.RemainingSeconds;
            yield return SimulatedSeconds(.3f);
            Assert.That(penalty.RemainingSeconds, Is.InRange(beforeContact - .6f, beforeContact - .2f));
            Assert.That(dash.collisionDisplay.activeSelf, Is.True);
            CheckPowertrains(car, segmentLimiter);
            Object.Destroy(wall);
            wall = null;
            yield return SimulatedSeconds(1.1f);
            Assert.That(penalty.RemainingSeconds, Is.InRange(1.5f, 2.6f));
            yield return null;
            Assert.That(dash.collisionBar.rectTransform.anchorMax.x * Perrinn424CollisionPenalty.MaximumTrackPenaltySeconds,
                Is.EqualTo(penalty.RemainingSeconds).Within(.05f));

            Time.timeScale = 0;
            float paused = penalty.RemainingSeconds;
            yield return RealSeconds(.15f);
            Assert.That(penalty.RemainingSeconds, Is.EqualTo(paused));
            Time.timeScale = 1;
            wall = CreateWall(car);
            yield return NextPhysicsStep();
            yield return NextPhysicsStep();
            Assert.That(penalty.RemainingSeconds, Is.LessThan(paused), "New body contact must not restart the track countdown.");

            penalty.enabled = false;
            yield return NextPhysicsStep();
            yield return null;
            CheckPowertrains(car, .8f);
            Assert.That(dash.normalDisplay.activeSelf, Is.True);
            penalty.enabled = true;
            yield return NextPhysicsStep();
            yield return NextPhysicsStep();
            Assert.That(penalty.RemainingSeconds, Is.Zero, "Re-enabling contact detection must not apply a power penalty.");
            Assert.That(car.onRawCollision.GetInvocationList().Count(action => ReferenceEquals(action.Target, penalty)), Is.EqualTo(1));

            Object.Destroy(wall);
            wall = null;
            yield return SimulatedSeconds(4.15f);
            yield return null;
            Assert.That(penalty.RemainingSeconds, Is.Zero);
            CheckPowertrains(car, .8f);
            Assert.That(dash.normalDisplay.activeSelf, Is.True);
            Assert.That(dash.collisionDisplay.activeSelf, Is.False);
        }
        finally
        {
            car.onBeforeUpdateBlocks -= inputs;
            car.onRawCollision -= countSolidContacts;
            penalty.BodyContact -= countRecordedContacts;
            if (marker != null) Object.Destroy(marker);
            if (wall != null) Object.Destroy(wall);
            Time.timeScale = oldTime;
            InputManager.instance.runtime.disableForceFeedback = oldFFB;
        }
    }

    static IEnumerator NextPhysicsStep()
    {
        float previous = Time.fixedTime;
        double deadline = EditorApplication.timeSinceStartup + 5;
        while (Time.fixedTime <= previous && EditorApplication.timeSinceStartup < deadline) yield return null;
        Assert.That(Time.fixedTime, Is.GreaterThan(previous), "Physics must advance in Play Mode.");
    }

    static IEnumerator SimulatedSeconds(float seconds)
    {
        float end = Time.time + seconds;
        double deadline = EditorApplication.timeSinceStartup + 10;
        while (Time.time < end && EditorApplication.timeSinceStartup < deadline) yield return null;
        Assert.That(Time.time, Is.GreaterThanOrEqualTo(end), "Simulation time must advance.");
    }

    static IEnumerator RealSeconds(float seconds)
    {
        double end = EditorApplication.timeSinceStartup + seconds;
        while (EditorApplication.timeSinceStartup < end) yield return null;
    }

    static GameObject CreateWall(Perrinn424CarController car)
    {
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "Collision penalty test wall";
        wall.transform.SetPositionAndRotation(car.transform.TransformPoint(SideContact), car.transform.rotation);
        // Keep the contact fixture clear of the wheel colliders.
        wall.transform.localScale = new Vector3(.1f, .1f, .3f);
        Physics.SyncTransforms();
        return wall;
    }

    static void CheckPowertrains(Perrinn424CarController car, float limiter)
    {
        foreach (string name in new[] { "m_frontPowertrain", "m_rearPowertrain" })
        {
            var train = typeof(Perrinn424CarController).GetField(name, Private).GetValue(car);
            var mgu = (MguCore)train.GetType().GetField("mgu").GetValue(train);
            Assert.That(mgu.limiterInput, Is.EqualTo(limiter).Within(.0001f), name);
            bool restricted = car.GetComponent<Perrinn424CollisionPenalty>().RemainingSeconds > 0;
            var power = typeof(Perrinn424CarController).GetField("m_penaltyPower", Private).GetValue(car);
            Assert.That((bool)power.GetType().GetProperty("Active").GetValue(power), Is.EqualTo(restricted));
            var provider = (MguTorqueProvider)power.GetType().GetProperty(name == "m_frontPowertrain" ? "Front" : "Rear").GetValue(power);
            var drive = provider.MguTorque(1000f, .96f, 1f, 0f, 1f, 0f, 1f);
            if (restricted) {
                Assert.That(drive.Item2, Is.LessThanOrEqualTo(100001f), "Shared penalties cap each balanced axle's power.");
                Assert.That(drive.Item1, Is.LessThanOrEqualTo(767.365f), "Shared penalties reduce both axle torque ceilings to 25%.");
            } else Assert.That(drive.Item1, Is.GreaterThan(767.365f), "Normal torque returns after the penalty.");
            Assert.That(mgu.throttleInput, Is.EqualTo(.8f).Within(.001f), "Throttle input must remain unchanged.");
        }
    }

    static void Capture(DashboardDisplay dash, string name)
    {
        Canvas.ForceUpdateCanvases();
        var camera = dash.GetComponentInChildren<Camera>();
        var lcd = dash.vehicle.GetComponentsInChildren<MeshFilter>().Single(filter => filter.name == "LCD Screen"
            && filter.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_EmissionMap") == camera.targetTexture);
        var uvMin = new Vector2(lcd.sharedMesh.uv.Min(uv => uv.x), lcd.sharedMesh.uv.Min(uv => uv.y));
        var uvMax = new Vector2(lcd.sharedMesh.uv.Max(uv => uv.x), lcd.sharedMesh.uv.Max(uv => uv.y));
        if (dash.collisionDisplay.activeSelf)
            foreach (var label in dash.collisionDisplay.GetComponentsInChildren<UnityEngine.UI.Text>())
            {
                Assert.That(label.cachedTextGenerator.characterCountVisible, Is.GreaterThan(0), label.name + " must actually render text.");
                var corners = new Vector3[4];
                label.rectTransform.GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    var point = camera.WorldToViewportPoint(corner);
                    Assert.That(point.x, Is.InRange(uvMin.x, uvMax.x), label.name + " must fit the physical LCD width.");
                    Assert.That(point.y, Is.InRange(uvMin.y, uvMax.y), label.name + " must fit the physical LCD height.");
                }
            }
        // Batch EditMode tests do not continuously repaint Game View. Render the
        // already-verified physical-screen layout before reading its pixels.
        camera.Render();
        var panel = dash.transform.Find("Canvas/Display") as RectTransform;
        var screenCorners = new Vector3[4];
        panel.GetWorldCorners(screenCorners);
        var bottom = camera.WorldToViewportPoint(screenCorners[0]);
        var top = camera.WorldToViewportPoint(screenCorners[2]);
        Assert.That(bottom.x, Is.EqualTo(uvMin.x).Within(.002f), "Use the LCD width.");
        Assert.That(bottom.y, Is.EqualTo(uvMin.y).Within(.002f), "Use the LCD bottom edge.");
        Assert.That(top.x, Is.EqualTo(uvMax.x).Within(.002f), "Use the LCD width.");
        Assert.That(top.y, Is.EqualTo(uvMax.y).Within(.002f), "Use the LCD top edge.");
        var target = camera.targetTexture;
        var old = RenderTexture.active;
        var sample = new Rect(uvMin.x * target.width, uvMin.y * target.height, (uvMax.x - uvMin.x) * target.width, (uvMax.y - uvMin.y) * target.height);
        var pixels = new Texture2D(Mathf.FloorToInt(sample.width), Mathf.FloorToInt(sample.height), TextureFormat.RGB24, false);
        try
        {
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(sample.x, sample.y, pixels.width, pixels.height), 0, 0);
            pixels.Apply();
            string output = Environment.GetEnvironmentVariable("DRIVE424_MINI_DASH_PROOF")
                ?? "/private/tmp/drive424-collision-review/penalty";
            Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
            if (dash.collisionDisplay.activeSelf) CapturePhysicalLcd(lcd, output, name);
        }
        finally
        {
            RenderTexture.active = old;
            Object.DestroyImmediate(pixels);
        }
    }

    static void CapturePhysicalLcd(MeshFilter lcd, string output, string name)
    {
        GameObject screen = null;
        GameObject cameraObject = null;
        var previous = RenderTexture.active;
        var image = new Texture2D(1256, 554, TextureFormat.RGB24, false);
        var texture = new RenderTexture(1256, 554, 24);
        Camera camera = null;
        try
        {
            screen = new GameObject("Physical mini LCD", typeof(MeshFilter), typeof(MeshRenderer));
            screen.layer = 31;
            screen.transform.SetPositionAndRotation(lcd.transform.position, lcd.transform.rotation);
            screen.transform.localScale = lcd.transform.lossyScale;
            screen.GetComponent<MeshFilter>().sharedMesh = lcd.sharedMesh;
            screen.GetComponent<MeshRenderer>().sharedMaterials = lcd.GetComponent<MeshRenderer>().sharedMaterials;
            cameraObject = new GameObject("Physical LCD review camera", typeof(Camera));
            camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 1 << 31;
            camera.orthographic = true;
            texture.Create();
            camera.targetTexture = texture;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = .001f;
            camera.farClipPlane = 2;
            var center = screen.GetComponent<MeshRenderer>().bounds.center;
            var normal = screen.transform.TransformDirection(lcd.sharedMesh.normals[0]).normalized;
            var up = Vector3.ProjectOnPlane(lcd.transform.root.up, normal).normalized;
            camera.transform.SetPositionAndRotation(center + normal * .5f, Quaternion.LookRotation(-normal, up));
            var vertices = lcd.sharedMesh.vertices.Select(v => camera.transform.InverseTransformPoint(screen.transform.TransformPoint(v))).ToArray();
            float width = vertices.Max(v => v.x) - vertices.Min(v => v.x);
            float height = vertices.Max(v => v.y) - vertices.Min(v => v.y);
            camera.orthographicSize = Mathf.Max(height, width / camera.aspect) * .515f;
            camera.Render();
            GL.Flush();
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.Combine(output, name + "-physical-lcd.png"), image.EncodeToPNG());
            int amberPixels = image.GetPixels32().Count(c => c.r > 60 && c.r > c.g * 1.2f && c.g > c.b * 1.2f);
            Assert.That(amberPixels, Is.GreaterThan(100), "The warning must render on the physical LCD mesh, with the horizontal remaining-time bar.");
        }
        finally
        {
            RenderTexture.active = previous;
            if (camera != null) camera.targetTexture = null;
            texture.Release();
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(image);
            if (cameraObject != null) Object.DestroyImmediate(cameraObject);
            if (screen != null) Object.DestroyImmediate(screen);
        }
    }
}
