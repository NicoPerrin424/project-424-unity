using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Perrinn.Drive424;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using VehiclePhysics.InputManagement;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn424
{
    public sealed class GoodwoodRunTests
    {
        [Test]
        public void GateRequiresForwardCrossingInsideItsWidth()
        {
            var gate = new GameObject("Gate");
            try
            {
                Assert.That(GoodwoodRun.Crosses(gate.transform, 6, new Vector3(0, 0, -2), Vector3.forward, out var fraction), Is.True);
                Assert.That(fraction, Is.EqualTo(2f / 3f).Within(.00001f));
                Assert.That(GoodwoodRun.Crosses(gate.transform, 6, Vector3.forward, Vector3.back, out _), Is.False);
                Assert.That(GoodwoodRun.Crosses(gate.transform, 6, new Vector3(4, 0, -1), new Vector3(4, 0, 1), out _), Is.False);
            }
            finally { Object.DestroyImmediate(gate); }
        }

        [Test]
        public void StagingAndVergeUseDifferentLeMansSurfaces()
        {
            EditorSceneManager.OpenScene(SetupGoodwoodScene.ScenePath);
            var run = Object.FindObjectOfType<GoodwoodRun>();
            var transponder = run.car.GetComponent<Transponder>();
            Physics.SyncTransforms();
            var road = GameObject.Find("GunnarRoad").GetComponent<MeshCollider>();
            Assert.That(road.Raycast(new Ray(run.staging.position + Vector3.up, Vector3.down), out var asphalt, 5), Is.True);
            Assert.That(transponder.trackMaterials, Is.EqualTo(new[] { asphalt.collider.sharedMaterial }));
            Assert.That(asphalt.collider.sharedMaterial.name, Is.EqualTo("Asphalt"));
            var grass = GameObject.Find("GunnarUnderlay").GetComponent<MeshCollider>();
            Assert.That(grass.sharedMaterial.name, Is.EqualTo("Grass"));
            Assert.That(GameObject.Find("Goodwood Ground Materials").GetComponent<VehiclePhysics.VPGroundMaterialManager>(), Is.Not.Null);
            Assert.That(Object.FindObjectsOfType<LapTimer>().Length, Is.EqualTo(1));
            var writer = run.car.transform.Find("TelemetryLapWriter");
            Assert.That(writer.gameObject.activeInHierarchy, Is.True);
            var autopilot = run.car.GetComponentInChildren<AutopilotSystem.Autopilot>();
            Assert.That(autopilot.HasReference, Is.True);
            Assert.That(autopilot.Duration, Is.EqualTo(32.416458f).Within(.001f));
            Assert.That(autopilot.GetComponent<AutopilotSystem.AutopilotInputController>().enabled, Is.True);
            Assert.That(run.gates[0].InverseTransformPoint(run.car.transform.position).z, Is.EqualTo(-1.4f).Within(.03f));
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator DrivesAndReturnsToStaging()
        {
            EditorSceneManager.OpenScene(SetupGoodwoodScene.ScenePath);
            foreach (var output in Object.FindObjectsOfType<MotionSystemsPlatform>(true))
                output.enabled = false;
            foreach (var particles in Object.FindObjectsOfType<ParticleSystemRenderer>(true))
                particles.enabled = false;
            Object.FindObjectOfType<GoodwoodRun>().car.transform.Find("TelemetryLapWriter").gameObject.SetActive(false);
            yield return new EnterPlayMode();
            yield return VerifyDrive();
            yield return new ExitPlayMode();
        }

        static IEnumerator VerifyDrive()
        {
            var run = Object.FindObjectOfType<GoodwoodRun>();
            yield return FinishInitialStart(run);
            var autopilot = run.car.GetComponentInChildren<Autopilot>();
            var body = run.car.GetComponent<Rigidbody>();
            var controls = autopilot.GetComponent<AutopilotInputController>();
            Assert.That(autopilot.HasReference && controls.enabled, Is.True);
            Assert.That(autopilot.IsOn, Is.False);
            Assert.That(autopilot.Duration, Is.EqualTo(32.416458f).Within(.001f));
            float finish = 0;
            bool bodyContact = false;
            run.car.GetComponent<Perrinn424CollisionPenalty>().BodyContact += () => bodyContact = true;
            bool valid = false;
            run.timer.onLap += (time, wasValid, splits, _) => { finish = time; valid = wasValid; };
            for (float until = Time.time + .4f; Time.time < until;) yield return null;
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn, Is.True);
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.True);
            float deadline = Time.time + 55f;
            while (finish == 0f && Time.time < deadline && autopilot.IsOn) yield return null;
            Debug.Log($"Goodwood autopilot finished in {finish:F3} seconds.");
            Assert.That(finish, Is.InRange(30f, 50f));
            Assert.That(valid, Is.True);
            Assert.That(bodyContact, Is.False);
            deadline = Time.time + 20f;
            while (Vector3.Distance(body.position, run.staging.position) > 2f && Time.time < deadline) yield return null;
            Assert.That(Vector3.Distance(body.position, run.staging.position), Is.LessThan(2f));
            Assert.That(autopilot.IsOn, Is.False);
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.False);
            yield return WaitUntilOrFail(() => run.car.RaceGridHold?.Invoke() != true, 20f);
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn, Is.True);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Actual424RecordsSplitsAndContinuesGripPlanAfterReturningToStart()
        {
            EditorSceneManager.OpenScene(SetupGoodwoodScene.ScenePath);
            foreach (var output in Object.FindObjectsOfType<MotionSystemsPlatform>(true))
                output.enabled = false;
            foreach (var particles in Object.FindObjectsOfType<ParticleSystemRenderer>(true))
                particles.enabled = false;
            Object.FindObjectOfType<GoodwoodRun>().car.transform.Find("TelemetryLapWriter").gameObject.SetActive(false);
            yield return new EnterPlayMode();
            yield return VerifyRuns();
            yield return new ExitPlayMode();
        }

        [UnityTest, Timeout(15000)]
        public IEnumerator GreenDuringPhysicsLaunchesWithAcceleratorAlreadyHeld()
        {
            EditorSceneManager.OpenScene(SetupGoodwoodScene.ScenePath);
            foreach (var output in Object.FindObjectsOfType<MotionSystemsPlatform>(true)) output.enabled = false;
            Object.FindObjectOfType<GoodwoodRun>().car.transform.Find("TelemetryLapWriter").gameObject.SetActive(false);
            yield return new EnterPlayMode();
            yield return VerifyPhysicsGreen();
            yield return new ExitPlayMode();
        }

        static IEnumerator VerifyPhysicsGreen()
        {
            var run = Object.FindObjectOfType<GoodwoodRun>();
            var greenAt = typeof(GoodwoodRun).GetField("greenAt", BindingFlags.Instance | BindingFlags.NonPublic);
            yield return WaitUntilOrFail(() => (double)greenAt.GetValue(run) > 0, 5f);
            var car = run.car;
            var input = car.GetComponentInChildren<Perrinn424Input>();
            input.externalThrottle = 1;
            yield return WaitFor(.05f);
            Assert.That(car.throttlePosition, Is.Zero, "The countdown holds the car with the accelerator pressed.");
            bool changed = false;
            System.Action release = () => {
                if (changed) return;
                changed = true;
                greenAt.SetValue(run, Time.timeAsDouble - .01);
            };
            car.onBeforeUpdateBlocks += release;
            try {
                yield return WaitUntilOrFail(() => changed, 2f);
                yield return WaitFor(.1f);
                Assert.That(car.throttlePosition, Is.GreaterThan(.9f), "Green in the physics callback cannot latch the reset pedal-release safeguard.");
                yield return WaitFor(1f);
                Assert.That(car.GetComponent<Rigidbody>().velocity.magnitude, Is.GreaterThan(2f), "Launch needs no accelerator release or second press.");
            } finally { car.onBeforeUpdateBlocks -= release; input.externalThrottle = 0; }
        }

        [UnityTest, Timeout(15000)]
        public IEnumerator CancellingReturnReleasesPhysicsAndFeedbackAndCanRestart()
        {
            EditorSceneManager.OpenScene(SetupGoodwoodScene.ScenePath);
            foreach (var output in Object.FindObjectsOfType<MotionSystemsPlatform>(true)) output.enabled = false;
            Object.FindObjectOfType<GoodwoodRun>().car.transform.Find("TelemetryLapWriter").gameObject.SetActive(false);
            yield return new EnterPlayMode();
            yield return VerifyReturnCancellation();
            yield return new ExitPlayMode();
        }

        static IEnumerator VerifyReturnCancellation()
        {
            var run = Object.FindObjectOfType<GoodwoodRun>();
            yield return FinishInitialStart(run);
            var input = run.car.GetComponentInChildren<Perrinn424Input>();
            var actors = run.car.GetComponentsInChildren<Rigidbody>(true);
            var original = actors.Select(actor => actor.isKinematic).ToArray();
            var transitionField = typeof(GoodwoodRun).GetField("transition", BindingFlags.Instance | BindingFlags.NonPublic);
            for (int attempt = 0; attempt < 2; attempt++) {
                run.StartCoroutine("ReturnToStart");
                yield return WaitUntilOrFail(() => ((Drive424GridTransition)transitionField.GetValue(run)).Held, 4f);
                Assert.That(input.TransitionFeedbackGain, Is.Zero);
                if (attempt == 1) {
                    yield return WaitUntilOrFail(() => !((Drive424GridTransition)transitionField.GetValue(run)).Active, 3f);
                    Assert.That(((Drive424GridTransition)transitionField.GetValue(run)).Held, Is.True,
                        "Finishing the visual fade must not release the car before green.");
                    Assert.That(input.TransitionFeedbackGain, Is.Zero, "A revealed grid stays quiet until green.");
                }
                run.enabled = false;
                Assert.That(input.TransitionFeedbackGain, Is.EqualTo(1));
                Assert.That(run.car.RaceGridHold, Is.Null);
                for (int i = 0; i < actors.Length; i++) Assert.That(actors[i].isKinematic, Is.EqualTo(original[i]));
                run.enabled = true; // Also support disabling and re-enabling in the same frame.
                yield return null;
                Assert.That(run.car.GetComponents<Drive424TrafficDisplay>().Length, Is.EqualTo(1));

            }
        }

        static IEnumerator VerifyRuns()
        {
            var run = Object.FindObjectOfType<GoodwoodRun>();
            yield return FinishInitialStart(run);
            var car = run.car;
            var input = car.GetComponentInChildren<Perrinn424Input>();
            var body = car.GetComponent<Rigidbody>();
            Assert.That(run.timer.hasStarted, Is.False);
            run.timer.minLapTime = 0;
            var autopilot = car.GetComponentInChildren<AutopilotSystem.Autopilot>();
            var benchmark = ScriptableObject.CreateInstance<AutopilotSystem.RecordedLap>();
            benchmark.lapTime = 42.46f;
            benchmark.timingBenchmark = true;
            benchmark.sampleTimes = new List<float> { 0f, benchmark.lapTime };
            benchmark.samples = run.gates.Where((_, index) => index == 0 || index == run.gates.Length - 1)
                .Select(gate => new AutopilotSystem.Sample { position = gate.position }).ToList();
            autopilot.SelectReference(benchmark);
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn, Is.False);
            var controls = ScriptableObject.CreateInstance<AutopilotSystem.RecordedLap>();
            controls.lapTime = 32.416f;
            controls.frequency = 50f;
            controls.sampleTimes = new List<float> { 0f, controls.lapTime };
            controls.samples = new List<AutopilotSystem.Sample>
            {
                new AutopilotSystem.Sample { position = run.staging.position, rotation = run.staging.rotation, speed = 6f },
                new AutopilotSystem.Sample { position = run.gates[0].position, rotation = run.staging.rotation, speed = 6f }
            };
            benchmark.controlRecording = controls;
            autopilot.SelectReference(benchmark);
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn, Is.True, "The recorded controls can engage Autopilot with the benchmark selected.");
            Assert.That(autopilot.Duration, Is.EqualTo(42.46f), "The dashboard retains the GEN4 timing reference.");
            autopilot.ToggleStatus();
            int begins = 0;
            int finishes = 0;
            float[] observedSplits = null;
            bool valid = true;
            var sectors = new List<int>();
            run.timer.onBeginLap += () => begins++;
            run.timer.onSector += (index, _) => sectors.Add(index);
            run.timer.onLap += (time, isValid, splits, flags) =>
            {
                finishes++;
                valid = isValid;
                observedSplits = (float[])splits.Clone();
                Assert.That(observedSplits.Sum(), Is.EqualTo(time).Within(.02f));
                Assert.That(autopilot.DeltaTime, Is.EqualTo(time - benchmark.lapTime).Within(.001f));
            };

            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var kind = typeof(Perrinn424Input).GetProperty("SpecialTestKind", instance);
            kind.SetValue(input, System.Enum.Parse(kind.PropertyType, "TrackGrip"));
            var plan = typeof(Perrinn424Input).GetProperty("TrackGripTestPlan", instance).GetValue(input);
            plan.GetType().GetMethod("Set", instance).Invoke(plan, new object[] { 0, 1 });
            plan.GetType().GetMethod("Set", instance).Invoke(plan, new object[] { 1, 8 });
            var remove = plan.GetType().GetMethod("Remove", instance);
            remove.Invoke(plan, new object[] { 3 });
            remove.Invoke(plan, new object[] { 2 });
            var active = typeof(Perrinn424Input).GetProperty("SpecialTestActive", instance);
            var status = typeof(Perrinn424Input).GetProperty("SpecialTestStatus", instance);
            var toggle = new object[] { null };
            Assert.That(typeof(Perrinn424Input).GetMethod("ToggleSpecialTest", instance).Invoke(input, toggle),
                Is.True, () => (string)toggle[0]);
            var surface = ((VPGroundMaterialManager)car.groundMaterialManager).fallback;
            float baselineGrip = surface.grip;
            var startGrips = new List<float>();
            var finishGrips = new List<float>();
            run.timer.onBeginLap += () => startGrips.Add(surface.grip);
            run.timer.onLap += (_, __, ___, ____) => finishGrips.Add(surface.grip);

            yield return WaitFor(.35f);
            Assert.That(Vector3.Distance(body.position, run.staging.position), Is.LessThan(.65f));
            input.externalThrottle = .65f;
            yield return WaitUntilOrFail(() => begins == 1, 7f);
            input.externalThrottle = 0;
            run.timer.InvalidateLap();
            yield return CrossRemainingGates(run, body, sectors);
            Assert.That(finishes, Is.EqualTo(1));
            Assert.That(valid, Is.False, "Invalid runs still populate the lap history.");
            Assert.That(sectors, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(observedSplits.All(split => split > 0f), Is.True);
            Assert.That(run.timer.hasStarted, Is.False);
            Assert.That(begins, Is.EqualTo(1));

            // Coast beyond the old timed return, then use the driver's brake to stop.
            yield return WaitFor(1.4f);
            Assert.That(Vector3.Distance(body.position, run.staging.position), Is.GreaterThan(100f));
            Assert.That(body.velocity.magnitude, Is.GreaterThan(2f), "The car should still be moving in the runoff.");
            Assert.That(finishes, Is.EqualTo(1));
            input.externalBrake = 1f;
            yield return WaitUntilOrFail(() => body.velocity.magnitude < .25f, 5f);
            Assert.That(Vector3.Distance(body.position, run.staging.position), Is.GreaterThan(100f));

            yield return WaitUntilOrFail(() => Vector3.Distance(body.position, run.staging.position) < 3f, 5f);
            input.externalBrake = 0;
            input.externalThrottle = .65f;
            yield return WaitFor(2f);
            Vector3 staged = run.gates[0].InverseTransformPoint(body.position);
            Assert.That(staged.x, Is.InRange(-1.1f, 1.1f), "Return stays within the staging lane.");
            Assert.That(staged.z, Is.InRange(-2f, -.4f), "Return stays just behind the timing line.");
            Assert.That(body.velocity.magnitude, Is.LessThan(.6f));
            Assert.That(car.data.Get(Channel.Custom)[Perrinn424Data.BrakePosition], Is.EqualTo(500));
            Assert.That(begins, Is.EqualTo(1), "Held throttle must not launch the next run.");
            Assert.That(active.GetValue(input), Is.True, "The test stays armed through the return to staging.");
            double green = (double)typeof(GoodwoodRun).GetField("greenAt", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(run);
            Assert.That(green - Time.timeAsDouble, Is.InRange(10d, 15d), "Goodwood uses its own 15-second countdown after the fade.");
            Assert.That(input.TransitionFeedbackGain, Is.Zero, "Feedback stays muted until the held start releases.");
            var display = car.GetComponent<Drive424TrafficDisplay>();
            Assert.That(display, Is.Not.Null, "Goodwood reuses the desktop/VR race-light display.");
            float previousScale = Time.timeScale;
            double paused = Time.timeAsDouble;
            try {
                Time.timeScale = 0;
                float until = Time.realtimeSinceStartup + .15f;
                while (Time.realtimeSinceStartup < until) yield return null;
                Assert.That(Time.timeAsDouble, Is.EqualTo(paused).Within(.01), "The solo countdown pauses with driving.");
                Assert.That(car.RaceGridHold(), Is.True);
            } finally { Time.timeScale = previousScale; }
            yield return WaitUntilOrFail(() => Time.timeAsDouble >= green - 4.5, 16f);
            yield return null;
            var lights = (UnityEngine.UI.Image[])typeof(Drive424TrafficDisplay).GetField("raceLights",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(display);
            Assert.That(lights.Count(light => light.color.r > .8f && light.color.g < .5f), Is.EqualTo(1), "The final five lights match the race sequence.");
            Assert.That(begins, Is.EqualTo(1));
            Assert.That(body.velocity.magnitude, Is.LessThan(.01f), "The car cannot launch before green.");
            // The accelerator remains held throughout; green must release it without a pedal reset.
            yield return WaitUntilOrFail(() => begins == 2, 8f);
            Assert.That(Time.timeAsDouble, Is.GreaterThanOrEqualTo(green));
            Assert.That(car.RaceGridHold(), Is.False);
            Assert.That(finishes, Is.EqualTo(1));
            input.externalThrottle = 0;
            Assert.That(startGrips[0], Is.EqualTo(baselineGrip * .975f).Within(1e-6));
            Assert.That(startGrips[1], Is.EqualTo(baselineGrip * .8f).Within(1e-6));
            yield return CrossRemainingGates(run, body, sectors);
            Assert.That(finishes, Is.EqualTo(2));
            Assert.That(finishGrips, Is.EqualTo(startGrips), "Lap recording sees the setting used for each run.");
            Assert.That(active.GetValue(input), Is.False);
            Assert.That(status.GetValue(input), Is.EqualTo("Test complete · baseline restored"));
            Assert.That(surface.grip, Is.EqualTo(baselineGrip));
        }

        static IEnumerator CrossRemainingGates(GoodwoodRun run, Rigidbody body, List<int> sectors)
        {
            int completedSectors = sectors.Count;
            for (int i = 1; i < run.gates.Length; i++)
            {
                Transform gate = run.gates[i];
                Vector3 approach = gate.position - gate.forward * 1.5f;
                run.car.Reposition(approach, gate.rotation);
                body.velocity = Vector3.zero;
                Physics.SyncTransforms();
                float previousStep = Time.fixedTime;
                yield return WaitUntilOrFail(() => Time.fixedTime > previousStep, 2f);
                body.velocity = gate.forward * 18f;
                int expected = completedSectors + i;
                yield return WaitUntilOrFail(() => sectors.Count == expected, 2f);
            }
        }

        static IEnumerator FinishInitialStart(GoodwoodRun run)
        {
            var field = typeof(GoodwoodRun).GetField("greenAt", BindingFlags.Instance | BindingFlags.NonPublic);
            yield return WaitUntilOrFail(() => (double)field.GetValue(run) > 0, 5f);
            field.SetValue(run, Time.timeAsDouble + .01);
            yield return WaitUntilOrFail(() => run.car.RaceGridHold?.Invoke() != true, 2f);
        }

        static IEnumerator WaitFor(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        static IEnumerator WaitUntilOrFail(System.Func<bool> condition, float timeout)
        {
            float deadline = Time.realtimeSinceStartup + timeout;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "Goodwood run state did not advance.");
        }
    }
}
