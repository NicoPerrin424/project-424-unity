using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;
#if ENABLE_INPUT_SYSTEM
using Keyboard = UnityEngine.InputSystem.Keyboard;
using Key = UnityEngine.InputSystem.Key;
using KeyboardState = UnityEngine.InputSystem.LowLevel.KeyboardState;
using InputState = UnityEngine.InputSystem.LowLevel.InputState;
using InputSystem = UnityEngine.InputSystem.InputSystem;
#endif

public class Perrinn424VrSettingsTests
{
    const string Prefab = "Assets/Vehicle Physics Pro/Examples/Input Settings UI Example/Prefabs/Input Settings Dialog UI.prefab";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void StartupFocusHandoffRunsOnceOnDisplayFocusAndExpiresAfterTenSeconds()
    {
        var type = typeof(VRWindowFocus).GetNestedType("StartupRequest", BindingFlags.NonPublic);
        Func<double, object> create = now => Activator.CreateInstance(type, new object[] { now });
        Func<object, bool, double, bool> observe = (gate, focused, now) =>
            (bool)type.GetMethod("Observe").Invoke(gate, new object[] { focused, now });
        var startup = create(100);
        Assert.That(observe(startup, false, 100), Is.False);
        Assert.That(observe(startup, true, 101.7), Is.True, "The late SteamVR focus transition performs the handoff.");
        Assert.That(observe(startup, false, 102), Is.False);
        Assert.That(observe(startup, true, 103), Is.False, "Later headset/dashboard changes must not steal desktop focus.");
        Assert.That(observe(create(100), true, 110), Is.False, "An abandoned launch cannot take focus later.");
    }

    [Test]
    public void StartupFocusHandoffHasOneDelayedFallbackWithoutADisplayCallback()
    {
        var type = typeof(VRWindowFocus).GetNestedType("StartupRequest", BindingFlags.NonPublic);
        Func<double, object> create = now => Activator.CreateInstance(type, new object[] { now });
        Func<object, double, bool> poll = (gate, now) => (bool)type.GetMethod("Poll").Invoke(gate, new object[] { now });
        var request = create(100);
        Assert.That(poll(request, 102.99), Is.False);
        Assert.That(poll(request, 103), Is.True);
        Assert.That(poll(request, 104), Is.False);
        Assert.That(poll(create(100), 110), Is.False);
    }

    [Test]
    public void FocusHandoffDisconnectsAfterSuccessFailureAndExceptions()
    {
        var method = typeof(VRWindowFocus).GetMethod("TryActivate", BindingFlags.Static | BindingFlags.NonPublic);
        Func<Func<bool>, Func<bool>, Action, bool> run = (activate, connect, disconnect) =>
            (bool)method.Invoke(null, new object[] { activate, connect, disconnect });
        int activations = 0, connections = 0, disconnections = 0;
        Assert.That(run(() => ++activations == 2, () => { connections++; return true; }, () => disconnections++), Is.True);
        Assert.That(new[] { activations, connections, disconnections }, Is.EqualTo(new[] { 2, 1, 1 }));
        activations = connections = disconnections = 0;
        Assert.That(run(() => { activations++; return false; }, () => { connections++; return true; }, () => disconnections++), Is.False);
        Assert.That(new[] { activations, connections, disconnections }, Is.EqualTo(new[] { 2, 1, 1 }));
        activations = connections = disconnections = 0;
        Assert.Throws<TargetInvocationException>(() => run(() => {
            if (++activations == 2) throw new InvalidOperationException("activation failed"); return false;
        }, () => { connections++; return true; }, () => disconnections++));
        Assert.That(disconnections, Is.EqualTo(1));
        activations = connections = disconnections = 0;
        Assert.That(run(() => { activations++; return true; }, () => { connections++; return true; }, () => disconnections++), Is.True);
        Assert.That(new[] { activations, connections, disconnections }, Is.EqualTo(new[] { 1, 0, 0 }));
        activations = connections = disconnections = 0;
        Assert.That(run(() => { activations++; return false; }, () => { connections++; return false; }, () => disconnections++), Is.False);
        Assert.That(new[] { activations, connections, disconnections }, Is.EqualTo(new[] { 1, 1, 0 }));
    }

