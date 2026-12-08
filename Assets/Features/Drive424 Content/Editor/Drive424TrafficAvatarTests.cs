using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;

public sealed class Drive424TrafficAvatarTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
    static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, Hidden).GetValue(value);
    static object Call(object value, string name, params object[] args) => value.GetType().GetMethod(name, Hidden).Invoke(value, args);
    static string Key(Drive424TrafficDisplay display, Drive424TrafficDriver driver) => (string)Call(display, "AvatarKey", driver);
    static Drive424TrafficDriver Driver(string uid, string photo) => new Drive424TrafficDriver { accountUid = uid, displayName = uid, avatarUrl = photo };
    static Texture2D Photo(Color color) {
        var texture = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        texture.SetPixels(Enumerable.Repeat(color, 256).ToArray()); texture.Apply(); return texture;
    }
    static void Seed(Drive424TrafficDisplay display, Drive424TrafficDriver driver, Texture2D photo, bool replay = false) {
        Field<Dictionary<string, Texture2D>>(display, replay ? "replayAvatars" : "avatarCache")[Key(display, driver)] = photo;
        Field<HashSet<string>>(display, replay ? "replayAvatarAttempts" : "avatarAttempts").Add(Key(display, driver));
    }
    static void Refresh(Drive424TrafficDisplay display) {
        typeof(Drive424TrafficDisplay).GetField("nextRefresh", Hidden).SetValue(display, 0f); Call(display, "Update");
    }
    static RawImage Shown(Drive424TrafficDisplay display) => Field<RawImage[]>(display, "photos").First(photo => photo.gameObject.transform.parent.gameObject.activeSelf);
    static Drive424PairClient Peer() {
        var peer = Drive424PairClient.CreateRecordingPeer();
        Assert.That(peer.AcceptRecording(new Drive424PairProtocol.State { sequence = 1, timed = true, sourceTime = 1,
            sentAt = 1, rotation = Quaternion.identity, simulationRate = 1 }, Drive424PairClient.Now, 0), Is.True);
        return peer;
    }
    [Test] public void LiveSeatReplacementUsesTheNewDriversCachedPhotoAndThenInitials() {
        var owner = new GameObject("Avatar owner"); owner.SetActive(false); var remote = new GameObject("Avatar remote");
        var display = owner.AddComponent<Drive424TrafficDisplay>(); var peer = Peer();
        try {
            display.Initialize(owner.transform);
            var a = Driver("Alex Driver", "https://storage.googleapis.com/a.png");
            var b = Driver("Blair Driver", "https://storage.googleapis.com/b.png");
            var first = Photo(Color.red); var second = Photo(Color.blue); Seed(display, a, first); Seed(display, b, second);
            display.Register("seat", remote.transform, a, () => true); Refresh(display); Assert.That(Shown(display).texture, Is.SameAs(first));
            display.RegisterPeer("seat", peer, b); Refresh(display); Assert.That(Shown(display).texture, Is.SameAs(second));
            b.avatarUrl = ""; display.RegisterPeer("seat", peer, b); Refresh(display);
            Assert.That(Shown(display).enabled, Is.False);
            Assert.That(Field<Text[]>(display, "initials").First(text => text.transform.parent.gameObject.activeSelf).text, Is.EqualTo("BD"));
        } finally { peer.Dispose(); UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(remote); }
    }
    [Test] public void PhotoChangesForTheSameAccountDoNotReuseThePreviousUrl() {
        var owner = new GameObject("Photo change owner"); owner.SetActive(false); var remote = new GameObject("Photo change remote");
        var display = owner.AddComponent<Drive424TrafficDisplay>();
        try {
            display.Initialize(owner.transform); var driver = Driver("Alex", "https://storage.googleapis.com/old.png");
            Seed(display, driver, Photo(Color.red)); display.Register("seat", remote.transform, driver, () => true);
            driver.avatarUrl = ""; display.Register("seat", remote.transform, driver, () => true); Refresh(display);
            Assert.That(Shown(display).enabled, Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(remote); }
    }
    [Test] public void ReplayCompletionSurvivesFollowSwitchAndCannotPaintAReusedSeat() {
        var owner = new GameObject("Replay avatar owner"); owner.SetActive(false); var remote = new GameObject("Replay avatar remote");
        var display = owner.AddComponent<Drive424TrafficDisplay>(); var image = Photo(Color.blue);
        try {
            display.Initialize(owner.transform); display.SetReplayObserver(remote.transform, "Following", () => 1);
            var a = Driver("Alex", "https://storage.googleapis.com/a.png"); var b = Driver("Blair", "https://storage.googleapis.com/b.png");
            string key = Key(display, a); Field<HashSet<string>>(display, "replayAvatarAttempts").Add(key);
            display.Register("seat", remote.transform, a, () => true); display.Remove("seat");
            display.Register("seat", remote.transform, b, () => true);
            Field<HashSet<string>>(display, "replayAvatarAttempts").Add(Key(display, b));
            Call(display, "StoreAvatar", true, key, null, image.EncodeToPNG());
            Refresh(display); Assert.That(Shown(display).enabled, Is.False);
            display.Register("seat", remote.transform, a, () => true); Refresh(display);
            Assert.That(Shown(display).enabled, Is.True);
            Assert.That(Field<HashSet<string>>(display, "replayAvatarAttempts").Count, Is.EqualTo(2));
            display.SetReplayObserver(null, null, null);
            Call(display, "StoreAvatar", true, "late", null, image.EncodeToPNG());
            Assert.That(Field<Dictionary<string, Texture2D>>(display, "replayAvatars").ContainsKey("late"), Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(remote); }
    }
    [Test] public void RepeatedReplayRowsConsumeOnlyOneAttemptForTheSamePhoto() {
        var owner = new GameObject("Repeated avatar owner"); owner.SetActive(false); var remote = new GameObject("Repeated avatar remote");
        var display = owner.AddComponent<Drive424TrafficDisplay>(); int attempts = 0;
        try {
            display.Initialize(owner.transform); display.SetReplayObserver(remote.transform, "Following", () => 1, () => { attempts++; return false; });
            var driver = Driver("Alex", "https://storage.googleapis.com/a.png");
            display.Register("one", remote.transform, driver, () => true); display.Register("two", remote.transform, driver, () => true);
            Refresh(display); display.Remove("one"); display.Register("one", remote.transform, driver, () => true); Refresh(display);
            Assert.That(attempts, Is.EqualTo(1));
        } finally { UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(remote); }
    }
    [Test] public void AvatarRequestsUseTheFixedEndpointScopedGrantAndExactSeatWithoutChangingTheName() {
        var owner = new GameObject("Avatar request owner"); owner.SetActive(false);
        var display = owner.AddComponent<Drive424TrafficDisplay>();
        try {
            var driver = Driver("Alex", "https://storage.googleapis.com/a.webp");
            var access = new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), token = "scoped.permission" };
            using (var request = (UnityEngine.Networking.UnityWebRequest)Call(display, "CreateAvatarRequest", driver, access)) {
                Assert.That(request.url, Is.EqualTo("https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424Avatar"));
                Assert.That(request.method, Is.EqualTo("POST")); Assert.That(request.timeout, Is.EqualTo(5)); Assert.That(request.redirectLimit, Is.EqualTo(0));
                Assert.That(request.GetRequestHeader("Authorization"), Is.EqualTo("Replay scoped.permission"));
                StringAssert.Contains("a.webp", System.Text.Encoding.UTF8.GetString(request.uploadHandler.data));
            }
            driver.liveSessionId = new string('a', 32); driver.liveLeaseId = new string('b', 32); driver.liveSlot = 3;
            string key = Key(display, driver);
            using (var request = (UnityEngine.Networking.UnityWebRequest)Call(display, "CreateAvatarRequest", driver, access)) {
                string body = System.Text.Encoding.UTF8.GetString(request.uploadHandler.data);
                StringAssert.Contains(driver.liveLeaseId, body); StringAssert.Contains("\"slot\":3", body); StringAssert.DoesNotContain("avatarUrl", body);
            }
            driver.liveLeaseId = new string('c', 32); Assert.That(Key(display, driver), Is.Not.EqualTo(key));
            Assert.That(driver.displayName, Is.EqualTo("Alex"));
        } finally { UnityEngine.Object.DestroyImmediate(owner); }
    }
    [Test] public void UnityDecodesTheServersRealWebPConversionProof() {
        string file = Environment.GetEnvironmentVariable("DRIVE424_AVATAR_PNG"); if (string.IsNullOrEmpty(file)) Assert.Ignore("Optional server/Unity proof");
        var owner = new GameObject("Conversion proof owner"); owner.SetActive(false); var remote = new GameObject("Conversion proof remote");
        var display = owner.AddComponent<Drive424TrafficDisplay>();
        try {
            display.Initialize(owner.transform); var driver = Driver("Photo", "https://storage.googleapis.com/a.webp");
            display.Register("seat", remote.transform, driver, () => true);
            Call(display, "StoreAvatar", false, Key(display, driver), null, File.ReadAllBytes(file)); Refresh(display);
            Assert.That(Shown(display).enabled, Is.True); Assert.That(Shown(display).texture.width, Is.EqualTo(180));
            Assert.That(Shown(display).texture.height, Is.EqualTo(120));
        } finally { UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(remote); }
    }
    [Test] public void SignedLivePacketsBindPhotosToTheExactLeaseAndLeaveReplayCarsWithoutProfileReads() {
        byte[] key = new byte[32]; long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", slot = 0,
            host = "34.153.161.55", port = 42486, accountUid = "viewer", trackId = "silverstone",
            sessionId = new string('a', 32), leaseId = new string('b', 32), issuedAt = utc,
            expiresAt = utc + 600000, key = Convert.ToBase64String(key), ticket = Convert.ToBase64String(new byte[64]) };
        using (var relay = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
        using (var connection = new Drive424LiveConnection(admission, "Blair Driver", "blue")) {
            Field<System.Net.Sockets.UdpClient>(connection, "socket").Close();
            var local = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            local.Connect((System.Net.IPEndPoint)relay.Client.LocalEndPoint);
            typeof(Drive424LiveConnection).GetField("socket", Hidden).SetValue(connection, local);
            typeof(Drive424LiveConnection).GetField("nextSend", Hidden).SetValue(connection, double.MaxValue);
            byte[] appearance = Field<byte[]>(connection, "encryptedAppearance");
            for (int i = 0; i < 2; i++) {
                var state = new Drive424PairProtocol.State { sequence = (uint)(i + 1), slot = 1, timed = true,
                    sourceTime = i + 1, sentAt = Drive424PairClient.Now, rotation = Quaternion.identity, simulationRate = 1 };
                byte[] encoded = Drive424PairProtocol.Encode(state, new byte[0], key, 1);
                var packet = new byte[120 + 24 + appearance.Length + 32]; Array.Copy(encoded, packet, 120);
                packet[2] = 83; packet[46] = (byte)i;
                for (int j = 0; j < 16; j++) packet[120 + j] = (byte)(i == 0 ? 0x22 : 0x33);
                BitConverter.GetBytes((double)(utc + i)).CopyTo(packet, 136); appearance.CopyTo(packet, 144);
                Drive424PairProtocol.Sign(packet, key);
                relay.Send(packet, packet.Length, (System.Net.IPEndPoint)local.Client.LocalEndPoint);
                Assert.That(System.Threading.SpinWait.SpinUntil(() => local.Available > 0, 1000), Is.True);
                connection.Step(null); var driver = connection.Driver(1);
                Assert.That(driver.displayName, Is.EqualTo("Blair Driver"));
                if (i == 0) {
                    Assert.That(driver.liveSessionId, Is.EqualTo(admission.sessionId)); Assert.That(driver.liveSlot, Is.EqualTo(1));
                    Assert.That(driver.liveLeaseId, Is.EqualTo(new string('2', 32))); Assert.That(driver.liveTrackId, Is.EqualTo("silverstone"));
                } else Assert.That(driver.liveLeaseId, Is.Null);
            }
        }
    }
    [Test] public void ANewPermissionDiscardsAnOldDirectPhotoCompletion() {
        var owner = new GameObject("Permission avatar owner"); owner.SetActive(false); var display = owner.AddComponent<Drive424TrafficDisplay>();
        var access = new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, accountUid = "viewer", trackId = "silverstone", token = "scoped.permission",
            expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
            indexUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
            chunkUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk" };
        var texture = Photo(Color.blue);
        try {
            Drive424RecordingAccess.SetEditorAccess(access, "viewer", "silverstone");
            Call(display, "StoreAvatar", false, "old-direct-photo", null, texture.EncodeToPNG());
            Assert.That(Field<Dictionary<string, Texture2D>>(display, "avatarCache").Count, Is.Zero);
        } finally { Drive424RecordingAccess.ClearEditorAccess(access); UnityEngine.Object.DestroyImmediate(texture); UnityEngine.Object.DestroyImmediate(owner); }
    }
    [TestCase(1920, 1080)] [TestCase(390, 844)]
    public void CaptureSeatReplacementAtDesktopAndNarrowSizes(int width, int height) {
        string output = Environment.GetEnvironmentVariable("DRIVE424_AVATAR_CAPTURES"); if (string.IsNullOrEmpty(output)) Assert.Ignore("Optional raster proof");
        var owner = new GameObject("Avatar render owner"); owner.SetActive(false); var remote = new GameObject("Avatar render remote");
        var cameraObject = new GameObject("Avatar proof camera"); var camera = cameraObject.AddComponent<Camera>();
        var target = new RenderTexture(width, height, 24); var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        var display = owner.AddComponent<Drive424TrafficDisplay>(); var peer = Peer();
        var previous = RenderTexture.active;
        try {
            display.Initialize(owner.transform, "Chris Driver"); display.ShowSession("active");
            var a = Driver("Alex Driver", "https://storage.googleapis.com/a.png"); var b = Driver("Blair Driver", "https://storage.googleapis.com/b.png");
            Seed(display, a, Photo(new Color(.8f, .15f, .12f))); Seed(display, b, Photo(new Color(.12f, .45f, .8f)));
            display.Register("seat", remote.transform, a, () => true); display.RegisterPeer("seat", peer, b); Refresh(display);
            camera.targetTexture = target; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.025f, .03f, .04f);
            camera.orthographic = true; camera.nearClipPlane = .01f;
            var canvas = Field<Canvas>(display, "canvas"); canvas.transform.SetParent(null, false); canvas.gameObject.SetActive(true); canvas.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1; canvas.enabled = true;
            Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
            Assert.That(pixels.GetPixels32().Count(pixel => pixel.r > 100 || pixel.g > 100 || pixel.b > 100), Is.GreaterThan(100), "Proof must contain the actual HUD");
            Directory.CreateDirectory(output); File.WriteAllBytes(Path.Combine(output, width + "x" + height + ".png"), pixels.EncodeToPNG());
        } finally {
            RenderTexture.active = previous; camera.targetTexture = null; target.Release(); peer.Dispose();
            UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(remote); UnityEngine.Object.DestroyImmediate(cameraObject);
            UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels);
        }
    }
}
