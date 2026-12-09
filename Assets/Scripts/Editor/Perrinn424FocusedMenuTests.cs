using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VehiclePhysics;
using Perrinn.Drive424;
using VehiclePhysics.UI;
using VersionCompatibility;
using Object = UnityEngine.Object;

public class Perrinn424FocusedMenuTests
{
    [TestCase(false, 7)]
    [TestCase(true, 8)]
    public void HomeGroupsEveryExistingActionAndBackReturnsToItsOpener(bool vr, int count)
    {
        using (var fixture = new MenuFixture(vr))
        {
            var root = fixture.Root;
            Assert.That(root.GetComponentsInChildren<Button>().Length, Is.EqualTo(count));
            Assert.That(root.GetComponentsInChildren<Button>().Select(b => b.name),
                Does.Not.Contain("Car setup").And.Not.Contain("Display"));
            var homeActions = root.GetComponentsInChildren<Button>().Select(b => b.name).ToArray();
            Assert.That(homeActions.Skip(homeActions.Length - 2), Is.EqualTo(new[] { "Reset simulation", "Exit driving" }));
            foreach (var expected in new[] {
                new[] { "Car", "Car setup", "Hatch & headrest off" },
                new[] { "Session", "Join session", "Lap times", "Race starts" },
                new[] { "Settings", "Controls & inputs", "Display", "Keyboard" } })
            {
                var opener = Find(root, expected[0]); opener.onClick.Invoke();
                Assert.That(root.GetComponentsInChildren<Button>().Select(b => b.name),
                    Is.SupersetOf(expected.Skip(1)));
                foreach (var button in root.GetComponentsInChildren<Button>())
                    foreach (var other in root.GetComponentsInChildren<Button>().Where(b => b != button))
                        Assert.That(Bounds(root, button).Overlaps(Bounds(root, other)), Is.False, button.name + " and " + other.name);
                Find(root, "Back to menu").onClick.Invoke();
                Assert.That(fixture.Property<Button>("Selected"), Is.SameAs(opener));
                Assert.That(root.GetComponentsInChildren<Button>().Length, Is.EqualTo(count));
            }
            Find(root, "Exit driving").onClick.Invoke();
            Assert.That(fixture.LastAction, Is.EqualTo("confirm-exit"), "Opening exit must use the existing confirmation callback");
        }
    }

    [Test]
    public void SessionOwnsEditorConnectionAndSettingsOnlyContainsPreferences()
    {
        using (var fixture = new MenuFixture(false)) {
            var root = (RectTransform)fixture.Root;
            root.sizeDelta = new Vector2(512, fixture.Property<float>("Bottom") + 22);
            Find(root, "Session").onClick.Invoke();
            CaptureMenu(root, "session");
            var connection = fixture.Property<Button>("Connection");
            bool inSession = connection.gameObject.activeInHierarchy;
            var position = ((RectTransform)connection.transform).anchoredPosition;
            fixture.Call("SetConnectionState", "Connecting to PERRINN… (cancel)", false);
            Assert.That(((RectTransform)connection.transform).anchoredPosition, Is.EqualTo(position));
            connection.onClick.Invoke(); Assert.That(fixture.LastAction, Is.EqualTo("connect"));
            Find(root, "Back to menu").onClick.Invoke();
            Find(root, "Settings").onClick.Invoke();
            CaptureMenu(root, "settings");
            Assert.That(inSession, Is.True, "The connection belongs alongside live session and replay actions");
            Assert.That(connection.gameObject.activeInHierarchy, Is.False, "Settings contains preferences only");
        }
    }