    [Test]
    public void ConfigurationTemplateContainsDefaultsWithoutTheLegacyWindow()
    {
        var template = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab).GetComponentInChildren<InputSetupDialog>(true);
        Assert.That(template.gameObject.activeSelf, Is.False);
        Assert.That(template.GetComponentsInChildren<Graphic>(true), Is.Empty, "The removed window must have no renderable layout, even while editing a scene.");
        Assert.That(template.closeButton, Is.Null);
        Assert.That(template.steeringWheelIcon, Is.Null);
        foreach (var defaults in new[] { template.steeringRangeSetup, template.ffbForceGainSetup, template.ffbDamperGainSetup })
        {
            Assert.That(defaults.slider, Is.Not.Null, "Generated menus retain the existing adjustment constraints.");
            Assert.That(defaults.slider.maxValue, Is.GreaterThan(defaults.slider.minValue));
        }
        Assert.That(template.wheelDetectDialog, Is.Not.Null);
        Assert.That(template.pedalDetectDialog, Is.Not.Null);
        Assert.That(template.buttonDetectDialog, Is.Not.Null);
    }

    [Test]
    public void ControllerTriggerRequiresReleaseAfterTrackingRecoveryAndSupportsEitherHand()
    {
        var type = typeof(VRInputSettings).Assembly.GetType("VehiclePhysics.UI.VRSettingsControllers");
        var controllers = Activator.CreateInstance(type, true);
        var left = type.GetField("left", Private).GetValue(controllers);
        var right = type.GetField("right", Private).GetValue(controllers);
        var step = left.GetType().GetMethod("Step");
        var select = type.GetMethod("Select", Private);
        var ray = new Ray(Vector3.zero, Vector3.forward);
        Action<object, bool, bool> sample = (hand, tracked, held) => step.Invoke(hand, new object[] { tracked, held, ray });
        Func<object[]> poll = () =>
        {
            var result = new object[] { default(Ray), false, false };
            select.Invoke(controllers, result);
            return result;
        };
        sample(right, true, true);
        Assert.That(poll()[1], Is.False, "A trigger already held on discovery must not click.");
        sample(right, true, false);
        poll();
        sample(right, true, true);
        Assert.That(poll()[1], Is.True);
        sample(right, true, false);
        Assert.That(poll()[2], Is.True, "Right trigger releases the pointer click.");
        sample(left, true, false);
        sample(right, true, false);
        poll();
        sample(left, true, true);
        Assert.That(poll()[1], Is.True, "The left trigger takes over the pointer.");
        Assert.That(type.GetProperty("Changed").GetValue(controllers), Is.True);
        sample(left, false, false);
        Assert.That(poll()[2], Is.False, "Tracking loss must cancel, never click.");
        sample(left, true, true);
        Assert.That(poll()[1], Is.False);
        type.GetMethod("Reset").Invoke(controllers, null);
        sample(right, true, true);
        Assert.That(poll()[1], Is.False, "Focus recovery must also discard held triggers.");
    }

    [Test]
    public void ControllerRayUsesTheRecenteredHeadPoseInAMovingRig()
    {
        var owner = new GameObject("Recentered camera", typeof(Camera));
        try
        {
            var camera = owner.GetComponent<Camera>();
            camera.transform.SetPositionAndRotation(new Vector3(40, 2, 100), Quaternion.Euler(0, 120, 0));
            Vector3 head = new Vector3(.2f, 1.6f, .3f);
            Quaternion headRotation = Quaternion.Euler(0, 30, 0);
            Vector3 hand = head + Vector3.right * .4f;
            var type = typeof(VRInputSettings).Assembly.GetType("VehiclePhysics.UI.VRSettingsControllers");
            var ray = (Ray)type.GetMethod("TrackingRay", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { camera, head, headRotation, hand, headRotation });
            Assert.That(Vector3.Distance(ray.origin, camera.transform.position + Quaternion.Euler(0, 90, 0) * Vector3.right * .4f), Is.LessThan(.0001f));
            Assert.That(Vector3.Angle(ray.direction, camera.transform.forward), Is.LessThan(.01f));
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [UnityTest]
    public IEnumerator ControllerOutsideClickToleratesHandAndHeadMovementAndMissedPanelRays()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
        var owner = new GameObject("Outside click handler"); owner.SetActive(false);
        var handler = owner.AddComponent<InputSetupHandler>();
        string fileName = Path.Combine(Path.GetTempPath(), "vr-outside-" + Guid.NewGuid().ToString("N") + ".json");
        handler.fileName = fileName;
        handler.inputSetupDialog = source.GetComponentInChildren<InputSetupDialog>(true);
        owner.SetActive(true);
        var vr = owner.AddComponent<VRInputSettings>(); vr.enabled = false;
        var cameraObject = new GameObject("Outside click camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        try
        {
            Invoke(vr, "Activate", camera);
            var view = typeof(VRInputSettings).GetField("view", Private).GetValue(vr);
            var menu = (GameObject)view.GetType().GetField("home").GetValue(view);
            void Open() { Invoke(vr, "OpenSettings"); Canvas.ForceUpdateCanvases(); }
            void Sample(Ray ray, bool down = false, bool up = false) =>
                Invoke(vr, "ProcessInputFrame", false, Vector2.zero, false, false, false, true, ray, down, up);
            Ray Outside()
            {
                var page = (RectTransform)view.GetType().GetProperty("DismissalBounds").GetValue(view);
                var origin = camera.transform.position + new Vector3(.2f, -.25f, 0);
                var point = page.TransformPoint(page.rect.center + Vector2.right * page.rect.width * .65f);
                return new Ray(origin, point - origin);
            }

            Open();
            var capturedPage = (RectTransform)view.GetType().GetProperty("DismissalBounds").GetValue(view);
            var outside = Outside();
            Sample(outside, true);
            camera.transform.rotation = Quaternion.Euler(0, 8, 0);
            var jitter = new Ray(outside.origin + Vector3.right * .005f,
                Quaternion.AngleAxis(.7f, Vector3.up) * outside.direction);
            Sample(jitter, up: true);
            string stage = Environment.GetEnvironmentVariable("DRIVE424_POINTER_RENDER");
            if (!string.IsNullOrEmpty(stage))
            {
                camera.transform.rotation = Quaternion.identity;
                CaptureSetup(camera, capturedPage, stage + "-outside", 1600, 1000);
                CaptureSetup(camera, capturedPage, stage + "-outside", 390, 844);
            }
            Assert.That(menu.activeSelf, Is.False,
                "A background XR trigger click must tolerate hand jitter and headset motion independently of mirror pixels.");

            foreach (var direction in new[] { Vector3.back, Vector3.right, Vector3.down })
            {
                Open();
                var miss = new Ray(outside.origin, direction);
                Sample(miss);
                Assert.That(menu.activeSelf, Is.True, "Pointing away alone must not close the menu.");
                Sample(miss, true); Sample(miss, up: true);
                Assert.That(menu.activeSelf, Is.False, "An explicit outside click also works when the ray misses the panel plane.");
            }

            Open(); outside = Outside();
            Sample(outside, true);
            Sample(new Ray(outside.origin, Quaternion.AngleAxis(12, Vector3.up) * outside.direction));
            Sample(outside, up: true);
            Assert.That(menu.activeSelf, Is.True, "A drag remains cancelled after returning to its start.");
            Sample(outside, true); Invoke(vr, "OnApplicationFocus", false); Sample(outside, up: true);
            Assert.That(menu.activeSelf, Is.True, "Focus transitions cancel an unfinished gesture.");
            Sample(outside, true);
            Invoke(vr, "ProcessInputFrame", false, Vector2.zero, false, false, false, false, outside, false, false);
            Sample(outside, up: true);
            Assert.That(menu.activeSelf, Is.True, "Losing the controller source cancels an unfinished gesture.");
            var inside = RayTo(camera, menu.GetComponentsInChildren<Button>().Single(b => b.name == "Settings"));
            Sample(inside, true); Sample(outside, up: true);
            Assert.That(menu.activeSelf, Is.True, "Dragging out of a menu control must not dismiss.");
            Sample(outside, true); Sample(inside, up: true);
            Assert.That(menu.activeSelf, Is.True, "Releasing inside must not dismiss.");
            Sample(outside, true);
            menu.GetComponentsInChildren<Button>().Single(b => b.name == "Settings").onClick.Invoke();
            Sample(outside, up: true);
            Assert.That(menu.activeSelf, Is.True, "Changing the menu page cancels an unfinished gesture.");
        }
        finally
        {
            Invoke(vr, "Deactivate");
            Object.DestroyImmediate(owner); Object.DestroyImmediate(source); Object.DestroyImmediate(cameraObject);
            if (File.Exists(fileName)) File.Delete(fileName);
        }
        yield return new ExitPlayMode();
    }

#if ENABLE_INPUT_SYSTEM
    [UnityTest]
    public IEnumerator VrCarSetupKeepsKeyboardAssignmentOpenAcrossPresentationFrames() => VrCarSetupKeyboard(false);

    [UnityTest]
    public IEnumerator VrCarSetupAcceptsAKeyReleasedBeforeTheNextRenderedFrame() => VrCarSetupKeyboard(true);

    [UnityTest]
    public IEnumerator VrCarSetupRejectsAReservedKeyReleasedBeforeTheNextRenderedFrame() => VrCarSetupKeyboard(true, Key.P);

    [UnityTest]
    public IEnumerator VrCarSetupControllerRayOpensAssignmentAndCapturesKeyboard() => VrCarSetupKeyboard(true, Key.L, true);

    [UnityTest]
    public IEnumerator VrAssignmentKeepsAControllerPressThroughSmallRayJitter() => VrCarSetupKeyboard(true, Key.L, true, true);

    [UnityTest]
    public IEnumerator VrControllerCanAssignWhileDesktopIsUnfocused() => VrCarSetupKeyboard(true, Key.L, true, false, true);

    [UnityTest]
    public IEnumerator VrColourAssignmentWorksAtCircuitCoordinates() => VrCarSetupKeyboard(true, Key.L, true, false, false, true);

    IEnumerator VrCarSetupKeyboard(bool buffered, Key key = Key.L, bool controllerOpen = false, bool releaseJitter = false, bool backgroundController = false, bool overviewEdge = false)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        EnsureCompatibilityInputLoop();
        var manager = InputManager.instance;
        var oldMapping = manager.customizableMapping;
        var carRoot = PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
        var car = carRoot.GetComponent<Perrinn424CarController>();
        var input = car.GetComponentInChildren<Perrinn424.Perrinn424Input>(true);
        var userType = input.GetType().Assembly.GetType("Perrinn424.Perrinn424InputUser");
        var user = (InputUser)Activator.CreateInstance(userType, input.inputUserName);
        manager.customizableMapping = new InputMapping(); manager.RegisterUser(user);
        var driverObject = new GameObject("Assignment input driver"); driverObject.SetActive(false);
        var driver = driverObject.AddComponent<VehiclePhysics.VPInputManager>();
        driver.directInput = false; driver.unityStandardInput = true;
        driver.updateDevicesAt = VehiclePhysics.VPInputManager.UpdateMethod.FixedUpdate;
        driverObject.SetActive(true);
        var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
        var owner = new GameObject("Car assignment handler"); owner.SetActive(false);
        var handler = owner.AddComponent<InputSetupHandler>();
        handler.fileName = Path.Combine(Path.GetTempPath(), "vr-car-assignment-" + Guid.NewGuid().ToString("N") + ".json");
        handler.inputSetupDialog = source.GetComponentInChildren<InputSetupDialog>(true); owner.SetActive(true);
        var vr = owner.AddComponent<VRInputSettings>(); vr.enabled = false;
        var cameraObject = new GameObject("Assignment VR camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        Assert.That(camera, Is.Not.Null, "The assignment fixture requires its camera.");
        if (overviewEdge) camera.transform.SetPositionAndRotation(new Vector3(3112.886f, 68.2f, -5278.125f), Quaternion.Euler(5.6f, 42.4f, 1.04f));
        string actionName = overviewEdge ? "Setup_carColour_Increase" : "Setup_tcSlipTarget_Increase";
        var keyboard = InputSystem.AddDevice<Keyboard>();
        Assert.That(InputSystem.settings, Is.Not.Null, "Input System settings must be initialized for assignment.");
        var background = InputSystem.settings.backgroundBehavior;
        var routing = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        try {
            Invoke(vr, "Activate", camera); Invoke(vr, "OpenSettings");
            Assert.That(driver.updateDevicesAt, Is.EqualTo(VehiclePhysics.VPInputManager.UpdateMethod.Update));
            var view = typeof(VRInputSettings).GetField("view", Private).GetValue(vr);
            var setup = view.GetType().GetField("carSetup", Private).GetValue(view);
            var model = setup.GetType().GetField("model", Private).GetValue(setup);
            Assert.That(model.GetType().GetMethod("Load").Invoke(model, new object[] { car }), Is.True);
            var assignment = setup.GetType().GetField("assignments", Private).GetValue(setup);
            assignment.GetType().GetMethod("Bind").Invoke(assignment, new object[] { car });
            var panel = (RectTransform)setup.GetType().GetField("Root").GetValue(setup);
            panel.gameObject.SetActive(true);
            setup.GetType().GetMethod("Build", Private).Invoke(setup, new object[] { overviewEdge ? "overview" : "driving" });
            var assignButton = (Button)setup.GetType().GetField("assign", Private).GetValue(setup);
            var increaseButton = overviewEdge ? panel.GetComponentsInChildren<Button>().Single(b => b.name == "+")
                : panel.GetComponentsInChildren<Button>().Single(b => b.name == "Increase Acceleration slip target");
            var assignedAction = overviewEdge ? user.actions.Single(a => a.name == "Setup_carColour_Increase")
                : user.actions.Single(a => a.name == "Setup_tcSlipTarget_Increase");
            if (controllerOpen) {
                Click(vr, camera, assignButton);
                yield return null;
                Invoke(vr, "UpdatePresentation");
                var buttons = (Button[])setup.GetType().GetProperty("Buttons").GetValue(setup);
                Assert.That(buttons, Does.Contain(increaseButton), "A visible setup control must be pickable in assignment mode.");
                var ray = RayTo(camera, increaseButton);
                if (backgroundController) {
                    Invoke(vr, "OnApplicationFocus", false);
                    Invoke(vr, "ProcessInputFrame", false, Vector2.one, true, true, true, false, ray, false, false);
                    Assert.That((bool)assignment.GetType().GetProperty("Listening").GetValue(assignment), Is.False,
                        "Background desktop mouse events must not open controls.");
                    Invoke(vr, "ProcessInputFrame", false, Vector2.zero, false, false, false, true, ray, true, false);
                } else Invoke(vr, "ProcessControllerPointer", ray, true, false);
                yield return null;
                Invoke(vr, "UpdatePresentation");
                if (releaseJitter) {
                    var rect = (RectTransform)increaseButton.transform;
                    ray = new Ray(camera.transform.position, rect.TransformPoint(new Vector3(rect.rect.xMax + 4, rect.rect.center.y)) - camera.transform.position);
                }
                if (backgroundController)
                    Invoke(vr, "ProcessInputFrame", false, Vector2.zero, false, false, false, true, ray, false, true);
                else Invoke(vr, "ProcessControllerPointer", ray, false, true);
                if (releaseJitter) {
                    string stage = Environment.GetEnvironmentVariable("DRIVE424_POINTER_RENDER");
                    if (!string.IsNullOrEmpty(stage)) {
                        CaptureSetup(camera, panel, stage, 1600, 1000);
                        CaptureSetup(camera, panel, stage, 390, 844);
                    }
                }
                Assert.That((bool)assignment.GetType().GetProperty("Listening").GetValue(assignment), Is.True, "Controller release must open assignment.");
            } else {
                assignButton.onClick.Invoke(); increaseButton.onClick.Invoke();
            }
            var dialog = (ButtonDetectDialog)assignment.GetType().GetField("dialog", Private).GetValue(assignment);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            if (buffered) InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            for (int frame = 0; frame < 4; frame++) {
                yield return null;
                Invoke(vr, "UpdatePresentation");
                Assert.That(dialog.gameObject.activeInHierarchy, Is.True, "The assignment must remain open on frame " + frame);
                Assert.That(dialog.deviceText.text, Is.EqualTo("Keyboard"));
                Assert.That(dialog.controlText.text, Is.EqualTo(key.ToString()));
                Assert.That(dialog.okButton.IsInteractable(), Is.EqualTo(key != Key.P), dialog.conflictText.text);
                var evidence = assignment.GetType().GetMethod("GetInputDiagnostic", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                Assert.That((int)evidence.GetType().GetField("keyboardEvents").GetValue(evidence), Is.GreaterThanOrEqualTo(1));
                Assert.That((int)evidence.GetType().GetField("bufferedPresses").GetValue(evidence), Is.GreaterThanOrEqualTo(1));
                Assert.That((bool)evidence.GetType().GetField("keyboardCandidate").GetValue(evidence), Is.True);
                Assert.That((bool)evidence.GetType().GetField("confirmEnabled").GetValue(evidence), Is.EqualTo(key != Key.P));
                Assert.That(JsonUtility.ToJson(evidence), Does.Not.Contain("\"" + key + "\""), "The diagnostic must not record the assigned key text.");
            }
            if (key == Key.P) {
                Assert.That(dialog.conflictText.text, Does.Contain("PERRINN Radio"));
                Invoke(dialog, "OnAccept");
                Assert.That(dialog.gameObject.activeInHierarchy, Is.True);
                Assert.That(assignedAction.bindings, Is.Empty);
                Assert.That(File.Exists(handler.fileName), Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.L));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                for (int frame = 0; frame < 4; frame++) { yield return null; Invoke(vr, "UpdatePresentation"); }
                Assert.That(dialog.okButton.IsInteractable(), Is.True, "A valid key must recover immediately from a reserved key: "
                    + dialog.controlText.text + "; " + dialog.Conflict + "; pending="
                    + assignment.GetType().GetField("pendingKey", Private).GetValue(assignment));
                var validColour = dialog.okButton.GetComponentInChildren<Text>().color;
                typeof(VRInputSettings).GetField("lastMouseTime", Private).SetValue(vr, float.NegativeInfinity);
                Invoke(vr, "ProcessInputFrame", true, Vector2.zero, false, false, false, false, default(Ray), false, false);
                Assert.That(dialog.okButton.GetComponentInChildren<Text>().color, Is.EqualTo(validColour),
                    "An idle pointer cannot leave a valid Confirm looking disabled.");
                Click(vr, camera, dialog.okButton);
                Invoke(vr, "UpdatePresentation");
                Assert.That(assignedAction.bindings.Single().control.name, Is.EqualTo("L"));
            } else {
                Click(vr, camera, dialog.okButton);
                Invoke(vr, "UpdatePresentation");
                var binding = assignedAction.bindings.Single();
                Assert.That(binding.control.name, Is.EqualTo("L"));
                Assert.That(File.ReadAllText(handler.fileName), Does.Contain(actionName));
            }
            Assert.That(car.tractionSlipTarget, Is.EqualTo(10), "Assignment must preserve the setup draft and running car.");
            Invoke(vr, "Deactivate");
            Assert.That(driver.updateDevicesAt, Is.EqualTo(VehiclePhysics.VPInputManager.UpdateMethod.FixedUpdate));
        } finally {
            Invoke(vr, "Deactivate");
            InputSystem.RemoveDevice(keyboard); InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = routing;
            Object.DestroyImmediate(owner); Object.DestroyImmediate(source); Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(driverObject);
            manager.UnregisterUser(user); manager.customizableMapping = oldMapping; manager.ResetAllMappings();
            PrefabUtility.UnloadPrefabContents(carRoot); File.Delete(handler.fileName);
        }
        yield return new ExitPlayMode();
    }
#endif

    [UnityTest]
    public IEnumerator RunningSettingsPollFreshHardwareAndKeyboardSamplesAndRestorePolling()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        EnsureCompatibilityInputLoop();
        var manager = InputManager.instance;
        var oldMapping = manager.customizableMapping;
        var oldSettings = manager.settings;
        var oldFixedMappings = manager.fixedMappings;
        float oldTime = Time.timeScale;
        bool oldFFB = manager.runtime.disableForceFeedback;
        string path = Path.Combine(Path.GetTempPath(), "drive424-vr-poll-" + Guid.NewGuid().ToString("N") + ".json");
        GameObject driverObject = null, source = null, owner = null, cameraObject = null;
        VRInputSettings vr = null;
#if ENABLE_INPUT_SYSTEM
        var oldBackground = UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior;
        var oldEditorInput = UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode;
        bool oldRunInBackground = Application.runInBackground;
        // Route synthetic events to the player loop even without a focused Game
        // view. Otherwise the batch Editor consumes them in its own input state.
        Application.runInBackground = true;
        UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode =
            UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        UnityEngine.InputSystem.InputSystem.EnableDevice(keyboard);
#endif
        try
        {
            driverObject = new GameObject("Input driver");
            driverObject.SetActive(false);
            var driver = driverObject.AddComponent<VehiclePhysics.VPInputManager>();
            driver.updateDevicesAt = VehiclePhysics.VPInputManager.UpdateMethod.FixedUpdate;
            driver.unityStandardInput = true;
            driver.directInput = false;
            driverObject.SetActive(true);
            manager.customizableMapping = new InputMapping();
            manager.RegisterDeviceProvider<VrTestProvider>();
            var hardware = manager.GetDeviceProvider<VrTestProvider>().device;
            hardware.sampleOnUpdate = true;
            source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
            owner = new GameObject("Input setup handler");
            owner.SetActive(false);
            var handler = owner.AddComponent<InputSetupHandler>();
            handler.inputSetupDialog = source.GetComponentInChildren<InputSetupDialog>(true);
            handler.fileName = path;
            owner.SetActive(true);
            vr = owner.AddComponent<VRInputSettings>();
            vr.enabled = false;
            cameraObject = new GameObject("Driver camera", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>();
            Invoke(vr, "Activate", camera);
            Invoke(vr, "OpenSettings");
            Invoke(vr, "OpenControls");
            var dialog = handler.activeDialog;
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            var movingBody = driverObject.AddComponent<Rigidbody>();
            movingBody.useGravity = false; movingBody.velocity = Vector3.right;
            double fixedStart = Time.fixedTimeAsDouble, deadline = Time.realtimeSinceStartupAsDouble + 2;
            float startX = movingBody.position.x;
            while (Time.fixedTimeAsDouble < fixedStart + .01 && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(movingBody.position.x - startX, Is.GreaterThan(.005f), "Settings must keep real physics advancing.");
            Assert.That(driver.updateDevicesAt, Is.EqualTo(VehiclePhysics.VPInputManager.UpdateMethod.Update));
            Click(vr, camera, dialog.throttleSetup.button);
            hardware.nextAnalog = 20000;
            for (int frame = 0; frame < 3; ++frame) yield return null;
            Assert.That(dialog.pedalDetectDialog.deviceText.text, Is.EqualTo("Vr test wheel"), "Detection must receive samples through the driver's real Update loop while the menu is open.");
            hardware.nextAnalog = 32767;
            for (int frame = 0; frame < 3; ++frame) yield return null;
            Assert.That(dialog.pedalDetectDialog.okButton.IsInteractable(), Is.True);
            Click(vr, camera, dialog.pedalDetectDialog.okButton);
            for (int frame = 0; frame < 3; ++frame) yield return null;
            Assert.That(dialog.throttleSetup.label.text, Does.Contain("Axis"));
#if ENABLE_INPUT_SYSTEM
            Click(vr, camera, dialog.brakeSetup.button);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
                new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Space));
            for (int frame = 0; frame < 3; ++frame) yield return null;
            Assert.That(dialog.pedalDetectDialog.deviceText.text, Is.EqualTo("Keyboard"),
                "raw=" + keyboard.spaceKey.isPressed + "; current=" + UnityEngine.InputSystem.Keyboard.current.spaceKey.isPressed
                + "; any=" + VersionCompatibility.UnityInput.anyKey + "; mode=" + UnityEngine.InputSystem.InputSystem.settings.updateMode
                + "; hooks=" + HasCompatibilityInputLoop(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()));
            Assert.That(dialog.pedalDetectDialog.okButton.IsInteractable(), Is.True);
            Click(vr, camera, dialog.pedalDetectDialog.okButton);
            for (int frame = 0; frame < 3; ++frame) yield return null;
            Assert.That(dialog.brakeSetup.label.text, Does.Contain("Space"));
#endif
            Time.timeScale = .3f;
            Invoke(vr, "LateUpdate");
            Assert.That(Time.timeScale, Is.EqualTo(.3f));
            Invoke(vr, "CloseSettings");
            Assert.That(driver.updateDevicesAt, Is.EqualTo(VehiclePhysics.VPInputManager.UpdateMethod.FixedUpdate));
            Assert.That(Time.timeScale, Is.EqualTo(.3f), "Closing settings must not restore an old playback speed.");
            Time.timeScale = oldTime;
            Invoke(vr, "OpenSettings");
            Assert.That(driver.updateDevicesAt, Is.EqualTo(VehiclePhysics.VPInputManager.UpdateMethod.Update));
            Invoke(vr, "Deactivate");
            Assert.That(driver.updateDevicesAt, Is.EqualTo(VehiclePhysics.VPInputManager.UpdateMethod.FixedUpdate), "Leaving VR also restores polling.");
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            if (owner != null) Object.DestroyImmediate(owner);
            if (source != null) Object.DestroyImmediate(source);
            if (cameraObject != null) Object.DestroyImmediate(cameraObject);
            if (driverObject != null) Object.DestroyImmediate(driverObject);
            manager.UnregisterDeviceProvider<VrTestProvider>();
            manager.customizableMapping = oldMapping;
            manager.settings = oldSettings;
            manager.fixedMappings = oldFixedMappings;
            manager.runtime.disableForceFeedback = oldFFB;
            Time.timeScale = oldTime;
#if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
            UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = oldBackground;
            UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = oldEditorInput;
            Application.runInBackground = oldRunInBackground;
#endif
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

#if ENABLE_INPUT_SYSTEM
    [UnityTest]
    public IEnumerator DrivingArrowsTakeOverOnlyForControlsWithoutConnectedHardware()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var manager = new InputManager();
        var updateKeyboard = typeof(VersionCompatibility.UnityInput).GetMethod("DoUpdate", BindingFlags.Static | BindingFlags.NonPublic);
        try
        {
            manager.RegisterDeviceProvider<StandardDeviceProvider>();
            manager.RegisterDeviceProvider<VrTestProvider>();
            var provider = manager.GetDeviceProvider<VrTestProvider>();
            var type = typeof(Perrinn424.Perrinn424Input).Assembly.GetType("Perrinn424.Perrinn424InputUser");
            var driver = (InputUser)Activator.CreateInstance(type, "Perrinn424");
            var defaults = AssetDatabase.LoadAssetAtPath<InputMappingAsset>("Assets/424 Setups/Input Mappings/Default Input Mapping.asset");
            manager.customizableMapping = defaults.mapping;
            manager.RegisterUser(driver);
            float Read(string control) => (float)type.GetMethod("Read" + control).Invoke(driver, null);
            void Press(params Key[] keys)
            {
                InputState.Change(keyboard, new KeyboardState(keys), InputState.currentUpdateType);
                keyboard.MakeCurrent();
                // The synthetic state is set after the normal player-loop input update.
                updateKeyboard.Invoke(null, null);
            }

            yield return null;
            Press(Key.LeftArrow, Key.UpArrow);
            manager.Update();
            Assert.That(manager.FindAction("Perrinn424", "Throttle").activeBindings, Has.Count.EqualTo(1));
            Assert.That(Read("Steer"), Is.LessThan(0));
            Assert.That(Read("Throttle"), Is.GreaterThan(0));

            // Keep the throttle arrow mapped as well, so a neutral connected pedal
            // must win even when both bindings are available.
            var throttle = manager.FindAction("Perrinn424", "Throttle");
            var pedalBinding = manager.CreateBinding(throttle, provider.device.definition,
                new ControlDefinition { type = ControlType.Analog, id0 = 0, name = "Axis 0" },
                new[] { ("min", "0"), ("max", "32767") });
            manager.RefreshActionBindings(throttle);
            manager.Update();
            Assert.That(Read("Throttle"), Is.Zero);
            Assert.That(Read("Steer"), Is.LessThan(0));

            // Disconnect with only the saved pedal binding left on this action.
            throttle.bindings.RemoveAll(binding => binding != pedalBinding);
            provider.connected = false;
            manager.Update();
            Assert.That(throttle.activeBindings, Is.Empty);
            Assert.That(Read("Throttle"), Is.GreaterThan(0));

            Press(Key.RightArrow, Key.DownArrow, Key.LeftShift);
            for (int i = 0; i < 3; i++) manager.Update();
            Assert.That(Read("Steer"), Is.GreaterThan(0));
            Assert.That(Read("Brake"), Is.Zero, "Shift + Down adjusts time scale.");
            Press(Key.DownArrow);
            manager.Update();
            Assert.That(Read("Brake"), Is.GreaterThan(0));

            provider.connected = true;
            provider.device.sampleOnUpdate = true;
            provider.device.nextAnalog = 16384;
            manager.Update();
            manager.Update();
            Assert.That(throttle.activeBindings.Single(), Is.SameAs(pedalBinding));
            Assert.That(Read("Throttle"), Is.EqualTo(0.5f).Within(0.01f));
        }
        finally
        {
            manager.UnregisterDeviceProvider<VrTestProvider>();
            manager.UnregisterDeviceProvider<StandardDeviceProvider>();
            InputSystem.RemoveDevice(keyboard);
            updateKeyboard.Invoke(null, null);
        }
        yield return new ExitPlayMode();
    }
#endif

#if ENABLE_INPUT_SYSTEM
    [UnityTest]
    public IEnumerator SharedKeyboardRecoversWhenVrFocusChangesWithoutADesktopFocusEvent()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        EnsureCompatibilityInputLoop();
        var background = InputSystem.settings.backgroundBehavior;
        var routing = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        var keyboard = InputSystem.AddDevice<Keyboard>();
        try {
            yield return null;
            var reader = typeof(VersionCompatibility.UnityInput).Assembly.GetType("VersionCompatibility.UnityKeyboardInput");
            reader.GetMethod("FocusChanged", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { false });
            // Model the captured VR condition: the player is focused, but its cached
            // startup/window-focus state is stale and no new desktop event arrives.
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.M)); InputSystem.Update();
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.M), Is.True);
            Assert.That(VersionCompatibility.UnityInput.GetKeyDownUnfiltered(VersionCompatibility.UnityKey.M), Is.True);
            var status = VersionCompatibility.UnityInput.GetKeyboardDiagnostic();
            Assert.That(status.available && status.cachedPlayerFocus, Is.True);
            Assert.That(status.acceptedEvents, Is.GreaterThanOrEqualTo(2));
            Assert.That(status.retainedHeldKeys, Is.GreaterThanOrEqualTo(1));
            Assert.That(status.enabledKeyboards, Is.GreaterThanOrEqualTo(1));
            string json = JsonUtility.ToJson(status);
            StringAssert.DoesNotContain("\"M\"", json);
            StringAssert.DoesNotContain("keyCode", json);
            StringAssert.DoesNotContain("deviceName", json);
            Assert.That(new VRInputDiagnosticReport(0).Add(json, 1), Is.True);
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.M), Is.True, "Diagnostics must not mutate input.");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.M), Is.False);
        } finally {
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = routing;
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator SharedKeyboardRetainsEventsAcrossVrPollingAndCurrentDeviceChanges()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        EnsureCompatibilityInputLoop();
        var background = InputSystem.settings.backgroundBehavior;
        var routing = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var secondary = InputSystem.AddDevice<Keyboard>();
        var update = typeof(VersionCompatibility.UnityInput).GetMethod("DoUpdate", BindingFlags.Static | BindingFlags.NonPublic);
        try {
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow, Key.M));
            InputSystem.Update();
            // A later polling snapshot/current-device change must not invent a physical release.
            InputState.Change(keyboard, new KeyboardState(), InputState.currentUpdateType);
            secondary.MakeCurrent();
            update.Invoke(null, null);
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.UpArrow), Is.True);
            Assert.That(VersionCompatibility.UnityInput.GetKeyDownUnfiltered(VersionCompatibility.UnityKey.M), Is.True);
            Assert.That(VersionCompatibility.UnityInput.anyKey, Is.True);
            yield return null;
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.UpArrow), Is.True);
            Assert.That(VersionCompatibility.UnityInput.GetKeyDownUnfiltered(VersionCompatibility.UnityKey.M), Is.False);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            update.Invoke(null, null);
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.UpArrow), Is.False);
            Assert.That(VersionCompatibility.UnityInput.GetKeyUp(VersionCompatibility.UnityKey.UpArrow), Is.True);
            Assert.That(VersionCompatibility.UnityInput.anyKey, Is.False);

            var keyboardType = typeof(VersionCompatibility.UnityInput).Assembly.GetType("VersionCompatibility.UnityKeyboardInput");
            var focus = keyboardType.GetMethod("FocusChanged", BindingFlags.Static | BindingFlags.NonPublic);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); InputSystem.Update();
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.True);
            focus.Invoke(null, new object[] { false });
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.False);
            focus.Invoke(null, new object[] { true });
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); InputSystem.Update();
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.False, "Focus recovery requires release before re-press.");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); InputSystem.Update();
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.True);
            InputSystem.ResetDevice(keyboard);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); InputSystem.Update();
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.False);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.Escape)); InputSystem.Update();
            VersionCompatibility.UnityInput.UpdateFocusedControl("text field"); update.Invoke(null, null);
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.False, "Typing must not drive the car.");
            Assert.That(VersionCompatibility.UnityInput.anyKey, Is.False);
            Assert.That(VersionCompatibility.UnityInput.escapeKeyPressed, Is.True);
            update.Invoke(null, null);
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.True);
            InputSystem.DisableDevice(keyboard);
            Assert.That(VersionCompatibility.UnityInput.GetKey(VersionCompatibility.UnityKey.W), Is.False);
        } finally {
            InputSystem.RemoveDevice(keyboard); InputSystem.RemoveDevice(secondary);
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = routing;
        }
        yield return new ExitPlayMode();
    }
