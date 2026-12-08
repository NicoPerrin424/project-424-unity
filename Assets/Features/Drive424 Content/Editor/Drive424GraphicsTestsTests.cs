using System;
using System.Linq;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class Drive424GraphicsTestsTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void LaunchValuesAreUntouchedAndEveryOptionChangesLiveWithinBounds()
    {
        using (var settings = new Drive424GraphicsSettings()) {
            int tier = QualitySettings.GetQualityLevel(), sync = QualitySettings.vSyncCount;
            float timestep = Time.fixedDeltaTime, lod = QualitySettings.lodBias;
            Assert.That(settings.Changed, Is.False);
            foreach (Drive424GraphicsOption option in Enum.GetValues(typeof(Drive424GraphicsOption))) {
                for (int i = 0; i < 12; i++) settings.Adjust(option, -1);
                Assert.That(settings.CanAdjust(option, -1), Is.False, option + " lower bound: " + Drive424GraphicsSettings.Current(option));
                float low = Drive424GraphicsSettings.Current(option);
                settings.Adjust(option, -1);
                Assert.That(Drive424GraphicsSettings.Current(option), Is.EqualTo(low));
                for (int i = 0; i < 12; i++) settings.Adjust(option, 1);
                Assert.That(settings.CanAdjust(option, 1), Is.False, option + " upper bound: " + Drive424GraphicsSettings.Current(option));
                Assert.That(Drive424GraphicsSettings.Current(option), Is.GreaterThan(low));
                settings.Restore();
                Assert.That(settings.Changed, Is.False);
            }
            Assert.That(QualitySettings.GetQualityLevel(), Is.EqualTo(tier));
            Assert.That(QualitySettings.vSyncCount, Is.EqualTo(sync));
            Assert.That(QualitySettings.lodBias, Is.EqualTo(lod));
            Assert.That(Time.fixedDeltaTime, Is.EqualTo(timestep));
        }
    }

    [Test]
    public void LighterPresetAppliesImmediatelyAndRestoresTheExactLaunchConfiguration()
    {
        using (var original = new Drive424GraphicsSettings()) {
            QualitySettings.antiAliasing = 8; QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowDistance = 137; QualitySettings.shadowCascades = 4;
            using (var settings = new Drive424GraphicsSettings()) {
                settings.Lighter();
                Assert.That(QualitySettings.antiAliasing, Is.EqualTo(2));
                Assert.That(QualitySettings.shadows, Is.EqualTo(ShadowQuality.HardOnly));
                Assert.That(QualitySettings.shadowResolution, Is.EqualTo(ShadowResolution.High));
                Assert.That(QualitySettings.shadowDistance, Is.EqualTo(100));
                Assert.That(QualitySettings.shadowCascades, Is.EqualTo(2));
                settings.Adjust(Drive424GraphicsOption.ShadowDistance, 1);
                Assert.That(QualitySettings.shadowDistance, Is.EqualTo(137), "An unusual launch value remains selectable.");
                settings.Restore();
                Assert.That(QualitySettings.antiAliasing, Is.EqualTo(8));
                Assert.That(QualitySettings.shadowDistance, Is.EqualTo(137));
                Assert.That(settings.Changed, Is.False);
            }
        }
    }

    [Test]
    public void LighterPresetDoesNotIncreaseAnAlreadyLowLaunchConfiguration()
    {
        using (var original = new Drive424GraphicsSettings()) {
            QualitySettings.antiAliasing = 0; QualitySettings.shadows = ShadowQuality.Disable;
            QualitySettings.shadowResolution = ShadowResolution.Low;
            QualitySettings.shadowDistance = 35; QualitySettings.shadowCascades = 1;
            using (var settings = new Drive424GraphicsSettings()) {
                settings.Lighter();
                Assert.That(settings.Changed, Is.False);
            }
        }
    }

    [Test]
    public void GraphicsControlsRequireSignedAdminStatusAndRestoreOnSessionEnd()
    {
        var root = new GameObject("Graphics access fixture");
        var runtime = root.AddComponent<Drive424LiveRuntime>();
        var tests = root.AddComponent<Drive424GraphicsTests>();
        typeof(Drive424GraphicsTests).GetMethod("Awake", Private).Invoke(tests, null);
        var socket = new UdpClient();
        var connection = (Drive424LiveConnection)FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
        var key = Enumerable.Repeat((byte)3, 32).ToArray();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", slot = 0,
            sessionId = new string('a', 32), leaseId = new string('b', 32), trackId = "silverstone",
            host = "34.153.161.55", port = 42486, accountUid = "test", issuedAt = now, expiresAt = now + Drive424PairAdmission.Lifetime };
        var control = new Drive424ReplayControl(admission, new byte[40], key, _ => {});
        typeof(Drive424LiveConnection).GetField("socket", Private).SetValue(connection, socket);
        typeof(Drive424LiveConnection).GetField("<Replay>k__BackingField", Private).SetValue(connection, control);
        typeof(Drive424LiveRuntime).GetField("connection", Private).SetValue(runtime, connection);
        var assembly = typeof(VehiclePhysics.UI.InputSetupDialog).Assembly;
        var style = Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"), new object[] { null, 1f });
        var section = new GameObject("Graphics section", typeof(RectTransform));
        var viewType = assembly.GetType("VehiclePhysics.UI.SpecialTestGraphicsView");
        var view = Activator.CreateInstance(viewType, Private, null, new object[] { section.GetComponent<RectTransform>(), style }, null);
        string performanceDirectory = Path.Combine(Path.GetTempPath(), "drive424-performance-access-" + Guid.NewGuid().ToString("N"));
        void Call(string method) => viewType.GetMethod(method, Private).Invoke(view, null);
        Button Button(string name) => section.GetComponentsInChildren<Button>(true).Single(b => b.name == name);
        void Reply(bool admin, bool signed = true)
        {
            control.Refresh();
            var body = Encoding.UTF8.GetBytes("{\"id\":0,\"admin\":" + (admin ? "true" : "false") + ",\"available\":9,\"count\":0}");
            var bytes = new byte[5 + body.Length + Drive424PairProtocol.Mac];
            bytes[0] = 68; bytes[1] = 52; bytes[2] = 83; bytes[3] = 49; bytes[4] = 9; body.CopyTo(bytes, 5);
            if (signed) Drive424PairProtocol.Sign(bytes, key);
            Assert.That(control.Observe(bytes), Is.EqualTo(signed));
            Call("Refresh");
        }
        try {
            Call("Open");
            Assert.That(Button("Lighter graphics").interactable, Is.False);
            Assert.That(Button("Record performance · 6 min").interactable, Is.False);
            var recorder = root.GetComponent<Drive424PerformanceCapture>();
            Assert.That(typeof(Drive424PerformanceCapture).GetMethod("Begin", Private).Invoke(recorder, new object[] { tests }), Is.False);
            Reply(true, false);
            Assert.That(Button("Lighter graphics").interactable, Is.False);
            Reply(false);
            typeof(Drive424GraphicsTests).GetMethod("Lighter", Private).Invoke(tests, null);
            Assert.That(tests.Settings.Changed, Is.False, "The controller also checks access.");
            Reply(true);
            Assert.That(Button("Lighter graphics").interactable, Is.True);
            Assert.That(Button("Record performance · 6 min").interactable, Is.True);
            Capture(section, "graphics-defaults");
            Button("Lighter graphics").onClick.Invoke();
            Capture(section, "graphics-lighter");
            Assert.That(QualitySettings.shadowDistance, Is.LessThanOrEqualTo(100));
            Assert.That(section.GetComponentsInChildren<Text>().Count(text => text.text.StartsWith("Default ")), Is.EqualTo(5));
            // Closing/reopening a page must not reset its shared runtime settings.
            float changedDistance = QualitySettings.shadowDistance;
            Call("Hide"); Call("Open");
            Assert.That(QualitySettings.shadowDistance, Is.EqualTo(changedDistance));
            Reply(true);
            typeof(Drive424ReplayControl).GetField("receivedAt", Private).SetValue(control, double.NegativeInfinity);
            Call("Refresh");
            Assert.That(Button("Lighter graphics").interactable, Is.False, "Expired access requires an explicit refresh.");
            Assert.That(Button("Record performance · 6 min").interactable, Is.False);
            Assert.That(Button("Restore defaults").interactable, Is.EqualTo(tests.Settings.Changed));
            Reply(true);
            Button("Record performance · 6 min").onClick.Invoke();
            Assert.That(recorder.Recording, Is.True);
            Assert.That(Button("Record performance · 6 min").GetComponentInChildren<Text>().text, Is.EqualTo("Stop performance recording"));
            string performancePath = Path.Combine(performanceDirectory, "performance.jsonl");
            typeof(Drive424PerformanceCapture).GetField("output", Private).SetValue(recorder, performancePath);
            Call("Hide"); Call("Open");
            Assert.That(recorder.Recording, Is.True, "Returning to driving preserves the recording.");
            Reply(false);
            typeof(Drive424PerformanceCapture).GetMethod("LateUpdate", Private).Invoke(recorder, null);
            Assert.That(recorder.Recording, Is.False, "Observed admin revocation ends capture.");
            var saving = (System.Threading.Tasks.Task)typeof(Drive424PerformanceCapture).GetField("saving", Private).GetValue(recorder);
            Assert.That(saving.Wait(5000), Is.True);
            typeof(Drive424PerformanceCapture).GetMethod("Update", Private).Invoke(recorder, null);
            Assert.That(recorder.SavedPath, Is.EqualTo(performancePath));
            Assert.That(File.ReadAllText(performancePath), Does.Contain("session or admin access ended"));
            typeof(Drive424GraphicsTests).GetMethod("Update", Private).Invoke(tests, null);
            Assert.That(tests.Settings.Changed, Is.False, "An observed role revocation restores defaults.");
            Reply(true); Button("Lighter graphics").onClick.Invoke();
            typeof(Drive424LiveRuntime).GetField("connection", Private).SetValue(runtime, null);
            typeof(Drive424GraphicsTests).GetMethod("Update", Private).Invoke(tests, null);
            Assert.That(tests.Settings.Changed, Is.False, "Ending the live session restores global quality values.");
            Call("Refresh");
            Assert.That(Button("Lighter graphics").interactable, Is.False);
            Canvas.ForceUpdateCanvases();
            foreach (var button in section.GetComponentsInChildren<Button>())
                Assert.That(((RectTransform)button.transform).rect.height, Is.GreaterThanOrEqualTo(44));
        } finally {
            tests.Settings.Restore();
            typeof(Drive424LiveRuntime).GetField("connection", Private).SetValue(runtime, null);
            socket.Close(); Object.DestroyImmediate(section); Object.DestroyImmediate(root);
            if (Directory.Exists(performanceDirectory)) Directory.Delete(performanceDirectory, true);
        }
    }

    static void Capture(GameObject section, string name)
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_GRAPHICS_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        var root = new GameObject("Graphics capture", typeof(RectTransform), typeof(Canvas));
        var cameraRoot = new GameObject("Graphics capture camera", typeof(Camera));
        var camera = cameraRoot.GetComponent<Camera>();
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; scaler.scaleFactor = 1.2f;
        var rect = section.GetComponent<RectTransform>();
        rect.SetParent(root.transform, false); rect.sizeDelta = new Vector2(820, 820);
        var texture = new RenderTexture(1100, 1120, 24);
        var previous = RenderTexture.active;
        var pixels = new Texture2D(1100, 1120, TextureFormat.RGB24, false);
        try {
            camera.targetTexture = texture; Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = texture;
            pixels.ReadPixels(new Rect(0, 0, 1100, 1120), 0, 0); pixels.Apply();
            File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
        } finally {
            section.transform.SetParent(null, false); camera.targetTexture = null; RenderTexture.active = previous;
            texture.Release(); Object.DestroyImmediate(texture); Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(root); Object.DestroyImmediate(cameraRoot);
        }
    }
}
