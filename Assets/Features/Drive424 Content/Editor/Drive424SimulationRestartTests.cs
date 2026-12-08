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
        [Test]
        public void ExternalDrivingCameraResolvesLocalCarWithOtherCarsPresent()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var local = new GameObject("Local car", typeof(Rigidbody)).AddComponent<Perrinn424CarController>();
            new GameObject("Remote car", typeof(Rigidbody)).AddComponent<Perrinn424CarController>();
            var rig = new GameObject("External driving rig", typeof(VehiclePhysics.VPCameraController));
            rig.GetComponent<VehiclePhysics.VPCameraController>().target = local.transform;
            var view = new GameObject("Driving camera", typeof(Camera));
            view.tag = "MainCamera"; view.transform.SetParent(rig.transform);
            var resolve = typeof(Drive424SimulationRestart).GetMethod("ResolveDriver", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(resolve.Invoke(null, null), Is.SameAs(local), "The camera target identifies the driver among multiplayer cars.");
            view.transform.SetParent(local.transform);
            Assert.That(resolve.Invoke(null, null), Is.SameAs(local), "A camera on the car keeps the same owner.");
            view.transform.SetParent(null);
            var views = new GameObject("Alternate views").AddComponent<Perrinn424.CameraSystem.CameraController>();
            views.mainCamera = view.GetComponent<Camera>(); views.tvCameraSystem = rig.transform;
            Assert.That(resolve.Invoke(null, null), Is.SameAs(local), "Detached physics/TV views retain the rig's driving target.");
            var logical = view.AddComponent<Drive424EditorCameraOwner>(); logical.Owner = local;
            rig.GetComponent<VehiclePhysics.VPCameraController>().target = null;
            Assert.That(resolve.Invoke(null, null), Is.SameAs(local), "Viewing another car in the Editor retains the local owner.");
            Object.DestroyImmediate(logical);
            Assert.That(resolve.Invoke(null, null), Is.Null, "An ambiguous scene must not choose an arbitrary car.");
            view.tag = "Untagged";
            Assert.That(resolve.Invoke(null, null), Is.Null, "A missing main camera cannot select a different car.");
            Object.DestroyImmediate(views.gameObject);
            Object.DestroyImmediate(local.gameObject);
            Assert.That(resolve.Invoke(null, null), Is.Not.Null, "Solo driving still supports the unique-car fallback.");
        }
        [UnityTest, Timeout(30000)]
        public IEnumerator SharedSessionResetKeepsRealTimeAcrossSceneReplacement()
        {
            Prepare("Silverstone");
            yield return new EnterPlayMode();
            yield return VerifyRealTimeReset();
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyRealTimeReset()
        {
            using var realTime = Perrinn424.Utilities.TimeScaleController.RequireRealTime();
            var original = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
            string path = original.gameObject.scene.path;
            bool checkedLoading = false;
            IEnumerator Reload()
            {
                Assert.That(Time.timeScale, Is.EqualTo(1), "Shared-session reload must not pause the clock.");
                EditorSceneManager.LoadSceneInPlayMode(path,
                    new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
                yield return null;
                Assert.That(Time.timeScale, Is.EqualTo(1));
                checkedLoading = true;
            }
            try {
                Drive424SimulationRestart.ReloadCircuit = Reload;
                Assert.That(Drive424SimulationRestart.Request(), Is.True);
                double deadline = Time.realtimeSinceStartupAsDouble + 15;
                while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                Assert.That(Drive424SimulationRestart.InProgress, Is.False);
                Assert.That(checkedLoading, Is.True);
                Assert.That(original == null, Is.True);
                Assert.That(Perrinn424.Utilities.TimeScaleController.IsRealTimeRequired, Is.True);
                Assert.That(Time.timeScale, Is.EqualTo(1));
            } finally { Drive424SimulationRestart.ReloadCircuit = null; }
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ManualSoloResetRetainsTheRejoinPermissionWithoutReconnecting()
        {
            Prepare("Silverstone");
            yield return new EnterPlayMode();
            yield return VerifySoloReset();
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifySoloReset()
        {
            var car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
            long utc = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", slot = 0,
                accountUid = "driver", trackId = "silverstone", host = "34.153.161.55", port = 42486,
                sessionId = new string('a', 32), leaseId = new string('b', 32), issuedAt = utc, expiresAt = utc + 3600000,
                key = System.Convert.ToBase64String(new byte[32]), ticket = System.Convert.ToBase64String(new byte[64]),
                recovery = new Drive424RecoveryPermission {version = 1, id = new string('c', 32), token = new string('d', 80), expiresAt = utc + 3600000} };
            int recoveries = 0;
            var control = new Drive424RecoveryClient(admission, (action, id, token) => {
                if (action == "recover" || action == "join") recoveries++;
                return System.Threading.Tasks.Task.FromResult(new Drive424RecoveryClient.Reply {status = action == "leave" ? "solo" : "closed"});
            });
            using var receiver = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            var connection = new Drive424LiveConnection(admission, "Driver", "blue");
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            ((System.Net.Sockets.UdpClient)typeof(Drive424LiveConnection).GetField("socket", hidden).GetValue(connection)).Close();
            var socket = new System.Net.Sockets.UdpClient();
            socket.Connect(System.Net.IPAddress.Loopback, ((System.Net.IPEndPoint)receiver.Client.LocalEndPoint).Port);
            typeof(Drive424LiveConnection).GetField("socket", hidden).SetValue(connection, socket);
            typeof(Drive424LiveConnection).GetField("recoveryClient", hidden).SetValue(connection, control);
            var live = Drive424LiveRuntime.Attach(car, admission, "Driver", "blue", connection);
            string path = car.gameObject.scene.path;
            IEnumerator Reload() {
                EditorSceneManager.LoadSceneInPlayMode(path, new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
                yield return null;
            }
            try {
                Assert.That(live.LeaveSession(), Is.True);
                Assert.That(car.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>().CanActivate, Is.True);
                Assert.That(car.RaceGridHold, Is.Null);
                Drive424SimulationRestart.ReloadCircuit = Reload;
                Assert.That(Drive424SimulationRestart.Request(), Is.True);
                double deadline = Time.realtimeSinceStartupAsDouble + 15;
                while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                Assert.That(Drive424SimulationRestart.InProgress, Is.False);
                var replacement = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                var restored = replacement.GetComponent<Drive424LiveRuntime>();
                Assert.That(restored.Connection, Is.SameAs(connection));
                Assert.That(connection.Suspended, Is.True); Assert.That(connection.CanManageSession, Is.True);
                Assert.That(Perrinn424.Utilities.TimeScaleController.IsRealTimeRequired, Is.False);
                Assert.That(recoveries, Is.Zero);
                Assert.That(replacement.RaceGridHold, Is.Null);
                Assert.That(restored.JoinSession(), Is.True);
                Assert.That(Perrinn424.Utilities.TimeScaleController.IsRealTimeRequired, Is.True);
                Assert.That(replacement.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>().CanActivate, Is.False);
                restored.LeaveSession();
            } finally { Drive424SimulationRestart.ReloadCircuit = null; connection.Dispose(); }
        }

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
            var car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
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
            if (circuit == "Silverstone") {
                var remoteRoot = new GameObject("Other multiplayer car", typeof(Rigidbody));
                remoteRoot.SetActive(false);
                var remote = remoteRoot.AddComponent<Perrinn424CarController>();
                remote.enabled = false;
                remoteRoot.SetActive(true);
                Assert.That(Camera.main.GetComponentInParent<Perrinn424CarController>(), Is.Null);
            }
            bool coveredBeforeLoad = false;
            Drive424SimulationRestart.ReloadCircuit = () => ReloadCovered();
            IEnumerator ReloadCovered()
            {
                coveredBeforeLoad = input.TransitionFeedbackGain == 0;
                Assert.That(Time.timeScale, Is.Zero);
                EditorSceneManager.LoadSceneInPlayMode(scenePath,
                    new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
                var replacement = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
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
                car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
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
            Assert.That(car.GetComponentInChildren<Perrinn424Input>().TransitionFeedbackGain, Is.EqualTo(circuit == "Goodwood" ? 0 : 1),
                "The shared reveal must retain feedback suppression for a continuing grid hold.");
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
#if ENABLE_INPUT_SYSTEM
        [UnityTest, Timeout(30000)]
        public IEnumerator BackspaceUsesSharedRestartWithOtherCarsPresent()
        {
            Prepare("Silverstone");
            yield return new EnterPlayMode();
            yield return VerifyBackspace();
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyBackspace()
        {
            yield return null; // Establish the ordinary player-loop input update before injecting a press.
            var original = Drive424DrivingVehicle.Resolve(Camera.main);
            var root = new GameObject("Other keyboard-reset car", typeof(Rigidbody)); root.SetActive(false);
            var other = root.AddComponent<Perrinn424CarController>(); other.enabled = false; root.SetActive(true);
            var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            var poll = typeof(VersionCompatibility.UnityInput).GetMethod("DoUpdate", BindingFlags.Static | BindingFlags.NonPublic);
            var mode = UnityEngine.InputSystem.InputSystem.settings.updateMode;
            var background = UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior;
            var routing = UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode;
            var update = typeof(UnityEngine.InputSystem.InputSystem).GetMethod("Update", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(UnityEngine.InputSystem.LowLevel.InputUpdateType) }, null);
            var dynamicUpdate = new object[] { UnityEngine.InputSystem.LowLevel.InputUpdateType.Dynamic };
            try {
                UnityEngine.InputSystem.InputSystem.settings.updateMode = UnityEngine.InputSystem.InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
                UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                UnityEngine.InputSystem.InputSystem.EnableDevice(keyboard);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                update.Invoke(null, dynamicUpdate);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
                    new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Backspace));
                update.Invoke(null, dynamicUpdate);
                keyboard.MakeCurrent(); poll.Invoke(null, null); poll.Invoke(null, null);
                Assert.That(VersionCompatibility.UnityInput.GetKeyDown(VersionCompatibility.UnityKey.Backspace), Is.True,
                    "Fresh key=" + keyboard.backspaceKey.wasPressedThisFrame + "; pressed=" + keyboard.backspaceKey.isPressed);
                var controller = Object.FindObjectOfType<Drive424SimulationRestart>();
                typeof(Drive424SimulationRestart).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
                Assert.That(Drive424SimulationRestart.InProgress, Is.True, "Backspace must dispatch the shared restart with multiple cars present.");
            } finally {
                UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
                UnityEngine.InputSystem.InputSystem.settings.updateMode = mode;
                UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = background;
                UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = routing;
                poll.Invoke(null, null);
            }
            float deadline = Time.realtimeSinceStartup + 15;
            while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(Drive424SimulationRestart.InProgress, Is.False);
            Assert.That(original == null, Is.True, "The keyboard path must replace the scene.");
            Assert.That(Drive424DrivingVehicle.Resolve(Camera.main), Is.Not.Null);
        }
#endif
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
