using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VehiclePhysics;
using Object = UnityEngine.Object;

public class Perrinn424DisplayModeTests
{
    const string Key = "Drive424.DisplayMode";
    bool hadPreference;
    int previous;

    [SetUp]
    public void SavePreference()
    {
        hadPreference = PlayerPrefs.HasKey(Key);
        previous = PlayerPrefs.GetInt(Key);
        PlayerPrefs.DeleteKey(Key);
        BeginLaunch();
    }

    [TearDown]
    public void RestorePreference()
    {
        if (hadPreference) PlayerPrefs.SetInt(Key, previous);
        else PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
        BeginLaunch();
    }

    static void BeginLaunch() => typeof(VRDisplayModeSettings)
        .GetMethod("BeginLaunch", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);

    [Test]
    public void FirstLaunchAndInvalidPreferencesKeepAutomaticDetection()
    {
        Assert.That(VRDisplayModeSettings.Selected, Is.EqualTo(VRDisplayMode.Auto));
        Assert.That(VRDisplayModeSettings.AllowsVR, Is.True);
        PlayerPrefs.SetInt(Key, 999);
        BeginLaunch();
        Assert.That(VRDisplayModeSettings.LaunchMode, Is.EqualTo(VRDisplayMode.Auto));
        Assert.Throws<ArgumentOutOfRangeException>(() => VRDisplayModeSettings.Select((VRDisplayMode)99));
    }

    [Test]
    public void SelectionOnlyChangesXRPermissionOnTheNextLaunch()
    {
        VRDisplayModeSettings.Select(VRDisplayMode.Monitor);
        Assert.That(PlayerPrefs.GetInt(Key), Is.EqualTo((int)VRDisplayMode.Monitor));
        Assert.That(VRDisplayModeSettings.NeedsRelaunch, Is.True);
        Assert.That(VRDisplayModeSettings.AllowsVR, Is.True, "Saving must not stop a running VR session.");
        BeginLaunch();
        Assert.That(VRDisplayModeSettings.AllowsVR, Is.False);
        Assert.That(VRDisplayModeSettings.NeedsRelaunch, Is.False);
        Assert.DoesNotThrow(VRCamera.InitializeAndStartVR, "Monitor mode must return before contacting an XR loader.");
        Assert.DoesNotThrow(VRCamera.StartVR);
        VRDisplayModeSettings.Select(VRDisplayMode.VR);
        Assert.That(VRDisplayModeSettings.AllowsVR, Is.False, "Saving must not start XR mid-drive.");
        BeginLaunch();
        Assert.That(VRDisplayModeSettings.AllowsVR, Is.True);
        VRDisplayModeSettings.Select(VRDisplayMode.Auto);
        BeginLaunch();
        Assert.That(VRDisplayModeSettings.AllowsVR, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisplayPageSeparatesChoicesAndExplainsDeferredChanges(bool vr)
    {
        var styleType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Perrinn424.UI.DrivingMenuStyle")).First(t => t != null);
        var assembly = styleType.Assembly;
        var viewType = assembly.GetType("Perrinn424.UI.DrivingDisplayView");
        Material material = vr ? new Material(Resources.Load<Shader>("VRRecenterGuide")) : null;
        var canvas = new GameObject("Display test canvas", typeof(RectTransform), typeof(Canvas));
        try
        {
            var style = Activator.CreateInstance(styleType, new object[] { material, vr ? 1f : 1.25f });
            var view = Activator.CreateInstance(viewType, new object[] { style, canvas.transform, (UnityAction)(() => {}) });
            var panel = (RectTransform)viewType.GetField("Root").GetValue(view);
            viewType.GetMethod("Open").Invoke(view, null);
            var buttons = panel.GetComponentsInChildren<Button>();
            var monitor = buttons.Single(b => b.name == "Monitor");
            var headset = buttons.Single(b => b.name == "VR");
            monitor.onClick.Invoke();
            Assert.That(VRDisplayModeSettings.Selected, Is.EqualTo(VRDisplayMode.Monitor));
            Assert.That(panel.GetComponentsInChildren<Text>().Any(t => t.text == "Applies next launch. Close and relaunch Drive 424."), Is.True);
            viewType.GetMethod("Open").Invoke(view, null);
            Assert.That(VRDisplayModeSettings.Selected, Is.EqualTo(VRDisplayMode.Monitor));
            headset.onClick.Invoke();
            Assert.That(VRDisplayModeSettings.Selected, Is.EqualTo(VRDisplayMode.VR));
            buttons.Single(b => b.name == "Auto").onClick.Invoke();
            Assert.That(VRDisplayModeSettings.NeedsRelaunch, Is.False);
            Assert.That(panel.GetComponentsInChildren<Text>().Any(t => t.text == "Detect a VR headset at launch."), Is.True);
            for (int i = 0; i < buttons.Length; i++)
                for (int j = i + 1; j < buttons.Length; j++)
                {
                    var a = (RectTransform)buttons[i].transform;
                    var b = (RectTransform)buttons[j].transform;
                    var ar = new Rect(a.anchoredPosition.x, -a.anchoredPosition.y, a.rect.width, a.rect.height);
                    var br = new Rect(b.anchoredPosition.x - 8, -b.anchoredPosition.y - 8, b.rect.width + 16, b.rect.height + 16);
                    Assert.That(ar.Overlaps(br), Is.False, buttons[i].name + " crowds " + buttons[j].name);
                }
            monitor.onClick.Invoke();
            if (!vr) Capture(canvas.GetComponent<Canvas>(), panel);
        }
        finally
        {
            Object.DestroyImmediate(canvas);
            if (material) Object.DestroyImmediate(material);
        }
    }

    static void Capture(Canvas canvas, RectTransform panel)
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_DISPLAY_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        var cameraObject = new GameObject("Display capture camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        var target = new RenderTexture(1100, 700, 24);
        var image = new Texture2D(1100, 700, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(14, 20, 25, 255);
            camera.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * .5f;
            panel.anchoredPosition = Vector2.zero;
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1100, 700), 0, 0);
            image.Apply();
            Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output, "display-menu.png"), image.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            camera.targetTexture = null;
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }
}
