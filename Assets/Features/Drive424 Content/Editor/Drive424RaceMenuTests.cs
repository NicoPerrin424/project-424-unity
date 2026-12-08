using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class Drive424RaceMenuTests
{
    static readonly byte[] Key = Enumerable.Repeat((byte)7, 32).ToArray();
    static Drive424PairAdmission Admission(long now) => new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", slot = 0,
        sessionId = new string('a', 32), leaseId = new string('b', 32), trackId = "silverstone", host = "34.153.161.55",
        port = 42486, accountUid = "admin", issuedAt = now, expiresAt = now + 3600000 };
    static byte[] Reply(byte[] request, long now, long expires, uint revision, bool admin, int code, params long[] starts)
    {
        var bytes = new byte[64 + starts.Length * 8];
        bytes[0] = 68; bytes[1] = 52; bytes[2] = 83; bytes[3] = 49; bytes[4] = 16;
        string json = System.Text.Encoding.UTF8.GetString(request, 48, request.Length - 80);
        uint id = uint.Parse(System.Text.RegularExpressions.Regex.Match(json, "\\\"id\\\":([0-9]+)").Groups[1].Value);
        BitConverter.GetBytes(id).CopyTo(bytes, 5); BitConverter.GetBytes((double)now).CopyTo(bytes, 9);
        BitConverter.GetBytes((double)expires).CopyTo(bytes, 17); BitConverter.GetBytes(revision).CopyTo(bytes, 25);
        bytes[29] = (byte)(admin ? 1 : 0); bytes[30] = (byte)code; bytes[31] = (byte)starts.Length;
        for (int i = 0; i < starts.Length; i++) BitConverter.GetBytes((double)starts[i]).CopyTo(bytes, 32 + i * 8);
        Drive424PairProtocol.Sign(bytes, Key); return bytes;
    }
    [TestCase("en-GB")]
    [TestCase("en-US")]
    [TestCase("fr-FR")]
    public void RaceTimesUseTheComputersLocalDayAndShortTime(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var type = typeof(VehiclePhysics.UI.InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.SpecialTestRaceView");
            var format = type.GetMethod("Format", BindingFlags.Static | BindingFlags.NonPublic);
            long time = new DateTimeOffset(2026, 12, 1, 0, 5, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var local = DateTimeOffset.FromUnixTimeMilliseconds(time).ToLocalTime();
            Assert.That(format.Invoke(null, new object[] { time }), Is.EqualTo(local.ToString("ddd") + " " + local.ToString("t")));
            Assert.That((string)format.Invoke(null, new object[] { time }), Does.Not.Contain("UTC"));
        } finally { CultureInfo.CurrentCulture = previous; }
    }
    [Test] public void SignedScheduleRejectsTamperingAndOutOfOrderRepliesWithoutRepeatingChanges()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), start = (long)Math.Ceiling((now + 90000) / 300000d) * 300000;
        double clock = 10; bool permitted = true; byte[] sent = null; int count = 0;
        var admission = Admission(now);
        var control = new Drive424RaceMenuControl(admission, new byte[40], Key, bytes => { sent = bytes; count++; }, () => permitted, () => clock);
        control.Open(); Assert.That(count, Is.EqualTo(1));
        var reply = Reply(sent, now, admission.expiresAt, 0, true, 0);
        reply[29] = 0; Assert.That(control.Observe(reply), Is.False);
        reply[29] = 1; Assert.That(control.Observe(reply), Is.True); Assert.That(control.Admin, Is.True);
        Assert.That(control.Change(start, false), Is.True); Assert.That(control.Change(start, false), Is.False);
        var old = Reply(sent, now, admission.expiresAt, 1, true, 1, start);
        clock += 12.1; control.Tick(false); Assert.That(control.Result, Is.EqualTo(8));
        Assert.That(count, Is.EqualTo(2), "closing/timeout never resubmits a mutation"); Assert.That(control.Observe(old), Is.False);
        clock += 3; control.Tick(true); Assert.That(count, Is.EqualTo(3));
        Assert.That(control.Observe(Reply(sent, now + 15000, admission.expiresAt, 1, true, 0, start)), Is.True);
        Assert.That(control.Starts, Is.EqualTo(new[] { start })); Assert.That(control.Change(start, false), Is.False);
        permitted = false; Assert.That(control.Admin, Is.False); Assert.That(control.Change(start, true), Is.False);
        clock += 40; control.Tick(false); Assert.That(count, Is.EqualTo(3));
    }
    [Test] public void BoundedSchedulesAndRevokedAccessRemainReadOnly()
    {
        // Keep all 96 slots inside eight hours, independently of the current five-minute phase.
        long actual = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long now = (actual - 180000) / 300000 * 300000 + 180000, start = now + 120000;
        var admission = Admission(now); admission.expiresAt = now + 28800000;
        double clock = 1; byte[] sent = null;
        var control = new Drive424RaceMenuControl(admission, new byte[40], Key, bytes => sent = bytes, () => true, () => clock);
        control.Open(); var starts = Enumerable.Range(0, 96).Select(i => start + i * 300000).ToArray();
        Assert.That(control.Observe(Reply(sent, now, admission.expiresAt, 1, false, 0, starts)), Is.True);
        Assert.That(control.Change(start, true), Is.False); Assert.That(control.Starts.Length, Is.EqualTo(96));
        clock += 15; control.Tick(true);
        Assert.That(control.Observe(Reply(sent, now + 15000, admission.expiresAt, 2, true, 0, start, start)), Is.False);
        Assert.That(control.Observe(Reply(sent, now + 15000, admission.expiresAt, 2, true, 0, starts)), Is.True);
        Assert.That(control.Change(start + 96 * 300000, false), Is.False);
        Assert.That(control.Change(start, true), Is.True);
        Assert.That(control.Observe(Reply(sent, now + 15000, admission.expiresAt, 2, false, 3, starts)), Is.True);
        Assert.That(control.Admin, Is.False); Assert.That(control.Result, Is.EqualTo(3));
    }
    [Test] public void RaceMenuRendersStableEmptyLoadedBusyAndUnavailableStates()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VehiclePhysics.UI.InputSetupDialog).Assembly;
        var type = assembly.GetType("VehiclePhysics.UI.SpecialTestRaceView");
        var style = Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"), new object[] { null, 1f });
        var root = new GameObject("Race menu fixture", typeof(RectTransform), typeof(Canvas));
        var cameraObject = new GameObject("Race menu camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color32(14, 20, 25, 255); camera.nearClipPlane = .01f;
        var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
        var scaler = root.AddComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        var section = new GameObject("Special tests", typeof(RectTransform)).GetComponent<RectTransform>();
        section.SetParent(root.transform, false); section.sizeDelta = new Vector2(820, 700);
        var view = Activator.CreateInstance(type, fields, null, new object[] { section, style }, null);
        var refresh = type.GetMethod("Refresh", fields);
        UdpClient socket = null;
        void Capture(string name)
        {
            string output = Environment.GetEnvironmentVariable("DRIVE424_MENU_PROOF"); if (string.IsNullOrEmpty(output)) return;
            Directory.CreateDirectory(output);
            foreach (var size in new[] { new Vector2Int(1440, 1000), new Vector2Int(390, 844) }) {
                var texture = new RenderTexture(size.x, size.y, 24); var previous = RenderTexture.active;
                var pixels = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                try {
                    scaler.scaleFactor = Mathf.Min((size.x - 32) / 820f, (size.y - 32) / 700f);
                    camera.targetTexture = texture; Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = texture;
                    pixels.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0); pixels.Apply();
                    File.WriteAllBytes(Path.Combine(output, name + "-" + size.x + ".png"), pixels.EncodeToPNG());
                } finally { camera.targetTexture = null; RenderTexture.active = previous; Object.DestroyImmediate(pixels); texture.Release(); Object.DestroyImmediate(texture); }
            }
        }
        try {
            type.GetMethod("Open", fields).Invoke(view, null);
            Button Find(string name) => root.GetComponentsInChildren<Button>(true).Single(button => button.name == name);
            Capture("race-unavailable"); Assert.That(Find("Add start").interactable, Is.False);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), start = (long)Math.Ceiling((now + 90000) / 300000d) * 300000;
            double clock = 1; byte[] sent = null; var admission = Admission(now);
            var control = new Drive424RaceMenuControl(admission, new byte[40], Key, bytes => sent = bytes, () => true, () => clock);
            var connection = (Drive424LiveConnection)FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
            socket = new UdpClient(); typeof(Drive424LiveConnection).GetField("socket", fields).SetValue(connection, socket);
            typeof(Drive424LiveConnection).GetField("<RaceMenu>k__BackingField", fields).SetValue(connection, control);
            type.GetField("connection", fields).SetValue(view, connection);
            control.Open(); Assert.That(control.Observe(Reply(sent, now, admission.expiresAt, 0, true, 0)), Is.True);
            refresh.Invoke(view, null); Assert.That(Find("Add start").interactable, Is.True); Capture("race-empty");
            var selected = type.GetField("selected", fields);
            Assert.That(selected.GetValue(view), Is.EqualTo(start));
            Text Clock() => root.GetComponentsInChildren<Text>().Single(text => text.name == "Current local time");
            Assert.That(Clock().text, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().ToString("ddd") + " "
                + DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().ToString("t")));
            Find("Add start").onClick.Invoke(); Capture("race-adding");
            Assert.That(selected.GetValue(view), Is.EqualTo(start), "pending additions retain the selected draft");
            Assert.That(control.Observe(Reply(sent, now, admission.expiresAt, 1, true, 1, start, start + 300000)), Is.True);
            refresh.Invoke(view, null); Capture("race-scheduled");
            Assert.That(selected.GetValue(view), Is.EqualTo(start + 600000), "confirmation selects the next unoccupied slot");
            Assert.That(Find("Add start").interactable, Is.True);
            Assert.That(Find("Earlier start").interactable, Is.False, "occupied slots cannot be selected");
            Find("Later start").onClick.Invoke(); Assert.That(selected.GetValue(view), Is.EqualTo(start + 900000));
            Find("Earlier start").onClick.Invoke(); Assert.That(selected.GetValue(view), Is.EqualTo(start + 600000));
            Find("Add start").onClick.Invoke();
            Assert.That(control.Observe(Reply(sent, now, admission.expiresAt, 1, true, 4, start, start + 300000)), Is.True);
            refresh.Invoke(view, null); Capture("race-add-failed");
            Assert.That(selected.GetValue(view), Is.EqualTo(start + 600000), "failed additions retain the draft");
            Find("Add start").onClick.Invoke();
            clock += 12.1; refresh.Invoke(view, null); Capture("race-add-unconfirmed");
            Assert.That(control.Result, Is.EqualTo(8));
            Assert.That(selected.GetValue(view), Is.EqualTo(start + 600000), "unconfirmed additions retain the draft");
            clock += 60; refresh.Invoke(view, null);
            Assert.That(control.Observe(Reply(sent, now + 72000, admission.expiresAt, 1, true, 0, start, start + 300000)), Is.True);
            refresh.Invoke(view, null);
            Assert.That(Clock().text, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(now + 72000).ToLocalTime().ToString("ddd") + " "
                + DateTimeOffset.FromUnixTimeMilliseconds(now + 72000).ToLocalTime().ToString("t")));
            Assert.That(Find("Remove start 1").interactable, Is.True);
            var positions = root.GetComponentsInChildren<Button>().ToDictionary(b => b.name, b => b.transform.position);
            Find("Remove start 1").onClick.Invoke(); refresh.Invoke(view, null); Capture("race-removing");
            Assert.That(control.Observe(Reply(sent, now, admission.expiresAt, 1, false, 3, start, start + 300000)), Is.True);
            refresh.Invoke(view, null); Capture("race-denied");
            foreach (var button in root.GetComponentsInChildren<Button>()) {
                Assert.That(button.transform.position, Is.EqualTo(positions[button.name]));
                Assert.That(((RectTransform)button.transform).rect.height, Is.GreaterThanOrEqualTo(44));
            }
            Assert.That(Find("Remove start 1").GetComponentInChildren<Text>().text, Is.EqualTo("Remove failed"));
            Assert.That(Find("Add start").interactable, Is.False);
            type.GetMethod("Hide", fields).Invoke(view, null);
            type.GetMethod("Open", fields).Invoke(view, null);
            type.GetField("connection", fields).SetValue(view, connection);
            clock += 15; control.Tick(true);
            Assert.That(control.Observe(Reply(sent, now + 87000, admission.expiresAt, 2, true, 0, start, start + 300000)), Is.True);
            refresh.Invoke(view, null);
            Assert.That(selected.GetValue(view), Is.EqualTo(start + 600000), "reopening preselects the first eligible unoccupied slot");
            clock += 15; control.Tick(true);
            Assert.That(control.Observe(Reply(sent, now + 102000, start + 603000, 2, true, 0, start, start + 300000)), Is.True);
            refresh.Invoke(view, null);
            Assert.That(Find("Add start").interactable, Is.False, "the next slot must finish before expiry");
            Assert.That(Find("Later start").interactable, Is.False);
        } finally { socket?.Close(); Object.DestroyImmediate(root); Object.DestroyImmediate(cameraObject); }
    }
}