#endif

    [Test]
    public void MouseRequiresPressAndReleaseOnTheSameButton()
    {
        var a = new GameObject("A", typeof(RectTransform), typeof(Image), typeof(Button));
        var b = new GameObject("B", typeof(RectTransform), typeof(Image), typeof(Button));
        try
        {
            int clicks = 0;
            var first = a.GetComponent<Button>();
            var second = b.GetComponent<Button>();
            first.onClick.AddListener(() => ++clicks);
            var pointer = new VRSettingsPointer();
            pointer.Step(first, false, true);
            Assert.That(clicks, Is.Zero, "A focus-restoring mouse-up must not click.");
            pointer.Step(first, true, false);
            pointer.Step(second, false, true);
            Assert.That(clicks, Is.Zero, "Dragging off a button cancels the click.");
            pointer.Step(first, true, false);
            pointer.Step(first, false, true);
            Assert.That(clicks, Is.EqualTo(1));
            first.interactable = false;
            pointer.Step(first, true, true);
            Assert.That(clicks, Is.EqualTo(1));
        }
        finally { Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
    }

    [Test]
    public void HoverNeverActivatesAndResetCancelsAPress()
    {
        var owner = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
        try
        {
            int clicks = 0;
            var button = owner.GetComponent<Button>();
            button.onClick.AddListener(() => ++clicks);
            var pointer = new VRSettingsPointer();
            for (int i = 0; i < 600; ++i) pointer.Step(button, false, false);
            Assert.That(clicks, Is.Zero, "Looking or pointing cannot activate settings.");
            pointer.Step(button, true, false);
            pointer.Reset();
            pointer.Step(button, false, true);
            Assert.That(clicks, Is.Zero, "Focus or tracking loss cancels a press.");
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [UnityTest]
    public IEnumerator ExplicitClicksConfigureRealBindingsSaveReloadAndRestoreDesktop()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var manager = InputManager.instance;
        var oldMapping = manager.customizableMapping;
        string oldSettings = JsonUtility.ToJson(manager.settings);
        float oldTime = Time.timeScale;
        bool oldAudioPause = AudioListener.pause;
        const string unityFeedbackKey = "Drive424.SteeringTests.UnityFeedback";
        int oldUnityFeedback = PlayerPrefs.GetInt(unityFeedbackKey, -1);
        bool oldFFB = manager.runtime.disableForceFeedback;
        var oldLock = Cursor.lockState;
        bool oldVisible = Cursor.visible;
        string path = Path.Combine(Path.GetTempPath(), "drive424-vr-" + Guid.NewGuid().ToString("N") + ".json");
        GameObject source = null, owner = null, cameraObject = null;
        VRInputSettings vr = null;
        try
        {
            manager.customizableMapping = new InputMapping();
            manager.RegisterDeviceProvider<VrTestProvider>();
            var hardware = manager.GetDeviceProvider<VrTestProvider>().device;
            hardware.state.analog[1] = -32767;
            source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
            var original = source.GetComponentInChildren<InputSetupDialog>(true);
            owner = new GameObject("Input setup handler");
            owner.SetActive(false);
            var handler = owner.AddComponent<InputSetupHandler>();
            handler.inputSetupDialog = original;
            handler.fileName = path;
            owner.SetActive(true);
            vr = owner.AddComponent<VRInputSettings>();
            vr.enabled = false; // Tests supply rays and device samples instead of headset input.
            cameraObject = new GameObject("Driver camera", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>();
            cameraObject.SetActive(false);
            var recenter = cameraObject.AddComponent<VehiclePhysics.VRCamera>();
            recenter.autoInitializeVR = false;
            recenter.forceDeviceTrackingMode = false;
            cameraObject.SetActive(true);
            camera.fieldOfView = 60;
            camera.backgroundColor = new Color32(63, 76, 87, 255);
            camera.clearFlags = CameraClearFlags.SolidColor;
            Invoke(vr, "Activate", camera);
            var dialog = handler.presentationOverride;
            Assert.That(dialog.wheelDetectDialog, Is.Not.SameAs(original.wheelDetectDialog));
            Assert.That(dialog.pedalDetectDialog, Is.Not.SameAs(original.pedalDetectDialog));
            Assert.That(dialog.buttonDetectDialog, Is.Not.SameAs(original.buttonDetectDialog));
            Assert.That(dialog.wheelDetectDialog.transform.IsChildOf(dialog.transform.parent), Is.True);
            Assert.That(original.gameObject.activeSelf, Is.False);
            Assert.That(source.GetComponent<Canvas>().renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(dialog.GetComponentInParent<Canvas>(true).rootCanvas.renderMode, Is.EqualTo(RenderMode.WorldSpace));
            Assert.That(handler.hasSavedSetup, Is.False);
            Assert.That(manager.users.Count, Is.Zero, "The hidden clone must not register a user.");
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            var launch = anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Menu");
            var launcher = (RectTransform)launch.transform.parent;
            Assert.That(launcher.anchoredPosition.x, Is.GreaterThan(280), "Keep the driving controls nearer the right A-pillar.");
            Vector3 originalLauncher = launch.transform.position;
            camera.transform.rotation = Quaternion.Euler(0, 25, 0);
            Assert.That(launch.transform.position, Is.EqualTo(originalLauncher), "Head turns must not move the controller target.");
            camera.transform.rotation = Quaternion.identity;
            yield return null;
            Capture(camera, "launcher");

            Time.timeScale = .5f;
            AudioListener.pause = false;
            Click(vr, camera, launch);
            Assert.That(Time.timeScale, Is.EqualTo(.5f));
            Assert.That(AudioListener.pause, Is.False, "Menu navigation must keep simulation audio playing.");
            Assert.That(manager.runtime.disableForceFeedback, Is.EqualTo(oldFFB), "The ordinary menu preserves wheel feedback.");
            var reset = anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Recenter view");
            var home = reset.transform.parent.parent.gameObject;
            foreach (string action in new[] { "Autopilot: Off", "Hatch & headrest off", "Reset simulation" })
                Assert.That(home.GetComponentsInChildren<Button>(true).Single(b => b.name == action).IsInteractable(), Is.False,
                    "Unavailable vehicle actions must not be clickable.");
            var panel = (RectTransform)home.transform;
            var pose = camera.transform.localRotation;
            var eye = camera.transform.localPosition;
            camera.transform.localRotation = Quaternion.Euler(20, 30, 12);
            camera.transform.localPosition += new Vector3(.1f, .08f, -.05f);
            Invoke(vr, "LateUpdate");
            var fixedCenter = anchor.TransformPoint(new Vector3(0, 0, 1.35f));
            Assert.That(Vector3.Distance(panel.TransformPoint(panel.rect.center), fixedCenter), Is.LessThan(.001f));
            Assert.That(Vector3.Angle(panel.up, Vector3.up), Is.LessThan(.01f));
            Assert.That(Vector3.Angle(panel.forward, Vector3.forward), Is.LessThan(.01f));
            var resume = home.GetComponentsInChildren<Button>().Single(b => b.name == "Back to driving");
            foreach (float yaw in new[] { -30f, 35f, 70f })
            {
                camera.transform.localRotation = Quaternion.Euler(20, yaw, 12);
                Click(vr, camera, resume);
                Assert.That(Vector3.Distance(launch.transform.position, originalLauncher), Is.LessThan(.001f));
                Click(vr, camera, launch);
                Invoke(vr, "LateUpdate");
                Assert.That(Vector3.Distance(panel.TransformPoint(panel.rect.center), fixedCenter), Is.LessThan(.001f),
                    "Opening the menu from a different head pose must preserve its cockpit position.");
                Assert.That(Vector3.Angle(panel.forward, Vector3.forward), Is.LessThan(.01f));
            }
            camera.transform.localRotation = pose;
            camera.transform.localPosition = eye;
            Invoke(vr, "LateUpdate");
            Capture(camera, "settings-home");
            var cursor = anchor.GetComponentInChildren<VRSettingsCursor>(true);
            var besideMenu = new Ray(camera.transform.position + camera.transform.right * .2f,
                (camera.transform.forward + camera.transform.right * .7f).normalized);
            cursor.mouse = true;
            Invoke(vr, "ProcessPointer", besideMenu, false, false);
            Assert.That(cursor.gameObject.activeSelf, Is.True, "The VR mouse arrow must remain visible away from buttons so the driver can find the menu.");
            Assert.That(Vector3.Distance(besideMenu.origin, cursor.transform.position), Is.LessThanOrEqualTo(3.01f));
            Assert.That(home.activeSelf, Is.True, "Moving the mouse away must not activate or dismiss anything.");
            Invoke(vr, "ProcessControllerPointer", besideMenu, false, false);
            var beam = GameObject.Find("VR Controller Pointer").GetComponent<LineRenderer>();
            Assert.That(beam.enabled, Is.True);
            Assert.That(cursor.gameObject.activeSelf, Is.True);
            Assert.That(beam.GetPosition(0), Is.EqualTo(besideMenu.origin));
            Assert.That(beam.GetPosition(1), Is.EqualTo(cursor.transform.position));
            var away = new Ray(camera.transform.position, -camera.transform.forward);
            Invoke(vr, "ProcessControllerPointer", away, false, false);
            Assert.That(beam.enabled, Is.True);
            Assert.That(Vector3.Distance(away.origin, beam.GetPosition(1)), Is.LessThanOrEqualTo(3f));
            int recenterClicks = 0;
            reset.onClick.AddListener(() => recenterClicks++);
            Invoke(vr, "ProcessPointer", RayTo(camera, reset), true, false);
            Assert.That(home.activeSelf, Is.True, "A press must not hide the menu for a hold workflow.");
            Assert.That(camera.transform.Find("VR Recenter Guide"), Is.Null);
            Invoke(vr, "ProcessPointer", RayTo(camera, reset), false, false);
            Assert.That(recenterClicks, Is.Zero, "Holding must not repeat an action.");
            Invoke(vr, "ProcessControllerPointer", besideMenu, false, true);
            Assert.That(recenterClicks, Is.Zero, "Releasing away cancels a normal button click.");
            Click(vr, camera, reset);
            Assert.That(recenterClicks, Is.EqualTo(1), "One click invokes the recenter action once.");
            Assert.That(home.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(.5f), "Recenter must preserve the running speed.");
            Invoke(vr, "ProcessPointer", RayTo(camera, reset), false, true);
            Assert.That(recenterClicks, Is.EqualTo(1), "An extra release must not repeat recentering.");
            Invoke(vr, "ProcessPointer", RayTo(camera, reset), true, false);
            Invoke(vr, "OnApplicationFocus", false);
            Assert.That(beam.enabled, Is.False);
            Assert.That(cursor.gameObject.activeSelf, Is.False);
            Invoke(vr, "ProcessPointer", RayTo(camera, reset), false, true);
            Assert.That(recenterClicks, Is.EqualTo(1), "Losing focus cancels a pending click.");
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Settings"));
            Assert.That(handler.isSetupOpen, Is.False, "The Settings group does not open controls by itself.");
            var controls = anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Controls & inputs");
            Click(vr, camera, controls);
            Assert.That(handler.activeDialog, Is.SameAs(dialog));
            Invoke(vr, "UpdateForceFeedback");
            Assert.That(manager.runtime.disableForceFeedback, Is.True, "Controls configuration retains its feedback hold.");
            Assert.That(handler.OpenInputSetup(), Is.False, "Repeated open must not register another user.");
            Assert.That(manager.users.Count, Is.EqualTo(1));
            yield return null;
            Capture(camera, "controls");

            Click(vr, camera, dialog.GetComponentsInChildren<Button>().Single(b => b.name == "Special tests  ›"));
            Click(vr, camera, dialog.GetComponentsInChildren<Button>().Single(b => b.name == "Graphics tests  ›"));
            Assert.That(dialog.GetComponentsInChildren<Button>().Single(b => b.name == "Lighter graphics").interactable, Is.False);
            Capture(camera, "graphics-tests");
            Click(vr, camera, dialog.GetComponentsInChildren<Button>().Single(b => b.name == "Back to special tests"));
            Button Choice(string name) => dialog.GetComponentsInChildren<Button>().Single(b => b.name == name);
            Assert.That(Choice("Activate test").IsInteractable(), Is.False,
                "The test needs a local timed drive.");
            string LapModel(int row) => Choice($"Lap row {row} model").GetComponentInChildren<Text>().text;
            Assert.That(Choice("Lap row 1 model").IsInteractable(), Is.True);
            Assert.That(LapModel(1), Does.StartWith("V2 baseline"));
            Click(vr, camera, Choice("Lap row 1 model"));
            Assert.That(Choice("Load comparison").IsInteractable(), Is.False);
            Click(vr, camera, Choice("Direct rack, 6.5 MN/m"));
            Assert.That(LapModel(1), Does.StartWith("Direct rack, 6.5 MN/m"));
            Click(vr, camera, Choice("Load comparison"));
            Assert.That(LapModel(1), Does.StartWith("V2 baseline"));
            Assert.That(LapModel(2), Does.StartWith("Direct rack"));
            Assert.That(LapModel(3), Does.StartWith("Direct rack, 16 MN/m"));
            Assert.That(LapModel(4), Does.StartWith("Kinematic load transfer"));
            Click(vr, camera, Choice("Add lap"));
            Assert.That(LapModel(1), Does.StartWith("V2 baseline"));
            Assert.That(LapModel(4), Does.StartWith("Kinematic load transfer"));
            Assert.That(LapModel(5), Does.StartWith("V2 baseline"));
            Click(vr, camera, Choice("Lap row 5 model"));
            Click(vr, camera, Choice("Direct rack, 8 MN/m"));
            Assert.That(LapModel(5), Does.StartWith("Direct rack, 8 MN/m"));
            Click(vr, camera, Choice("Remove lap row 5"));
            Assert.That(LapModel(4), Does.StartWith("Kinematic load transfer"));
            Click(vr, camera, Choice("All baseline"));
            Assert.That(LapModel(4), Does.StartWith("V2 baseline"));
            Assert.That(Choice("Steering test logging").GetComponentInChildren<Text>().text, Does.EndWith("Off"));
            Click(vr, camera, Choice("Steering test logging"));
            Assert.That(Choice("Steering test logging").GetComponentInChildren<Text>().text, Does.EndWith("On"));
            Click(vr, camera, Choice("Test type"));
            Assert.That(Choice("Steering test logging").IsInteractable(), Is.False);
            Click(vr, camera, Choice("Track grip"));
            Assert.That(LapModel(1), Does.StartWith("100%"));
            Click(vr, camera, Choice("Lap row 2 model"));
            Click(vr, camera, Choice(82.5f.ToString("0.#") + "%"));
            Assert.That(LapModel(2), Does.StartWith(82.5f.ToString("0.#") + "%"));
            Click(vr, camera, Choice("Load comparison"));
            Assert.That(LapModel(9), Does.StartWith("80%"));
            Click(vr, camera, Choice("Test type"));
            Click(vr, camera, Choice("Steering comparison"));
            Assert.That(LapModel(4), Does.StartWith("V2 baseline"));
            Assert.That(Choice("Steering test logging").GetComponentInChildren<Text>().text, Does.EndWith("On"));
            Click(vr, camera, Choice("Back to controls"));
            Assert.That(dialog.steeringSetup.button.gameObject.activeInHierarchy, Is.True);

            // The real detection code processes a simulated device's raw samples.
            Click(vr, camera, dialog.steeringSetup.button);
            var wheel = dialog.wheelDetectDialog;
            Assert.That(wheel.gameObject.activeSelf, Is.True);
            Assert.That(wheel.okButton.IsInteractable(), Is.False);
            Click(vr, camera, dialog.throttleSetup.button);
            Assert.That(dialog.pedalDetectDialog.gameObject.activeSelf, Is.False, "The modal blocks buttons underneath.");
            hardware.state.analog[0] = 20000;
            Invoke(wheel, "Update");
            hardware.state.analog[0] = 32767;
            Invoke(wheel, "Update");
            hardware.state.analog[0] = -32767;
            Invoke(wheel, "Update");
            Assert.That(wheel.okButton.IsInteractable(), Is.True);
            yield return null;
            Capture(camera, "steering");
            Click(vr, camera, wheel.checkButton);
            Assert.That(wheel.gameObject.activeSelf, Is.True, "Checking direction must not save the binding.");
            Assert.That(wheel.reverseButton.gameObject.activeSelf, Is.True, "The explicit direction check must start through the VR pointer.");
            Assert.That(wheel.assigned, Is.False);
            foreach (int sample in new[] { 0, -32767, 0, 32767, 0 })
            {
                hardware.state.analog[0] = sample;
                Invoke(wheel, "Update");
            }
            Assert.That(wheel.okButton.IsInteractable(), Is.True);
            Capture(camera, "steering-verified");
            Click(vr, camera, wheel.okButton);
            yield return null;
            Assert.That(wheel.gameObject.activeSelf, Is.False);
            Invoke(dialog, "Update");
            Assert.That(dialog.steeringSetup.label.text, Does.Contain("Axis"));

            Click(vr, camera, dialog.throttleSetup.button);
            var pedal = dialog.pedalDetectDialog;
            hardware.state.analog[1] = 0;
            Invoke(pedal, "Update");
            hardware.state.analog[1] = 32767;
            Invoke(pedal, "Update");
            hardware.state.analog[1] = -32767;
            Invoke(pedal, "Update");
            Assert.That(pedal.okButton.IsInteractable(), Is.True);
            Click(vr, camera, pedal.okButton);
            yield return null;
            Invoke(dialog, "Update");
            Assert.That(dialog.throttleSetup.label.text, Does.Contain("Axis"));

            Click(vr, camera, dialog.brakeSetup.button);
            Click(vr, camera, pedal.restartButton);
            Assert.That(pedal.okButton.IsInteractable(), Is.False);
            Click(vr, camera, pedal.cancelButton);
            yield return null;
            Assert.That(dialog.brakeSetup.label.text, Is.EqualTo("None"), "Cancel preserves the previous binding.");

            Click(vr, camera, dialog.gearUpSetup.button);
            var button = dialog.buttonDetectDialog;
            hardware.state.button[0] = 1;
            Invoke(button, "Update");
            Assert.That(button.okButton.IsInteractable(), Is.True);
            Click(vr, camera, button.okButton);
            yield return null;
            Invoke(dialog, "Update");
            Assert.That(dialog.gearUpSetup.label.text, Does.Contain("Button"));

            if (dialog.steeringRangeSetup != null)
            {
                float range = dialog.steeringRangeSetup.GetValue();
                var minus = dialog.steeringRangeSetup.GetComponentsInChildren<Button>().Single(b => b.name == "−");
                Click(vr, camera, minus);
                Assert.That(dialog.steeringRangeSetup.GetValue(), Is.LessThan(range));
            }
            Invoke(dialog, "Update");
            float configuredRange = manager.settings.physicalWheelRange;
            Click(vr, camera, Choice("Special tests  ›"));
            Click(vr, camera, Choice("Save controls"));
            yield return null;
            Invoke(vr, "UpdatePresentation");
            Assert.That(handler.isSetupOpen, Is.False);
            Assert.That(manager.users.Count, Is.Zero);
            Assert.That(Time.timeScale, Is.EqualTo(.5f), "Saving from the menu preserves the running speed.");
            Assert.That(AudioListener.pause, Is.False, "Menu navigation must keep simulation audio playing.");
            Assert.That(home.activeSelf, Is.True);
            Invoke(vr, "UpdateForceFeedback");
            Assert.That(manager.runtime.disableForceFeedback, Is.EqualTo(oldFFB), "Saving releases the controls feedback hold.");
            Click(vr, camera, home.GetComponentsInChildren<Button>().Single(b => b.name == "Back to menu"));
            Click(vr, camera, home.GetComponentsInChildren<Button>().Single(b => b.name == "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(.5f), "Closing the menu must preserve the running speed.");
            Assert.That(AudioListener.pause, Is.False);
            Assert.That(manager.runtime.disableForceFeedback, Is.EqualTo(oldFFB));
            string saved = File.ReadAllText(path);
            Assert.That(saved, Does.Contain("Vr test wheel"));
            Assert.That(saved, Does.Contain("Perrinn424.Steer"));
            Assert.That(saved, Does.Contain("Perrinn424.Throttle"));
            Assert.That(saved, Does.Contain("Perrinn424.GearShiftUp"));

            Invoke(vr, "Deactivate");
            Assert.That(handler.presentationOverride, Is.Null);
            Assert.That(Cursor.lockState, Is.EqualTo(oldLock));
            Assert.That(Cursor.visible, Is.EqualTo(oldVisible));
            handler.enabled = false;
            manager.customizableMapping = new InputMapping();
            manager.settings.physicalWheelRange = 180;
            handler.enabled = true;
            vr.enabled = false;
            Assert.That(handler.hasSavedSetup, Is.True);
            Assert.That(manager.settings.physicalWheelRange, Is.EqualTo(configuredRange));
            Assert.That(JsonUtility.ToJson(manager.customizableMapping), Does.Contain("Vr test wheel"));
            var previousAnchor = anchor;
            Invoke(vr, "Activate", camera);
            vr.enabled = false;
            anchor = handler.presentationOverride.GetComponentsInParent<Transform>(true).Single(t => t.name == "VR Menu Anchor");
            Assert.That(anchor, Is.Not.SameAs(previousAnchor), "Reactivating VR creates fresh menu targets.");
            Assert.That(handler.OpenInputSetup(), Is.True, "The I-key entry point must use the VR override.");
            Invoke(vr, "UpdatePresentation");
            Assert.That(Time.timeScale, Is.EqualTo(.5f));

            handler.fileName = Path.Combine(path, "blocked.json"); // The parent is an existing file.
            LogAssert.Expect(LogType.Warning, new Regex("Error writing input settings to file:"));
            handler.CloseInputSetup();
            Invoke(vr, "UpdatePresentation");
            Assert.That(handler.saveError, Is.Not.Null);
            Assert.That(Time.timeScale, Is.EqualTo(.5f), "Failed saving leaves the running speed unchanged.");
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Settings"));
            Assert.That(handler.saveError, Is.Not.Null, "Group navigation preserves an unsuccessful save.");
            var reopen = anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Controls & inputs");
            Assert.That(reopen.GetComponentInChildren<Text>().text, Is.EqualTo("Controls & inputs unavailable"));
            handler.fileName = path;
            Click(vr, camera, reopen);
            Assert.That(handler.saveError, Is.Null);
            Click(vr, camera, handler.activeDialog.brakeSetup.button);
            Assert.That(handler.activeDialog.pedalDetectDialog.gameObject.activeSelf, Is.True);
            Invoke(vr, "OnApplicationFocus", false);
            Invoke(vr, "Deactivate");
            Assert.That(handler.isSetupOpen, Is.False);
            Assert.That(manager.users.Count, Is.Zero);
            Assert.That(Time.timeScale, Is.EqualTo(.5f), "Leaving VR during detection preserves simulation speed.");
            Assert.That(handler.OpenInputSetup(), Is.False, "Without a menu presentation, the removed window must never be a fallback.");
            Assert.That(handler.activeDialog, Is.Null);
            Assert.That(original.gameObject.activeSelf, Is.False);
            var desktopHost = new GameObject("Desktop menu host", typeof(RectTransform));
            try
            {
                var type = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
                using (var desktop = (IDisposable)Activator.CreateInstance(type, new object[] { original, desktopHost.transform, null, null, 1f, 1.25f }))
                {
                    var modern = (InputSetupDialog)type.GetField("dialog").GetValue(desktop);
                    typeof(InputSetupHandler).GetProperty("desktopPresentation", Private).SetValue(handler, modern);
                    Assert.That(handler.OpenInputSetup(), Is.True);
                    Assert.That(handler.activeDialog, Is.SameAs(modern), "Leaving VR restores the generated desktop menu.");
                    handler.enabled = false;
                    Assert.That(handler.isSetupOpen, Is.False, "Disabling the handler also closes and saves.");
                    Assert.That(manager.users.Count, Is.Zero);
                }
            }
            finally { Object.DestroyImmediate(desktopHost); }
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            if (owner != null) Object.DestroyImmediate(owner);
            if (source != null) Object.DestroyImmediate(source);
            if (cameraObject != null) Object.DestroyImmediate(cameraObject);
            manager.UnregisterDeviceProvider<VrTestProvider>();
            manager.customizableMapping = oldMapping;
            JsonUtility.FromJsonOverwrite(oldSettings, manager.settings);
            manager.runtime.disableForceFeedback = oldFFB;
            Time.timeScale = oldTime;
            AudioListener.pause = oldAudioPause;
            if (oldUnityFeedback < 0) PlayerPrefs.DeleteKey(unityFeedbackKey);
            else PlayerPrefs.SetInt(unityFeedbackKey, oldUnityFeedback);
            PlayerPrefs.Save();
            Cursor.lockState = oldLock;
            Cursor.visible = oldVisible;
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

#if ENABLE_INPUT_SYSTEM
    [UnityTest]
    public IEnumerator RawMouseClicksOperateVrAssignmentDialogsWhileShortcutsAreSuppressed()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return RawMouseDialogBody();
        yield return new ExitPlayMode();
    }

    static IEnumerator RawMouseDialogBody()
    {
        var manager = InputManager.instance;
        var mapping = manager.customizableMapping;
        var inputSettings = InputSystem.settings;
        var routing = inputSettings.editorInputBehaviorInPlayMode;
        var mode = inputSettings.updateMode;
        var background = inputSettings.backgroundBehavior;
        var mouse = InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        GameObject source = null, owner = null, cameraObject = null;
        VRInputSettings vr = null;
        string path = Path.Combine(Path.GetTempPath(), "drive424-raw-mouse-" + Guid.NewGuid().ToString("N") + ".json");
        try {
            inputSettings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            inputSettings.updateMode = UnityEngine.InputSystem.InputSettings.UpdateMode.ProcessEventsManually;
            inputSettings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
            manager.customizableMapping = new InputMapping();
            manager.RegisterDeviceProvider<VrTestProvider>();
            var hardware = manager.GetDeviceProvider<VrTestProvider>().device;
            source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
            owner = new GameObject("Raw mouse settings"); owner.SetActive(false);
            var handler = owner.AddComponent<InputSetupHandler>();
            handler.inputSetupDialog = source.GetComponentInChildren<InputSetupDialog>(true);
            handler.fileName = path; owner.SetActive(true);
            vr = owner.AddComponent<VRInputSettings>(); vr.enabled = false;
            cameraObject = new GameObject("Raw mouse camera", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>(); camera.fieldOfView = 60; camera.aspect = 1.6f;
            Invoke(vr, "Activate", camera); Invoke(vr, "OpenSettings"); Invoke(vr, "OpenControls");
            var dialog = handler.activeDialog;

            void MouseState(bool pressed) {
                var state = new UnityEngine.InputSystem.LowLevel.MouseState();
                if (pressed) state = state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left);
                InputSystem.QueueStateEvent(mouse, state); InputSystem.Update(); mouse.MakeCurrent();
                typeof(VersionCompatibility.UnityInput).GetMethod("DoUpdate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            }
            IEnumerator RawClick(Button button) {
                Canvas.ForceUpdateCanvases();
                var rect = (RectTransform)button.transform;
                var point = camera.WorldToViewportPoint(rect.TransformPoint(rect.rect.center));
                Assert.That(point.x, Is.InRange(.02f, .98f), button.name + " must be reachable by the VR mouse.");
                Assert.That(point.y, Is.InRange(.02f, .98f), button.name + " must be reachable by the VR mouse.");
                typeof(VRInputSettings).GetField("mousePosition", Private).SetValue(vr, new Vector2(point.x, point.y));
                MouseState(false);
                MouseState(true);
                if (Perrinn.Drive424.Drive424InputBindings.Capturing) {
                    Assert.That(VersionCompatibility.UnityInput.GetMouseButtonDown(0), Is.False, "Game shortcut suppression must stay enabled.");
                    Assert.That(VersionCompatibility.UnityInput.GetKeyDownUnfiltered(VersionCompatibility.UnityKey.Mouse0), Is.True);
                }
                Invoke(vr, "PollInput", true); yield return null;
                MouseState(false); Invoke(vr, "PollInput", true); yield return null;
                Invoke(vr, "UpdatePresentation");
            }
            void Calibrate(InputDetectionDialogBase active) {
                hardware.state.analog[0] = 32767; active.SendMessage("Update");
                hardware.state.analog[0] = 0; active.SendMessage("Update"); active.SendMessage("Update");
            }
            foreach (var assign in new[] { dialog.gearUpSetup.button, dialog.throttleSetup.button, dialog.steeringSetup.button }) {
                hardware.state.analog[0] = 0;
                yield return RawClick(assign);
                var active = dialog.buttonDetectDialog.gameObject.activeSelf ? (InputDetectionDialogBase)dialog.buttonDetectDialog
                    : dialog.pedalDetectDialog.gameObject.activeSelf ? dialog.pedalDetectDialog : (InputDetectionDialogBase)dialog.wheelDetectDialog;
                Assert.That(Perrinn.Drive424.Drive424InputBindings.Capturing, Is.True);
                var restart = (Button)active.GetType().GetField("restartButton").GetValue(active);
                var cancel = (Button)active.GetType().GetField("cancelButton").GetValue(active);
                var confirm = (Button)active.GetType().GetField("okButton").GetValue(active);
                if (active is ButtonDetectDialog candidate) candidate.DetectButton(hardware.definition,
                    new ControlDefinition { type = ControlType.Binary, id0 = 0, name = "Button 0" });
                else Calibrate(active);
                Assert.That(confirm.interactable, Is.True);
                yield return RawClick(restart);
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DRIVE424_POINTER_PROOF"))) {
                    CaptureSetup(camera, (RectTransform)active.transform, "raw-restart", 1440, 1000);
                    CaptureSetup(camera, (RectTransform)active.transform, "raw-restart", 390, 844);
                }
                Assert.That(confirm.interactable, Is.False, "A real mouse press must activate Restart during capture.");
                yield return RawClick(cancel);
                Assert.That(active.gameObject.activeSelf, Is.False, "A real mouse press must activate Cancel during capture.");
                yield return RawClick(assign);
                if (active is ButtonDetectDialog selected) selected.DetectButton(hardware.definition,
                    new ControlDefinition { type = ControlType.Binary, id0 = 0, name = "Button 0" });
                else Calibrate(active);
                if (active is PedalDetectDialog pedal) {
                    yield return RawClick(pedal.reverseButton);
                    yield return RawClick(pedal.moreDeadZoneButton);
                    Assert.That(pedal.deadZoneText.text, Does.Contain("1%"));
                    yield return RawClick(pedal.lessDeadZoneButton);
                    Assert.That(pedal.deadZoneText.text, Does.Contain("0%"));
                } else if (active is WheelDetectDialog steering) {
                    yield return RawClick(steering.checkButton);
                    Assert.That(steering.reverseButton.gameObject.activeSelf, Is.True);
                    yield return RawClick(steering.reverseButton);
                }
                yield return RawClick(confirm);
                Assert.That(active.gameObject.activeSelf, Is.False, "A real mouse press must confirm the candidate during capture.");
                Assert.That(active.assigned, Is.True);
                Assert.That(Perrinn.Drive424.Drive424InputBindings.Capturing, Is.False);
            }
        } finally {
            if (vr) Invoke(vr, "Deactivate");
            if (owner) Object.DestroyImmediate(owner);
            if (source) Object.DestroyImmediate(source);
            if (cameraObject) Object.DestroyImmediate(cameraObject);
            manager.UnregisterDeviceProvider<VrTestProvider>();
            manager.customizableMapping = mapping; manager.ResetAllMappings();
            InputSystem.RemoveDevice(mouse);
            inputSettings.updateMode = mode; inputSettings.editorInputBehaviorInPlayMode = routing; inputSettings.backgroundBehavior = background;
            File.Delete(path);
        }
    }
#endif

    [UnityTest]
    public IEnumerator DrivingSceneInstallsSettingsAndRendersAllVrPanels()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
        string path = Path.Combine(Path.GetTempPath(), "drive424-vr-scene-" + Guid.NewGuid().ToString("N") + ".json");
        Object.FindObjectOfType<InputSetupHandler>().fileName = path;
        foreach (var controller in Object.FindObjectsOfType<VehiclePhysics.VRCamera>())
        {
            controller.autoInitializeVR = false;
            controller.forceDeviceTrackingMode = false;
        }
        // The hardware network listener belongs to the driving installation.
        foreach (var provider in Object.FindObjectsOfType<Perrinn424.DynismaInputProvider>()) provider.enabled = false;
        foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>(true))
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter")
                behaviour.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        var handler = Object.FindObjectOfType<InputSetupHandler>();
        var vr = handler.GetComponent<VRInputSettings>();
        try
        {
            Assert.That(vr, Is.Not.Null, "The shipped scene must install VR settings without prefab edits.");
            vr.enabled = false;
            var camera = Object.FindObjectsOfType<VehiclePhysics.VRCamera>()
                .Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
            Invoke(vr, "Activate", camera);
            yield return null;
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            Capture(camera, "driver-launcher");
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Menu"));
            yield return null;
            Capture(camera, "driver-menu");
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Settings"));
            Assert.That(handler.isSetupOpen, Is.False);
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Controls & inputs"));
            yield return null;
            var corners = new Vector3[4];
            ((RectTransform)handler.activeDialog.transform).GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var viewport = camera.WorldToViewportPoint(corner);
                Assert.That(viewport.x, Is.InRange(.04f, .96f), "Controls must fit horizontally in the driving view.");
                Assert.That(viewport.y, Is.InRange(.04f, .96f), "Save and header must fit vertically in the driving view.");
            }
            Capture(camera, "driver-controls");
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var surfaces = (VehiclePhysics.VPGroundMaterialManager)car.groundMaterialManager;
            var baseline = surfaces.groundMaterials.Select(surface => surface.grip).ToArray();
            float fallback = surfaces.fallback.grip;
            Button SettingsButton(string name) => handler.activeDialog.GetComponentsInChildren<Button>()
                .Single(button => button.name == name);
            Click(vr, camera, SettingsButton("Special tests  ›"));
            Click(vr, camera, SettingsButton("Test type"));
            Click(vr, camera, SettingsButton("Track grip"));
            Click(vr, camera, SettingsButton("Lap row 1 model"));
            Click(vr, camera, SettingsButton("80%"));
            Click(vr, camera, SettingsButton("Activate test"));
            yield return null;
            Invoke(vr, "UpdatePresentation");
            Assert.That(surfaces.groundMaterials.Select(surface => surface.grip), Is.EqualTo(baseline),
                "Arming keeps the current lap at baseline.");

            var timer = Object.FindObjectOfType<VehiclePhysics.Timing.LapTimer>();
            timer.OnTimerHit(car, 0, Time.fixedTime, 0f);
            for (int i = 0; i < baseline.Length; i++)
                Assert.That(surfaces.groundMaterials[i].grip, Is.EqualTo(baseline[i] * .8f).Within(1e-6));
            Assert.That(surfaces.fallback.grip, Is.EqualTo(fallback * .8f).Within(1e-6));
            Assert.That(handler.isSetupOpen, Is.False, "Activating or stopping a special test returns to the menu.");
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Controls & inputs"));
            Click(vr, camera, SettingsButton("Special tests  ›"));
            Assert.That(SettingsButton("Test type").IsInteractable(), Is.False);
            Assert.That(SettingsButton("Steering test logging").IsInteractable(), Is.False);
            Click(vr, camera, SettingsButton("Activate test"));
            yield return null;
            Invoke(vr, "UpdatePresentation");
            Assert.That(surfaces.groundMaterials.Select(surface => surface.grip), Is.EqualTo(baseline));
            Assert.That(surfaces.fallback.grip, Is.EqualTo(fallback));

            Assert.That(handler.isSetupOpen, Is.False, "Activating or stopping a special test returns to the menu.");
            Click(vr, camera, anchor.GetComponentsInChildren<Button>().Single(b => b.name == "Controls & inputs"));
            Click(vr, camera, handler.activeDialog.steeringSetup.button);
            yield return null;
            Capture(camera, "driver-steering");
            Assert.That(handler.activeDialog.wheelDetectDialog.gameObject.activeSelf, Is.True);
            Invoke(vr, "Deactivate");
            Assert.That(handler.presentationOverride, Is.Null);
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

    static void EnsureCompatibilityInputLoop()
    {
        // EnterPlayMode can reset a custom player loop without re-running a
        // static constructor previously used by another Editor test.
        var type = typeof(VersionCompatibility.UnityInput);
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle);
        if (!HasCompatibilityInputLoop(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()))
            type.GetMethod("InjectPlayerLoopSystems", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
    }

    static bool HasCompatibilityInputLoop(UnityEngine.LowLevel.PlayerLoopSystem loop)
    {
        if (loop.type == typeof(VersionCompatibility.UnityInput)) return true;
        if (loop.subSystemList != null)
            foreach (var child in loop.subSystemList)
                if (HasCompatibilityInputLoop(child)) return true;
        return false;
    }

    static void Click(VRInputSettings vr, Camera camera, Button button)
    {
        Ray ray = RayTo(camera, button);
        Invoke(vr, "ProcessPointer", ray, true, false);
        Invoke(vr, "ProcessPointer", ray, false, true);
    }

    static Ray RayTo(Camera camera, Button button)
    {
        Canvas.ForceUpdateCanvases();
        var rect = (RectTransform)button.transform;
        return new Ray(camera.transform.position, rect.TransformPoint(rect.rect.center) - camera.transform.position);
    }

    static object Invoke(object target, string method, params object[] args)
    {
        return target.GetType().GetMethod(method, Private).Invoke(target, args);
    }

    static void CaptureSetup(Camera camera, RectTransform panel, string stage, int width, int height)
    {
        var previous = camera.targetTexture; var active = RenderTexture.active;
        bool orthographic = camera.orthographic; float size = camera.orthographicSize, aspect = camera.aspect;
        var texture = new RenderTexture(width, height, 24); var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        try {
            Canvas.ForceUpdateCanvases(); var corners = new Vector3[4]; panel.GetWorldCorners(corners);
            camera.orthographic = true; camera.aspect = (float)width / height;
            camera.orthographicSize = Mathf.Max(.65f, Vector3.Distance(corners[0], corners[3]) * .55f / camera.aspect);
            texture.Create(); camera.targetTexture = texture; RenderTexture.active = texture;
            GL.Clear(true, true, new Color32(7, 13, 17, 255)); camera.Render(); GL.Flush();
            RenderTexture.active = texture; pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
            string directory = Environment.GetEnvironmentVariable("DRIVE424_POINTER_PROOF") ?? "/private/tmp/drive424-vr-menu-025-20261130/renders";
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, stage + "-" + width + ".png"), pixels.EncodeToPNG());
        } finally {
            camera.targetTexture = previous; camera.orthographic = orthographic; camera.orthographicSize = size; camera.aspect = aspect;
            RenderTexture.active = active; Object.DestroyImmediate(texture); Object.DestroyImmediate(pixels);
        }
    }

    static void Capture(Camera camera, string name)
    {
        var vr = Object.FindObjectOfType<VRInputSettings>();
        if (vr != null)
        {
            Invoke(vr, "UpdatePresentation");
            var view = typeof(VRInputSettings).GetField("view", Private).GetValue(vr);
            var page = (Transform)view.GetType().GetProperty("Page").GetValue(view);
            var target = page.GetComponentsInChildren<Button>().First(b => b.IsActive() && b.IsInteractable());
            Invoke(vr, "ProcessControllerPointer", RayTo(camera, target), false, false);
        }
        Canvas.ForceUpdateCanvases();
        var cursor = Object.FindObjectOfType<VRSettingsCursor>();
        Assert.That(cursor.GetComponent<CanvasRenderer>(), Is.Not.Null, "The custom cursor needs a CanvasRenderer.");
        var cursorPosition = camera.WorldToViewportPoint(cursor.transform.position);
        Assert.That(cursorPosition.x, Is.InRange(0f, 1f));
        Assert.That(cursorPosition.y, Is.InRange(0f, 1f));
        Assert.That(cursor.transform.lossyScale.x, Is.InRange(.0001f, .002f), "The cursor must retain its world-space scale.");
        var texture = new RenderTexture(1600, 1000, 24);
        var previous = camera.targetTexture;
        var active = RenderTexture.active;
        var pixels = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
        try
        {
            texture.Create();
            camera.targetTexture = texture;
            RenderTexture.active = texture;
            GL.Clear(true, true, camera.backgroundColor);
            Canvas.ForceUpdateCanvases();
            camera.Render();
            GL.Flush();
            RenderTexture.active = texture;
            pixels.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0);
            pixels.Apply();
            string output = Path.Combine(Path.GetTempPath(), "drive424-vr-settings-review");
            Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
            var cursorSample = camera.WorldToViewportPoint(cursor.transform.TransformPoint(new Vector3(8.5f, 0, 0)));
            var ring = pixels.GetPixel(Mathf.RoundToInt(cursorSample.x * 1600), Mathf.RoundToInt(cursorSample.y * 1000));
            Assert.That(Mathf.Min(ring.r, ring.g, ring.b), Is.GreaterThan(.5f), "The controller marker must be visible over a target.");
        }
        finally
        {
            camera.targetTexture = previous;
            RenderTexture.active = active;
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(pixels);
        }
    }

    // Exercises the actual VPP binding/calibration code without a Windows wheel.
    public sealed class VrTestDevice : InputDevice
    {
        public bool sampleOnUpdate;
        public int nextAnalog;
        public override void Open() { }
        public override void Close() { }
        public override void Update() { if (sampleOnUpdate) state.analog[0] = nextAnalog; }
        public override void SetCustomControlName(ref ControlDefinition control)
        {
            control.name = (control.type == ControlType.Analog ? "Axis " : "Button ") + control.id0;
        }
    }

    public sealed class VrTestProvider : InputDeviceProvider
    {
        public readonly VrTestDevice device = new VrTestDevice { definition = new DeviceDefinition { name = "Vr test wheel", product = "VR test", instance = "VR test" } };
        public bool connected = true;
        bool wasConnected = true;
        public override bool Initialize() { return true; }
        public override void Release() { }
        public override void Update() { device.Update(); }
        public override bool DetectDevicesChanged() { return wasConnected != connected; }
        public override void EnumerateConnectedDevices() { wasConnected = connected; }
        public override DeviceDefinition[] GetDeviceList() { return connected ? new[] { device.definition } : Array.Empty<DeviceDefinition>(); }
        public override InputDevice GetDevice(DeviceDefinition definition, DeviceSearchMode mode = DeviceSearchMode.Default) { return connected && definition.Match(device.definition) ? device : null; }
        public override InputDevice GetDeviceByIndex(int index) { return index == 0 ? device : null; }
        public override DeviceInfo GetDeviceInfo(int index) { return new DeviceInfo { name = device.definition.name, axes = 3, buttons = 1 }; }
        public override void OpenAllDevices() { }
        public override void CloseAllDevices() { }
        public override void CloseUnusedDevices() { }
        public override void TakeControlSnapshot() { device.TakeControlSnapshot(); }
        public override bool DetectPressedControl(ref ControlDefinition control, ref DeviceDefinition definition)
        {
            if (!device.DetectPressedControl(ref control)) return false;
            definition = device.definition;
            return true;
        }
    }
}
