using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics;

public class Perrinn424VrRecenterTests
{
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void InitialCenterWaitsForTrackingAndNeverRepeatsForMovementOrRecovery()
    {
        var go = new GameObject("Initial seat calibration");
        go.SetActive(false);
        var camera = go.AddComponent<VRCamera>();
        try
        {
            var center = typeof(VRCamera).GetMethod("CenterInitialPose", PrivateInstance);
            var offset = typeof(VRCamera).GetField("m_positionOffset", PrivateInstance);
            var rotation = typeof(VRCamera).GetField("m_rotationOffset", PrivateInstance);
            // A previous session's offset must be replaced only by valid tracking.
            offset.SetValue(camera, Vector3.one * 5);
            var head = new Vector3(.4f, 1.7f, -.3f);
            var heading = Quaternion.Euler(0, 65, 0);
            center.Invoke(camera, new object[] { false, head, heading });
            Assert.That((Vector3)offset.GetValue(camera), Is.EqualTo(Vector3.one * 5));
            center.Invoke(camera, new object[] { true, head, heading });
            var seatRotation = (Quaternion)rotation.GetValue(camera);
            Assert.That((Vector3)offset.GetValue(camera), Is.EqualTo(-head));
            Assert.That(Quaternion.Angle(seatRotation * heading, Quaternion.identity), Is.LessThan(.01f));
            var moved = head + Vector3.right * .2f;
            center.Invoke(camera, new object[] { false, Vector3.zero, Quaternion.identity });
            center.Invoke(camera, new object[] { true, moved, Quaternion.Euler(0, 100, 0) });
            Assert.That((Vector3)offset.GetValue(camera), Is.EqualTo(-head));
            Assert.That(Quaternion.Angle((Quaternion)rotation.GetValue(camera), seatRotation), Is.LessThan(.01f));
            Assert.That((seatRotation * (moved + (Vector3)offset.GetValue(camera))).magnitude, Is.EqualTo(.2f).Within(.0001f));
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Test]
    public void TiltUsesPhysicalUpAndIgnoresHeading()
    {
        Quaternion[] poses = { Quaternion.identity, Quaternion.Euler(0, 137, 0), Quaternion.Euler(12, 0, 0), Quaternion.Euler(0, 0, -8), Quaternion.Euler(180, 0, 0) };
        float[] expected = { 0, 0, 12, 8, 180 };
        for (int i = 0; i < poses.Length; ++i)
            Assert.That(VRCamera.CalculateHeadsetTilt(poses[i]), Is.EqualTo(expected[i]).Within(.01f));
        var combined = Quaternion.Euler(7, 0, -9);
        float tilt = VRCamera.CalculateHeadsetTilt(combined);
        Assert.That(tilt, Is.GreaterThan(9));
        Assert.That(VRCamera.CalculateHeadsetTilt(Quaternion.Euler(0, 123, 0) * combined), Is.EqualTo(tilt).Within(.01f));
    }

    [UnityTest]
    public IEnumerator HoldShowsGuideAndOnlyReleaseRequestsRecenter()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        float previousTimeScale = Time.timeScale;
        var go = new GameObject("VR recenter test camera");
        go.SetActive(false);
        var camera = go.AddComponent<Camera>();
        var controller = go.AddComponent<VRCamera>();
        controller.autoInitializeVR = false;
        controller.forceDeviceTrackingMode = false;
        go.SetActive(true);
        // Drive the same transition method as Update, without relying on a physical H key.
        controller.enabled = false;
        try
        {
            Assert.That(Input(controller, false, true, false), Is.False, "An unarmed release does nothing.");
            Assert.That(go.transform.Find("VR Recenter Guide"), Is.Null);
            Assert.That(Input(controller, true, false, true), Is.False, "Press must not recenter.");
            var guide = go.transform.Find("VR Recenter Guide");
            Assert.That(guide.gameObject.activeSelf, Is.True);
            Assert.That(guide.GetComponent<Canvas>().renderMode, Is.EqualTo(RenderMode.WorldSpace));
            Assert.That(guide.GetComponent<Canvas>().worldCamera, Is.SameAs(camera));
            Assert.That(guide.Find("Label").GetComponent<Text>().text, Is.EqualTo("HEAD LEVEL"));
            Assert.That(guide.Find("Instruction").GetComponent<Text>().text, Does.Contain("Release H to recenter"));
            if (!VRCamera.IsVRActive()) Assert.That(guide.Find("Angle").GetComponent<Text>().text, Is.EqualTo("--°"));

            Time.timeScale = 0;
            Assert.That(Input(controller, false, false, true), Is.False, "Holding while paused must not recenter.");
            go.transform.SetPositionAndRotation(new Vector3(10, 20, -30), Quaternion.Euler(17, 123, -8));
            var viewport = camera.WorldToViewportPoint(guide.position);
            Assert.That(viewport.x, Is.EqualTo(.5f).Within(.001f));
            Assert.That(viewport.y, Is.EqualTo(.5f).Within(.001f));
            Assert.That(Quaternion.Angle(guide.rotation, camera.transform.rotation), Is.LessThan(.001f));
            Assert.That(guide.GetComponentInChildren<Graphic>().material.shader.isSupported, Is.True);

            foreach (float degrees in new[] { 0f, 1f, 1.1f, 4.2f, 4.8f, float.NaN })
            {
                Show(controller, degrees);
                var angle = guide.Find("Angle").GetComponent<Text>();
                string expected = float.IsNaN(degrees) ? "--°" : degrees < .5f ? "0°" : degrees < 1.5f ? "1°" : degrees < 4.5f ? "4°" : "5°";
                Assert.That(angle.text, Is.EqualTo(expected));
                Color expectedColour = float.IsNaN(degrees) ? (Color)new Color32(167, 176, 184, 255)
                    : degrees <= 1 ? (Color)new Color32(105, 230, 161, 255) : new Color32(255, 194, 107, 255);
                Assert.That(angle.color, Is.EqualTo(expectedColour));
                yield return null; // Allow the dynamic font atlas to rebuild before capture.
                if (degrees == 0 || degrees == 4.2f) Capture(camera, guide, degrees == 0 ? "level" : "tilted");
            }

            Assert.That(Input(controller, false, true, false), Is.True, "Release requests exactly one recenter.");
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(Input(controller, false, true, false), Is.False, "Release must not repeat.");
            Input(controller, true, false, true);
            Invoke(controller, "OnApplicationFocus", false);
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(Input(controller, false, true, false), Is.False, "Losing focus cancels the pending recenter.");
            Input(controller, true, false, true);
            Invoke(controller, "OnApplicationPause", true);
            Assert.That(Input(controller, false, true, false), Is.False, "Suspending cancels the pending recenter.");
            Input(controller, true, false, true);
            Assert.That(Input(controller, false, false, false), Is.False, "A missing key-up cancels without recentering.");
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Input(controller, true, false, true);
            Invoke(controller, "OnDisable");
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(Input(controller, false, true, false), Is.False, "Changing cameras cancels the pending recenter.");
        }
        finally
        {
            Time.timeScale = previousTimeScale;
            Object.DestroyImmediate(go);
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator SettingsHoldUsesTheKeyboardGuideAndCancelsWithoutRecenter()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var go = new GameObject("Settings recenter camera");
        go.SetActive(false);
        go.AddComponent<Camera>();
        var controller = go.AddComponent<VRCamera>();
        controller.autoInitializeVR = false;
        controller.forceDeviceTrackingMode = false;
        go.SetActive(true);
        try
        {
            Assert.That(controller.UpdateSettingsRecenter(false, true, false, "trigger"), Is.False);
            Assert.That(controller.UpdateSettingsRecenter(true, false, true, "trigger"), Is.False);
            var guide = go.transform.Find("VR Recenter Guide");
            Assert.That(guide.gameObject.activeSelf, Is.True);
            Assert.That(guide.Find("Instruction").GetComponent<Text>().text, Does.Contain("Release trigger"));
            Invoke(controller, "Update");
            Assert.That(guide.gameObject.activeSelf, Is.True, "An idle H key cannot cancel the controller hold.");
            Assert.That(controller.UpdateSettingsRecenter(false, true, false, "trigger"), Is.True);
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(controller.UpdateSettingsRecenter(false, true, false, "trigger"), Is.False,
                "A controller release requests exactly one recenter.");

            controller.UpdateSettingsRecenter(true, false, true, "mouse button");
            Assert.That(guide.Find("Instruction").GetComponent<Text>().text, Does.Contain("Release mouse button"));
            controller.CancelSettingsRecenter();
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(controller.UpdateSettingsRecenter(false, true, false, "mouse button"), Is.False,
                "Tracking loss or switching pointer source must cancel without recentering.");

            controller.UpdateSettingsRecenter(true, false, true, "trigger");
            Invoke(controller, "OnApplicationFocus", false);
            Assert.That(controller.UpdateSettingsRecenter(false, true, false, "trigger"), Is.False);
            Assert.That(guide.gameObject.activeSelf, Is.False);
            controller.UpdateSettingsRecenter(true, false, true, "trigger");
            controller.enabled = false;
            Assert.That(controller.UpdateSettingsRecenter(false, true, false, "trigger"), Is.False);
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Input(controller, true, false, true);
            Assert.That(guide.Find("Instruction").GetComponent<Text>().text, Does.Contain("Release H"),
                "Keyboard recenter must restore its own release instruction.");
        }
        finally { Object.DestroyImmediate(go); }
        yield return new ExitPlayMode();
    }

    static bool Input(VRCamera controller, bool pressed, bool released, bool held)
    {
        return (bool)Invoke(controller, "UpdateRecenterInput", pressed, released, held);
    }

    static object Invoke(VRCamera controller, string method, params object[] args)
    {
        return typeof(VRCamera).GetMethod(method, PrivateInstance).Invoke(controller, args);
    }

    static void Show(VRCamera controller, float degrees)
    {
        var guide = typeof(VRCamera).GetField("m_recenterGuide", PrivateInstance).GetValue(controller);
        guide.GetType().GetMethod("Show").Invoke(guide, new object[] { degrees });
    }

    static void Capture(Camera camera, Transform guide, string name)
    {
        Canvas.ForceUpdateCanvases();
        foreach (var text in guide.GetComponentsInChildren<Text>())
        {
            Assert.That(text.cachedTextGenerator.vertexCount, Is.GreaterThan(0), text.name + " must render.");
            Assert.That(text.cachedTextGenerator.lineCount, Is.EqualTo(text.name == "Instruction" ? 2 : 1), text.name + " must fit.");
        }
        var target = new RenderTexture(1280, 720, 24);
        var previousTarget = camera.targetTexture;
        var previousActive = RenderTexture.active;
        var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            pixels.Apply();
            Directory.CreateDirectory("Private/VRRecenterReview");
            File.WriteAllBytes("Private/VRRecenterReview/guide-" + name + ".png", pixels.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(pixels);
        }
    }
}
