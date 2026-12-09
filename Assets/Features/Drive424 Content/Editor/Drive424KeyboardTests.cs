using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using VersionCompatibility;
using Object = UnityEngine.Object;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
#endif

public class Drive424KeyboardTests
{
    [Test] public void RadioKeyIsReservedAndPitLimiterUsesTheExistingAssignmentSystem()
    {
        var map = new InputMapping(); var device = new DeviceDefinition(); var control = new ControlDefinition();
        Assert.That(map.ParseControl("P", ref device, ref control), Is.True);
        Assert.That(new Drive424InputBindings().Conflict("Driver.PitLimiter", device, control), Does.Contain("PERRINN Radio"));
        foreach (var key in new[] { UnityKey.F1, UnityKey.F2, UnityKey.F3, UnityKey.F4, UnityKey.F5, UnityKey.F6, UnityKey.F7, UnityKey.A, UnityKey.D, UnityKey.S, UnityKey.W, UnityKey.I, UnityKey.R, UnityKey.Tab })
            Assert.That(new Drive424InputBindings().KeyboardReservations.ContainsKey(key), Is.False, key + " is no longer reserved");
        var type = typeof(Perrinn424.Perrinn424Input).Assembly.GetType("Perrinn424.Perrinn424InputUser");
        var user = (InputUser)Activator.CreateInstance(type, new object[] { "Keyboard test" });
        Assert.That(user.actions.Select(a => a.name), Does.Contain("PitLimiter"));
    }

    [Test] public void InventoryIncludesCustomKeyboardAssignmentsAndSavedBindingsWithoutDuplicates()
    {
        var manager = InputManager.instance; var saved = manager.customizableMapping;
        var type = typeof(Perrinn424.Perrinn424Input).Assembly.GetType("Perrinn424.Perrinn424InputUser");
        var user = (InputUser)Activator.CreateInstance(type, new object[] { "Keyboard test" });
        var action = user.actions.Single(a => a.name == "PitLimiter"); manager.RegisterUser(user);
        var cameraSettings = new GameObject("Keyboard camera settings").AddComponent<Perrinn424.Utilities.DriverCameraSettingsController>();
        cameraSettings.increaseHeight = UnityKey.Digit7;
        try
        {
            manager.customizableMapping = new InputMapping();
            var device = new DeviceDefinition(); var control = new ControlDefinition();
            Assert.That(manager.customizableMapping.ParseControl("L", ref device, ref control), Is.True);
            manager.CreateBinding(action, device, control);
            Drive424InputBindings.StoreUser(user);
            var inventory = new Drive424KeyboardInventory();
            Assert.That(inventory.Entries.Any(e => e.Key == UnityKey.L && e.Action == "Pit Limiter" && !e.Fixed), Is.True);
            Assert.That(inventory.Entries.Any(e => e.Key == UnityKey.P && e.Action == "PERRINN Radio" && e.Fixed), Is.True);
            Assert.That(inventory.Entries.Count(e => e.Key == UnityKey.L && e.Action == "Pit Limiter"), Is.EqualTo(1));
            Assert.That(inventory.Entries.Any(e => e.Key == UnityKey.Mouse0), Is.False);
            Assert.That(inventory.Entries.Any(e => e.Key == UnityKey.Digit7 && e.Action == "View height +"), Is.True);
            Assert.That(inventory.Rows().Any(row => row.Available && row.Keys.Contains("N")), Is.True);
            Assert.That(inventory.Rows().Where(row => row.Available).All(row => row.Action == "Available" && !row.Fixed), Is.True);
        }
        finally { Object.DestroyImmediate(cameraSettings.gameObject); manager.UnregisterUser(user); manager.customizableMapping = saved; manager.ResetAllMappings(); }
    }

