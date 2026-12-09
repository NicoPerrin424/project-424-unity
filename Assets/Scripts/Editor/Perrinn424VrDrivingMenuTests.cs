using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424;
using Perrinn424.CameraSystem;
using Perrinn424.AutopilotSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;
using Path = System.IO.Path;

public class Perrinn424VrDrivingMenuTests
{
    [UnityTest]
    public IEnumerator EscapeNavigatesOneLevelThroughDesktopPagesAndBackToDriving()
    {
        EditorSceneManager.OpenScene(Scenes[0]);
        var handler = Object.FindObjectOfType<InputSetupHandler>();
        string settings = Path.Combine(Path.GetTempPath(), "drive424-escape-" + System.Guid.NewGuid().ToString("N") + ".json");
        handler.fileName = settings;
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        { camera.autoInitializeVR = false; camera.forceDeviceTrackingMode = false; }
        foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>())
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter") behaviour.enabled = false;
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        handler = Object.FindObjectOfType<InputSetupHandler>();
        var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var launcher = Object.FindObjectsOfType<Button>().Single(b => b.name == "Menu");
        var menu = launcher.transform.parent.Find("Desktop driving menu");
        launcher.onClick.Invoke();
        foreach (string page in new[] { "Race starts", "Display", "Car setup", "Keyboard", "Lap times", "Exit driving" })
        {
            Find(menu, page).onClick.Invoke();
            Assert.That(menu.gameObject.activeSelf, Is.False, page);
            if (page == "Car setup") {
                var setupPage = menu.parent.Find("Car setup");
                var assign = Find(setupPage, "Assign buttons");
                assign.onClick.Invoke();
                Assert.That(assign.GetComponentInChildren<Text>().text, Is.EqualTo("✓ Done assigning"));
                yield return Escape(keyboard);
                Assert.That(setupPage.gameObject.activeSelf, Is.True, "Leave assignment mode first");
                Assert.That(assign.GetComponentInChildren<Text>().text, Is.EqualTo("Assign buttons"));
            }
            yield return Escape(keyboard);
            Assert.That(menu.gameObject.activeSelf, Is.True, page + " returns to menu");
        }
        Find(menu, "Controls & inputs").onClick.Invoke();
        yield return null;
        var dialog = handler.activeDialog;
        Find(dialog.transform, "Special tests  ›").onClick.Invoke();
        var section = dialog.transform.Find("Special tests section");
        foreach (string page in new[] { "Graphics tests  ›", "Test type" })
        {
            Find(section, page).onClick.Invoke();
            yield return Escape(keyboard);
            Assert.That(section.gameObject.activeSelf, Is.True, page + " keeps special tests open");
            Assert.That(section.Find("Graphics tests").gameObject.activeSelf, Is.False);
            Assert.That(section.Find("Lap model options").gameObject.activeSelf, Is.False);
        }
        yield return Escape(keyboard);
        Assert.That(section.gameObject.activeSelf, Is.False);
        Assert.That(dialog.gameObject.activeSelf, Is.True);
        dialog.lookLeftSetup.button.onClick.Invoke();
        yield return null;
        yield return Escape(keyboard);
        Assert.That(dialog.buttonDetectDialog.gameObject.activeSelf, Is.False);
        Assert.That(dialog.gameObject.activeSelf, Is.True, "Cancel capture only");
        yield return Escape(keyboard);
        Assert.That(handler.isSetupOpen, Is.False);
        Assert.That(menu.gameObject.activeSelf, Is.True, "Closing controls must not skip menu");
        yield return Escape(keyboard);
        Assert.That(menu.gameObject.activeSelf, Is.True, "Return through the Settings group");
        yield return Escape(keyboard);
        Assert.That(menu.gameObject.activeSelf, Is.False, "Back to driving");
        yield return Escape(keyboard);
        Assert.That(menu.gameObject.activeSelf, Is.False, "Escape while driving stays in driving");
        var vr = handler.GetComponent<VRInputSettings>();
        vr.enabled = false;
        var headset = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
        bool previousFfb = InputManager.instance.runtime.disableForceFeedback;
        Invoke(vr, "Activate", headset);
        try {
            Invoke(vr, "OpenSettings");
            var view = typeof(VRInputSettings).GetField("view", Private).GetValue(vr);
            var home = Find(GameObject.Find("VR Menu Anchor").transform, "Back to driving").transform.parent.parent;
            foreach (string page in new[] { "Race starts", "Display", "Car setup", "Keyboard", "Lap times", "Exit driving" }) {
                Find(home, page).onClick.Invoke();
                Assert.That(home.gameObject.activeSelf, Is.False);
                Invoke(view, "NavigateBack");
                Assert.That(home.gameObject.activeSelf, Is.True, "VR " + page);
            }
            Invoke(view, "NavigateBack");
            Assert.That(home.gameObject.activeSelf, Is.False);
            Assert.That((bool)typeof(VRInputSettings).GetField("menuActive", Private).GetValue(vr), Is.False);
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.EqualTo(previousFfb));
        }
        finally { Invoke(vr, "Deactivate"); }
        UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
        if (File.Exists(settings)) File.Delete(settings);
        yield return new ExitPlayMode();
    }

    static IEnumerator Escape(UnityEngine.InputSystem.Keyboard keyboard)
    {
        var settings = UnityEngine.InputSystem.InputSystem.settings;
        var background = settings.backgroundBehavior;
        var editorInput = settings.editorInputBehaviorInPlayMode;
        settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        bool delivered = false;
        System.Action deliver = () => {
            if (UnityEngine.InputSystem.LowLevel.InputState.currentUpdateType == UnityEngine.InputSystem.LowLevel.InputUpdateType.Editor) return;
            keyboard.MakeCurrent();
            typeof(VersionCompatibility.UnityInput).GetMethod("DoUpdate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            if (!VersionCompatibility.UnityInput.GetKeyDownUnfiltered(VersionCompatibility.UnityKey.Escape)) return;
            delivered = true;
            var handler = Object.FindObjectOfType<InputSetupHandler>();
            var dialog = handler.activeDialog;
            if (dialog) {
                if (dialog.buttonDetectDialog.gameObject.activeSelf) Invoke(dialog.buttonDetectDialog, "Update");
                Invoke(dialog, "Update");
            }
            foreach (var ui in Object.FindObjectsOfType<Perrinn424.UI.UserInterfaceController>()) {
                var presentation = ui.GetType().GetField("drivingMenu", Private).GetValue(ui);
                if (presentation != null) {
                    presentation.GetType().GetMethod("Update").Invoke(presentation, null);
                    presentation.GetType().GetMethod("Update").Invoke(presentation, null);
                }
            }
        };
        UnityEngine.InputSystem.InputSystem.onAfterUpdate += deliver;
        try {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
                new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
            UnityEngine.InputSystem.InputSystem.Update();
            Assert.That(delivered, Is.True, "Deliver Escape in the game's input update, outside the Editor test-runner phase");
        }
        finally {
            UnityEngine.InputSystem.InputSystem.onAfterUpdate -= deliver;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.InputSystem.InputSystem.Update();
            settings.backgroundBehavior = background;
            settings.editorInputBehaviorInPlayMode = editorInput;
        }
        yield return null;
        yield return null;
    }

    [UnityTest]
    public IEnumerator SpecialTestsKeepOnlyDrivingAndGraphicsControls()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        string settings = Path.Combine(Path.GetTempPath(), "drive424-special-menu-" + System.Guid.NewGuid().ToString("N") + ".json");
        Object.FindObjectOfType<InputSetupHandler>().fileName = settings;
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        { camera.autoInitializeVR = false; camera.forceDeviceTrackingMode = false; }
        foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>())
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter") behaviour.enabled = false;
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        var handler = Object.FindObjectOfType<InputSetupHandler>();
        Assert.That(handler.OpenInputSetup(), Is.True);
        var dialog = handler.activeDialog.transform;
        Find(dialog, "Special tests  ›").onClick.Invoke();
        yield return null;
        Canvas.ForceUpdateCanvases();
        var section = dialog.Find("Special tests section");
        Assert.That(section.GetComponentsInChildren<Button>(true).Any(b => b.name == "Replay bots  ›" || b.name == "Race starts  ›"), Is.False);
        CaptureSpecialMenu(Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled), dialog, "special-tests-menu");
        var cameraView = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
        Find(section, "Test type").onClick.Invoke();
        Assert.That(section.Find("Lap model options").gameObject.activeSelf, Is.True);
        Find(section, "Graphics tests  ›").onClick.Invoke();
        Assert.That(section.Find("Lap model options").gameObject.activeSelf, Is.False);
        Assert.That(section.Find("Lap plan").gameObject.activeSelf, Is.False);
        Assert.That(Find(section, "Lighter graphics").interactable, Is.False);
        CaptureSpecialMenu(cameraView, dialog, "graphics-tests-menu");
        var graphicsButtons = section.GetComponentsInChildren<Button>();
        for (int i = 0; i < graphicsButtons.Length; i++)
            for (int j = i + 1; j < graphicsButtons.Length; j++) {
                var first = LocalBounds(section, (RectTransform)graphicsButtons[i].transform);
                var second = LocalBounds(section, (RectTransform)graphicsButtons[j].transform);
                first.xMin -= 8; first.xMax += 8; first.yMin -= 8; first.yMax += 8;
                Assert.That(first.Overlaps(second), Is.False, graphicsButtons[i].name + " crowds " + graphicsButtons[j].name);
            }
        Find(section, "Back to special tests").onClick.Invoke();
        Assert.That(section.Find("Lap plan").gameObject.activeSelf, Is.True);
        Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("Graphics tests  ›"));
        handler.CloseInputSetup();
        if (File.Exists(settings)) File.Delete(settings);
        yield return new ExitPlayMode();
    }

    static Rect LocalBounds(Transform parent, RectTransform child)
    {
        var corners = new Vector3[4]; child.GetWorldCorners(corners);
        var points = corners.Select(parent.InverseTransformPoint).ToArray();
        return Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y), points.Max(p => p.x), points.Max(p => p.y));
    }

    static void CaptureSpecialMenu(Camera camera, Transform dialog, string name)
    {
        CaptureSpecialMenuAtSize(camera, dialog, name, 1440, 1000);
        CaptureSpecialMenuAtSize(camera, dialog, name, 390, 844);
    }

    static void CaptureSpecialMenuAtSize(Camera camera, Transform dialog, string name, int width, int height)
    {
        string output = System.Environment.GetEnvironmentVariable("DRIVE424_MENU_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        var root = dialog.GetComponentsInParent<Transform>(true).First(t => t.name == "Desktop Input Configuration");
        var previousParent = root.parent; var position = root.localPosition; var scale = root.localScale;
        var rotation = root.localRotation;
        var canvases = root.GetComponentsInChildren<Canvas>(true);
        var modes = canvases.Select(c => c.renderMode).ToArray();
        var cameras = canvases.Select(c => c.worldCamera).ToArray();
        var distances = canvases.Select(c => c.planeDistance).ToArray();
        var transforms = root.GetComponentsInChildren<Transform>(true);
        var layers = transforms.Select(t => t.gameObject.layer).ToArray();
        var scaler = root.GetComponent<CanvasScaler>();
        var previousMode = scaler.uiScaleMode; var previousScale = scaler.scaleFactor;
        var captureObject = new GameObject("Isolated menu capture", typeof(Camera));
        var capture = captureObject.GetComponent<Camera>();
        capture.clearFlags = CameraClearFlags.SolidColor; capture.backgroundColor = new Color32(14, 20, 25, 255);
        capture.cullingMask = 1 << 31; capture.nearClipPlane = .01f;
        var active = RenderTexture.active;
        var texture = new RenderTexture(width, height, 24) { antiAliasing = 4 };
        var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            root.SetParent(null, false); root.localScale = Vector3.one;
            for (int i = 0; i < transforms.Length; i++) transforms[i].gameObject.layer = 31;
            foreach (var canvas in canvases)
            { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = capture; canvas.planeDistance = 1; }
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; scaler.scaleFactor = Mathf.Min((width - 32) / 820f, (height - 32) / ((RectTransform)dialog).sizeDelta.y);
            capture.targetTexture = texture; Canvas.ForceUpdateCanvases(); capture.Render(); RenderTexture.active = texture;
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
            File.WriteAllBytes(Path.Combine(output, name + "-" + width + ".png"), pixels.EncodeToPNG());
        }
        finally
        {
            capture.targetTexture = null; RenderTexture.active = active;
            Object.DestroyImmediate(pixels); texture.Release(); Object.DestroyImmediate(texture); Object.DestroyImmediate(captureObject);
            root.SetParent(previousParent, false); root.localPosition = position; root.localScale = scale; root.localRotation = rotation;
            for (int i = 0; i < canvases.Length; i++)
            { canvases[i].renderMode = modes[i]; canvases[i].worldCamera = cameras[i]; canvases[i].planeDistance = distances[i]; }
            for (int i = 0; i < transforms.Length; i++) transforms[i].gameObject.layer = layers[i];
            scaler.uiScaleMode = previousMode; scaler.scaleFactor = previousScale;
            Canvas.ForceUpdateCanvases();
        }
    }

    static IEnumerator WaitForRestart()
    {
        float deadline = Time.realtimeSinceStartup + 10;
        while (Drive424SimulationRestart.InProgress && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(Drive424SimulationRestart.InProgress, Is.False, "The shared restart must complete.");
    }
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string[] Scenes = new[] {
        "Assets/Scenes/424 Nordschleife Scene.unity",
        "Assets/Scenes/424 Silverstone Scene.unity",
        "Assets/Scenes/424 Le Mans Scene.unity"
    }.Where(File.Exists).ToArray();

    static readonly string[] CameraScenes = Scenes.Concat(new[] {
        "Assets/Scenes/424 Goodwood Scene.unity",
        "Assets/Scenes/424 Spa Scene.unity"
    }).Where(File.Exists).ToArray();

    [UnityTearDown]
    public IEnumerator LeavePlayModeAfterFailedAssertions()
    {
        MGUAudioUpdater.EditorEnabled-=MuteTestMotor;
        if (UnityEditor.EditorApplication.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator AutopilotCameraShortcutsWorkAcrossAllScenes([ValueSource(nameof(CameraScenes))] string scene)
    {
        EditorSceneManager.OpenScene(scene);
        string path = Path.Combine(Path.GetTempPath(), "drive424-vr-cameras-" + System.Guid.NewGuid().ToString("N") + ".json");
        Object.FindObjectOfType<InputSetupHandler>().fileName = path;
        foreach (var camera in Object.FindObjectsOfType<VRCamera>()) { camera.autoInitializeVR = false; camera.forceDeviceTrackingMode = false; }
        foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>())
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter") behaviour.enabled = false;
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        if (scene.Contains("Goodwood")) {
            // The covered reveal uses wall time; wait for the actual green,
            // rather than assuming simulation-time waiting finishes its hold.
            yield return null;
            yield return null;
            var run = Object.FindObjectOfType<GoodwoodRun>();
            var returning = typeof(GoodwoodRun).GetField("returning", Private);
            float deadline = Time.realtimeSinceStartup + 25f;
            while ((bool)returning.GetValue(run) && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That((bool)returning.GetValue(run), Is.False, "Goodwood must reach green before selecting autopilot cameras");
        }
        var vr = Object.FindObjectOfType<InputSetupHandler>().GetComponent<VRInputSettings>();
        float oldTime = Time.timeScale;
        bool oldFFB = InputManager.instance.runtime.disableForceFeedback;
        try
        {
            vr.enabled = false;
            var camera = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
            Invoke(vr, "Activate", camera);
            var controller = Object.FindObjectOfType<CameraController>();
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var autopilot = car.GetComponentInChildren<BaseAutopilot>();
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            var shortcuts = anchor.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Autopilot cameras");
            var buttons = shortcuts.GetComponentsInChildren<Button>(true);
            Assert.That(buttons.Length, Is.EqualTo(CameraController.SelectableModes.Count));
            var previousRect = (RectTransform)buttons[0].transform;
            for (int i = 1; i < buttons.Length; i++)
            {
                var rect = (RectTransform)buttons[i].transform;
                Assert.That(rect.anchoredPosition.x, Is.EqualTo(previousRect.anchoredPosition.x), "Camera choices form one side column.");
                Assert.That(Mathf.Abs(rect.anchoredPosition.y - previousRect.anchoredPosition.y), Is.GreaterThan(rect.rect.height + 8), "Each trigger target has a separated hit area.");
                previousRect = rect;
            }
            Assert.That(shortcuts.gameObject.activeInHierarchy, Is.False, "Manual driving has no VR camera shortcuts.");
            Invoke(vr, "SelectCamera", CameraController.Mode.SmoothFollow);
            Invoke(vr, "SelectCamera", CameraController.Mode.Drone);
            Assert.That(controller.CurrentMode, Is.EqualTo(CameraController.Mode.Driver), "A hidden camera choice cannot switch while autopilot is off.");
            var menu = Find(anchor, "Menu");
            float soloChoicesY = ((RectTransform)shortcuts).anchoredPosition.y;
            var traffic = Drive424TrafficDisplay.Ensure(car.transform);
            traffic.Register("test-slot", car.transform, new Drive424TrafficDriver { displayName = "Test Driver" }, () => true);
            Invoke(vr, "UpdatePresentation");
            Invoke(traffic, "Update");
            var list = (RectTransform)anchor.GetComponentsInChildren<Transform>().Single(t => t.name == "Traffic list");
            var menuRect = (RectTransform)menu.transform;
            var menuCanvas = menu.GetComponentInParent<Canvas>();
            Assert.That(list.GetComponentInParent<Canvas>(), Is.SameAs(menuCanvas));
            Assert.That(list.GetComponentInChildren<Graphic>().material, Is.SameAs(menu.targetGraphic.material));
            Assert.That(list.GetComponentsInChildren<Graphic>(true).Any(graphic => graphic.raycastTarget), Is.False);
            var mount = (RectTransform)list.parent;
            var cameraChoicesRect = (RectTransform)shortcuts;
            var summary = (RectTransform)mount.parent.Find("Lap summary");
            Assert.That(summary, Is.Not.Null);
            Assert.That(list.localPosition.z + mount.localPosition.z, Is.EqualTo(menuRect.localPosition.z));
            Assert.That(list.rect.size, Is.EqualTo(mount.rect.size));
            Assert.That(mount.anchoredPosition.x, Is.EqualTo(summary.anchoredPosition.x));
            Assert.That(summary.anchoredPosition.y - summary.rect.height - mount.anchoredPosition.y, Is.GreaterThan(8));
            var pillarCorners = new Vector3[4];
            summary.GetWorldCorners(pillarCorners);
            Assert.That(camera.WorldToViewportPoint(pillarCorners[2]).x, Is.LessThan(.28f),
                "The right edge of the lap summary must stay out of the central driving view.");
            var pillarPosition = summary.position;
            var initialRotation = camera.transform.localRotation;
            camera.transform.localRotation *= Quaternion.Euler(0, 20, 0);
            Invoke(vr, "LateUpdate");
            Assert.That(Vector3.Distance(summary.position, pillarPosition), Is.LessThan(.0001f),
                "Aiming the menu while looking aside must not move the pillar stack.");
            camera.transform.localRotation = initialRotation;
            Invoke(vr, "LateUpdate");
            Assert.That(camera.WorldToViewportPoint(menuRect.position).x, Is.GreaterThan(.5f));
            Assert.That(cameraChoicesRect.anchoredPosition.y, Is.EqualTo(soloChoicesY));

            Click(vr, camera, menu);
            Assert.That(list.gameObject.activeInHierarchy, Is.False);
            var home = Find(anchor, "Back to driving").transform.parent.parent;
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.True);
            Assert.That(shortcuts.gameObject.activeInHierarchy, Is.False, "The full menu owns interaction while open.");
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(shortcuts.gameObject.activeInHierarchy, Is.True);
            Assert.That(list.gameObject.activeInHierarchy, Is.True);
            var followButton = buttons.Single(button => button.name == "Follow");
            Canvas.ForceUpdateCanvases();
            var followRect = (RectTransform)followButton.transform;
            var hoverRay = new Ray(camera.transform.position, followRect.TransformPoint(followRect.rect.center) - camera.transform.position);
            Invoke(vr, "ProcessPointer", hoverRay, false, false);
            var hoverColour = followButton.targetGraphic.color;
            Assert.That(hoverColour, Is.Not.EqualTo(followButton.colors.normalColor));
            Invoke(vr, "UpdatePresentation");
            Invoke(vr, "ProcessPointer", hoverRay, false, false);
            Assert.That(followButton.targetGraphic.color, Is.EqualTo(hoverColour), "A stationary controller must retain hover feedback across refreshes.");
            Click(vr,camera,menu);
            Click(vr,camera,Find(home,"Car setup"));
            var setupSave=anchor.GetComponentsInChildren<Button>().Single(b=>b.name=="Save");
            var setupRoot=setupSave.transform.parent;
            Assert.That(home.gameObject.activeSelf,Is.False);
            Click(vr,camera,Find(setupRoot,"Acceleration & braking"));
            Assert.That(setupRoot.GetComponentsInChildren<Transform>().Any(t=>t.name=="driver-response"),Is.True);
            Click(vr,camera,Find(setupRoot,"Increase Brake response"));
            Assert.That(setupRoot.GetComponentsInChildren<Text>().Any(t=>t.text=="1.1 (1.0)"),Is.True,"VR controls must adjust the shared setup value");
            Click(vr,camera,Find(setupRoot,"Revert to default"));
            Assert.That(setupRoot.GetComponentsInChildren<Text>().Any(t=>t.text=="1.1 (1.0)"),Is.False);
            Click(vr,camera,Find(setupRoot,"Back to menu"));
            Click(vr,camera,Find(home,"Back to driving"));
            traffic.enabled = false;
            Invoke(vr, "UpdatePresentation");
            Assert.That(((RectTransform)shortcuts).anchoredPosition.y, Is.EqualTo(soloChoicesY));
            Assert.That(list.GetComponentInParent<Canvas>(true).renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(list.parent.parent.name, Is.EqualTo("Left"));
            var modes = new[] { CameraController.Mode.SmoothFollow, CameraController.Mode.PhysicsRear,
                CameraController.Mode.Tv, CameraController.Mode.Drone, CameraController.Mode.Driver };
            var labels = new[] { "Follow", "Physics", "TV", "Drone", "Cockpit" };
            for (int i = 0; i < modes.Length; i++)
            {
                Click(vr, camera, buttons.Single(button => button.name == labels[i]));
                Assert.That(controller.CurrentMode, Is.EqualTo(modes[i]), labels[i]);
                Assert.That(Time.timeScale, Is.EqualTo(oldTime), "Camera shortcuts must not pause autopilot.");
                Assert.That(autopilot.IsOn, Is.True);
                Assert.That(camera.GetComponent<VRCamera>().isActiveAndEnabled, Is.True, "Changing view must retain headset tracking.");
                Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.True);
                if (i == 0) Capture(camera, "cameras-" + Path.GetFileNameWithoutExtension(scene));
                yield return null;
            }
            Click(vr, camera, buttons.Single(button => button.name == "Drone"));
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(controller.CurrentMode, Is.EqualTo(CameraController.Mode.Driver));
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(shortcuts.gameObject.activeInHierarchy, Is.False);
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.False);
            // A keyboard/reference change is observed without going through the VR menu.
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Click(vr, camera, Find(home, "Back to driving"));
            Click(vr, camera, buttons.Single(button => button.name == "TV"));
            autopilot.ToggleStatus();
            Invoke(vr, "UpdatePresentation");
            Assert.That(controller.CurrentMode, Is.EqualTo(CameraController.Mode.Driver));
            Assert.That(shortcuts.gameObject.activeInHierarchy, Is.False);
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Click(vr, camera, Find(home, "Back to driving"));
            var physics = controller.physicsCameraRear.GetComponent<PhysicsCameraMode>();
            var parts = physics.disableGameObjects.Where(part => part != null).ToDictionary(part => part, part => part.activeSelf);
            Click(vr, camera, buttons.Single(button => button.name == "Physics"));
            Assert.That(controller.physicsCameraRear.activeSelf, Is.True);
            Invoke(vr, "Deactivate");
            Assert.That(controller.CurrentMode, Is.EqualTo(CameraController.Mode.Driver), "Leaving VR controls must restore the cockpit.");
            Assert.That(controller.physicsCameraRear.activeSelf, Is.False);
            foreach (var part in parts) Assert.That(part.Key.activeSelf, Is.EqualTo(part.Value), "Restore the car body after Physics.");
            Assert.That(autopilot.IsOn, Is.True, "Closing VR controls does not turn off the chosen driving assistance.");
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            Time.timeScale = oldTime;
            InputManager.instance.runtime.disableForceFeedback = oldFFB;
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

    static void MuteTestMotor(MGUAudioUpdater sound){sound.enabled=false;}

    [UnityTest]
    public IEnumerator DisplayMenuControlsDrivingAndConfirmsExit()
    {
        EditorSceneManager.OpenScene(Scenes[0]);
        if(System.Environment.GetCommandLineArgs().Contains("-noaudio"))
            foreach(var sound in Object.FindObjectsOfType<MGUAudioUpdater>(true))sound.enabled=false;
        var setup = Object.FindObjectOfType<InputSetupHandler>();
        setup.fileName = Path.Combine(Path.GetTempPath(), "drive424-display-menu-" + System.Guid.NewGuid().ToString("N") + ".json");
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        {
            camera.autoInitializeVR = false;
            camera.forceDeviceTrackingMode = false;
        }
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        if(System.Environment.GetCommandLineArgs().Contains("-noaudio"))MGUAudioUpdater.EditorEnabled+=MuteTestMotor;
        yield return null;

        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var autopilot = car.GetComponentInChildren<BaseAutopilot>();
        var hatch = car.GetComponentInChildren<Perrinn424CadHatch>();
        var button = Object.FindObjectsOfType<Button>().Single(b => b.name == "Menu");
        var menu = button.transform.parent.Find("Desktop driving menu");
        var confirmation = menu.parent.Find("Desktop exit confirmation");
        AudioListener.pause = false;
        button.onClick.Invoke();
        yield return null;
        Assert.That(AudioListener.pause, Is.False, "Opening the desktop menu must keep simulation audio playing.");

        Assert.That(menu.GetComponentsInChildren<Button>().Length, Is.EqualTo(7));
        var outerFrame = (RectTransform)menu.parent;
        var outside = Object.FindObjectOfType<Perrinn424.UI.DrivingMenuBackdrop>();
        var gesture = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) {
            button = UnityEngine.EventSystems.PointerEventData.InputButton.Left, position = Vector2.one };
        outside.OnPointerDown(gesture); outside.OnPointerUp(gesture);
        Assert.That(menu.gameObject.activeSelf, Is.False, "Outside click closes without exiting driving");
        Assert.That(UnityEditor.EditorApplication.isPlaying, Is.True);
        button.onClick.Invoke();
        gesture.position=Vector2.one;outside.OnPointerDown(gesture);gesture.position=new Vector2(40,10);outside.OnDrag(gesture);
        gesture.position=Vector2.one;outside.OnPointerUp(gesture);
        Assert.That(menu.gameObject.activeSelf,Is.True,"Outside camera drags do not dismiss, even after returning");
        var center = RectTransformUtility.WorldToScreenPoint(null, menu.TransformPoint(((RectTransform)menu).rect.center));
        gesture.position = center; outside.OnPointerDown(gesture); gesture.position = Vector2.one; outside.OnPointerUp(gesture);
        Assert.That(menu.gameObject.activeSelf, Is.True, "Dragging out must not dismiss");
        Find(menu, "Car setup").onClick.Invoke();
        var setupPage = outerFrame.Find("Car setup");
        var draftColour = SetupMenuDefinition.Shared.colours.First(c => c.id != "white");
        Find(setupPage, draftColour.name).onClick.Invoke();
        Find(setupPage, "Assign buttons").onClick.Invoke();
        gesture.position = Vector2.one; outside.OnPointerDown(gesture); outside.OnPointerUp(gesture);
        Assert.That(setupPage.gameObject.activeSelf, Is.True, "Outside click cannot interrupt assignment");
        Find(setupPage, "Assign buttons").onClick.Invoke();
        outside.OnPointerDown(gesture); outside.OnPointerUp(gesture);
        Assert.That(setupPage.gameObject.activeSelf, Is.False);
        button.onClick.Invoke(); Find(menu, "Car setup").onClick.Invoke();
        Assert.That(Find(setupPage, draftColour.name).transform.Find("Selected colour").GetComponent<Image>().enabled, Is.True, "Reopening preserves the applied colour");
        Find(setupPage, "Back to menu").onClick.Invoke();
        Find(menu, "Autopilot: Off").onClick.Invoke();
        Assert.That(autopilot.IsOn, Is.True);
        Find(menu, "Autopilot: Off").onClick.Invoke();
        Assert.That(autopilot.IsOn, Is.False);
        var hatchButton = Find(menu, "Hatch & headrest off");
        hatchButton.onClick.Invoke();
        Assert.That(hatch.Fitted || hatch.HeadrestFitted, Is.False);
        hatchButton.onClick.Invoke();
        Assert.That(hatch.Fitted && hatch.HeadrestFitted, Is.True);

        Find(menu, "Session").onClick.Invoke();
        var sessionPage = menu.Find("Session choices");
        yield return null;
        Assert.That(sessionPage.gameObject.activeSelf, Is.True);
        Assert.That(menu.gameObject.activeSelf, Is.True);
        var join = Find(sessionPage, "Join session");
        Assert.That(join.GetComponentInChildren<Text>().text, Is.EqualTo("Join session unavailable"));
        Assert.That(join.interactable, Is.False, "A solo launch without a delegated admission must request a new Drive.");
        AssertSessionPage(sessionPage);
        CaptureSessionPage(menu, "session-desktop-unavailable");
        using var sessionFixture = new SessionMenuFixture(car);
        yield return null; yield return null;
        Assert.That(sessionPage.GetComponentsInChildren<Text>().Any(t => t.text == "Exit session"), Is.True);
        Assert.That(sessionPage.GetComponentsInChildren<Text>().Any(t => t.text == "Silverstone · 2 cars"), Is.True);
        Assert.That(sessionPage.GetComponentsInChildren<Text>().Any(t => t.text == "Le Mans · 1 car"), Is.True);
        Assert.That(join.interactable, Is.True);
        var botEntry = menu.GetComponentsInChildren<Button>(true).Single(b => b.name == "Add bots");
        Assert.That(botEntry.gameObject.activeSelf, Is.False);
        sessionFixture.SetBotAdmin(true);
        yield return null;
        Assert.That(botEntry.gameObject.activeSelf, Is.True);
        CaptureSessionPage(menu, "session-desktop-admin");
        botEntry.onClick.Invoke();
        var sessionControls = menu.parent.Find("Session controls");
        Assert.That(menu.gameObject.activeSelf, Is.False);
        Assert.That(sessionControls.Find("Add bots").gameObject.activeSelf, Is.True);
        Find(sessionControls, "Back to Session").onClick.Invoke();
        Assert.That(menu.gameObject.activeSelf, Is.True);
        Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(botEntry.gameObject));
        Find(menu, "Race starts").onClick.Invoke();
        Assert.That(sessionControls.Find("Race starts").gameObject.activeSelf, Is.True);
        Find(sessionControls, "Back to Session").onClick.Invoke();
        Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("Race starts"));
        Find(sessionPage, "Back to menu").onClick.Invoke();
        Find(menu, "Back to driving");
        yield return null;
        Assert.That(Find(menu, "Autopilot: Off").GetComponentInChildren<Text>().text, Is.EqualTo("Autopilot · solo only"));
        Find(menu, "Session").onClick.Invoke();
        CaptureSessionPage(menu, "session-desktop-connected");
        join.onClick.Invoke();
        Assert.That(join.GetComponentInChildren<Text>().text, Is.EqualTo("Join session"));
        Assert.That(autopilot.CanActivate, Is.True);
        Assert.That(car.RaceGridHold, Is.Null);
        Time.timeScale = .3f;
        yield return null; yield return null;
        Assert.That(Time.timeScale, Is.EqualTo(.3f));
        CaptureSessionPage(menu, "session-desktop-solo");
        join.onClick.Invoke();
        Assert.That(Time.timeScale, Is.EqualTo(1));
        Assert.That(autopilot.CanActivate, Is.False);
        Assert.That(join.GetComponentInChildren<Text>().text, Is.EqualTo("Joining session…"));
        join.onClick.Invoke();
        Find(sessionPage, "Back to menu").onClick.Invoke();
        Assert.That(menu.gameObject.activeSelf, Is.True);
        Assert.That(sessionPage.gameObject.activeSelf, Is.False);

        Find(menu, "Exit driving").onClick.Invoke();
        Assert.That(menu.gameObject.activeSelf, Is.False);
        Assert.That(confirmation.gameObject.activeSelf, Is.True);
        yield return null;
        Assert.That(AudioListener.pause, Is.False, "Exit confirmation must keep simulation audio playing.");
        Find(confirmation, "Back to menu").onClick.Invoke();
        Assert.That(menu.gameObject.activeSelf, Is.True);
        Assert.That(confirmation.gameObject.activeSelf, Is.False);
        Assert.That(UnityEditor.EditorApplication.isPlaying, Is.True);

        var vr = Object.FindObjectOfType<InputSetupHandler>().GetComponent<VRInputSettings>();
        vr.enabled = false;
        var headsetCamera = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
        Invoke(vr, "Activate", headsetCamera);
        try
        {
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            Click(vr, headsetCamera, Find(anchor, "Menu"));
            var vrMenu = Find(anchor, "Back to driving").transform.parent.parent;
            var vrFrame = (RectTransform)vrMenu;
            var outsidePoint = vrFrame.TransformPoint(vrFrame.rect.center + Vector2.right * (vrFrame.rect.width * .6f));
            var outsideRay = new Ray(headsetCamera.transform.position, outsidePoint - headsetCamera.transform.position);
            bool feedbackBefore=InputManager.instance.runtime.disableForceFeedback;
            Invoke(vr,"LateUpdate");Assert.That(InputManager.instance.runtime.disableForceFeedback,Is.EqualTo(feedbackBefore));
            Invoke(vr, "ProcessPointer", outsideRay, true, false);
            var movedRay=new Ray(outsideRay.origin,Quaternion.AngleAxis(12,headsetCamera.transform.up)*outsideRay.direction);
            Invoke(vr,"ProcessPointer",movedRay,false,false);Invoke(vr,"ProcessPointer",outsideRay,false,true);
            Assert.That(vrMenu.gameObject.activeSelf,Is.True,"Outside VR drags retain the menu");
            Invoke(vr,"ProcessPointer",outsideRay,true,false);
            Invoke(vr, "ProcessPointer", outsideRay, false, true);
            Assert.That(vrMenu.gameObject.activeSelf, Is.False, "Outside trigger closes the VR menu");
            Click(vr, headsetCamera, Find(anchor, "Menu"));
            var desktopActions = menu.GetComponentsInChildren<Button>(true).Select(item => item.name).ToArray();
            Assert.That(desktopActions, Does.Contain("Connect to PERRINN"));
            Assert.That(desktopActions, Does.Contain("Enter replay mode"));
            var displayActions = desktopActions.Where(name => name != "Connect to PERRINN" && name != "Enter replay mode");
            var vrActions = vrMenu.GetComponentsInChildren<Button>(true).Select(item => item.name).ToArray();
            Assert.That(vrActions, Does.Contain("Recenter view"));
            Assert.That(vrActions.Where(name => name != "Recenter view"), Is.EqualTo(displayActions));
            Click(vr, headsetCamera, Find(vrMenu, "Session"));
            var vrSession = vrMenu.Find("Session choices");
            Assert.That(vrSession.gameObject.activeSelf, Is.True);
            AssertSessionPage(vrSession);
            CaptureSessionPage(vrMenu, "session-vr");
            Click(vr, headsetCamera, Find(vrSession, "Race starts"));
            var vrControls = anchor.Find("VR Menu/Session controls");
            Assert.That(vrMenu.gameObject.activeSelf, Is.False);
            Assert.That(vrControls.Find("Race starts").gameObject.activeSelf, Is.True);
            Click(vr, headsetCamera, Find(vrControls, "Back to Session"));
            Assert.That(vrMenu.gameObject.activeSelf, Is.True);
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("Race starts"));
            Click(vr, headsetCamera, Find(vrSession, "Back to menu"));
            Assert.That(vrMenu.gameObject.activeSelf, Is.True);
            Click(vr, headsetCamera, Find(vrMenu, "Back to driving"));
        }
        finally
        {
            Invoke(vr, "Deactivate");
        }

        var reset = Find(menu, "Reset simulation");
        Assert.That(reset.interactable, Is.True);
        reset.onClick.Invoke();
        Assert.That(menu.gameObject.activeSelf, Is.False);
        yield return WaitForRestart();
        Assert.That(car == null, Is.True, "Reset must reload the scene and replace the car.");
        Assert.That(Object.FindObjectOfType<Perrinn424CarController>(), Is.Not.Null);
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator MenuFollowsCockpitThroughRolloverWithoutFollowingHeadMovement()
    {
        EditorSceneManager.OpenScene(Scenes[0]);
        string path = Path.Combine(Path.GetTempPath(), "drive424-rollover-" + System.Guid.NewGuid().ToString("N") + ".json");
        Object.FindObjectOfType<InputSetupHandler>().fileName = path;
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        {
            camera.autoInitializeVR = false;
            camera.forceDeviceTrackingMode = false;
        }
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        var handler = Object.FindObjectOfType<InputSetupHandler>();
        var vr = handler.GetComponent<VRInputSettings>();
        try
        {
            vr.enabled = false;
            var camera = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
            Invoke(vr, "Activate", camera);
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            var rig = anchor.parent;
            var cockpitRotation = camera.transform.localRotation;
            Click(vr, camera, Find(anchor, "Menu"));
            var originalRigRotation = rig.rotation;
            foreach (float roll in new[] { 180f, 90f, 270f, 360f, 0f })
            {
                rig.rotation = originalRigRotation * Quaternion.Euler(15, 35, roll);
                camera.transform.localRotation = cockpitRotation;
                Invoke(vr, "LateUpdate");
                var expected = rig.rotation * cockpitRotation;
                Assert.That(Quaternion.Angle(anchor.rotation, expected), Is.LessThan(.01f), "Menu must follow cockpit pitch, heading and roll at " + roll);
                var menuRotation = anchor.rotation;
                var menuPosition = anchor.position;
                camera.transform.localRotation = cockpitRotation * Quaternion.Euler(18, 42, -27);
                camera.transform.localPosition += new Vector3(.1f, .05f, -.1f);
                Invoke(vr, "LateUpdate");
                Assert.That(Quaternion.Angle(anchor.rotation, menuRotation), Is.LessThan(.01f), "Head turns must not move the menu.");
                Assert.That(Vector3.Distance(anchor.position, menuPosition), Is.LessThan(.0001f), "Head movement must not move the menu.");
                camera.transform.localRotation = cockpitRotation;
                Click(vr, camera, Find(anchor, "Controls & inputs"));
                Assert.That(handler.isSetupOpen, Is.True, "The settings action must work through a rollover.");
                Assert.That(Quaternion.Angle(handler.activeDialog.transform.rotation, expected), Is.LessThan(.01f), "Input settings must share the cockpit orientation.");
                handler.CloseInputSetup();
                Invoke(vr, "UpdatePresentation");
            }
            rig.rotation = originalRigRotation;
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator MenuControlsTheDrivingCarAndRestartsSimulation([ValueSource(nameof(Scenes))] string scene)
    {
        EditorSceneManager.OpenScene(scene);
        string path = Path.Combine(Path.GetTempPath(), "drive424-menu-inputs.json");
        Object.FindObjectOfType<InputSetupHandler>().fileName = path;
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        {
            camera.autoInitializeVR = false;
            camera.forceDeviceTrackingMode = false;
        }
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        var handler = Object.FindObjectOfType<InputSetupHandler>();
        var vr = handler.GetComponent<VRInputSettings>();
        float oldTime = Time.timeScale;
        bool oldFFB = InputManager.instance.runtime.disableForceFeedback;
        try
        {
            vr.enabled = false;
            var camera = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
            Assert.That(handler.OpenInputSetup(), Is.True);
            var desktopSettings = handler.activeDialog;
            Assert.That(desktopSettings, Is.Not.SameAs(handler.inputSetupDialog));
            Assert.That(desktopSettings.GetComponentsInChildren<Text>().Any(t => t.text == "Controls & Inputs"), Is.True);
            handler.CloseInputSetup();
            Invoke(vr, "Activate", camera);
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var autopilot = car.GetComponentInChildren<BaseAutopilot>();
            var hatch = car.GetComponentInChildren<Perrinn424CadHatch>();
            var body = car.GetComponent<Rigidbody>();
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            var cockpitRotation = anchor.localRotation;
            camera.transform.rotation = Quaternion.Euler(18, 42, -27);
            Click(vr, camera, Find(anchor, "Menu"));
            Assert.That(Quaternion.Angle(anchor.rotation, anchor.parent.rotation * cockpitRotation), Is.LessThan(.01f), "A tilted headset must not tilt the cockpit menu.");
            anchor.parent.rotation *= Quaternion.Euler(8, 0, 12);
            Invoke(vr, "LateUpdate");
            Assert.That(Quaternion.Angle(anchor.localRotation, cockpitRotation), Is.LessThan(.01f), "The menu must follow cockpit motion.");
            anchor.parent.rotation *= Quaternion.Inverse(Quaternion.Euler(8, 0, 12));
            Invoke(vr, "LateUpdate");
            // Measure fit from a neutral headset pose after the rig tilt check.
            camera.transform.rotation = anchor.rotation;
            Click(vr, camera, Find(anchor, "Back to driving"));
            Click(vr, camera, Find(anchor, "Menu"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            var home = Find(anchor, "Back to driving").transform.parent.parent;
            Assert.That(Find(home, "Back to driving").GetComponentInChildren<Text>().fontStyle, Is.EqualTo(FontStyle.Bold));
            Assert.That(Find(home, "Back to driving").colors.normalColor, Is.Not.EqualTo(Find(home, "Settings").colors.normalColor));
            foreach (var button in home.GetComponentsInChildren<Button>())
            {
                var corners = new Vector3[4];
                ((RectTransform)button.transform).GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    var point = camera.WorldToViewportPoint(corner);
                    Assert.That(point.x, Is.InRange(.04f, .96f), button.name);
                    Assert.That(point.y, Is.InRange(.04f, .96f), button.name);
                }
            }
            Capture(camera, "menu-" + Path.GetFileNameWithoutExtension(scene));
            Click(vr, camera, Find(home, "Keyboard"));
            Invoke(vr, "UpdatePresentation");
            Assert.That(home.gameObject.activeSelf, Is.False);
            Assert.That(Time.timeScale, Is.EqualTo(oldTime), "Reading the guide must preserve the running speed.");
            var guide = anchor.Find("VR Menu/Keyboard list");
            Assert.That(guide.gameObject.activeInHierarchy, Is.True);
            Click(vr, camera, Find(guide, "Back to menu"));
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(home.gameObject.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>()) writer.enabled = false;
            var timer = Object.FindObjectOfType<VehiclePhysics.Timing.LapTimer>();
            var splits = Enumerable.Repeat(15f, timer.sectors).ToArray();
            timer.onLap.Invoke(15f * timer.sectors, true, splits, Enumerable.Repeat(true, timer.sectors).ToArray());
            splits[0] = 1f;
            var validity = Enumerable.Repeat(true, timer.sectors).ToArray();
            validity[0] = false;
            timer.onLap.Invoke(splits.Sum(), false, splits, validity);
            splits[0] = 0f;

            Click(vr, camera, Find(home, "Lap times"));
            Invoke(vr, "UpdatePresentation");
            var timingPage = anchor.Find("VR Menu/Lap times");
            var timingText = timingPage.GetComponentsInChildren<Text>().Select(t => t.text).ToArray();
            Assert.That(timingText, Does.Contain($"S{timer.sectors}"));
            Assert.That(timingText, Does.Contain("Lap 2 · Invalid"));
            Assert.That(timingText, Does.Contain("0:01.000"), "The table must preserve the original split values.");
            Assert.That(timingText.Count(t => t == $"{15 * timer.sectors / 60}:{15 * timer.sectors % 60:00}.000"), Is.EqualTo(2),
                "The ideal must exclude the faster invalid split.");
            Click(vr, camera, Find(timingPage, "Back to menu"));
            Assert.That(home.gameObject.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));

            Assert.That(autopilot.IsOn, Is.False);
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.True, "The menu must control the real scene autopilot.");
            Assert.That(Find(home, "Autopilot: Off").GetComponentInChildren<Text>().text, Is.EqualTo("Autopilot"));
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.True, "Watching autopilot must leave wheel FFB disabled.");
            for (int i = 0; i < 12; ++i) yield return null;
            Assert.That(autopilot.IsOn, Is.True);
            Assert.That(body.velocity.magnitude, Is.GreaterThan(.01f), "The car must actually drive after resuming.");
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.False);
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.False, "Taking control must restore FFB.");
            Click(vr, camera, Find(anchor, "Menu"));
            body.velocity = Vector3.zero;
            Invoke(vr, "UpdatePresentation");
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.False);
            Assert.That(hatch.HeadrestFitted, Is.False);
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.True);
            Assert.That(hatch.HeadrestFitted, Is.True);
            // Recover both keyboard-created partial states with one VR click.
            hatch.SetFitted(false);
            Invoke(vr, "UpdatePresentation");
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.True);
            Assert.That(hatch.HeadrestFitted, Is.True);
            hatch.SetHeadrestFitted(false);
            Invoke(vr, "UpdatePresentation");
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.True);
            Assert.That(hatch.HeadrestFitted, Is.True);
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.False);
            Assert.That(hatch.HeadrestFitted, Is.False);
            Assert.That(Find(home, "Hatch & headrest off").GetComponentInChildren<Text>().text, Is.EqualTo("Hatch & headrest on"));
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime), "An open hatch must not block returning to driving.");
            Assert.That(hatch.Fitted, Is.False);
            Assert.That(hatch.HeadrestFitted, Is.False);
            body.velocity = car.transform.forward * (5.1f / 3.6f);
            yield return null;
            Assert.That(hatch.Fitted, Is.True, "The existing hatch controller must close automatically at 5 km/h.");
            Assert.That(hatch.HeadrestFitted, Is.True, "The headrest must also restore automatically at 5 km/h.");
            Click(vr, camera, Find(anchor, "Menu"));
            body.velocity = car.transform.forward * (5.1f / 3.6f);
            Invoke(vr, "UpdatePresentation");
            Assert.That(Find(home, "Hatch & headrest off").IsInteractable(), Is.False);
            body.velocity = Vector3.zero;
            Invoke(vr, "UpdatePresentation");
            Assert.That(Find(home, "Hatch & headrest off").IsInteractable(), Is.True);

            // A misaligned car must report a refused engagement rather than showing On.
            Quaternion rotation = car.transform.rotation;
            car.transform.rotation = rotation * Quaternion.Euler(0, 180, 0);
            Physics.SyncTransforms();
            LogAssert.Expect(LogType.Warning, "Autopilot can't operate from these conditions");
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.False);
            Assert.That(home.GetComponentsInChildren<Text>().Any(t => t.text.Contains("Autopilot unavailable")), Is.True);
            car.transform.rotation = rotation;
            Physics.SyncTransforms();
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.True);
            Click(vr, camera, Find(home, "Exit driving"));
            Invoke(vr, "UpdatePresentation");
            Assert.That(home.gameObject.activeSelf, Is.False);
            var back = Find(anchor, "Back to menu");
            Assert.That(back.IsActive(), Is.True);
            Capture(camera, "exit-" + Path.GetFileNameWithoutExtension(scene));
            Click(vr, camera, back);
            Assert.That(home.gameObject.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            Click(vr, camera, Find(home, "Controls & inputs"));
            Assert.That(handler.isSetupOpen, Is.True);
            Assert.That(handler.activeDialog.GetComponentsInChildren<Text>().Any(t => t.text == "Controls & Inputs"), Is.True);
            Click(vr, camera, handler.activeDialog.closeButton);
            yield return null;
            Invoke(vr, "UpdatePresentation");
            Assert.That(home.gameObject.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));

            Vector3 startPosition = car.transform.position;
            car.transform.position += Vector3.right * 50f;
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Reset simulation"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime), "Restart must resume simulation time.");
            Assert.That(home.gameObject.activeSelf, Is.False, "Restart must immediately close the menu.");
            yield return WaitForRestart();
            var restartedCar = Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car == null, Is.True, "Restart must replace the old scene, not recover the existing car.");
            Assert.That(restartedCar, Is.Not.Null);
            Assert.That(Vector3.Distance(restartedCar.transform.position, startPosition), Is.LessThan(5f));
            Assert.That(restartedCar.GetComponentInChildren<BaseAutopilot>().IsOn, Is.False);
            Assert.That(GameObject.Find("VR Menu Anchor"), Is.Null, "The restarted session must not retain the old menu.");
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            Time.timeScale = oldTime;
            InputManager.instance.runtime.disableForceFeedback = oldFFB;
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

    static Button Find(Transform root, string name)
    {
        var visible = root.GetComponentsInChildren<Button>().Where(b => b.name == name).ToArray();
        if (visible.Length == 1) return visible[0];
        var all = root.GetComponentsInChildren<Button>(true);
        var target = all.Single(b => b.name == name);
        string group = target.transform.parent.name;
        if (group.EndsWith(" choices"))
            all.Single(b => b.name == group.Replace(" choices", "")).onClick.Invoke();
        else if (group == "Focused home")
        {
            var back = root.GetComponentsInChildren<Button>().SingleOrDefault(b => b.name == "Back to menu");
            if (back) back.onClick.Invoke();
        }
        Assert.That(target.IsActive(), Is.True, name + " is reachable through its group");
        return target;
    }

    static object Invoke(object target, string method, params object[] args) => target.GetType().GetMethod(method, Private).Invoke(target, args);

    static void Click(VRInputSettings menu, Camera camera, Button button)
    {
        Canvas.ForceUpdateCanvases();
        var rect = (RectTransform)button.transform;
        var ray = new Ray(camera.transform.position, rect.TransformPoint(rect.rect.center) - camera.transform.position);
        Invoke(menu, "ProcessPointer", ray, true, false);
        Invoke(menu, "ProcessPointer", ray, false, true);
    }

    sealed class SessionMenuFixture : System.IDisposable
    {
        readonly System.Net.Sockets.UdpClient receiver;
        readonly Drive424LiveConnection connection;
        public SessionMenuFixture(Perrinn424CarController car)
        {
            long utc = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var admission = new Drive424PairAdmission {serverTime = utc, version = 1, protocol = "D4S1", slot = 0,
                accountUid = "driver", trackId = "silverstone", host = "34.153.161.55", port = 42486,
                sessionId = new string('a', 32), leaseId = new string('b', 32), issuedAt = utc, expiresAt = utc + 3600000,
                key = System.Convert.ToBase64String(new byte[32]), ticket = System.Convert.ToBase64String(new byte[64]),
                recovery = new Drive424RecoveryPermission {version = 1, id = new string('c', 32), token = new string('d', 80), expiresAt = utc + 3600000}};
            var client = new Drive424RecoveryClient(admission, (action, id, token) => {
                if (action == "join") return new System.Threading.Tasks.TaskCompletionSource<Drive424RecoveryClient.Reply>().Task;
                return System.Threading.Tasks.Task.FromResult(new Drive424RecoveryClient.Reply {
                    status = action == "status" ? "status" : action == "leave" ? "solo" : "closed",
                    session = new Drive424RecoveryClient.SessionInfo { counts = new Drive424RecoveryClient.Counts {silverstone = 2, leMans = 1}} });
            });
            receiver = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            connection = new Drive424LiveConnection(admission, "Driver", "blue");
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            ((System.Net.Sockets.UdpClient)typeof(Drive424LiveConnection).GetField("socket", hidden).GetValue(connection)).Close();
            var socket = new System.Net.Sockets.UdpClient();
            socket.Connect(System.Net.IPAddress.Loopback, ((System.Net.IPEndPoint)receiver.Client.LocalEndPoint).Port);
            typeof(Drive424LiveConnection).GetField("socket", hidden).SetValue(connection, socket);
            typeof(Drive424LiveConnection).GetField("recoveryClient", hidden).SetValue(connection, client);
            var recovery = typeof(Drive424LiveConnection).GetField("recovery", hidden).GetValue(connection);
            recovery.GetType().GetField("authorityUntil", hidden).SetValue(recovery, Drive424PairClient.Now + 60);
            Drive424LiveRuntime.Attach(car, admission, "Driver", "blue", connection);
        }
        public void SetBotAdmin(bool admin)
        {
            connection.Replay.Refresh();
            var body = System.Text.Encoding.UTF8.GetBytes("{\"id\":0,\"admin\":" + (admin ? "true" : "false") + ",\"available\":7,\"count\":0}");
            var packet = new byte[5 + body.Length + Drive424PairProtocol.Mac];
            packet[0] = 68; packet[1] = 52; packet[2] = 83; packet[3] = 49; packet[4] = 9; body.CopyTo(packet, 5);
            Drive424PairProtocol.Sign(packet, new byte[32]);
            Assert.That(connection.Replay.Observe(packet), Is.True);
        }
        public void Dispose() { connection.Dispose(); receiver.Dispose(); }
    }

    static void AssertSessionPage(Transform page)
    {
        Canvas.ForceUpdateCanvases();
        var buttons = page.GetComponentsInChildren<Button>();
        Assert.That(buttons.Length, Is.GreaterThanOrEqualTo(4));
        foreach (var button in buttons) {
            var bounds = LocalBounds(page, (RectTransform)button.transform);
            Assert.That(button.GetComponent<Perrinn424.UI.DrivingMenuBackButton>() ? ((RectTransform)button.transform).rect.height : bounds.height, Is.GreaterThanOrEqualTo(44));
            foreach (var text in page.GetComponentsInChildren<Text>()) {
                if (text.transform.IsChildOf(button.transform)) continue;
                Assert.That(bounds.Overlaps(LocalBounds(page, (RectTransform)text.transform)), Is.False,
                    "Session control overlaps " + text.text);
            }
        }
        for (int i = 0; i < buttons.Length; i++)
            for (int j = i + 1; j < buttons.Length; j++)
                Assert.That(LocalBounds(page, (RectTransform)buttons[i].transform)
                    .Overlaps(LocalBounds(page, (RectTransform)buttons[j].transform)), Is.False);
    }

    static void CaptureSessionPage(Transform page, string name)
    {
        string output = System.Environment.GetEnvironmentVariable("DRIVE424_MENU_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        foreach (var size in new[] { new Vector2Int(1440, 1000), new Vector2Int(390, 844) }) {
            var copy = Object.Instantiate(page.gameObject);
            var canvas = new GameObject("Session capture", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvas.layer = 31;
            var cameraObject = new GameObject("Session capture camera", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>();
            var texture = new RenderTexture(size.x, size.y, 24);
            var pixels = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(14, 20, 25, 255);
            camera.cullingMask = 1 << 31; camera.nearClipPlane = .01f;
            try {
                copy.transform.SetParent(canvas.transform, false);
                var rect = (RectTransform)copy.transform;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
                rect.anchoredPosition = Vector2.zero; rect.localScale = Vector3.one;
                foreach (var item in copy.GetComponentsInChildren<Transform>(true)) item.gameObject.layer = 31;
                var surface = canvas.GetComponent<Canvas>();
                surface.renderMode = RenderMode.ScreenSpaceCamera; surface.worldCamera = camera; surface.planeDistance = 1;
                canvas.GetComponent<CanvasScaler>().scaleFactor = Mathf.Min(1.25f, (size.x - 32f) / rect.rect.width, (size.y - 32f) / rect.rect.height);
                camera.targetTexture = texture; Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = texture;
                pixels.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0); pixels.Apply();
                Directory.CreateDirectory(output);
                File.WriteAllBytes(Path.Combine(output, name + "-" + size.x + ".png"), pixels.EncodeToPNG());
            } finally {
                RenderTexture.active = active; camera.targetTexture = null;
                Object.DestroyImmediate(texture); Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(canvas); Object.DestroyImmediate(cameraObject);
            }
        }
    }

    static void Capture(Camera camera, string name)
    {
        Canvas.ForceUpdateCanvases();
        var texture = new RenderTexture(1600, 1000, 24);
        var pixels = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
        var previous = camera.targetTexture;
        var active = RenderTexture.active;
        try
        {
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            pixels.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0);
            pixels.Apply();
            Directory.CreateDirectory("/private/tmp/drive424-menu-review");
            File.WriteAllBytes("/private/tmp/drive424-menu-review/" + name + ".png", pixels.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previous;
            RenderTexture.active = active;
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(pixels);
        }
    }
}
