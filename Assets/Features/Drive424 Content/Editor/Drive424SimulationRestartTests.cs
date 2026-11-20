using System.Collections;
using System.Linq;
using System.Reflection;
using EdyCommonTools;
using NUnit.Framework;
using Perrinn424;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SimulationRestartTests
    {
        static readonly string[] Circuits = { "Silverstone", "Nordschleife", "Le Mans", "Goodwood" };
        static void Prepare(string circuit)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 " + circuit + " Scene.unity");
            foreach (var output in Object.FindObjectsOfType<MotionSystemsPlatform>(true)) output.enabled = false;
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
        }
        [UnityTest, Timeout(60000)]
        public IEnumerator FullResetCoversReplacementAndTransfersSession([ValueSource(nameof(Circuits))] string circuit)
        {
            Prepare(circuit);
            yield return new EnterPlayMode();
            yield return VerifyReset(circuit);
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyReset(string circuit)
        {
            yield return null;
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var old = car;
            var input = car.GetComponentInChildren<Perrinn424Input>();
            string scenePath = car.gameObject.scene.path;
            var shortcut = Object.FindObjectOfType<SceneReload>();
            Assert.That(shortcut, Is.Not.Null);
            Assert.That(shortcut.enabled, Is.False, "The common restart owner replaces the vendor shortcut.");
            Drive424LiveConnection connection = null;
            if (circuit == "Silverstone") {
                connection = Drive424LiveConnection.CreateEditorEcho();
                Drive424LiveRuntime.AttachEditorEcho(car, connection);
            }
            bool coveredBeforeLoad = false;
            Drive424SimulationRestart.ReloadCircuit = () => ReloadCovered();
            IEnumerator ReloadCovered()
            {
                coveredBeforeLoad = input.TransitionFeedbackGain == 0;
                Assert.That(Time.timeScale, Is.Zero);
                EditorSceneManager.LoadSceneInPlayMode(scenePath,
                    new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
                var replacement = Object.FindObjectOfType<Perrinn424CarController>();
                Assert.That(replacement.GetComponentInChildren<Perrinn424Input>().TransitionFeedbackGain, Is.Zero,
                    "The scene-loaded hook mutes the replacement before loading/validation can yield a frame.");
                yield return null;
            }
            Assert.That(Drive424SimulationRestart.Request(), Is.True);
            Assert.That(Drive424SimulationRestart.Request(), Is.False, "Repeated requests coalesce.");
            float deadline = Time.realtimeSinceStartup + 15;
            bool sawReplacementMuted = false;
            while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartup < deadline) {
                yield return null;
                car = Object.FindObjectOfType<Perrinn424CarController>();
                if (old == null && car) {
                    float gain = car.GetComponentInChildren<Perrinn424Input>().TransitionFeedbackGain;
                    Assert.That(gain, Is.InRange(0f, 1f));
                    sawReplacementMuted |= gain == 0;
                }
            }
            Drive424SimulationRestart.ReloadCircuit = null;
            Drive424SimulationRestart.CanRestart = null;
            Assert.That(Drive424SimulationRestart.InProgress, Is.False);
            Assert.That(old == null, Is.True, "Full reset replaces the old car.");
            Assert.That(coveredBeforeLoad, Is.True);
            Assert.That(sawReplacementMuted, Is.True, "The replacement starts with zero feedback before fading in.");
            Assert.That(car.GetComponentInChildren<Perrinn424Input>().TransitionFeedbackGain, Is.EqualTo(1));
            if (connection != null) {
                Assert.That(car.GetComponent<Drive424LiveRuntime>().Connection, Is.SameAs(connection));
                Assert.That(connection.Running, Is.True);
            }
            if (circuit == "Goodwood") {
                var run = Object.FindObjectOfType<GoodwoodRun>();
                var field = typeof(GoodwoodRun).GetField("greenAt", BindingFlags.Instance | BindingFlags.NonPublic);
                deadline = Time.realtimeSinceStartup + 3;
                while ((double)field.GetValue(run) <= 0 && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That((double)field.GetValue(run) - Time.timeAsDouble, Is.InRange(14d, 15d));
                Assert.That(car.RaceGridHold(), Is.True);
                Assert.That(run.timer.hasStarted, Is.False);
            }
        }
        [UnityTest, Timeout(30000)]
        public IEnumerator InitialGoodwoodStartUsesTheSameFifteenSecondHold()
        {
            Prepare("Goodwood");
            yield return new EnterPlayMode();
            yield return VerifyInitialGoodwood();
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyInitialGoodwood()
        {
            var run = Object.FindObjectOfType<GoodwoodRun>();
            var input = run.car.GetComponentInChildren<Perrinn424Input>();
            input.externalThrottle = .65f;
            var field = typeof(GoodwoodRun).GetField("greenAt", BindingFlags.Instance | BindingFlags.NonPublic);
            float deadline = Time.realtimeSinceStartup + 5;
            while ((double)field.GetValue(run) <= 0 && Time.realtimeSinceStartup < deadline) yield return null;
            double green = (double)field.GetValue(run);
            Assert.That(green - Time.timeAsDouble, Is.InRange(14d, 15d));
            while (Time.timeAsDouble < green) {
                Assert.That(run.timer.hasStarted, Is.False);
                Assert.That(run.car.GetComponent<Rigidbody>().velocity.magnitude, Is.LessThan(.01f));
                yield return null;
            }
            deadline = Time.realtimeSinceStartup + 5;
            while (!run.timer.hasStarted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(run.timer.hasStarted, Is.True, "A held accelerator launches at green and timing starts at the beam.");
        }
        [UnityTest, Timeout(30000)]
        public IEnumerator FailureRestoresDrivingAndOwnerReenableKeepsShortcut()
        {
            Prepare("Silverstone");
            yield return new EnterPlayMode();
            yield return VerifyFailureAndReenable();
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyFailureAndReenable()
        {
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var controller = Object.FindObjectOfType<Drive424SimulationRestart>();
            var shortcut = Object.FindObjectOfType<SceneReload>();
            controller.enabled = false; controller.enabled = true;
            Assert.That(shortcut.enabled, Is.False);
            var hotkey = typeof(Drive424SimulationRestart).GetField("hotkey", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(hotkey.GetValue(controller), Is.EqualTo(shortcut.hotkey));
            Drive424SimulationRestart.CanRestart = () => false;
            Assert.That(Drive424SimulationRestart.Request(), Is.False, "Keys/menus cannot restart a packaged circuit during its initial load.");
            Drive424SimulationRestart.CanRestart = null;
            Drive424SimulationRestart.ReloadCircuit = FailLoad;
            LogAssert.Expect(LogType.Error, "Simulation restart failed: Synthetic restart failure");
            Assert.That(Drive424SimulationRestart.Request(), Is.True);
            float deadline = Time.realtimeSinceStartup + 5;
            while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(Drive424SimulationRestart.InProgress, Is.False);
            Assert.That(car, Is.Not.Null);
            Assert.That(Time.timeScale, Is.EqualTo(1));
            Assert.That(car.GetComponentInChildren<Perrinn424Input>().TransitionFeedbackGain, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<Drive424SimulationRestart>().Length, Is.EqualTo(1));
        }
        static IEnumerator FailLoad() { yield return null; throw new System.InvalidOperationException("Synthetic restart failure"); }
        [UnityTest, Timeout(30000)]
        public IEnumerator FullResetKeepsHeldAcceleratorSuppressedUntilPedalIsReleased()
        {
            Prepare("Silverstone");
            yield return new EnterPlayMode();
            yield return VerifyHeldAccelerator();
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyHeldAccelerator()
        {
            Assert.That(Drive424SimulationRestart.Request(), Is.True);
            float deadline = Time.realtimeSinceStartup + 10;
            var original = Object.FindObjectOfType<Perrinn424CarController>();
            Perrinn424CarController replacement = null;
            while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartup < deadline) {
                yield return null;
                var car = Object.FindObjectOfType<Perrinn424CarController>();
                if (!car || object.ReferenceEquals(car, original)) continue;
                replacement = car;
                car.GetComponentInChildren<Perrinn424Input>().externalThrottle = .8f;
                Assert.That(car.throttlePosition, Is.Zero, "Neither raw input nor speed control can bypass the covered restart.");
            }
            Assert.That(Drive424SimulationRestart.InProgress, Is.False);
            Assert.That(replacement, Is.Not.Null);
            var input = replacement.GetComponentInChildren<Perrinn424Input>();
            for (float until = Time.time + .2f; Time.time < until;) {
                yield return null;
                Assert.That(replacement.throttlePosition, Is.Zero, "Free driving waits for pedal release after a reset.");
            }
            input.externalThrottle = 0;
            for (float until = Time.time + .1f; Time.time < until;) yield return null;
            input.externalThrottle = .8f;
            for (float until = Time.time + .2f; Time.time < until;) yield return null;
            Assert.That(replacement.throttlePosition, Is.GreaterThan(.5f));
        }
        [UnityTearDown] public IEnumerator Cleanup()
        {
            Drive424SimulationRestart.ReloadCircuit = null;
            Drive424SimulationRestart.CanRestart = null;
            if (Application.isPlaying) yield return new ExitPlayMode();
        }
    }
}