    [Test] public void F7RemainsAvailableDuringTheEditorContactTest()
    {
        Assert.That(new Drive424InputBindings().KeyboardReservations.ContainsKey(UnityKey.F7), Is.False);
        var host = new GameObject("Editor contact shortcut");
        try {
            var overlay = host.AddComponent<Drive424CrashContactOverlay>();
            Assert.That(new Drive424InputBindings().KeyboardReservations.ContainsKey(UnityKey.F7), Is.False);
            overlay.Attach(host.AddComponent<Drive424CrashContactTest>());
            Assert.That(new Drive424InputBindings().KeyboardReservations.ContainsKey(UnityKey.F7), Is.False);
            overlay.enabled = false;
            Assert.That(new Drive424InputBindings().KeyboardReservations.ContainsKey(UnityKey.F7), Is.False);
        } finally { Object.DestroyImmediate(host); }
    }

    [Test] public void GuideScrollsTheCompleteReadableKeyboardList()
    {
        var assembly = typeof(Perrinn424.Perrinn424Input).Assembly;
        var cameraObject = new GameObject("Keyboard review camera", typeof(Camera));
        var host = new GameObject("Keyboard review canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var camera = cameraObject.GetComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color32(14,20,25,255);
        var canvas = host.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
        var scaler = host.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(984,784); scaler.matchWidthOrHeight = 1;
        var style = Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"), new object[] { null, 1f });
        try
        {
            foreach (string name in new[] { "BeforeDrivingGuideView", "DrivingGuideView" })
            {
                var type = assembly.GetType("Perrinn424.UI." + name);
                if (type == null) continue; // Before reference exists only in the disposable review project.
                var view = Activator.CreateInstance(type, new object[] { style, host.transform, 0f, 0f, (UnityEngine.Events.UnityAction)(() => {}) });
                type.GetMethod("Refresh")?.Invoke(view, null);
                var root = (RectTransform)type.GetField("Root").GetValue(view);
                root.anchorMin = root.anchorMax = root.pivot = Vector2.one * .5f; root.anchoredPosition = Vector2.zero;
                if (name == "DrivingGuideView") {
                    Assert.That(root.GetComponentsInChildren<Text>().Any(t => t.text == "Keyboard list"), Is.True);
                    Assert.That(root.GetComponentsInChildren<Text>().Any(t => t.text.Contains("Tap to toggle") || t.text.Contains("Hold to talk")), Is.False);
                    var scrolling = root.GetComponentsInChildren<ScrollRect>().Single();
                    var assigned = root.Find("All keyboard controls/Assigned keys");
                    var inventory = new Drive424KeyboardInventory();
                    var caps = assigned.GetComponentsInChildren<Transform>().Where(child => child.name.StartsWith("Keycap ·")).ToArray();
                    var seen = new System.Collections.Generic.HashSet<string>();
                    foreach (var cap in caps)
                    {
                        var rect = (RectTransform)cap;
                        Assert.That(rect.rect.width, Is.EqualTo(44));
                        Assert.That(rect.rect.width, Is.EqualTo(rect.rect.height));
                        Assert.That(cap.GetComponent<Image>(), Is.Not.Null);
                        Assert.That(cap.GetComponent<Shadow>(), Is.Not.Null);
                        seen.Add(cap.name.Substring("Keycap · ".Length));
                    }
                    foreach (var label in assigned.GetComponentsInChildren<Text>().Where(t => t.name == "Action"))
                        Assert.That(label.fontSize, Is.GreaterThanOrEqualTo(22), "No shrinking text to fit the list");
                    foreach (var key in inventory.Rows().Where(r => !r.Available).SelectMany(r => r.Keycaps))
                        Assert.That(seen, Does.Contain(key), "The complete keyboard list remains mounted");
                    var oldHeight = scrolling.content.rect.height;
                    root.GetComponentsInChildren<Button>().Single(b => b.name == "↓").onClick.Invoke();
                    Assert.That(scrolling.content.anchoredPosition.y, Is.GreaterThan(0), "Controller scrolling uses the same full list");
                    Assert.That(scrolling.content.rect.height, Is.EqualTo(oldHeight));
                    Assert.That(assigned.GetComponentsInChildren<Transform>().Count(t => t.name.StartsWith("Keycap ·")), Is.EqualTo(caps.Length));
                    root.GetComponentsInChildren<Button>().Single(b => b.name == "↑").onClick.Invoke();
                    Assert.That(scrolling.content.anchoredPosition.y, Is.EqualTo(0));
                    Assert.That(root.GetComponentsInChildren<Button>().Select(b => b.name), Does.Not.Contain("Next").And.Not.Contain("Previous"));
                    Assert.That(root.GetComponentsInChildren<Transform>().Any(t => t.name == "Cannot be reassigned"), Is.True);
                    Assert.That(root.GetComponentsInChildren<Text>().Any(t => t.text.Contains("Fixed shortcut")), Is.False);
                }
                foreach (var size in new[] { new Vector2Int(1440,1000), new Vector2Int(1024,768) }) {
                    Capture(camera, name, size);
                    if (name != "DrivingGuideView") continue;
                    foreach (var label in root.GetComponentsInChildren<Text>().Where(t => t.name == "Action")) {
                        Canvas.ForceUpdateCanvases();
                        label.cachedTextGenerator.Populate(label.text, label.GetGenerationSettings(label.rectTransform.rect.size));
                        Assert.That(label.cachedTextGenerator.lineCount, Is.LessThanOrEqualTo(3), label.text + " must fit at " + size);
                        var settings = label.GetGenerationSettings(label.rectTransform.rect.size);
                        settings.resizeTextForBestFit = false;
                        settings.fontSize = label.fontSize;
                        Assert.That(label.cachedTextGenerator.GetPreferredHeight(label.text, settings) / label.pixelsPerUnit,
                            Is.LessThanOrEqualTo(label.rectTransform.rect.height + 1), label.text + " must fit without clipping");
                    }
                }
                Object.DestroyImmediate(root.gameObject);
            }
        }
        finally { Object.DestroyImmediate(host); Object.DestroyImmediate(cameraObject); }
    }

    static void Capture(Camera camera, string name, Vector2Int size)
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_KEYBOARD_REVIEW");
        if (string.IsNullOrEmpty(output)) return;
        var texture = new RenderTexture(size.x, size.y, 24);
        var pixels = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
        var previous = camera.targetTexture; var active = RenderTexture.active;
        try {
            camera.targetTexture = texture; Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = texture;
            pixels.ReadPixels(new Rect(0,0,size.x,size.y),0,0); pixels.Apply(); Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output,name+"-"+size.x+".png"),pixels.EncodeToPNG());
        } finally { camera.targetTexture = previous; RenderTexture.active = active; Object.DestroyImmediate(texture); Object.DestroyImmediate(pixels); }
    }