    static void CaptureMenu(RectTransform menu, string name)
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_MENU_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        // Render the actual menu hierarchy through Unity UI at desktop and phone sizes.
        foreach (var size in new[] { new Vector2Int(1440, 1000), new Vector2Int(390, 844) }) {
            var copy = Object.Instantiate(menu.gameObject);
            var canvas = new GameObject("Menu capture", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvas.layer = 31;
            copy.AddComponent<Image>().color = new Color32(23, 33, 44, 255);
            var cameraObject = new GameObject("Menu capture camera", typeof(Camera));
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
                System.IO.Directory.CreateDirectory(output);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, name + "-" + size.x + ".png"), pixels.EncodeToPNG());
            } finally {
                RenderTexture.active = active; camera.targetTexture = null;
                Object.DestroyImmediate(texture); Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(canvas); Object.DestroyImmediate(cameraObject);
            }
        }
    }

    [Test]
    public void ActionFeedbackKeepsTheButtonFootprintAndFocus()
    {
        using (var fixture = new MenuFixture(false))
        {
            Find(fixture.Root, "Session").onClick.Invoke();
            var replay = Find(fixture.Root, "Enter replay mode");
            var rect = ((RectTransform)replay.transform).rect;
            fixture.Call("SetReplayUnavailable", true);
            Assert.That(replay.GetComponentInChildren<Text>().text, Is.EqualTo("Enter replay mode unavailable"));
            Assert.That(((RectTransform)replay.transform).rect, Is.EqualTo(rect));
            Assert.That(fixture.Root.GetComponentsInChildren<Button>().Select(b => b.name), Does.Not.Contain("Retry"));
            fixture.Call("SetReplayUnavailable", false);
            Assert.That(replay.GetComponentInChildren<Text>().text, Is.EqualTo("Enter replay mode"));
        }
    }

    [Test]
    public void SessionUsesDirectActionsAndHidesBotsWithoutAdminPermission()
    {
        using (var fixture = new MenuFixture(false)) {
            Find(fixture.Root, "Session").onClick.Invoke();
            var join = Find(fixture.Root, "Join session");
            var replay = Find(fixture.Root, "Enter replay mode");
            Assert.That(join.transform.GetComponentsInChildren<Text>().Any(t => t.text == "›"), Is.False);
            Assert.That(replay.transform.GetComponentsInChildren<Text>().Any(t => t.text == "›"), Is.False);
            join.onClick.Invoke(); Assert.That(fixture.LastAction, Is.EqualTo("online"));
            replay.onClick.Invoke(); Assert.That(fixture.LastAction, Is.EqualTo("replay"));
            var bots = fixture.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "Add bots");
            var bounds = Bounds(fixture.Root, join);
            fixture.Call("SetSessionState", "Join session", false, false, null, false);
            Assert.That(bots.gameObject.activeSelf, Is.False);
            Assert.That(join.interactable, Is.False);
            fixture.Call("SetSessionState", "Exit session", true, true, new[] { 0, 2, 1, 0 }, false);
            Assert.That(bots.gameObject.activeSelf, Is.True);
            Assert.That(join.GetComponentInChildren<Text>().text, Is.EqualTo("Exit session"));
            Assert.That(Bounds(fixture.Root, join), Is.EqualTo(bounds));
            bots.onClick.Invoke(); Assert.That(fixture.LastAction, Is.EqualTo("bots"));
            Find(fixture.Root, "Race starts").onClick.Invoke(); Assert.That(fixture.LastAction, Is.EqualTo("races"));
            fixture.Call("SetSessionState", "Join session unavailable", true, false, null, true);
            Assert.That(fixture.Root.GetComponentsInChildren<Text>().Any(t => t.text == "Silverstone · unavailable"), Is.True);
        }
    }

    [Test]
    public void OutsideGestureRequiresTheSamePageAndCompleteOutsidePress()
    {
        var page = new GameObject("Page", typeof(RectTransform));
        var second = new GameObject("Other page", typeof(RectTransform));
        try
        {
            var gesture = new DrivingMenuDismissal();
            Assert.That(gesture.Step(page.transform, true, false, true), Is.False, "Opening release is harmless");
            gesture.Step(page.transform, false, true, false);
            Assert.That(gesture.Step(page.transform, true, false, true), Is.False, "Dragging out is harmless");
            gesture.Step(page.transform, true, true, false);
            Assert.That(gesture.Step(page.transform, false, false, true), Is.False, "Releasing inside is harmless");
            gesture.Step(page.transform, true, true, false);
            Assert.That(gesture.Step(second.transform, true, false, true), Is.False, "Changing page cancels");
            gesture.Step(page.transform, true, true, false); gesture.Reset();
            Assert.That(gesture.Step(page.transform, true, false, true), Is.False, "Focus/source loss cancels");
            gesture.Step(page.transform, true, true, false);
            Assert.That(gesture.Step(page.transform, true, false, true), Is.True);
        }
        finally { Object.DestroyImmediate(page); Object.DestroyImmediate(second); }
    }

    [Test]
    public void OutsideDragNeverDismissesEvenAfterReturningToItsStart()
    {
        var page=new GameObject("Outside drag",typeof(RectTransform));
        try {
            var gesture=new DrivingMenuDismissal();
            gesture.Step(page.transform,true,true,false,Vector2.zero,5);
            gesture.Step(page.transform,true,false,false,new Vector2(20,0),5);
            Assert.That(gesture.Step(page.transform,true,false,true,Vector2.zero,5),Is.False);
            gesture.Step(page.transform,true,true,false,Vector2.zero,5);
            Assert.That(gesture.Step(page.transform,true,false,true,new Vector2(2,1),5),Is.True,"Small click jitter still dismisses");
            var backdrop=page.AddComponent<DrivingMenuBackdrop>();int closes=0;
            backdrop.Context=()=>page.transform;backdrop.Close=()=>closes++;
            var data=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left,position=Vector2.zero};
            var bounds=(RectTransform)page.transform;bounds.sizeDelta=new Vector2(100,100);bounds.position=new Vector3(1000,1000,0);backdrop.Bounds=()=>bounds;
            backdrop.OnPointerDown(data);data.position=new Vector2(30,0);backdrop.OnDrag(data);data.position=Vector2.zero;backdrop.OnPointerUp(data);
            Assert.That(closes,Is.Zero);
            data.button=PointerEventData.InputButton.Right;backdrop.OnPointerDown(data);backdrop.OnPointerUp(data);Assert.That(closes,Is.Zero);
        } finally {Object.DestroyImmediate(page);}
    }

    [TestCase(false)] [TestCase(true)]
    public void VrMenuPreservesWheelFeedbackAndOnlyHoldsItDuringConfiguration(bool initiallyDisabled)
    {
        var host=new GameObject("Inactive VR input");host.SetActive(false);
        var settings=host.AddComponent<VRInputSettings>();var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var runtime=VehiclePhysics.InputManagement.InputManager.instance.runtime;bool previous=runtime.disableForceFeedback;
        var capture=new object();
        try {
            runtime.disableForceFeedback=initiallyDisabled;
            typeof(VRInputSettings).GetMethod("BeginMenu",flags).Invoke(settings,null);
            Assert.That(runtime.disableForceFeedback,Is.EqualTo(initiallyDisabled),"An ordinary menu retains driving feedback");
            Drive424InputBindings.Capture(capture,true);
            typeof(VRInputSettings).GetMethod("UpdateForceFeedback",flags).Invoke(settings,null);
            Assert.That(runtime.disableForceFeedback,Is.True,"Learning a control retains its feedback safeguard");
            Drive424InputBindings.Capture(capture,false);
            typeof(VRInputSettings).GetMethod("UpdateForceFeedback",flags).Invoke(settings,null);
            Assert.That(runtime.disableForceFeedback,Is.EqualTo(initiallyDisabled));
            typeof(VRInputSettings).GetMethod("EndMenu",flags).Invoke(settings,null);
            Assert.That(runtime.disableForceFeedback,Is.EqualTo(initiallyDisabled));
        } finally {Drive424InputBindings.Capture(capture,false);typeof(VRInputSettings).GetMethod("EndMenu",flags).Invoke(settings,null);runtime.disableForceFeedback=previous;Object.DestroyImmediate(host);}
    }

    [Test]
    public void CockpitRayChecksThePanelNotTheSpacesBetweenButtons()
    {
        var page = new GameObject("Panel", typeof(RectTransform));
        try
        {
            var rect = (RectTransform)page.transform;
            rect.sizeDelta = new Vector2(4, 4); rect.position = new Vector3(0, 0, 5);
            Assert.That(DrivingMenuDismissal.Outside(rect, new Ray(Vector3.zero, Vector3.forward)), Is.False);
            Assert.That(DrivingMenuDismissal.Outside(rect, new Ray(Vector3.zero, new Vector3(3, 0, 5))), Is.True);
            Assert.That(DrivingMenuDismissal.Outside(rect, new Ray(Vector3.zero, Vector3.back)), Is.False, "Looking away never closes the menu");
            Assert.That(DrivingMenuDismissal.Outside(rect, new Ray(Vector3.zero, Vector3.back), true), Is.True,
                "An explicit controller click may dismiss even when aimed away from the panel plane");
            Assert.That(DrivingMenuDismissal.Outside(rect, new Ray(Vector3.zero, Vector3.right), true), Is.True);
            rect.gameObject.SetActive(false);
            Assert.That(DrivingMenuDismissal.Outside(rect, new Ray(Vector3.zero, Vector3.back), true), Is.False);
        }
        finally { Object.DestroyImmediate(page); }
    }

    [Test]
    public void BadgesFollowTheActualHeadsetBindingAndKeyboardInventory()
    {
        var host = new GameObject("Shortcut source", typeof(Camera)); host.SetActive(false);
        var headset = host.AddComponent<VRCamera>(); headset.autoInitializeVR = false;
        try
        {
            using (var fixture = new MenuFixture(true))
            {
                var actionsType = typeof(UserInterfaceController).Assembly.GetType("VehiclePhysics.UI.VRDrivingActions");
                var actions = Activator.CreateInstance(actionsType, new object[] { host.GetComponent<Camera>() });
                foreach (var key in new[] { UnityKey.H, UnityKey.Digit8, UnityKey.None })
                {
                    headset.recenterKey = key;
                    fixture.Call("Refresh", actions);
                    var recenter = Find(fixture.Root, "Recenter view");
                    var cap = recenter.GetComponentsInChildren<Transform>().SingleOrDefault(t => t.name.StartsWith("Keycap ·"));
                    Assert.That(cap != null, Is.EqualTo(key != UnityKey.None));
                    if (key != UnityKey.None)
                    {
                        Assert.That(cap.name, Is.EqualTo("Keycap · " + Drive424KeyboardInventory.KeyName(key)));
                        Assert.That(new Drive424KeyboardInventory().Entries.Any(e => e.Key == key && e.Action == "Recenter VR"), Is.True);
                    }
                }
                Assert.That(Find(fixture.Root, "Autopilot: Off").GetComponentsInChildren<Transform>()
                    .Any(t => t.name == "Keycap · " + Drive424KeyboardInventory.KeyName(Perrinn424.AutopilotSystem.AutopilotInputController.ToggleKey)), Is.True);
            }
        }
        finally { Object.DestroyImmediate(host); }
    }

    [Test]
    public void BackButtonsKeepTheSameVisibleSizeAndInsetsAcrossPanelScales()
    {
        var assembly = typeof(UserInterfaceController).Assembly;
        var style = Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"), new object[] { null, 1f });
        foreach (float scale in new[] { .75f, 1f, 1.25f })
        {
            var page = new GameObject("Page", typeof(RectTransform));
            try
            {
                var rect = (RectTransform)page.transform; rect.sizeDelta = new Vector2(820, 800); rect.localScale = Vector3.one * scale;
                int returned = 0;
                var button = (Button)typeof(DrivingMenuBackButton).GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { style, rect, (UnityAction)(() => returned++), "Back to menu", 32f, 24f });
                button.GetComponent<DrivingMenuBackButton>().Fit(1f);
                var corners = new Vector3[4]; ((RectTransform)button.transform).GetWorldCorners(corners);
                var outer = new Vector3[4]; rect.GetWorldCorners(outer);
                Assert.That(corners[3].x - corners[0].x, Is.EqualTo(188).Within(.001));
                Assert.That(corners[1].y - corners[0].y, Is.EqualTo(52).Within(.001));
                Assert.That(outer[2].x - corners[2].x, Is.EqualTo(32).Within(.001));
                Assert.That(outer[2].y - corners[2].y, Is.EqualTo(24).Within(.001));
                Assert.That(button.GetComponentInChildren<Text>().text, Is.EqualTo("Back"));
                Assert.That(button.GetComponentsInChildren<Transform>().Any(t => t.name == "Keycap · Esc"), Is.True);
                button.onClick.Invoke(); Assert.That(returned, Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(page); }
        }
    }

    [Test]
    public void CategoryActionsStayClearOfBackInNarrowWindows()
    {
        using (var fixture = new MenuFixture(false))
        {
            fixture.Root.localScale = Vector3.one * .75f;
            fixture.Call("FitHeader", 1f);
            foreach (string group in new[] { "Car", "Session", "Settings" })
            {
                fixture.Call("ShowGroup", group);
                foreach (var back in fixture.Root.GetComponentsInChildren<DrivingMenuBackButton>()) back.Fit(1f);
                var buttons = fixture.Root.GetComponentsInChildren<Button>();
                for (int i = 0; i < buttons.Length; i++) for (int j = i + 1; j < buttons.Length; j++)
                    Assert.That(Bounds(fixture.Root, buttons[i]).Overlaps(Bounds(fixture.Root, buttons[j])), Is.False,
                        buttons[i].name + " overlaps " + buttons[j].name);
            }
        }
    }

    static Button Find(Transform root, string name) => root.GetComponentsInChildren<Button>().Single(b => b.name == name);
    static Rect Bounds(Transform root, Button button)
    {
        var corners = new Vector3[4]; ((RectTransform)button.transform).GetWorldCorners(corners);
        var points = corners.Select(root.InverseTransformPoint).ToArray();
        return Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y), points.Max(p => p.x), points.Max(p => p.y));
    }
    sealed class MenuFixture : IDisposable
    {
        readonly object menu;
        public readonly Transform Root;
        public string LastAction;
        readonly Material material;
        public MenuFixture(bool vr)
        {
            Root = new GameObject("Focused menu", typeof(RectTransform)).transform;
            var assembly = typeof(UserInterfaceController).Assembly;
            material = vr ? new Material(Resources.Load<Shader>("VRRecenterGuide")) : null;
            var style = Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"), new object[] { material, 1f });
            Func<string, UnityAction> action = name => () => LastAction = name;
            menu = Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenu"), new object[] {
                style, Root, new Rect(0, 80, 512, 0), 64f, 20f, 26f,
                action("resume"), action("autopilot"), action("hatch"), action("reset"), action("controls"),
                action("guide"), action("laps"), action("confirm-exit"), vr ? action("recenter") : null,
                action("setup"), action("display"), action("online"), vr ? null : action("replay"), vr ? null : action("connect"), action("bots"), action("races")
            });
        }
        public T Property<T>(string name) => (T)menu.GetType().GetProperty(name).GetValue(menu);
        public void Call(string name, params object[] args) => menu.GetType().GetMethod(name).Invoke(menu, args);
        public void Dispose() { Object.DestroyImmediate(Root.gameObject); if (material) Object.DestroyImmediate(material); }
    }
}