#if ENABLE_INPUT_SYSTEM
    [TestCase(80)] [TestCase(600)] [TestCase(800)]
    public void BufferedPressRetainsPhysicalDurationWhenBothEdgesArriveBeforeRendering(int duration)
    {
        var host = new GameObject("Buffered radio hold");
        var bridge = host.AddComponent<Drive424GameRadio>();
        var listener = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        listener.Client.ReceiveTimeout = 1000;
        var sender = new System.Net.Sockets.UdpClient();
        sender.Connect((System.Net.IPEndPoint)listener.Client.LocalEndPoint);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(Drive424GameRadio);
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var previousMode = InputSystem.settings.updateMode;
        InputSystem.settings.updateMode = UnityEngine.InputSystem.InputSettings.UpdateMode.ProcessEventsManually;
        var read = (Action<InputEventPtr, UnityEngine.InputSystem.InputDevice>)Delegate.CreateDelegate(
            typeof(Action<InputEventPtr, UnityEngine.InputSystem.InputDevice>), bridge, type.GetMethod("ReadEvent", flags));
        try {
            type.GetField("socket", flags).SetValue(bridge, sender);
            type.GetField("packet", flags).SetValue(bridge, new byte[49]);
            type.GetField("focused", flags).SetValue(bridge, true);
            type.GetField("previous", flags).SetValue(bridge, 0);
            type.GetField("expires", flags).SetValue(bridge, Time.realtimeSinceStartup + 20);
            InputSystem.onEvent += read;
            double at = InputState.currentTime;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.P), at);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), at + duration / 1000d);
            // Age the buffered events past device creation without future timestamps.
            System.Threading.Thread.Sleep(duration + 10);
            InputSystem.Update(); keyboard.MakeCurrent();
            type.GetMethod("Update", flags).Invoke(bridge, null);
            System.Net.IPEndPoint remote = null;
            var down = listener.Receive(ref remote); var up = listener.Receive(ref remote);
            Assert.That(down[40], Is.EqualTo(1)); Assert.That(up[40], Is.EqualTo(0));
            Assert.That(BitConverter.ToDouble(down, 41), Is.InRange((Drive424PairClient.Now - 2) * 1000, Drive424PairClient.Now * 1000 + 2),
                "Relay timestamps use the OS performance counter shared with the launcher.");
            Assert.That(BitConverter.ToDouble(up, 41) - BitConverter.ToDouble(down, 41), Is.EqualTo(duration).Within(2),
                "Physical tap/hold timing must survive a rendered-frame stall.");
            type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Available, Is.Zero, "Polling the same input update cannot invent another tap.");

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.P)); InputSystem.Update();
            InputState.Change(keyboard, new KeyboardState(), InputState.currentUpdateType);
            type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Receive(ref remote)[40], Is.EqualTo(1));
            Assert.That(listener.Available, Is.Zero, "A different input state buffer must not invent a release.");
            type.GetMethod("OnApplicationFocus", flags).Invoke(bridge, new object[] { false });
            type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Receive(ref remote)[40], Is.EqualTo(2));
            Assert.That(listener.Available, Is.Zero, "Focus loss must discard the buffered opening.");
            type.GetMethod("OnApplicationFocus", flags).Invoke(bridge, new object[] { true });
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Receive(ref remote)[40], Is.EqualTo(0));

            for (int i = 0; i < 18; i++)
                InputSystem.QueueStateEvent(keyboard, i % 2 == 0 ? new KeyboardState(Key.P) : new KeyboardState());
            InputSystem.Update(); type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Receive(ref remote)[40], Is.EqualTo(2));
            Assert.That(listener.Available, Is.Zero, "More than sixteen queued edges must cancel without replay.");
            type.GetMethod("ReadDeviceChange", flags).Invoke(bridge, new object[] { keyboard, InputDeviceChange.Disconnected });
            Assert.That(listener.Receive(ref remote)[40], Is.EqualTo(2));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.P)); InputSystem.Update();
            type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Available, Is.Zero, "A held key on recovery cannot reopen the microphone.");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            type.GetMethod("Update", flags).Invoke(bridge, null);
            Assert.That(listener.Receive(ref remote)[40], Is.EqualTo(0));
        } finally {
            InputSystem.onEvent -= read; InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.updateMode = previousMode;
            Object.DestroyImmediate(host); listener.Close();
        }
    }

    static void VerifyArrowMenuNavigation(Keyboard keyboard)
    {
        var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        var host = new GameObject("Arrow menu navigation", typeof(UnityEngine.EventSystems.EventSystem));
        host.AddComponent<UnityUIInputModule>();
        var module = host.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        var asset = module.actionsAsset;
        Assert.That(module.move.action.enabled, Is.True, "UI navigation must be enabled");
        Assert.That(module.move.action.controls.Any(control => control.device == keyboard), Is.True, "UI navigation must include the test keyboard: " + string.Join(",", module.move.action.controls.Select(control => control.path)));
        // Navigate is a pass-through action: the UI consumes callback values, not the idle ReadValue result.
        Vector2 navigation = Vector2.zero;
        Action<UnityEngine.InputSystem.InputAction.CallbackContext> moved = context => navigation = context.ReadValue<Vector2>();
        module.move.action.performed += moved;
        try {
            foreach (var key in new[] { Key.A, Key.D, Key.S, Key.W }) {
                navigation = Vector2.zero;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key)); InputSystem.Update();
                Assert.That(navigation, Is.EqualTo(Vector2.zero), key + " must not navigate menus");
                Assert.That(new Drive424InputBindings().KeyboardReservations.ContainsKey((UnityKey)Enum.Parse(typeof(UnityKey), key.ToString())), Is.False);
            }
            foreach (var expected in new[] { (Key.LeftArrow, Vector2.left), (Key.RightArrow, Vector2.right), (Key.UpArrow, Vector2.up), (Key.DownArrow, Vector2.down) }) {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(expected.Item1)); InputSystem.Update();
                Assert.That(navigation, Is.EqualTo(expected.Item2), "Arrow " + expected.Item1 + " must navigate menus");
            }
        } finally {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            module.move.action.performed -= moved;
            module.enabled = false; Object.DestroyImmediate(host); Object.DestroyImmediate(asset);
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
        }
    }

    [UnityTest] public IEnumerator MenuArrowsNavigateWithoutTakingAvailableWasdKeys()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var background = InputSystem.settings.backgroundBehavior;
        var routing = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        try { VerifyArrowMenuNavigation(keyboard); }
        finally {
            InputSystem.RemoveDevice(keyboard); InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = routing;
        }
        yield return new ExitPlayMode();
    }

    [UnityTest] public IEnumerator RealGamePKeySendsPressReleaseAndFocusCancelOverLoopback()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DRIVE424_RADIO_PORT"))) Assert.Ignore("Requires the bounded native radio review runner.");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var bridge = Object.FindObjectOfType<Drive424GameRadio>(); Assert.That(bridge, Is.Not.Null);
        string ready = Environment.GetEnvironmentVariable("DRIVE424_RADIO_TEST_READY");
        float until = Time.realtimeSinceStartup + 5;
        while (!File.Exists(ready) && Time.realtimeSinceStartup < until) yield return null;
        Assert.That(File.Exists(ready), Is.True);
        var focus = typeof(Drive424GameRadio).GetMethod("OnApplicationFocus",BindingFlags.Instance|BindingFlags.NonPublic);
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var background = InputSystem.settings.backgroundBehavior; InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        var update = typeof(Drive424GameRadio).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic);
        focus.Invoke(bridge,new object[] { true });
        InputSystem.QueueStateEvent(keyboard,new KeyboardState()); InputSystem.Update();
        yield return new WaitForSecondsRealtime(.3f);
        InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.P)); InputSystem.Update(); keyboard.MakeCurrent(); update.Invoke(bridge,null); yield return new WaitForSecondsRealtime(.1f);
        InputSystem.QueueStateEvent(keyboard,new KeyboardState()); InputSystem.Update(); keyboard.MakeCurrent(); update.Invoke(bridge,null); yield return new WaitForSecondsRealtime(.1f);
        InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.P)); InputSystem.Update(); keyboard.MakeCurrent(); update.Invoke(bridge,null); yield return new WaitForSecondsRealtime(.65f);
        InputSystem.QueueStateEvent(keyboard,new KeyboardState()); InputSystem.Update(); keyboard.MakeCurrent(); update.Invoke(bridge,null); yield return new WaitForSecondsRealtime(.1f);
        InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.P));
        InputSystem.QueueStateEvent(keyboard,new KeyboardState());
        InputSystem.Update(); keyboard.MakeCurrent(); update.Invoke(bridge,null);
        yield return new WaitForSecondsRealtime(.1f);
        focus.Invoke(bridge,new object[] { false });
        yield return new WaitForSecondsRealtime(.1f);
        InputSystem.RemoveDevice(keyboard); InputSystem.settings.backgroundBehavior = background;
        yield return new ExitPlayMode();
    }
#endif
}
